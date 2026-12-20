using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One independent consumer of input: made by <see cref="EnhancedInput.CreateUser"/>, ended by
/// <see cref="Close"/>. This object is a handle: the user's state belongs to its host's world, so disposing the handle
/// ends that handle only (the user stays open, and the host hands out a fresh handle for it); <see cref="Close"/> is
/// how a user ends. Three cases: a valid handle of an open user does everything; a valid handle of a closed user is a
/// tombstone (<see cref="IsOpen"/> is false, its id, name and route stay readable, every change throws
/// <see cref="ObjectDisposedException"/>), and stays valid as long as anything holds it; a disposed handle is no way to
/// the user at all: every member throws <see cref="ObjectDisposedException"/>, and the host gives out a fresh handle.
/// </summary>
[GlobalClass]
public sealed partial class InputUser : RefCounted
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly UserState _state;

    /// <summary>For Godot only: a user made this way belongs to no host and reads as closed.</summary>
    public InputUser() { }

    internal InputUser(UserState state) => _state = state;

    internal UserState State => _state;

    /// <summary>The runtime of an open user for a read on its behalf, null for null or a closed user (a disposed handle throws).</summary>
    [IgnoreMember]
    internal static InputPlayer OpenRuntime(InputUser user) => user is { IsOpen: true } ? user._state.Runtime : null;

    /// <summary>
    /// The user's state, through a handle that is still valid. A disposed handle is not a way to the user, open or
    /// closed (a closed user's tombstone is read through a valid handle): every member throws.
    /// </summary>
    private UserState Live => IsInstanceValid(this)
        ? _state
        : throw new ObjectDisposedException(nameof(InputUser), "This handle was disposed: get the user again from its host (GetUser, Users).");

    /// <summary>
    /// Raised once, when the user has closed: its input was cut off and its runtime released. Handlers see it closed.
    /// Every connection ends with it.
    /// </summary>
    [Signal] public delegate void ClosedEventHandler();

    /// <summary>Who the user is; kept after <see cref="Close"/>.</summary>
    public InputUserId Id => Live?.Id ?? default;

    /// <summary>A label for diagnostics and pickers. Settable after <see cref="Close"/> too.</summary>
    [IgnoreMember]
    public string Name
    {
        get => Live?.Name ?? string.Empty;
        set { if (Live != null) Live.Name = value ?? string.Empty; }
    }

    /// <summary>The host the user belongs to; null once the user is closed or the host is gone.</summary>
    [IgnoreMember]
    public EnhancedInput Host => Live?.Host is { } host && IsInstanceValid(host) ? host : null;

    /// <summary>False from the moment <see cref="Close"/> starts.</summary>
    [IgnoreMember]
    public bool IsOpen => Live?.IsOpen ?? false;

    /// <summary>How events reach the user; kept after <see cref="Close"/>.</summary>
    [IgnoreMember]
    public InputRoute Route => Live?.Route;

    /// <summary>Raised when the user's route changed (<see cref="SetRoute"/>, <see cref="EnhancedInput.TransferDevice"/>), after the change.</summary>
    [Signal] public delegate void RouteChangedEventHandler(InputRoute route);

    /// <summary>
    /// Raised when a device routed to the user (claimed or selected) disconnects. Its held input is cut off: already,
    /// or, when the disconnect happens in the user's own callback, when the current step ends.
    /// </summary>
    [Signal] public delegate void DeviceLostEventHandler(InputDeviceInfo device);

    /// <summary>Raised when a device the user lost comes back to it.</summary>
    [Signal] public delegate void DeviceRegainedEventHandler(InputDeviceInfo device);

    /// <summary>Raised when <see cref="HasDevices"/> changes: false when nothing is left to give the user input.</summary>
    [Signal] public delegate void DevicesAvailableChangedEventHandler(bool available);

    /// <summary>
    /// Whether anything gives the user input from Godot: its window, the InputMap, or at least one connected device its
    /// route claims or selects. False for a manual route and for a closed user.
    /// </summary>
    [IgnoreMember]
    public bool HasDevices => Live is { IsOpen: true } state && state.HasDevices;

    /// <summary>
    /// The devices the user owns now (its route claims them). Empty for a closed user.
    /// </summary>
    public IReadOnlyList<InputDeviceInfo> GetOwnedDevices() => ControlSchemes?.GetOwnedDevices() ?? Array.Empty<InputDeviceInfo>();

    /// <summary>
    /// The connected devices the user may read now (owned, or shared with it): the devices its control schemes'
    /// required devices are checked against. Pass one to haptics, prompts or device-specific reads. Empty for a closed user.
    /// </summary>
    public IReadOnlyList<InputDeviceInfo> GetUsableDevices() => ControlSchemes?.GetUsableDevices() ?? Array.Empty<InputDeviceInfo>();

    /// <summary>
    /// Takes a new route. Transactional: on a conflict with another user's claims nothing
    /// changes. What the user no longer receives (a window, a device claimed or selected before) ends as cut off with
    /// <see cref="InputEndReason.DeviceReassigned"/>, never as a release; from the user's own callback, when its tick
    /// ends. Raises <see cref="RouteChanged"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">An empty route, or a device of another host.</exception>
    /// <exception cref="InputRouteConflictException">Another user claims what the route claims.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    [IgnoreMember]
    [UserChange]
    public void SetRoute(InputRoute route)
    {
        if (!TrySetRoute(route, out var conflicts)) throw new InputRouteConflictException(conflicts);
    }

    /// <summary>Like <see cref="SetRoute"/>, but a conflict is returned instead of thrown (empty on success).</summary>
    [ScriptBind("try_set_route", Via = "ScriptTrySetRoute", Refused = "null")]
    public bool TrySetRoute(InputRoute route, out IReadOnlyList<InputRouteConflict> conflicts)
    {
        ThrowIfNotOpen();
        bool ok = Live.Host.TrySetRoute(Live, route, out var found);
        conflicts = found;
        return ok;
    }

    /// <summary>
    /// Ends the user, once: it stops taking changes, input it was given but has not evaluated yet is dropped, its held
    /// input ends as cut off (<see cref="InputEndReason.Cleared"/>, never a release), its runtime is released, then
    /// <see cref="Closed"/> and the host's <see cref="EnhancedInput.UserClosed"/> are raised (the handlers see it closed,
    /// with no host). Does nothing on a user that is closing or closed, so a handler cannot close it again. Called from
    /// the user's own action callback, the user evaluates nothing after that step and raises no other callback; the
    /// teardown runs when its tick ends.
    /// </summary>
    [IgnoreMember]
    public void Close() => Live?.Host?.CloseUser(Live);

    /// <summary>Rejects a change once the user is closing or closed.</summary>
    [IgnoreMember]
    internal void ThrowIfNotOpen()
    {
        var state = Live;
        if (state is not { IsOpen: true }) throw UserChanges.NotOpen(nameof(InputUser), state);
    }

    public override string ToString()
    {
        var id = _state?.Id ?? default;
        var name = _state?.Name;
        var text = string.IsNullOrEmpty(name) ? id.ToString() : $"{name} ({id})";
        return IsInstanceValid(this) ? text : text + " (disposed handle)";
    }
}
