using System;
using System.Buffers;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Routes (api-proposal.md §2.2): which user an event reaches. Claims are read from the open users' routes, so there is
// no table to keep in step: a route change, a transfer or a close takes effect for the next event. Until the old entry
// points are retired (phase 3, slice 4), the host's players keep receiving as before: a route's claims exclude other
// users, not players.
public partial class EnhancedInput
{
    private readonly List<UserState> _routeTargets = new();
    private readonly Dictionary<Window, (WindowInputRelay Relay, System.Action Exiting)> _userWindowRelays = new();

    /// <summary>Whether the host has open users (checked before anything is allocated for them on a hot path).</summary>
    private bool HasUsers => _world.Open.Count > 0;

    /// <summary>The window the host's own events come from (its window when it is in the tree), or null.</summary>
    internal Window MainWindow => IsInsideTree() ? GetWindow() : null;

    // ------------------------------------------------------------------
    //  Claims and conflicts
    // ------------------------------------------------------------------

    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">An empty route, or a device of another host.</exception>
    private void CheckRoute(InputRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (!route.IsBuilt) throw new ArgumentException("An empty route: make one with InputRoute.ForWindow, ForDevices or Manual.", nameof(route));
        EnsureBuiltinDevices();
        foreach (var device in route.Devices)
            if (!_devices.Contains(device)) throw new ArgumentException($"{device.Id} is not a device of this host.", nameof(route));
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
            if (route.Filter is { } mine && theirs.Filter is { } their && InputRoute.FiltersOverlap(mine, their) && !bothShared)
                conflicts.Add(new InputRouteConflict(InputRouteConflictReason.FiltersOverlap, other.View(), null, null, their));
        }
        return conflicts;
    }

    // ------------------------------------------------------------------
    //  Who an event reaches
    // ------------------------------------------------------------------

    /// <summary>
    /// The open users a joypad or backend device reaches: the users claiming it explicitly; else the users whose
    /// filter selects it (AnyJoypad, AnyXR, AnyBackendDevice); else, for a joypad, the UnclaimedJoypads users.
    /// </summary>
    private void DeviceTargets(InputDeviceInfo device, List<UserState> into)
    {
        into.Clear();
        if (device == null) return;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.ClaimsDevice(device)) into.Add(state);
        if (into.Count > 0) return;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Filter is { } filter && filter != DeviceFilter.UnclaimedJoypads && InputRoute.FilterMatches(filter, device))
                into.Add(state);
        if (into.Count > 0 || device.Kind != InputDeviceKind.Joypad) return;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Filter == DeviceFilter.UnclaimedJoypads) into.Add(state);
    }

    private void WindowTargets(Window window, List<UserState> into)
    {
        into.Clear();
        if (window == null) return;
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Window == window) into.Add(state);
    }

    /// <summary>The open users a device reaches now, by claim or by filter (in creation order).</summary>
    public IReadOnlyList<InputUser> GetDeviceUsers(InputDeviceInfo device)
    {
        var targets = new List<UserState>();
        DeviceTargets(device, targets);
        var users = new List<InputUser>(targets.Count);
        foreach (var state in targets) users.Add(state.View());
        return users;
    }

    /// <summary>Hands an event of a window, a joypad or a device to the users its routes give it to.</summary>
    private bool RouteToUsers(InputEvent @event, IntakeStage stage, Window window)
    {
        if (_world.Open.Count == 0) return false;
        if (@event is InputEventJoypadButton or InputEventJoypadMotion) DeviceTargets(GetJoypadDevice(@event.Device), _routeTargets);
        else WindowTargets(window, _routeTargets);
        int count = _routeTargets.Count;
        if (count == 0) return false;
        var targets = ArrayPool<UserState>.Shared.Rent(count);   // a copy without garbage: a handler may change routes
        _routeTargets.CopyTo(targets);
        bool captured = false;
        try
        {
            for (int i = 0; i < count; i++)
                if (targets[i].IsOpen && targets[i].Runtime.FeedEvent(@event, stage)) captured = true;
        }
        finally { ArrayPool<UserState>.Shared.Return(targets, clearArray: true); }
        return captured;
    }

    /// <summary>Hands a backend device's sample to the users its routes give it to.</summary>
    private void RouteDeviceToUsers(string deviceType, int runtime, Action<InputPlayer> deliver)
    {
        if (_world.Open.Count == 0) return;
        DeviceTargets(GetCustomDevice(deviceType, runtime), _routeTargets);
        int count = _routeTargets.Count;
        if (count == 0) return;
        var targets = ArrayPool<UserState>.Shared.Rent(count);
        _routeTargets.CopyTo(targets);
        try
        {
            for (int i = 0; i < count; i++)
                if (targets[i].IsOpen) deliver(targets[i].Runtime);
        }
        finally { ArrayPool<UserState>.Shared.Return(targets, clearArray: true); }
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
        var after = Reached();
        foreach (var (state, had) in before)
        {
            if (!state.IsOpen) continue;
            after.TryGetValue(state, out var has);
            foreach (var lost in had)
                if (has == null || !has.Contains(lost)) CutOff(state, lost, InputEndReason.DeviceReassigned);
        }
        SyncUserWindowRelays();
        foreach (var (state, route) in changes)
            if (state.IsOpen && state.Route == route) state.ExistingView?.EmitSignal(InputUser.SignalName.RouteChanged, route);
    }

    /// <summary>What every open user is reached by now: its window, and the connected devices that reach it.</summary>
    private Dictionary<UserState, HashSet<GodotObject>> Reached()
    {
        var reached = new Dictionary<UserState, HashSet<GodotObject>>();
        HashSet<GodotObject> Of(UserState state)
        {
            if (!reached.TryGetValue(state, out var set)) reached[state] = set = new HashSet<GodotObject>();
            return set;
        }
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Window is { } window) Of(state).Add(window);
        var targets = new List<UserState>();
        foreach (var device in _devices)
        {
            if (!device.IsDeviceConnected || device.Kind is not (InputDeviceKind.Joypad or InputDeviceKind.Custom)) continue;
            DeviceTargets(device, targets);
            foreach (var state in targets) Of(state).Add(device);
        }
        return reached;
    }

    /// <summary>Ends a user's held input from a window or a device as cut off (deferred while the user ticks).</summary>
    private void CutOff(UserState state, GodotObject lost, InputEndReason reason)
    {
        if (state.Runtime.IsBusy)
        {
            (state.PendingCuts ??= new()).Add((lost, reason));
            return;
        }
        var runtime = state.Runtime;
        switch (lost)
        {
            case Window:
                runtime.ClearWindowInput(reason);
                break;
            case InputDeviceInfo { Kind: InputDeviceKind.Joypad } pad:
                runtime.ReleaseHapticDevice(pad);
                runtime.Raw.ClearDevice(pad.Index, reason);
                break;
            case InputDeviceInfo device:
                runtime.ReleaseHapticDevice(device);
                runtime.Raw.ClearCustomDevice(device.DeviceType, device.Index, reason);
                break;
        }
    }

    /// <summary>The cuts asked for while the user was in its own tick, now that the tick is over.</summary>
    private void ApplyPendingCuts(UserState state)
    {
        if (state.PendingCuts is not { Count: > 0 } cuts || !state.IsOpen) return;
        state.PendingCuts = null;
        foreach (var (lost, reason) in cuts)
            if (!StillReaches(state, lost)) CutOff(state, lost, reason);   // re-routed back within the tick: nothing was lost
    }

    private bool StillReaches(UserState state, GodotObject lost)
    {
        if (lost is Window window) return state.Route.Window == window;
        var targets = new List<UserState>();
        DeviceTargets(lost as InputDeviceInfo, targets);
        return targets.Contains(state);
    }

    /// <summary>A device disconnected or was replaced: the users it reached lose what they held on it.</summary>
    private void CutDevice(InputDeviceInfo device, InputEndReason reason)
    {
        if (device == null || !HasUsers) return;
        var targets = new List<UserState>();
        DeviceTargets(device, targets);
        foreach (var state in targets) CutOff(state, device, reason);
    }

    // ------------------------------------------------------------------
    //  Windows other than the host's own
    // ------------------------------------------------------------------

    /// <summary>
    /// Keeps a relay in every window an open user claims, other than the host's own window (whose events the host
    /// receives itself) and the windows attached for players (whose relay already hands their events to users).
    /// </summary>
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
            var relay = new WindowInputRelay { System = this, UsersOnly = true, Name = "EnhancedInputUserRelay" };
            System.Action exiting = () => OnUserWindowExiting(window);
            _userWindowRelays.Add(window, (relay, exiting));
            window.TreeExiting += exiting;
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

    private void RemoveUserWindowRelay(Window window)
    {
        if (!_userWindowRelays.Remove(window, out var registration)) return;
        if (IsInstanceValid(window)) window.TreeExiting -= registration.Exiting;
        if (!IsInstanceValid(registration.Relay)) return;
        registration.Relay.System = null;
        registration.Relay.QueueFree();
    }

    // A claimed window left the tree: what its users held through it ends as cut off, as for a detached window. The
    // claim and the relay stay, so the window works again if it comes back.
    private void OnUserWindowExiting(Window window)
    {
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.Window == window) CutOff(state, window, InputEndReason.FocusLost);
    }

    /// <summary>Whether players have a relay in this window (it then hands the window's events to users too).</summary>
    internal bool HasPlayerRelay(Window window) => window != null && _windowRelays.ContainsKey(window);

    private void RemoveAllUserWindowRelays()
    {
        foreach (var window in new List<Window>(_userWindowRelays.Keys)) RemoveUserWindowRelay(window);
    }
}
