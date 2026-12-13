using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Users (api-proposal.md §2.1, §2.3): every host, main or not, creates and lists users the same way. A user runs, for
// now, on a player of today's runtime that the host ticks but keeps apart from its players.
public partial class EnhancedInput
{
    private readonly InputWorld _world = new();
    private bool _closingDown;   // the host is being deleted: its users are closing and no new one is made

    /// <summary>Raised when a user is created, after it loaded its configuration.</summary>
    [Signal] public delegate void UserCreatedEventHandler(InputUser user);

    /// <summary>Raised when a user has closed, after its own <see cref="InputUser.Closed"/>.</summary>
    [Signal] public delegate void UserClosedEventHandler(InputUser user);

    /// <summary>
    /// Creates a user and returns it. Transactional: when the route conflicts with another user's claims
    ///, no user is created. A user that takes a device another user's filter selected cuts that
    /// user's held input on it (<see cref="InputEndReason.DeviceReassigned"/>). The user loads the options'
    /// configuration (null: the host's, as it is now: a later change of the host's configuration does not reach the
    /// user) and, by default, activates its startup contexts. A user's actions are mirrored to Godot's InputMap only with
    /// <see cref="InputUserOptions.MirrorsToInputMap"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">An empty route, a device of another host, or mirroring asked of a host that is
    /// not the main host.</exception>
    /// <exception cref="InputRouteConflictException">Another user claims what the route claims.</exception>
    /// <exception cref="InvalidOperationException">The host is being deleted.</exception>
    public InputUser CreateUser(InputRoute route, InputUserOptions options = null)
    {
        CheckRoute(route);
        if (options?.MirrorsToInputMap == true && (!IsMainHost || Instance != this))
            throw new ArgumentException("Only a user of the main host (IsMainHost, EnhancedInput.Instance) can mirror to Godot's InputMap.", nameof(options));
        if (_closingDown) throw new InvalidOperationException("The host is being deleted: it creates no more users.");
        var conflicts = FindConflicts(route, null);
        if (conflicts.Count > 0) throw new InputRouteConflictException(conflicts);
        var state = _world.Create();
        state.Host = this;
        state.Route = InputRoute.Manual();   // claims nothing until the route is committed below
        state.Name = string.IsNullOrEmpty(options?.Name) ? state.Id.ToString() : options.Name;
        var runtime = new InputPlayer
        {
            Name = $"User{state.Id.Slot}_{state.Id.Generation}",
            PlayerIndex = -1,
            ProfileId = string.IsNullOrEmpty(options?.ProfileId) ? $"user_{state.Id.World}_{state.Id.Slot}_{state.Id.Generation}" : options.ProfileId,
            ProfileIdGenerated = string.IsNullOrEmpty(options?.ProfileId),
            UseEventTimes = TickMode != TickMode.Manual,
            AcceptKeyboardMouse = false,
            AcceptTouch = false,
            AcceptActionEvents = false,
            ReceivesUnownedJoypads = false,
            PollInputMap = false,
            MirrorsToInputMap = options?.MirrorsToInputMap ?? false,
            RouteGameActionEvents = options?.RouteGameActionEvents ?? true,
            AnalogSampling = options?.AnalogSampling ?? AnalogSampling.Extremes,
        };
        state.Runtime = runtime;
        state.Mirrors = runtime.MirrorsToInputMap;
        runtime.OwningUser = state;
        // An internal child: the runtime is no node of the game's (not in GetChildren(), not walked by scene code).
        AddChild(runtime, false, InternalMode.Back);
        InputUser.ForwardFeatureSignals(runtime, state);
        // Frame views are always on for users: a user made mid-frame reads empty views until its first publication.
        runtime.EnableFrameViews();
        state.ProcessData = runtime.FrameDataOf(InputLoop.Process);
        state.PhysicsData = runtime.FrameDataOf(InputLoop.Physics);
        CommitRoutes(new Dictionary<UserState, InputRoute> { [state] = route });   // no handle yet: no RouteChanged
        var user = state.View();
        var configuration = options?.Configuration ?? Configuration;
        if (configuration != null) user.LoadConfiguration(configuration, options?.ActivateStartupContexts ?? true);
        EmitSignal(SignalName.UserCreated, user);
        return user;
    }

    /// <summary>The open users, in creation order.</summary>
    public IReadOnlyList<InputUser> Users
    {
        get
        {
            var users = new List<InputUser>(_world.Open.Count);
            foreach (var state in _world.Open)
                if (state.IsOpen) users.Add(state.View());
            return users;
        }
    }

    /// <summary>The open user with this id, or null (a closed user, another host's id).</summary>
    public InputUser GetUser(InputUserId id) => _world.Find(id) is { IsOpen: true } state ? state.View() : null;

