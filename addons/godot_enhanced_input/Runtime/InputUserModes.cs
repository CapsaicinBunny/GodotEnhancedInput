using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's input modes and settings (api-proposal.md §2.3, module "Modes"): the active mode (binding groups),
/// switching on device use, devices a mode requires, and the user's settings and flags. A handle under the lifecycle
/// contract of the user's feature objects: on a closed user, reads answer idle and changes throw
/// <see cref="ObjectDisposedException"/>; a disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserModes : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserModes() => _a = new FeatureAccess(this, null, nameof(InputUserModes));

    internal InputUserModes(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserModes));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.ModeChanged };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.ModeChanged += mode => (state.IsOpen ? state.ExistingFeature<InputUserModes>() : null)?.EmitSignal(SignalName.ModeChanged, mode);

    /// <summary>Raised when the active mode changed.</summary>
    [Signal] public delegate void ModeChangedEventHandler(InputMode mode);

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>The modes the user can be in (its configuration's control schemes).</summary>
    public IReadOnlyList<InputMode> Available => _a.Reading is { } runtime ? new List<InputMode>(runtime.Modes) : new List<InputMode>();

    /// <summary>The active mode, or null (every binding group).</summary>
    public InputMode Active
    {
        get => _a.Reading?.ActiveMode;
        set => _a.Changing().ActiveMode = value;
    }

    /// <summary>Whether the mode follows the device the user uses (unless locked).</summary>
    public bool AutoSwitch
    {
        get => _a.Reading?.AutoSwitchModes ?? false;
        set => _a.Changing().AutoSwitchModes = value;
    }

    /// <summary>Whether the mode is locked (<see cref="Lock"/>).</summary>
    public bool IsLocked => _a.Reading?.IsModeLocked ?? false;

    /// <summary>Activates a mode and keeps it until <see cref="Unlock"/>, whatever device is used.</summary>
    [UserChange]
    public void Lock(InputMode mode) => _a.Changing().LockMode(mode);

    /// <summary>Lets the mode follow the device again.</summary>
    [UserChange]
    public void Unlock() => _a.Changing().UnlockMode();

    /// <summary>Whether the active mode allows a binding (its groups as the user's layout has them in <paramref name="context"/>).</summary>
    [UserRead]
    public bool IsBindingActive(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        return _a.Reading?.IsBindingActive(binding, context) ?? false;
    }

    /// <summary>The devices the user owns (its route's, connected or not).</summary>
    [UserRead]
    public IReadOnlyList<InputDeviceInfo> GetOwnedDevices() => _a.Reading?.GetOwnedDevices() ?? new List<InputDeviceInfo>();

    /// <summary>The ids of the devices the user owns.</summary>
    public IReadOnlyList<string> OwnedDeviceIds => _a.Reading?.OwnedDeviceIds ?? new List<string>();

    /// <summary>The connected devices the user can use.</summary>
    [UserRead]
    public IReadOnlyList<InputDeviceInfo> GetUsableDevices() => _a.Reading?.GetUsableDevices() ?? new List<InputDeviceInfo>();

    /// <summary>Whether the devices a mode requires are connected and usable by the user.</summary>
    [UserRead]
    public bool RequiredDevicesAvailable(InputMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return _a.Reading?.RequiredDevicesAvailable(mode) ?? false;
    }

    /// <summary>A user setting: the profile's, else the active mode's default, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public double GetSetting(string name, double fallback = 0) => _a.Reading?.GetSetting(name, fallback) ?? fallback;

    /// <summary>A user flag (a setting that is 0 or 1).</summary>
    [UserRead]
    public bool GetFlag(string name, bool fallback = false) => _a.Reading?.GetFlag(name, fallback) ?? fallback;

    /// <summary>Sets a user setting in its profile (sensitivity, a deadzone…): it wins over the mode's default.</summary>
    [UserChange]
    public void SetSetting(string name, double value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetSetting(name, value);
    }

    /// <summary>Sets a user flag (a setting of 0 or 1) in its profile.</summary>
    [UserChange]
    public void SetFlag(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetFlag(name, value);
    }

    /// <summary>Removes a user setting from its profile, so the mode's default applies again. False when it had none.</summary>
    [UserChange]
    public bool RemoveSetting(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return _a.Changing().Profile.RemoveSetting(name);
    }

    /// <summary>Makes a hold action toggle instead (accessibility): pressing it once holds it, pressing again lets go.</summary>
    [UserChange]
    public void SetHoldToToggle(EnhancedInputAction action, bool toggle)
    {
        ArgumentNullException.ThrowIfNull(action);
        _a.Changing().SetHoldToToggle(action, toggle);
    }

    /// <summary>Whether a hold action toggles for the user.</summary>
    [UserRead]
    public bool IsHoldToToggle(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.IsHoldToToggle(action) ?? false;
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    private bool Change(string method, Action work)
    {
        if (!_a.Open(method)) return false;
        work();
        return true;
    }

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the modes the user can be in.</summary>
    [UserRead]
    public Godot.Collections.Array<InputMode> get_available() => new(Available);

    /// <summary>GDScript: the active mode, or null.</summary>
    [UserRead]
    public InputMode get_active() => Active;

    /// <summary>GDScript: activates a mode (null: none). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_active(InputMode mode) => Change("set_active", () => Active = mode);

    /// <summary>GDScript: whether the mode follows the device used.</summary>
    [UserRead]
    public bool get_auto_switch() => AutoSwitch;

    /// <summary>GDScript: lets the mode follow the device used, or not.</summary>
    [UserChange]
    public bool set_auto_switch(bool on) => Change("set_auto_switch", () => AutoSwitch = on);

    /// <summary>GDScript: whether the mode is locked.</summary>
    [UserRead]
    public bool is_locked() => IsLocked;

    /// <summary>GDScript: activates a mode and keeps it.</summary>
    [UserChange]
    public bool @lock(InputMode mode) => Change("lock", () => Lock(mode));

    /// <summary>GDScript: lets the mode follow the device again.</summary>
    [UserChange]
    public bool unlock() => Change("unlock", Unlock);

    /// <summary>GDScript: whether the active mode allows a binding in a context (the resource, its id or its name).</summary>
    [UserRead]
    public bool is_binding_active(ActionBinding binding, Variant context)
    {
        var c = _a.Context(context, "is_binding_active");
        if (binding == null) GD.PushError("[GodotEnhancedInput] modes.is_binding_active: no binding.");
        return binding != null && c != null && IsBindingActive(binding, c);
    }

    /// <summary>GDScript: the devices the user owns.</summary>
    [UserRead]
    public Godot.Collections.Array<InputDeviceInfo> get_owned_devices() => new(GetOwnedDevices());

    /// <summary>GDScript: the ids of the devices the user owns.</summary>
    [UserRead]
    public string[] get_owned_device_ids() => new List<string>(OwnedDeviceIds).ToArray();

    /// <summary>GDScript: the connected devices the user can use.</summary>
    [UserRead]
    public Godot.Collections.Array<InputDeviceInfo> get_usable_devices() => new(GetUsableDevices());

    /// <summary>GDScript: whether a mode's required devices are there.</summary>
    [UserRead]
    public bool required_devices_available(InputMode mode) => _a.Live != null && mode != null && RequiredDevicesAvailable(mode);

    /// <summary>GDScript: a user setting, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public double get_setting(string name, double fallback) => GetSetting(name, fallback);

    /// <summary>GDScript: a user flag, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public bool get_flag(string name, bool fallback) => GetFlag(name, fallback);

    /// <summary>GDScript: sets a user setting. False, with an error, on a closed user or an empty name.</summary>
    [UserChange]
    public bool set_setting(string name, double value) => Named("set_setting", name) && Finite(value) && Change("set_setting", () => SetSetting(name, value));

    private static bool Finite(double value)
    {
        if (double.IsFinite(value)) return true;
        GD.PushError($"set_setting: {value} is not a finite number.");
        return false;
    }

    /// <summary>GDScript: sets a user flag.</summary>
    [UserChange]
    public bool set_flag(string name, bool value) => Named("set_flag", name) && Change("set_flag", () => SetFlag(name, value));

    /// <summary>GDScript: removes a user setting. False when it had none (or on a closed user, with an error).</summary>
    [UserChange]
    public bool remove_setting(string name) => Named("remove_setting", name) && _a.Open("remove_setting") && RemoveSetting(name);

    private bool Named(string method, string name)
    {
        _ = _a.Live;
        if (!string.IsNullOrEmpty(name)) return true;
        GD.PushError($"[GodotEnhancedInput] modes.{method}: no setting name.");
        return false;
    }

    /// <summary>GDScript: makes a hold action toggle (or not).</summary>
    [UserChange]
    public bool set_hold_to_toggle(Variant action, bool toggle)
        => _a.Open("set_hold_to_toggle") && _a.Action(action, "set_hold_to_toggle") is { } a && Change("set_hold_to_toggle", () => SetHoldToToggle(a, toggle));

    /// <summary>GDScript: whether a hold action toggles.</summary>
    [UserRead]
    public bool is_hold_to_toggle(Variant action) => _a.Action(action, "is_hold_to_toggle") is { } a && IsHoldToToggle(a);
}
