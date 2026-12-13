using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's control schemes (api-proposal.md §2.3, module "Control schemes"): the active scheme (keyboard and mouse,
/// gamepad, touch… and the binding groups it allows), switching on device use, and the devices a scheme requires. The
/// user's own settings and flags, which a scheme can give defaults for, are <see cref="InputUser.Settings"/>. A handle under the lifecycle
/// contract of the user's feature objects: on a closed user, reads answer idle and changes throw
/// <see cref="ObjectDisposedException"/>; a disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserControlSchemes : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserControlSchemes() => _a = new FeatureAccess(this, null, nameof(InputUserControlSchemes));

    internal InputUserControlSchemes(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserControlSchemes));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.ControlSchemeChanged };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.ControlSchemeChanged += mode => FeatureAccess.Signaled<InputUserControlSchemes>(state)?.EmitSignal(SignalName.ControlSchemeChanged, mode);

    /// <summary>Raised when the active control scheme changed.</summary>
    [Signal] public delegate void ControlSchemeChangedEventHandler(InputControlScheme scheme);

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>The control schemes the user can be in (its configuration's).</summary>
    public IReadOnlyList<InputControlScheme> Available => _a.Reading is { } runtime ? new List<InputControlScheme>(runtime.ControlSchemes) : new List<InputControlScheme>();

    /// <summary>The active control scheme, or null (every binding group).</summary>
    public InputControlScheme Active
    {
        get => _a.Reading?.ActiveMode;
        set => _a.Changing().ActiveMode = value;
    }

    /// <summary>Whether the control scheme follows the device the user uses (unless locked).</summary>
    public bool AutoSwitch
    {
        get => _a.Reading?.AutoSwitchModes ?? false;
        set => _a.Changing().AutoSwitchModes = value;
    }

    /// <summary>Whether the control scheme is locked (<see cref="Lock"/>).</summary>
    public bool IsLocked => _a.Reading?.IsModeLocked ?? false;

    /// <summary>Activates a control scheme and keeps it until <see cref="Unlock"/>, whatever device is used.</summary>
    [UserChange]
    public void Lock(InputControlScheme scheme) => _a.Changing().LockMode(scheme);

    /// <summary>Lets the control scheme follow the device again.</summary>
    [UserChange]
    public void Unlock() => _a.Changing().UnlockMode();

    /// <summary>Whether the active control scheme allows a binding (its groups as the user's layout has them in <paramref name="context"/>).</summary>
    [UserRead]
    public bool IsBindingActive(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        return _a.Reading?.IsBindingActive(binding, context) ?? false;
    }

    /// <summary>The devices the user owns (its route's, connected or not).</summary>
    [UserRead]
    internal IReadOnlyList<InputDeviceInfo> GetOwnedDevices() => _a.Reading?.GetOwnedDevices() ?? new List<InputDeviceInfo>();

    /// <summary>The ids of the devices the user owns.</summary>
    internal IReadOnlyList<string> OwnedDeviceIds => _a.Reading?.OwnedDeviceIds ?? new List<string>();

    /// <summary>The connected devices the user can use.</summary>
    [UserRead]
    internal IReadOnlyList<InputDeviceInfo> GetUsableDevices() => _a.Reading?.GetUsableDevices() ?? new List<InputDeviceInfo>();

    /// <summary>Whether the devices a control scheme requires are connected and usable by the user.</summary>
    [UserRead]
    public bool RequiredDevicesAvailable(InputControlScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        return _a.Reading?.RequiredDevicesAvailable(scheme) ?? false;
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the control schemes the user can be in.</summary>
    [UserRead]
    public Godot.Collections.Array<InputControlScheme> get_available() => new(Available);

    /// <summary>GDScript: the active control scheme, or null.</summary>
    [UserRead]
    public InputControlScheme get_active() => Active;

    /// <summary>GDScript: activates a control scheme (null: none). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_active(InputControlScheme scheme) => _a.Change("set_active", () => Active = scheme);

    /// <summary>GDScript: whether the control scheme follows the device used.</summary>
    [UserRead]
    public bool get_auto_switch() => AutoSwitch;

    /// <summary>GDScript: lets the control scheme follow the device used, or not.</summary>
    [UserChange]
    public bool set_auto_switch(bool on) => _a.Change("set_auto_switch", () => AutoSwitch = on);

    /// <summary>GDScript: whether the control scheme is locked.</summary>
    [UserRead]
    public bool is_locked() => IsLocked;

    /// <summary>GDScript: activates a control scheme (null: none) and keeps it.</summary>
    [UserChange]
    public bool @lock(InputControlScheme scheme) => _a.Change("lock", () => Lock(scheme));

    /// <summary>GDScript: lets the control scheme follow the device again.</summary>
    [UserChange]
    public bool unlock() => _a.Change("unlock", Unlock);

    /// <summary>GDScript: whether the active control scheme allows a binding in a context (the resource, its id or its name).</summary>
    [UserRead]
    public bool is_binding_active(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "is_binding_active", out var c) && IsBindingActive(binding, c);

    /// <summary>GDScript: the devices the user owns.</summary>
    [UserRead]
    internal Godot.Collections.Array<InputDeviceInfo> get_owned_devices() => new(GetOwnedDevices());

    /// <summary>GDScript: the ids of the devices the user owns.</summary>
    [UserRead]
    internal string[] get_owned_device_ids() => new List<string>(OwnedDeviceIds).ToArray();

    /// <summary>GDScript: the connected devices the user can use.</summary>
    [UserRead]
    internal Godot.Collections.Array<InputDeviceInfo> get_usable_devices() => new(GetUsableDevices());

    /// <summary>GDScript: whether a control scheme's required devices are there. False, with an error, without one.</summary>
    [UserRead]
    public bool required_devices_available(InputControlScheme scheme) => _a.Present("required_devices_available", scheme, "scheme") && RequiredDevicesAvailable(scheme);
}
