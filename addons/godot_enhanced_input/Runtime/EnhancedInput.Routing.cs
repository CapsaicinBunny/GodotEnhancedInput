using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Routes (api-proposal.md §2.2): a route commit replaces the recipient index. An event already
// being delivered keeps its recipient list, and each subsequent event sees the committed routes.
public partial class EnhancedInput
{
    private static readonly List<UserState> NoRouteTargets = new();
    private RouteRecipients _recipients = new();

    private sealed class RouteRecipients
    {
        public readonly Dictionary<Window, List<UserState>> Windows = new();
        public readonly Dictionary<InputDeviceInfo, List<UserState>> Claims = new();
        public readonly List<UserState> Joypads = new(), UnclaimedJoypads = new(), XR = new(), OtherBackends = new();
        // Routes whose filter yields to every other filter (the Single Player preset's pads): reached only when none selects.
        public readonly List<UserState> YieldingJoypads = new(), YieldingXR = new(), YieldingOtherBackends = new();

        public static RouteRecipients Compile(IReadOnlyList<UserState> users)
        {
            var next = new RouteRecipients();
            foreach (var state in users)
            {
                if (!state.IsOpen || state.Route.IsManual) continue;
                var route = state.Route;
                if (route.Window is { } window) AddRecipient(next.Windows, window, state);
                var devices = route.Devices;
                for (int i = 0; i < devices.Count; i++) AddRecipient(next.Claims, devices[i], state);
                if (route.FilterYields)
                {
                    switch (route.Filter)
                    {
                        case DeviceFilter.AnyJoypad or DeviceFilter.UnclaimedJoypads: next.YieldingJoypads.Add(state); break;
                        case DeviceFilter.AnyXR: next.YieldingXR.Add(state); break;
                        case DeviceFilter.AnyBackendDevice:
                            next.YieldingXR.Add(state);
                            next.YieldingOtherBackends.Add(state);
                            break;
                    }
                    continue;
                }
                switch (route.Filter)
                {
                    case DeviceFilter.AnyJoypad: next.Joypads.Add(state); break;
                    case DeviceFilter.UnclaimedJoypads: next.UnclaimedJoypads.Add(state); break;
                    case DeviceFilter.AnyXR: next.XR.Add(state); break;
                    case DeviceFilter.AnyBackendDevice:
                        next.XR.Add(state);
                        next.OtherBackends.Add(state);
                        break;
                }
            }
            // Once published these lists are immutable, including during a callback that changes routes.
            return next;
        }
    }

    private static void AddRecipient<TKey>(Dictionary<TKey, List<UserState>> routes, TKey key, UserState state)
    {
        if (!routes.TryGetValue(key, out var targets)) routes[key] = targets = new();
        targets.Add(state);
    }
    private readonly Dictionary<Window, (WindowInputRelay Relay, System.Action Exiting, System.Action Entered)> _userWindowRelays = new();

    /// <summary>Whether the host has open users (checked before anything is allocated for them on a hot path).</summary>
    [IgnoreMember]
    private bool HasUsers => _world.Open.Count > 0;

    /// <summary>The window the host's own events come from (its window when it is in the tree), or null.</summary>
    [IgnoreMember]
    internal Window MainWindow => IsInsideTree() ? GetWindow() : null;

    // ------------------------------------------------------------------
    //  Claims and conflicts
    // ------------------------------------------------------------------

    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">An empty route, or a device of another host.</exception>
    [IgnoreMember]
    private void CheckRoute(InputRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (!route.IsBuilt) throw new ArgumentException("An empty route: make one with InputRoute.ForWindow, ForDevices or Manual.", nameof(route));
        EnsureBuiltinDevices();
        foreach (var device in route.Devices)
            if (!_devices.Contains(device)) throw new ArgumentException($"{device.Id} is not a device of this host.", nameof(route));
        if (route.PollsInputMap && (!IsMainHost || Instance != this))
            throw new ArgumentException("Only a route of the main host (IsMainHost, EnhancedInput.Instance) can poll Godot's InputMap.", nameof(route));
    }

