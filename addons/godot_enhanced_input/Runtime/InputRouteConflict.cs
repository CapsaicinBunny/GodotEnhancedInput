using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Why a claim cannot be made (api-proposal.md §2.2 rules 1, 2 and 4).</summary>
public enum InputRouteConflictReason
{
    /// <summary>Another user claims the device or window exclusively.</summary>
    ClaimedExclusively,
    /// <summary>Another user shares the device or window, and this route does not (sharing is mutual).</summary>
    NotShared,
    /// <summary>Another user's exclusive filter can select the same devices (two AnyJoypad routes, say).</summary>
    FiltersOverlap,
    /// <summary>Another user polls Godot's InputMap: only one route at a time can (§2.2 rule 10).</summary>
    InputMapPolled,
}

/// <summary>One conflict between a route and the claims of another user of the same host.</summary>
[GlobalClass]
public sealed partial class InputRouteConflict : RefCounted
{
    /// <summary>For Godot only.</summary>
    public InputRouteConflict() { }

    internal InputRouteConflict(InputRouteConflictReason reason, InputUser holder, InputDeviceInfo device, Window window, DeviceFilter? filter)
    {
        Reason = reason;
        Holder = holder;
        Device = device;
        Window = window;
        Filter = filter;
    }

    /// <summary>Why the claim cannot be made.</summary>
    public InputRouteConflictReason Reason { get; }

    /// <summary>The user holding the claim.</summary>
    public InputUser Holder { get; }

    /// <summary>The device in conflict, or null (a window or a filter).</summary>
    public InputDeviceInfo Device { get; }

    /// <summary>The window in conflict, or null.</summary>
    public Window Window { get; }

    /// <summary>The holder's filter, for <see cref="InputRouteConflictReason.FiltersOverlap"/>.</summary>
    public DeviceFilter? Filter { get; }

    /// <summary>What is in conflict, for messages: a device id, a window name or a filter.</summary>
    public string What => Device != null ? Device.Id
        : Window != null ? (IsInstanceValid(Window) ? $"window {Window.Name}" : "a freed window")
        : Reason == InputRouteConflictReason.InputMapPolled ? "the InputMap"
        : $"filter {Filter}";

    public override string ToString() => Reason switch
    {
        InputRouteConflictReason.ClaimedExclusively => $"{What} is claimed exclusively by {Holder}",
        InputRouteConflictReason.NotShared => $"{What} is shared by {Holder}; only a shared route may claim it too",
        InputRouteConflictReason.InputMapPolled => $"{What} is already polled by {Holder}; only one route at a time can poll it",
        _ => $"{What} of {Holder} selects the same devices",
    };

    // GDScript (api-proposal.md §5)

    /// <summary>GDScript: why the claim cannot be made (<see cref="InputRouteConflictReason"/>).</summary>
    public InputRouteConflictReason get_reason() => Reason;

    /// <summary>GDScript: the user holding the claim.</summary>
    public InputUser get_holder() => Holder;

    /// <summary>GDScript: the device in conflict, or null.</summary>
    public InputDeviceInfo get_device() => Device;

    /// <summary>GDScript: the window in conflict, or null.</summary>
    public Window get_window() => Window;

    /// <summary>GDScript: the holder's filter name for an overlap ("any_joypad"…), or "".</summary>
    public string get_filter() => Filter switch
    {
        DeviceFilter.AnyJoypad => "any_joypad",
        DeviceFilter.UnclaimedJoypads => "unclaimed_joypads",
        DeviceFilter.AnyXR => "any_xr",
        DeviceFilter.AnyBackendDevice => "any_backend_device",
        _ => string.Empty,
    };

    /// <summary>GDScript: a sentence saying what conflicts with what.</summary>
    public string get_message() => ToString();
}

/// <summary>
/// A route could not be taken: <see cref="EnhancedInput.CreateUser"/> created no user, or
/// <see cref="InputUser.SetRoute"/> left the route as it was.
/// </summary>
public sealed class InputRouteConflictException : InvalidOperationException
{
    internal InputRouteConflictException(IReadOnlyList<InputRouteConflict> conflicts)
        : base("The route conflicts with other users' claims: " + string.Join("; ", conflicts)) => Conflicts = conflicts;

    /// <summary>Every conflict found: each names the device or window, the user holding it, and why.</summary>
    public IReadOnlyList<InputRouteConflict> Conflicts { get; }
}
