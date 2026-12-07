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
    /// Creates a user and returns it. Only <see cref="InputRoute.Manual"/> routes exist so far. The user loads the
    /// options' configuration (null: the host's, as it is now: a later change of the host's configuration does not
    /// reach the user) and, by default, activates its startup contexts. A user's actions are not mirrored to Godot's
    /// InputMap.
    /// </summary>
    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">A route that is not <see cref="InputRoute.Manual"/> (none other exists yet).</exception>
    /// <exception cref="InvalidOperationException">The host is being deleted.</exception>
    public InputUser CreateUser(InputRoute route, InputUserOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (!route.IsManual) throw new ArgumentException("Only InputRoute.Manual() routes exist so far.", nameof(route));
        if (_closingDown) throw new InvalidOperationException("The host is being deleted: it creates no more users.");
        var state = _world.Create();
        state.Host = this;
        state.Route = route;
        state.Name = string.IsNullOrEmpty(options?.Name) ? state.Id.ToString() : options.Name;
        var runtime = new InputPlayer
        {
            Name = $"User{state.Id.Slot}_{state.Id.Generation}",
            PlayerIndex = -1,
            ProfileId = string.IsNullOrEmpty(options?.ProfileId) ? $"user_{state.Id.World}_{state.Id.Slot}_{state.Id.Generation}" : options.ProfileId,
            UseEventTimes = TickMode != TickMode.Manual,
            AcceptKeyboardMouse = false,
            AcceptTouch = false,
            AcceptActionEvents = false,
            ReceivesUnownedJoypads = false,
            PollInputMap = false,
            MirrorsToInputMap = false,   // a user never presses Godot's InputMap actions for the whole game
        };
        state.Runtime = runtime;
        AddChild(runtime);
        var configuration = options?.Configuration ?? _configuration;
        if (configuration != null) runtime.LoadConfiguration(configuration, options?.ActivateStartupContexts ?? true);
        var user = state.View();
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
        var runtime = state.Runtime;
        state.Runtime = null;
        if (IsInstanceValid(runtime))   // the host freed from the user's own callback may have freed it already
        {
            runtime.CallbacksSuspended = false;
            // Input not evaluated before the close is dropped; what is held ends as cut off, never as a release, in
            // one evaluation step.
            runtime.Raw.DiscardPending();
            runtime.ClearRawInput(InputEndReason.Cleared);
            runtime.Tick(0);
            runtime.ReleaseAllHapticOutputs();
            InputMapBridge.Forget(runtime);
            if (runtime.GetParent() == this) RemoveChild(runtime);
            runtime.Free();
        }
        _world.Release(state);
        state.Lifecycle = UserLifecycle.Closed;
        state.Host = null;   // handlers see the tombstone: closed, no host
        var user = state.ExistingView;
        if (user != null)
        {
            user.EmitSignal(InputUser.SignalName.Closed);
            if (IsInstanceValid(user)) EndClosedConnections(user);   // a Closed handler may have disposed the handle
            else user = null;
        }
        // The host's listeners hear every close, also of a user whose only handle was disposed.
        if (IsInstanceValid(this)) EmitSignal(SignalName.UserClosed, user ?? state.View());
        state.ForgetView();
    }

    // Closed is raised once, so its connections end with it. A script handler must not be left to the .NET collector:
    // a GDScript lambda's callable released by a finalizer after the engine shut GDScript down ends the process. So
    // the connections are dropped here, and every engine copy this makes (the list, its dictionaries, the callables)
    // is released at once too.
    // The handle's own entry is the bridge to its C# event handlers, which are managed and go with the handle.
    private static void EndClosedConnections(InputUser user)
    {
        using var list = user.Call(GodotObject.MethodName.GetSignalConnectionList, InputUser.SignalName.Closed);
        using var connections = list.AsGodotArray();
        foreach (var entry in connections)
        {
            using (entry)
            {
                using var connection = entry.AsGodotDictionary();
                using var callable = connection["callable"];   // goes back as the Variant it came as: a lambda has no C# form
                if (callable.AsCallable().Target == user) continue;
                user.Call(GodotObject.MethodName.Disconnect, InputUser.SignalName.Closed, callable);
            }
        }
    }

    // Ticks every open user's runtime, after the players. A user created during the tick is ticked from the next.
    private void TickUsers(double delta)
    {
        var open = _world.Open;
        if (open.Count == 0) return;
        var users = new UserState[open.Count];
        for (int i = 0; i < users.Length; i++) users[i] = open[i];
        foreach (var state in users)
        {
            // A user closing here was closed from its own callback in this very loop (the only place a runtime
            // dispatches) and finished below; a nested host Tick from such a callback is skipped by this check too.
            if (!state.IsOpen) continue;
            state.Runtime.Tick(delta);
            if (state.CloseDeferred) FinishClose(state);
        }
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
    /// Godot matches a C# method by its argument count, so a C# default never reaches GDScript.
    /// </summary>
    public InputUser create_user(InputRoute route, InputUserOptions options) => CreateUser(route, options);

    /// <summary>GDScript: the open users, in creation order.</summary>
    public Godot.Collections.Array<InputUser> get_users() => new(Users);

    /// <summary>GDScript: a route that receives nothing from Godot (<see cref="InputRoute.Manual"/>).</summary>
    public InputRoute manual_route() => InputRoute.Manual();
}