    /// <summary>The conflicts of a route with every other open user's claims (rules 1, 2 and 4).</summary>
    private List<InputRouteConflict> FindConflicts(InputRoute route, UserState self)
    {
        var conflicts = new List<InputRouteConflict>();
        foreach (var other in _world.Open)
        {
            if (other == self || !other.IsOpen) continue;
            var theirs = other.Route;
            if (theirs == null || theirs.IsManual) continue;
            bool bothShared = route.IsShared && theirs.IsShared;
            var reason = theirs.IsShared ? InputRouteConflictReason.NotShared : InputRouteConflictReason.ClaimedExclusively;
            if (route.Window != null && route.Window == theirs.Window && !bothShared)
                conflicts.Add(new InputRouteConflict(reason, other.View(), null, route.Window, null));
            foreach (var device in route.Devices)
                if (theirs.ClaimsDevice(device) && !bothShared)
                    conflicts.Add(new InputRouteConflict(reason, other.View(), device, null, null));
            if (route.Filter is { } mine && theirs.Filter is { } their && !route.FilterYields && !theirs.FilterYields
                && InputRoute.FiltersOverlap(mine, their) && !bothShared)
                conflicts.Add(new InputRouteConflict(InputRouteConflictReason.FiltersOverlap, other.View(), null, null, their));
            if (route.PollsInputMap && theirs.PollsInputMap)   // one at a time, shared or not (design ROB-2)
                conflicts.Add(new InputRouteConflict(InputRouteConflictReason.InputMapPolled, other.View(), null, null, null));
        }
        return conflicts;
    }

    // ------------------------------------------------------------------
    //  Who an event reaches
    // ------------------------------------------------------------------

    /// <summary>
    /// The open users a joypad or backend device reaches: the users claiming it explicitly; else the users whose
    /// filter selects it (AnyJoypad, AnyXR, AnyBackendDevice); else, for a joypad, the UnclaimedJoypads users; else the
    /// users whose filter yields (the Single User preset's pads).
    /// </summary>
    private void DeviceTargets(InputDeviceInfo device, List<UserState> into)
    {
        into.Clear();
        into.AddRange(RecipientsOf(device));
    }

    private List<UserState> RecipientsOf(InputDeviceInfo device)
    {
        if (device == null) return NoRouteTargets;
        if (_recipients.Claims.TryGetValue(device, out var claims)) return claims;
        return device.Kind switch
        {
            InputDeviceKind.Joypad => _recipients.Joypads.Count > 0 ? _recipients.Joypads
                : _recipients.UnclaimedJoypads.Count > 0 ? _recipients.UnclaimedJoypads : _recipients.YieldingJoypads,
            InputDeviceKind.Custom => InputRoute.FilterMatches(DeviceFilter.AnyXR, device)
                ? (_recipients.XR.Count > 0 ? _recipients.XR : _recipients.YieldingXR)
                : (_recipients.OtherBackends.Count > 0 ? _recipients.OtherBackends : _recipients.YieldingOtherBackends),
            _ => NoRouteTargets,
        };
    }

    /// <summary>The open users a device reaches now, by claim or by filter (in creation order).</summary>
    [ScriptReleasedArray("GDScript's form, not C# API: its array is released on the engine thread once Godot holds it (#169)")]
    public IReadOnlyList<InputUser> GetDeviceUsers(InputDeviceInfo device)
    {
        var targets = new List<UserState>();
        DeviceTargets(device, targets);
        var users = new List<InputUser>(targets.Count);
        foreach (var state in targets) users.Add(state.View());
        return users;
    }

    /// <summary>Raised when a device that no route claims or selects is used: a joypad's button pressed or stick pushed,
    /// a backend device's control set (the event is null for those). The event reaches no user (§2.2 rule 6); a handler
    /// that creates a user for the device may give it to that user with <see cref="InputUser.Feed"/>, once.</summary>
    [Signal] public delegate void UnclaimedDeviceUsedEventHandler(InputDeviceInfo device, InputEvent @event);

    // The event that raised UnclaimedDeviceUsed at the early stage: it comes back from _UnhandledInput, and is dropped there.
    [IgnoreMember]
    private InputEvent _joinEvent;

    /// <summary>
    /// One pressed pointer: the window it was pressed in, the device that reports it and its id (mouse −1, a finger's
    /// index). Two windows' pointers with the same id are two pointers, each captured on its own.
    /// </summary>
    internal readonly record struct PointerAddress(ulong Window, int Device, int Pointer);

    // Pointers pressed in a user's region stay with that user until released (rule 7).
    private readonly Dictionary<PointerAddress, UserState> _userPointerCapture = new();

