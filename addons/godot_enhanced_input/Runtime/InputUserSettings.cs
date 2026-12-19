using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's own settings: numbers such as a look sensitivity, flags such as
/// "invert_y", and accessibility choices such as hold-to-toggle. They are kept in the user's profile, so they are saved
/// and loaded with it; the active control scheme can give a default for a number or flag the profile does not set
/// (<see cref="InputControlScheme.SettingDefaults"/>). A handle under the lifecycle contract of the user's feature objects:
/// on a closed user, reads answer the fallback and changes throw <see cref="ObjectDisposedException"/>; a disposed handle
/// throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserSettings : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserSettings() => _a = new FeatureAccess(this, null, nameof(InputUserSettings));

    internal InputUserSettings(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserSettings));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>A setting: the profile's, else the active control scheme's default, else the configuration's (<see cref="EnhancedInputConfig.DefaultSettings"/>), else <paramref name="fallback"/>.</summary>
    [IgnoreMember]
    [UserRead]
    public double GetValue(string name, double fallback = 0) => _a.Reading?.GetSetting(name, fallback) ?? fallback;

    /// <summary>A flag (a setting that is 0 or 1), looked up as <see cref="GetValue"/> does, else <paramref name="fallback"/>.</summary>
    [IgnoreMember]
    [UserRead]
    public bool GetFlag(string name, bool fallback = false) => _a.Reading?.GetFlag(name, fallback) ?? fallback;

    /// <summary>Sets a setting in the user's profile (a sensitivity, a deadzone…): it wins over the control scheme's default.</summary>
    [IgnoreMember]
    [UserChange]
    public void SetValue(string name, double value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetSetting(name, value);
    }

    /// <summary>Sets a flag (a setting of 0 or 1) in the user's profile.</summary>
    [IgnoreMember]
    [UserChange]
    public void SetFlag(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _a.Changing().Profile.SetFlag(name, value);
    }

    /// <summary>Removes a setting or flag from the user's profile, so the control scheme's or configuration's default applies again. False when it had none.</summary>
    [IgnoreMember]
    [UserChange]
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return _a.Changing().Profile.RemoveSetting(name);
    }

    /// <summary>Makes a hold action toggle instead (accessibility): pressing it once holds it, pressing again lets go.</summary>
    [IgnoreMember]
    [UserChange]
    public void SetHoldToToggle(EnhancedInputAction action, bool toggle)
    {
        ArgumentNullException.ThrowIfNull(action);
        _a.Changing().SetHoldToToggle(action, toggle);
    }

    /// <summary>Whether a hold action toggles for the user.</summary>
    [IgnoreMember]
    [UserRead]
    public bool IsHoldToToggle(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.IsHoldToToggle(action) ?? false;
    }
}
