using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One independent consumer of input (api-proposal.md §2.3): made by <see cref="EnhancedInput.CreateUser"/>, ended by
/// <see cref="Close"/>. This object is a handle: the user's state belongs to its host's world, so disposing the handle
/// ends that handle only (the user stays open, and the host hands out a fresh handle for it); <see cref="Close"/> is
/// how a user ends. A closed user's handle stays valid as long as anything holds it: <see cref="IsOpen"/> is false, its
/// id, name and route stay readable, and every change throws <see cref="ObjectDisposedException"/>.
/// </summary>
[GlobalClass]
public sealed partial class InputUser : RefCounted
{
    private readonly UserState _state;

    /// <summary>For Godot only: a user made this way belongs to no host and reads as closed.</summary>
    public InputUser() { }

    internal InputUser(UserState state) => _state = state;

    internal UserState State => _state;

    /// <summary>
    /// Raised once, when the user has closed: its input was cut off and its runtime released. Handlers see it closed.
    /// Every connection ends with it.
    /// </summary>
    [Signal] public delegate void ClosedEventHandler();

    /// <summary>Who the user is; kept after <see cref="Close"/>.</summary>
    public InputUserId Id => _state?.Id ?? default;

    /// <summary>A label for diagnostics and pickers. Settable after <see cref="Close"/> too.</summary>
    public string Name
    {
        get => _state?.Name ?? string.Empty;
        set { if (_state != null) _state.Name = value ?? string.Empty; }
    }

    /// <summary>The host the user belongs to; null once the user is closed or the host is gone.</summary>
    public EnhancedInput Host => _state?.Host is { } host && IsInstanceValid(host) ? host : null;

    /// <summary>False from the moment <see cref="Close"/> starts.</summary>
    public bool IsOpen => _state?.IsOpen ?? false;

    /// <summary>How events reach the user; kept after <see cref="Close"/>.</summary>
    public InputRoute Route => _state?.Route;

    /// <summary>Raised when the user's route changed (<see cref="SetRoute"/>, <see cref="EnhancedInput.TransferDevice"/>), after the change.</summary>
    [Signal] public delegate void RouteChangedEventHandler(InputRoute route);

    /// <summary>
    /// Takes a new route (api-proposal.md §2.2). Transactional: on a conflict with another user's claims nothing
    /// changes. What the user no longer receives (a window, a device claimed or selected before) ends as cut off with
    /// <see cref="InputEndReason.DeviceReassigned"/>, never as a release; from the user's own callback, when its tick
    /// ends. Raises <see cref="RouteChanged"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No route.</exception>
    /// <exception cref="ArgumentException">An empty route, or a device of another host.</exception>
    /// <exception cref="InputRouteConflictException">Another user claims what the route claims.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public void SetRoute(InputRoute route)
    {
        if (!TrySetRoute(route, out var conflicts)) throw new InputRouteConflictException(conflicts);
    }

    /// <summary>Like <see cref="SetRoute"/>, but a conflict is returned instead of thrown (empty on success).</summary>
    public bool TrySetRoute(InputRoute route, out IReadOnlyList<InputRouteConflict> conflicts)
    {
        ThrowIfNotOpen();
        bool ok = _state.Host.TrySetRoute(_state, route, out var found);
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
    public void Close() => _state?.Host?.CloseUser(_state);

    /// <summary>Gives the user an event, as if its route had delivered it (the way a <see cref="InputRoute.Manual"/> user gets input).</summary>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public void Feed(InputEvent @event)
    {
        ThrowIfNotOpen();
        if (@event != null) _state.Runtime.FeedEvent(@event);
    }

    /// <summary>Rejects a change once the user is closing or closed.</summary>
    internal void ThrowIfNotOpen()
    {
        if (_state is not { IsOpen: true })
            throw new ObjectDisposedException(nameof(InputUser), $"{Id} is {(_state?.Lifecycle == UserLifecycle.Closing ? "closing" : "closed")}: it takes no more changes.");
    }

    public override string ToString() => string.IsNullOrEmpty(Name) ? Id.ToString() : $"{Name} ({Id})";
}