    /// <summary>Hands an event of a window or a joypad to the users its routes give it to.</summary>
    [IgnoreMember]
    private bool RouteToUsers(InputEvent @event, IntakeStage stage, Window window)
    {
        List<UserState> targets;
        if (@event is InputEventJoypadButton or InputEventJoypadMotion)
        {
            if (_joinEvent != null && ReferenceEquals(@event, _joinEvent))
            {
                if (stage == IntakeStage.Unhandled) _joinEvent = null;
                return false;
            }
            var device = GetJoypadDevice(@event.Device);
            targets = RecipientsOf(device);
            if (targets.Count == 0)
            {
                if (device != null && device.IsDeviceConnected && stage != IntakeStage.Unhandled && IsUse(device, @event))
                {
                    _joinEvent = stage == IntakeStage.Early ? @event : null;
                    this.EmitAndRelease(SignalName.UnclaimedDeviceUsed, device, @event);
                }
                return false;
            }
        }
        else
        {
            if (window == null || !_recipients.Windows.TryGetValue(window, out targets)) return false;
        }
        bool captured = false;
        int pointer = PointerId(@event);
        var address = new PointerAddress(window != null && IsInstanceValid(window) ? window.GetInstanceId() : 0, @event.Device, pointer);
        UserState holder = null, pressedFor = null;
        if (pointer != NoPointer && _userPointerCapture.TryGetValue(address, out holder))
        {
            if (!holder.IsOpen || holder.Route.PointerRegion == null || holder.Route.Window != window)
            {
                _userPointerCapture.Remove(address);
                holder = null;
            }
            else if (!holder.Runtime.HasPointerRegion)
            {
                // The region the pointer was pressed in is gone (freed, out of the tree): what the pointer holds
                // there ends as cut off, never waiting for a release that will not reach the user.
                holder.Runtime.Raw.ClearPointer(pointer, InputEndReason.FocusLost);
                _userPointerCapture.Remove(address);
                holder = null;
            }
        }
        for (int i = 0; i < targets.Count; i++)
        {
            var state = targets[i];
            if (!state.IsOpen) continue;
            var runtime = state.Runtime;
            var local = @event;
            if (pointer != NoPointer && state.Route.PointerRegion != null)
            {
                // A region that is gone or out of the tree takes no pointer events (never the whole window).
                if (!runtime.HasPointerRegion) continue;
                // Split screen: a pressed pointer stays with the user it was pressed for until it is released,
                // wherever it moves; otherwise it goes to the user whose region it is in.
                if (holder != null)
                {
                    if (holder != state) continue;
                    local = runtime.ToRegion(@event);
                }
                else if (!runtime.TryLocalizePointer(@event, out local)) continue;
                else if (IsPointerPress(@event)) pressedFor = state;
            }
            if (runtime.FeedEvent(local, stage)) captured = true;
        }
        if (pressedFor != null) _userPointerCapture[address] = pressedFor;
        if (pointer != NoPointer && IsPointerRelease(@event)) _userPointerCapture.Remove(address);
        return captured;
    }

    // The unclaimed controls pushed past half now: a held stick or trigger is one use, not one per sample.
    private readonly HashSet<(InputDeviceInfo Device, string Control, int Axis)> _unclaimedPushed = new();

    /// <summary>Whether a pad event is a use worth a join: a button pressed, or a stick or trigger pushed past half.</summary>
    [IgnoreMember]
    private bool IsUse(InputDeviceInfo device, InputEvent @event) => @event switch
    {
        InputEventJoypadButton button => button.Pressed,
        InputEventJoypadMotion motion => Pushed((device, null, (int)motion.Axis), Mathf.Abs(motion.AxisValue) >= 0.5f),
        _ => false,
    };

    /// <summary>True when a control goes past half (once until it comes back under).</summary>
    private bool Pushed((InputDeviceInfo, string, int) control, bool past) => past ? _unclaimedPushed.Add(control) : _unclaimedPushed.Remove(control) && false;

