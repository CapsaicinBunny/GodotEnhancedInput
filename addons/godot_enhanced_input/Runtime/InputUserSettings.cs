using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's own settings (api-proposal.md §2.3, module "Settings"): numbers such as a look sensitivity, flags such as
/// "invert_y", and accessibility choices such as hold-to-toggle. They are kept in the user's profile, so they are saved
/// and loaded with it; the active control scheme can give a default for a number or flag the profile does not set
/// (<see cref="InputControlScheme.SettingDefaults"/>). A handle under the lifecycle contract of the user's feature objects:
/// on a closed user, reads answer the fallback and changes throw <see cref="ObjectDisposedException"/>; a disposed handle
/// throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserSettings : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserSettings() => _a = new FeatureAccess(this, null, nameof(InputUserSettings));

    internal InputUserSettings(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserSettings));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>A setting: the profile's, else the active control scheme's default, else the configuration's (<see cref="EnhancedInputConfig.DefaultSettings"/>), else <paramref name="fallback"/>.</summary>
    [UserRead]
    public double GetValue(string name, double fallback = 0) => _a.Reading?.GetSetting(name, fallback) ?? fallback;

    /// <summary>A flag (a setting that is 0 or 1), looked up as <see cref="GetValue"/> does, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public bool GetFlag(string name, bool fallback = false) => _a.Reading?.GetFlag(name, fallback) ?? fallback;

    /// <summary>Sets a setting in the user's profile (a sensitivity, a deadzone…): it wins over the control scheme's default.</summary>
    [UserChange]
    public void SetValue(string name, double value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetSetting(name, value);
    }

    /// <summary>Sets a flag (a setting of 0 or 1) in the user's profile.</summary>
    [UserChange]
    public void SetFlag(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetFlag(name, value);
    }

    /// <summary>Removes a setting or flag from the user's profile, so the control scheme's or configuration's default applies again. False when it had none.</summary>
    [UserChange]
    public bool Remove(string name)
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

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: a setting, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public double get_value(string name, double fallback) => GetValue(name, fallback);

    /// <summary>GDScript: a flag, else <paramref name="fallback"/>.</summary>
    [UserRead]
    public bool get_flag(string name, bool fallback) => GetFlag(name, fallback);

    /// <summary>GDScript: sets a setting. False, with an error, on a closed user or an empty name.</summary>
    [UserChange]
    public bool set_value(string name, double value) => _a.Named("set_value", name, "setting name") && _a.Change("set_value", () => SetValue(name, value));

    /// <summary>GDScript: sets a flag. False, with an error, on a closed user or an empty name.</summary>
    [UserChange]
    public bool set_flag(string name, bool value) => _a.Named("set_flag", name, "setting name") && _a.Change("set_flag", () => SetFlag(name, value));

    /// <summary>GDScript: removes a setting or flag. False when it had none (or, with an error, on a closed user or an empty name).</summary>
    [UserChange]
    public bool remove(string name) => _a.Named("remove", name, "setting name") && _a.Answer("remove", () => Remove(name), false);

    /// <summary>GDScript: makes a hold action toggle (or not). False, with an error, on a closed user or an unknown action.</summary>
    [UserChange]
    public bool set_hold_to_toggle(Variant action, bool toggle)
        => _a.ChangeAction("set_hold_to_toggle", action, a => SetHoldToToggle(a, toggle));

    /// <summary>GDScript: whether a hold action toggles.</summary>
    [UserRead]
    public bool is_hold_to_toggle(Variant action) => _a.Action(action, "is_hold_to_toggle") is { } a && IsHoldToToggle(a);
}