    /// <summary>The world's identity for diagnostics and tests.</summary>
    internal InputWorld World => _world;

    // Open → Closing → Closed (api-proposal.md §2.3). Idempotent: a closing or closed user is left alone.
    internal void CloseUser(UserState state)
    {
        if (state == null || state.Host != this || state.Lifecycle != UserLifecycle.Open) return;
        state.Lifecycle = UserLifecycle.Closing;   // from here every change is rejected
        _recipients = RouteRecipients.Compile(_world.Open);
        if (state.Runtime.IsBusy)
        {
            // From the user's own callback: no further callbacks from this tick; the rest when the tick ends.
            state.Runtime.CallbacksSuspended = true;
            state.CloseDeferred = true;
            return;
        }
        FinishClose(state);
    }

    private void FinishClose(UserState state)
    {
        state.CloseDeferred = false;
        // A capture still waiting ends as UserClosed (only its handle hears of it: the user is closing), before the
        // session, which would end it as SessionEnded.
        if (IsInstanceValid(state.Runtime) && state.Runtime.IsCapturing)
        {
            try { state.Runtime.CancelCapture(RebindCaptureCancelReason.UserClosed); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] closing user {state.Name} ({state.Id}): {e}"); }
        }
        // An open rebinding session ends now, keeping what was done (and letting go of the profile), not when next read.
        if (state.RebindSession is { } session)
        {
            try { session.EndForClose(); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] closing user {state.Name} ({state.Id}): {e}"); }
        }
        var runtime = state.Runtime;
        state.Runtime = null;
        // Every step runs, and the close is published, even when one of them fails (an output or a backend that
        // throws): the failure is reported after the user is closed, never left half torn down.
        List<Exception> failures = null;
        void Step(Action work)
        {
            try { work(); }
            catch (Exception e) { (failures ??= new()).Add(e); }
        }
        if (IsInstanceValid(runtime))   // the host freed from the user's own callback may have freed it already
        {
            runtime.CallbacksSuspended = false;
            // Input not evaluated before the close is dropped; what is held ends as cut off, never as a release, in
            // one evaluation step.
            Step(() => runtime.Raw.DiscardPending());
            Step(() => runtime.ClearRawInput(InputEndReason.Cleared));
            Step(() => runtime.Tick(0));
            // Its scopes, holds and subscriptions end: none is called again, and script callables are let go at once.
            foreach (var scope in state.Scopes.ToArray()) Step(scope.ReleaseForClose);
            state.ConfigurationHolds.Clear();
            Step(runtime.ReleaseAllSubscriptions);
            Step(runtime.ReleaseAllHapticOutputs);
            Step(runtime.RetryHapticStops);   // the last chance for a stop that failed: the runtime goes now
            Step(() => InputMapBridge.Forget(runtime));
            Step(() => { if (runtime.GetParent() == this) RemoveChild(runtime); });
            runtime.Free();
        }
        try { Publish(state); }
        finally
        {
            if (failures != null)
                foreach (var e in failures)
                    GD.PushError($"[GodotEnhancedInput] closing user {state.Name} ({state.Id}): {e}");
        }
    }

    // The world lets go of a closed user, and everyone hears of it: Closed, then the host's UserClosed.
    private void Publish(UserState state)
    {
        _world.Release(state);
        ForgetPointerCaptures(state, null);
        state.Missing = null;
        state.Lifecycle = UserLifecycle.Closed;
        SyncUserWindowRelays();   // its claims are gone
        RefreshAvailability();    // filters of others may select its devices now
        state.Host = null;   // handlers see the tombstone: closed, no host
        var user = state.ExistingView;
        if (user != null)
        {
            user.EmitSignal(InputUser.SignalName.Closed);
            if (IsInstanceValid(user)) EndConnections(user);   // a Closed handler may have disposed the handle
            else user = null;
        }
        // The feature objects' signals end with the user's (api-proposal.md §2.3, one lifecycle contract).
        EndFeatureConnections(state);
        state.DeviceSwitched = null;
        state.RebindCompleted = null;
        // The host's listeners hear every close, also of a user whose only handle was disposed.
        var closedView = user ?? state.View();
        if (IsInstanceValid(this)) EmitSignal(SignalName.UserClosed, closedView);
        // A UserClosed handler may have connected to the tombstone or its features: those end now too, at once.
        if (IsInstanceValid(closedView)) EndConnections(closedView);
        EndFeatureConnections(state);
        state.ForgetView();
    }

