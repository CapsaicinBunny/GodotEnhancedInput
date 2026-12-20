using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Why a claim cannot be made.</summary>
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
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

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
    [IgnoreMember]
    public InputRouteConflictReason Reason { get; }

    /// <summary>The user holding the claim.</summary>
    [IgnoreMember]
    public InputUser Holder { get; }

    /// <summary>The device in conflict, or null (a window or a filter).</summary>
    [IgnoreMember]
    public InputDeviceInfo Device { get; }

    /// <summary>The window in conflict, or null.</summary>
    [IgnoreMember]
    public Window Window { get; }

    /// <summary>The holder's filter, for <see cref="InputRouteConflictReason.FiltersOverlap"/>.</summary>
    public DeviceFilter? Filter { get; }

    /// <summary>What is in conflict, for messages: a device id, a window name or a filter.</summary>
    [IgnoreMember]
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

    [IgnoreMember]
    [ScriptEntry("get_message", "GDScript: a sentence saying what conflicts with what (ToString in C#).")]
    private string ScriptGetMessage(string method) => ToString();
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