    /// <summary>
    /// Notifies a join listener when an unrouted backend control is pushed past half.
    /// </summary>
    [IgnoreMember]
    private bool UnclaimedBackendUse(string deviceType, int runtime, string control, Vector4 value, bool tracked, bool clear)
    {
        if (tracked) return false;
        var device = GetCustomDevice(deviceType, runtime);
        if (device == null || RecipientsOf(device).Count != 0) return false;
        if (Pushed((device, control, -1), !clear && value.LengthSquared() >= 0.25f))
            this.EmitAndRelease(SignalName.UnclaimedDeviceUsed, device, default(Variant));
        return true;
    }

    // ------------------------------------------------------------------
    //  Changing routes
    // ------------------------------------------------------------------

    /// <summary>
    /// Takes a new route for a user, or reports why it cannot (rule 1: transactional, nothing changes on a conflict).
    /// </summary>
    internal bool TrySetRoute(UserState state, InputRoute route, out List<InputRouteConflict> conflicts)
    {
        CheckRoute(route);
        conflicts = FindConflicts(route, state);
        if (conflicts.Count > 0) return false;
        if (route != state.Route) CommitRoutes(new Dictionary<UserState, InputRoute> { [state] = route });
        return true;
    }

    /// <summary>
    /// Moves a device to a user (rule 3): it leaves every other user's route and joins <paramref name="to"/>'s. Users
    /// that lose it, by claim or by filter, have their held input on it cut off with
    /// <see cref="InputEndReason.DeviceReassigned"/>; each user whose route changed raises
    /// <see cref="InputUser.RouteChanged"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No device or no user.</exception>
    /// <exception cref="ArgumentException">
    /// The device is not a joypad or backend device of this host, the user belongs to another host, or its route is
    /// manual.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    [IgnoreMember]
    [UserChange]
    public void TransferDevice(InputDeviceInfo device, InputUser to)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(to);
        to.ThrowIfNotOpen();
        if (to.State.Host != this) throw new ArgumentException($"{to} belongs to another host.", nameof(to));
        if (to.Route.IsManual) throw new ArgumentException($"{to} has a manual route, which takes no devices.", nameof(to));
        EnsureBuiltinDevices();
        if (!_devices.Contains(device)) throw new ArgumentException($"{device.Id} is not a device of this host.", nameof(device));
        var target = to.Route.WithDevices(device);   // throws for the keyboard, touch and pen
        var changes = new Dictionary<UserState, InputRoute>();
        foreach (var state in _world.Open)
            if (state != to.State && state.IsOpen && state.Route.ClaimsDevice(device)) changes[state] = state.Route.WithoutDevices(device);
        if (target != to.Route && !to.Route.ClaimsDevice(device)) changes[to.State] = target;
        if (changes.Count > 0) CommitRoutes(changes);
    }

    /// <summary>
    /// Applies route changes at once: what each open user loses (a window, a device claimed or selected) is cut off
    /// with <see cref="InputEndReason.DeviceReassigned"/>, never released; then each changed user raises RouteChanged.
    /// A user in its own tick has the cut applied when its tick ends (rule 8: the step in progress is never re-routed).
    /// </summary>
    private void CommitRoutes(Dictionary<UserState, InputRoute> changes)
    {
        var before = Reached();
        foreach (var (state, route) in changes) state.Route = route;
        _recipients = RouteRecipients.Compile(_world.Open);
        var after = Reached();
        foreach (var (state, had) in before)
        {
            if (!state.IsOpen) continue;
            after.TryGetValue(state, out var has);
            foreach (var lost in had)
                if (has == null || !has.Contains(lost)) CutOff(state, lost, InputEndReason.DeviceReassigned);
        }
        foreach (var (state, route) in changes)
        {
            if (!state.IsOpen || state.Route != route) continue;
            state.Runtime.PointerRegion = route.PointerRegion;
            if (PollsHere(route)) state.Runtime.PollInputMap = true;   // turned off by its cut, when lost
        }
        foreach (var state in _world.Open)
            state.Missing?.RemoveWhere(device => !Reaches(device, state));   // no longer routed: no longer missed
        if (_unclaimedPushed.Count > 0) _unclaimedPushed.RemoveWhere(e => GetDeviceUsers(e.Device).Count > 0);   // claimed: no longer pushed unclaimed
        SyncUserWindowRelays();
        SyncAllDeviceOwnership();   // before RouteChanged: a handler that rumbles the new pad finds it the user's
        foreach (var (state, route) in changes)
            if (state.IsOpen && state.Route == route) state.ExistingView?.EmitAndRelease(InputUser.SignalName.RouteChanged, route);
        RefreshAvailability();
    }

    /// <summary>What every open user is reached by now: its window, and the connected devices that reach it.</summary>
    private Dictionary<UserState, HashSet<object>> Reached()
    {
        var reached = new Dictionary<UserState, HashSet<object>>();
        HashSet<object> Of(UserState state)
        {
            if (!reached.TryGetValue(state, out var set)) reached[state] = set = new HashSet<object>();
            return set;
        }
        foreach (var state in _world.Open)
        {
            if (!state.IsOpen) continue;
            if (state.Route.Window is { } window) Of(state).Add(window);
            if (PollsHere(state.Route)) Of(state).Add(InputMapClaim);
        }
        var targets = new List<UserState>();
        foreach (var device in _devices)
        {
            if (!device.IsDeviceConnected || device.Kind is not (InputDeviceKind.Joypad or InputDeviceKind.Custom)) continue;
            DeviceTargets(device, targets);
            foreach (var state in targets) Of(state).Add(device);
        }
        return reached;
    }

    /// <summary>Stands for "polls Godot's InputMap" among what reaches a user.</summary>
    private static readonly object InputMapClaim = new();

    /// <summary>Whether a route polls the InputMap here: it asks to, and this is the main host (rule 10).</summary>
    [IgnoreMember]
    private bool PollsHere(InputRoute route) => route.PollsInputMap && IsMainHost;

    /// <summary>
    /// The host stopped (or started again) being the main host: a route that polls the InputMap loses it, cut off like
    /// any lost claim (<see cref="InputEndReason.DeviceReassigned"/>), or gets it back. The route itself is kept.
    /// </summary>
    [IgnoreMember]
    private void MainHostChanged()
    {
        if (!HasUsers) return;
        foreach (var state in new List<UserState>(_world.Open))
        {
            if (state.IsOpen && state.Mirrors)
            {
                // Mirroring is the main host's too: it stops (what it pressed is let go) and starts again with it.
                state.Runtime.MirrorsToInputMap = IsMainHost;
                if (!IsMainHost) state.Runtime.ReleaseInputMapOutput();
            }
            if (!state.IsOpen || !state.Route.PollsInputMap) continue;
            if (IsMainHost) state.Runtime.PollInputMap = true;
            else CutOff(state, InputMapClaim, InputEndReason.DeviceReassigned);
        }
        RefreshAvailability();
    }

    /// <summary>
    /// Ends what a user held from a window, a device or the InputMap as cut off. From the user's own callback it
    /// happens when the current step ends (rule 8): the step in progress is never re-routed, and the next one sees the
    /// cut. A lost claim (<see cref="InputEndReason.DeviceReassigned"/>) also drops what was queued for the user on it
    /// and not evaluated yet, so stale events start nothing more for the previous owner (and reach no one else); a
    /// claim given back within the same step is not cut at all. A physical loss (a disconnect, a window leaving the
    /// tree) is always cut, and its queued events, which really happened, are evaluated first. The device's index is
    /// taken now: a pad that reconnects elsewhere before the step ends keeps its new input.
    /// </summary>
    private void CutOff(UserState state, object lost, InputEndReason reason)
    {
        bool reassigned = reason == InputEndReason.DeviceReassigned;
        int index = lost is InputDeviceInfo device ? device.Index : -1;
        var runtime = state.Runtime;
        bool deferred = runtime.IsBusy;
        runtime.AfterStep(() =>
        {
            if (!state.IsOpen || state.Runtime != runtime) return;
            if (reassigned && deferred && StillReaches(state, lost)) return;   // given back before the step ended
            CutOffNow(runtime, lost, index, reason, discardQueued: reassigned);
        });
    }

    private static void CutOffNow(InputPlayer runtime, object lost, int index, InputEndReason reason, bool discardQueued)
    {
        switch (lost)
        {
            case Window:
                if (discardQueued) runtime.Raw.DiscardPending(key => RawInputState.IsWindowChannel(key));
                runtime.ClearWindowInput(reason);
                break;
            case not null when lost == InputMapClaim:
                runtime.StopPollingInputMap(reason);
                break;
            case InputDeviceInfo { Kind: InputDeviceKind.Joypad } pad:
                runtime.ReleaseHapticDevice(pad);
                if (discardQueued) runtime.Raw.DiscardPending(key => key.IsJoypad && key.Device == index);
                runtime.Raw.ClearDevice(index, reason);
                break;
            case InputDeviceInfo device:
                runtime.ReleaseHapticDevice(device);
                var prefix = device.DeviceType + "/";
                if (discardQueued) runtime.Raw.DiscardPending(key => key.Kind == RawKind.DeviceControl && key.Device == index
                    && key.Name != null && key.Name.StartsWith(prefix, StringComparison.Ordinal));
                runtime.Raw.ClearCustomDevice(device.DeviceType, index, reason);
                break;
        }
    }

    private bool StillReaches(UserState state, object lost)
    {
        if (lost is Window window) return state.Route.Window == window;
        if (lost == InputMapClaim) return PollsHere(state.Route);
        return Reaches(lost as InputDeviceInfo, state);
    }

    private bool Reaches(InputDeviceInfo device, UserState state)
    {
        var targets = new List<UserState>();
        DeviceTargets(device, targets);
        return targets.Contains(state);
    }

    /// <summary>
    /// A device is going (disconnected, or replaced by another pad at its index): the users it reaches lose what they
    /// held on it. Returns them, for <see cref="DeviceGone"/> once the device is marked disconnected.
    /// </summary>
    private List<UserState> DeviceGoing(InputDeviceInfo device, InputEndReason reason)
    {
        if (device == null) return null;
        if (_unclaimedPushed.Count > 0) _unclaimedPushed.RemoveWhere(e => e.Device == device);
        if (!HasUsers) return null;
        var targets = new List<UserState>();
        DeviceTargets(device, targets);
        foreach (var state in targets)
        {
            // Haptics do not come back with the device: effects for every device of the user's leave it out from now on
            // (the ones aimed at it end with its cut).
            if (reason == InputEndReason.DeviceDisconnected) state.Runtime?.LeaveOutOfHaptics(device);
            CutOff(state, device, reason);
        }
        return targets;
    }

    /// <summary>The device is gone: each user it reached misses it and raises DeviceLost.</summary>
    private void DeviceGone(InputDeviceInfo device, List<UserState> targets)
    {
        if (device == null || targets == null || targets.Count == 0) return;
        SyncAllDeviceOwnership();   // before any handler hears of it
        foreach (var state in targets)
        {
            if (!state.IsOpen) continue;
            (state.Missing ??= new()).Add(device);
            // The device it used last is gone: its prompts fall back to another device it can use.
            state.Runtime.OnDeviceLost(device);
            if (!state.IsOpen) continue;   // a handler of the prompts' change may have closed the user
            state.ExistingView?.EmitAndRelease(InputUser.SignalName.DeviceLost, device);
        }
        RefreshAvailability();
    }

    /// <summary>A device (re)connected: each user that missed it and that it reaches again raises DeviceRegained.</summary>
    [IgnoreMember]
    private void DeviceCame(InputDeviceInfo device)
    {
        if (device == null || !HasUsers) return;
        var targets = new List<UserState>();
        SyncAllDeviceOwnership();   // before DeviceRegained: a handler finds the pad the user's again
        DeviceTargets(device, targets);
        foreach (var state in targets)
            if (state.IsOpen && state.Missing != null && state.Missing.Remove(device))
                state.ExistingView?.EmitAndRelease(InputUser.SignalName.DeviceRegained, device);
        RefreshAvailability();
    }

    /// <summary>Whether anything still gives the user input from Godot: its window, the InputMap, or a connected device.</summary>
    internal bool ComputeHasDevices(UserState state)
    {
        var route = state.Route;
        if (route == null || route.IsManual) return false;
        if (route.Window != null && IsInstanceValid(route.Window) && route.Window != _leavingWindow
            && (route.Window.IsInsideTree() || route.Window == MainWindow)) return true;
        if (PollsHere(route)) return true;
        var targets = new List<UserState>();
        foreach (var device in _devices)
        {
            if (!device.IsDeviceConnected || device.Kind is not (InputDeviceKind.Joypad or InputDeviceKind.Custom)) continue;
            if (!route.ClaimsDevice(device) && route.Filter == null) continue;
            DeviceTargets(device, targets);
            if (targets.Contains(state)) return true;
        }
        return false;
    }

    // A claimed window on its way out of the tree (still in it while TreeExiting is raised): it gives nothing more.
    [IgnoreMember]
    private Window _leavingWindow;

    /// <summary>Raises DevicesAvailableChanged on every open user whose <see cref="InputUser.HasDevices"/> flipped.</summary>
    [IgnoreMember]
    private void RefreshAvailability()
    {
        if (!HasUsers) return;
        foreach (var state in new List<UserState>(_world.Open))
        {
            if (!state.IsOpen) continue;
            SyncDeviceOwnership(state);
            bool has = ComputeHasDevices(state);
            if (has == state.HasDevices) continue;
            state.HasDevices = has;
            state.ExistingView?.EmitSignal(InputUser.SignalName.DevicesAvailableChanged, has);
        }
    }

    /// <summary>
    /// Tells a user's runtime which connected pads and backend devices reach it now (claimed or selected), so what the
    /// runtime does per device — haptics, force feedback, sensors, a control scheme's required devices — follows the route, and an
    /// effect on a device the user lost ends (outputs stop through the plugin's ownership of the
    /// device). Routing itself does not read these: events reach a user by its route.
    /// </summary>
    [IgnoreMember]
    private void SyncAllDeviceOwnership()
    {
        foreach (var state in _world.Open)
            if (state.IsOpen) SyncDeviceOwnership(state);
    }

    private void SyncDeviceOwnership(UserState state)
    {
        var runtime = state.Runtime;
        if (runtime == null) return;
        var pads = new List<int>();
        var customs = new HashSet<string>();
        var owned = new List<InputDeviceInfo>();
        var targets = new List<UserState>();
        // A shared device has one output owner: the first of its users in creation order (the open users' order).
        var outputPads = new HashSet<int>();
        var outputCustoms = new HashSet<string>();
        foreach (var device in _devices)
        {
            if (device.Kind is not (InputDeviceKind.Joypad or InputDeviceKind.Custom)) continue;
            if (!device.IsDeviceConnected)
            {
                if (state.Route.ClaimsDevice(device)) owned.Add(device);   // claimed and missing: still the user's
                continue;
            }
            DeviceTargets(device, targets);
            if (!targets.Contains(state)) continue;
            owned.Add(device);
            bool drives = targets[0] == state;
            if (device.Kind == InputDeviceKind.Joypad)
            {
                pads.Add(device.Index);
                if (drives) outputPads.Add(device.Index);
            }
            else
            {
                customs.Add(device.Id);
                if (drives) outputCustoms.Add(device.Id);
            }
        }
        runtime.UserOwnedDevices = owned;
        // A device whose outputs another user now drives, though this one still reads it: what this one left running
        // there stops at once, so the new owner starts from nothing. (A device it no longer reads stops with its cut.)
        // An output that throws is reported, never thrown out of the sync: a close, a route change or a hotplug that
        // runs it completes, and every other user is synced.
        var previousPads = runtime.OutputJoypads;
        var previousCustoms = runtime.OutputCustomDevices;
        runtime.OutputJoypads = outputPads;
        runtime.OutputCustomDevices = outputCustoms;
        if (previousPads != null)
            foreach (var pad in previousPads)
                if (!outputPads.Contains(pad) && pads.Contains(pad)) ReleaseOutputsOf(state, () => runtime.ReleaseHapticDevice(pad));
        if (previousCustoms != null)
            foreach (var id in previousCustoms)
                if (!outputCustoms.Contains(id) && customs.Contains(id)) ReleaseOutputsOf(state, () => runtime.ReleaseHapticDevice(GetDevice(id)));
        // A window gives keyboard, mouse, pen and touch: what modes, handheld vibration and sensors look for.
        bool window = state.Route.Window != null;
        if (runtime.AcceptKeyboardMouse != window) runtime.InvalidatePrompts();   // what a lost device falls back to
        runtime.AcceptKeyboardMouse = window;
        runtime.AcceptTouch = window;
        bool samePads = runtime.JoypadDevices.Count == pads.Count;
        if (samePads)
            foreach (var pad in pads)
                if (!runtime.JoypadDevices.Contains(pad)) { samePads = false; break; }
        if (!samePads)
        {
            runtime.JoypadDevices = new Godot.Collections.Array<int>(pads);
            runtime.InvalidatePrompts();   // the pad whose style and names prompts use when none was used yet
        }
        if (!runtime.OwnedCustomDevices.SetEquals(customs))
        {
            runtime.OwnedCustomDevices.Clear();
            runtime.OwnedCustomDevices.UnionWith(customs);
        }
    }

    private static void ReleaseOutputsOf(UserState state, System.Action release)
    {
        try { release(); }
        catch (Exception e) { GD.PushError($"[GodotEnhancedInput] user {state.Name} ({state.Id}): stopping its outputs on a device another user drives now failed: {e}"); }
    }

    /// <summary>A joypad record claimed explicitly by an open user (it goes back to that user when it returns).</summary>
    [IgnoreMember]
    private bool ClaimedByAUser(InputDeviceInfo device)
    {
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.ClaimsDevice(device)) return true;
        return false;
    }

    // ------------------------------------------------------------------
    //  Windows other than the host's own
    // ------------------------------------------------------------------

    /// <summary>
    /// Keeps a relay in every window an open user claims, other than the host's own window (whose events the host
    /// receives itself) and the windows attached for users (whose relay already hands their events to users).
    /// </summary>
    [IgnoreMember]
    private void SyncUserWindowRelays()
    {
        var wanted = new HashSet<Window>();
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Window is { } window && IsInstanceValid(window) && window != MainWindow) wanted.Add(window);
        foreach (var window in new List<Window>(_userWindowRelays.Keys))
            if (!wanted.Contains(window)) RemoveUserWindowRelay(window);
        foreach (var window in wanted)
        {
            if (_userWindowRelays.ContainsKey(window)) continue;
            var relay = new WindowInputRelay { System = this, Name = "EnhancedInputUserRelay" };
            System.Action exiting = () => OnUserWindowExiting(window);
            System.Action entered = RefreshAvailability;
            _userWindowRelays.Add(window, (relay, exiting, entered));
            window.TreeExiting += exiting;
            window.TreeEntered += entered;
            // A window still setting up its children (a route made in a child's _Ready or _EnterTree) refuses a new
            // child: it gets the relay once it is done.
            if (window.IsInsideTree() && !window.IsNodeReady())
                window.CallDeferred(Node.MethodName.AddChild, relay, true, (int)InternalMode.Front);
            else
            {
                window.AddChild(relay, forceReadableName: true, InternalMode.Front);
                if (relay.GetParent() != window)   // refused all the same (busy in another way): once the frame's work is done
                    window.CallDeferred(Node.MethodName.AddChild, relay, true, (int)InternalMode.Front);
            }
        }
    }

    /// <summary>Forgets the pointers a closed user captured, or a window's, so no entry keeps them reachable.</summary>
    private void ForgetPointerCaptures(UserState user, Window window)
    {
        if (_userPointerCapture.Count == 0) return;
        ulong id = window != null && IsInstanceValid(window) ? window.GetInstanceId() : ulong.MaxValue;
        List<PointerAddress> gone = null;
        foreach (var (address, holder) in _userPointerCapture)
            if (holder == user || address.Window == id) (gone ??= new()).Add(address);
        if (gone != null) foreach (var address in gone) _userPointerCapture.Remove(address);
    }

    [IgnoreMember]
    private void RemoveUserWindowRelay(Window window)
    {
        ForgetPointerCaptures(null, window);
        if (!_userWindowRelays.Remove(window, out var registration)) return;
        if (IsInstanceValid(window))
        {
            window.TreeExiting -= registration.Exiting;
            window.TreeEntered -= registration.Entered;
        }
        if (!IsInstanceValid(registration.Relay)) return;
        registration.Relay.System = null;
        registration.Relay.QueueFree();
    }

    // A claimed window left the tree: what its users held through it ends as cut off, as for a detached window. The
    // claim and the relay stay, so the window works again if it comes back.
    [IgnoreMember]
    private void OnUserWindowExiting(Window window)
    {
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Window == window) CutOff(state, window, InputEndReason.FocusLost);
        // Its held pointers end with it: back in the tree, the window's first press goes by region again.
        ForgetPointerCaptures(null, window);
        _leavingWindow = window;
        try { RefreshAvailability(); }
        finally { _leavingWindow = null; }
    }

    [IgnoreMember]
    private void RemoveAllUserWindowRelays()
    {
        foreach (var window in new List<Window>(_userWindowRelays.Keys)) RemoveUserWindowRelay(window);
    }
}