    // A closed user raises nothing more, so every connection of its signals ends with Closed. A script handler must
    // not be left to the .NET collector: a GDScript lambda's callable released by a finalizer after the engine shut
    // GDScript down ends the process. So the connections are dropped here, and every engine copy this makes (the
    // list, its dictionaries, the callables) is released at once too. The handle's own entry is the bridge to its C#
    // event handlers, which are managed and go with the handle. Every signal InputUser declares is listed here.
    internal static readonly StringName[] UserSignals =
    {
        InputUser.SignalName.Closed, InputUser.SignalName.RouteChanged, InputUser.SignalName.DeviceLost,
        InputUser.SignalName.DeviceRegained, InputUser.SignalName.DevicesAvailableChanged, InputUser.SignalName.ContextsChanged,
        InputUser.SignalName.ActionStarted, InputUser.SignalName.ActionOngoing, InputUser.SignalName.ActionTriggered,
        InputUser.SignalName.ActionCompleted, InputUser.SignalName.ActionCanceled, InputUser.SignalName.SequenceEvent,
    };

    // Every signal of every feature object of a user (api-proposal.md §2.3, one lifecycle contract).
    private static void EndFeatureConnections(UserState state)
    {
        foreach (var feature in state.ExistingFeatures())
            foreach (var signal in ((IUserFeature)feature).Signals) EndScriptConnections(feature, signal);
    }

    private static void EndConnections(InputUser user)
    {
        foreach (var signal in UserSignals) EndScriptConnections(user, signal);
    }

    /// <summary>
    /// Disconnects every handler of <paramref name="signal"/> on <paramref name="owner"/> but the owner's own bridge to
    /// its C# event handlers, releasing every engine copy made on the way at once (see <see cref="UserSignals"/>).
    /// </summary>
    internal static void EndScriptConnections(GodotObject owner, StringName signal)
    {
        using var list = owner.Call(GodotObject.MethodName.GetSignalConnectionList, signal);
        using var connections = list.AsGodotArray();
        foreach (var entry in connections)
        {
            using (entry)
            {
                using var connection = entry.AsGodotDictionary();
                using var callable = connection["callable"];   // goes back as the Variant it came as: a lambda has no C# form
                if (callable.AsCallable().Target == owner) continue;
                owner.Call(GodotObject.MethodName.Disconnect, signal, callable);
            }
        }
    }

    // Ticks every open user's runtime. A user created during the tick is ticked from the next. With releaseStuck,
    // keys and buttons Godot no longer reports as held are let go first, for the users that take Godot's own input.
    // A user whose tick throws (a custom trigger or modifier of its own) does not keep the others from ticking: the
    // failure is thrown once every user has ticked, as it was (several together in an AggregateException).
    private void TickUsers(double delta, bool releaseStuck = false)
    {
        var open = _world.Open;
        if (open.Count == 0) return;
        int count = open.Count;
        var users = System.Buffers.ArrayPool<UserState>.Shared.Rent(count);   // a copy without garbage: callbacks may open or close users
        for (int i = 0; i < count; i++) users[i] = open[i];
        List<System.Runtime.ExceptionServices.ExceptionDispatchInfo> failures = null;
        try
        {
            for (int i = 0; i < count; i++)
            {
                try { TickOne(users[i], delta, releaseStuck); }
                catch (Exception e) { (failures ??= new()).Add(System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e)); }
            }
        }
        finally { System.Buffers.ArrayPool<UserState>.Shared.Return(users, clearArray: true); }
        if (failures == null) return;
        if (failures.Count == 1) failures[0].Throw();
        throw new AggregateException("Ticking the users: some threw; every user was ticked.", failures.ConvertAll(f => f.SourceException));
    }

    private void TickOne(UserState state, double delta, bool releaseStuck)
    {
        // A close asked for in a tick that ended elsewhere (a replay ticking the user itself): finished now.
        if (state.CloseDeferred && state.Runtime is { IsBusy: false })
        {
            FinishClose(state);
            return;
        }
        // A user closing here was closed from its own callback in this very loop (the only place a runtime
        // dispatches) and finished below; a nested host Tick from such a callback is skipped by this check too.
        if (!state.IsOpen) return;
        if (releaseStuck && !state.Route.IsManual && !state.Runtime.IsReplaying) StuckInputReleased += state.Runtime.Raw.ReleaseStuck();
        TickUser(state, delta);
    }

    /// <summary>
    /// Ticks one user's runtime and, when the user was closed from its own callback in that tick, finishes the close.
    /// The host's loop and a replay played at once (<see cref="InputRecording.ReplayInto(InputUser)"/>) go through it.
    /// </summary>
    internal void TickUser(UserState state, double delta)
    {
        if (!state.IsOpen) return;
        state.Runtime.Tick(delta);
        if (state.CloseDeferred && !state.Runtime.IsBusy) FinishClose(state);
    }

    // The host is going away: its users close first, each through Closing.
    private void CloseAllUsers()
    {
        _closingDown = true;
        var open = _world.Open;
        var users = new UserState[open.Count];
        for (int i = 0; i < users.Length; i++) users[i] = open[i];
        foreach (var state in users)
        {
            if (state.Lifecycle == UserLifecycle.Open) CloseUser(state);
            else if (state.CloseDeferred) FinishClose(state);
        }
    }

    // Every open user's runtime, for the host's per-runtime chores (frames, focus, event times). A copy: a chore's
    // callback may create or close users.
    private List<InputPlayer> UserRuntimes()
    {
        var runtimes = new List<InputPlayer>(_world.Open.Count);
        foreach (var state in _world.Open)
            if (state.Runtime != null) runtimes.Add(state.Runtime);
        return runtimes;
    }

    // ------------------------------------------------------------------
    //  GDScript (api-proposal.md §5)
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript: creates a user (<see cref="CreateUser"/>). Both arguments are required, <c>null</c> for no options:
    /// Godot matches a C# method by its argument count, so a C# default never reaches GDScript. A route that cannot
    /// be taken reports an error and returns null.
    /// </summary>
    public InputUser create_user(InputRoute route, InputUserOptions options)
    {
        try { return CreateUser(route, options); }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] create_user: {e.Message}");
            return null;
        }
    }

    /// <summary>GDScript: the open users, in creation order.</summary>
    public Godot.Collections.Array<InputUser> get_users() => new(Users);

    /// <summary>GDScript: the open users a device reaches (<see cref="GetDeviceUsers"/>).</summary>
    public Godot.Collections.Array<InputUser> get_device_users(InputDeviceInfo device) => new(GetDeviceUsers(device));

    /// <summary>GDScript: moves a device to a user (<see cref="TransferDevice"/>). False, with an error, when it cannot.</summary>
    public bool transfer_device(InputDeviceInfo device, InputUser user)
    {
        try
        {
            TransferDevice(device, user);
            return true;
        }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] transfer_device: {e.Message}");
            return false;
        }
    }

    /// <summary>GDScript: the devices the host knows, connected or not.</summary>
    public Godot.Collections.Array<InputDeviceInfo> get_devices() => new(Devices);

    /// <summary>GDScript: a device by its id ("keyboard_mouse", "joypad:…"), or null.</summary>
    public InputDeviceInfo get_device(string id) => GetDevice(id);

    /// <summary>GDScript: a route that receives nothing from Godot (<see cref="InputRoute.Manual"/>).</summary>
    public InputRoute manual_route() => InputRoute.Manual();

    /// <summary>GDScript: a window's keyboard, mouse, touch, pen and action events (<see cref="InputRoute.ForWindow"/>).</summary>
    public InputRoute window_route(Window window)
    {
        if (window != null) return InputRoute.ForWindow(window);
        GD.PushError("[GodotEnhancedInput] window_route: no window.");
        return null;
    }

    /// <summary>
    /// GDScript: a device route (<see cref="InputRoute.ForDevices(InputDeviceInfo[])"/>) from an array of devices,
    /// or a filter route (<see cref="InputRoute.ForDevices(DeviceFilter)"/>) from a filter name: "any_joypad",
    /// "unclaimed_joypads", "any_xr" or "any_backend_device". Null, with an error, for anything else.
    /// </summary>
    public InputRoute device_route(Variant devices_or_filter)
    {
        try
        {
            switch (devices_or_filter.VariantType)
            {
                case Variant.Type.String:
                case Variant.Type.StringName:
                    if (InputRoute.ParseFilter(devices_or_filter.AsString()) is { } filter) return InputRoute.ForDevices(filter);
                    break;
                case Variant.Type.Array:
                    return InputRoute.ForDevices(DevicesOf(devices_or_filter.AsGodotArray()));
            }
        }
        catch (ArgumentException e)
        {
            GD.PushError($"[GodotEnhancedInput] device_route: {e.Message}");
            return null;
        }
        GD.PushError($"[GodotEnhancedInput] device_route: expected an array of InputDeviceInfo or a filter name (any_joypad, unclaimed_joypads, any_xr, any_backend_device), got {devices_or_filter}.");
        return null;
    }

    /// <summary>The devices of a GDScript array; anything else in it is an <see cref="ArgumentException"/>.</summary>
    internal static InputDeviceInfo[] DevicesOf(Godot.Collections.Array array)
    {
        if (array == null) throw new ArgumentException("Expected an array of InputDeviceInfo, got null.");
        var devices = new InputDeviceInfo[array.Count];
        for (int i = 0; i < devices.Length; i++)
        {
            var element = array[i];
            devices[i] = (element.VariantType == Variant.Type.Object ? element.AsGodotObject() as InputDeviceInfo : null)
                         ?? throw new ArgumentException($"Element {i} is not an InputDeviceInfo.");
        }
        return devices;
    }
}
