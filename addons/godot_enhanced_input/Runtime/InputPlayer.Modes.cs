using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>Raised when the active mode changes.</summary>
    [Signal] public delegate void ControlSchemeChangedEventHandler(InputControlScheme mode);

    /// <summary>The modes this player can be in (first one is the starting mode when none is set).</summary>
    [Export] public Array<InputControlScheme> ControlSchemes { get; set; } = new();

    [IgnoreMember]
    private InputControlScheme _activeMode;

    /// <summary>
    /// The active mode, or null (then every binding is evaluated regardless of its groups). Setting it
    /// directly does not lock it; see <see cref="LockMode"/>.
    /// </summary>
    [IgnoreMember]
    public InputControlScheme ActiveMode
    {
        get => _activeMode;
        set
        {
            if (ReferenceEquals(_activeMode, value)) return;
            _activeMode = value;
            _planDirty = true;
            InvalidatePrompts();
            _planChangeReason = InputEndReason.ControlSchemeChanged;
            this.EmitAndRelease(SignalName.ControlSchemeChanged, value);
        }
    }

    /// <summary>When on (default), using a device switches to the first unlocked mode that lists it in <see cref="InputControlScheme.SwitchOn"/>.</summary>
    [Export] public bool AutoSwitchModes { get; set; } = true;

    /// <summary>Whether the mode is locked (the player chose it; devices do not switch it).</summary>
    [IgnoreMember]
    public bool IsModeLocked { get; private set; }

    /// <summary>Activates a mode and keeps it until <see cref="UnlockMode"/>.</summary>
    [IgnoreMember]
    public void LockMode(InputControlScheme mode)
    {
        ActiveMode = mode;
        IsModeLocked = true;
    }

    /// <summary>Lets devices switch the mode again, starting with the device used last.</summary>
    [IgnoreMember]
    public void UnlockMode()
    {
        IsModeLocked = false;
        SwitchModeFor(LastDeviceKind);
    }

    /// <summary>Whether a binding is evaluated in the active mode, in a context (see <see cref="GetEffectiveGroups"/>).</summary>
    [IgnoreMember]
    public bool IsBindingActive(ActionBinding binding, EnhancedInputMappingContext context = null) => _activeMode == null || _activeMode.Allows(GetEffectiveGroups(binding, context));

    [IgnoreMember]
    private void SwitchModeFor(InputDeviceKind kind)
    {
        if (!AutoSwitchModes || IsModeLocked || ControlSchemes.Count == 0) return;
        // A device kind the active mode can also use (its OptionalDevices: a pen beside the mouse) keeps the mode.
        if (_activeMode != null && _activeMode.OptionalDevices.Has(kind)) return;
        foreach (var mode in ControlSchemes)
        {
            if (mode == null || !mode.SwitchOn.Has(kind)) continue;
            if (!RequiredDevicesAvailable(mode)) continue;
            ActiveMode = mode;
            return;
        }
    }

    /// <summary>
    /// The devices this player owns, connected or missing, by identity — a missing pad is listed and comes
    /// back to this player when it reconnects. (Joypad indices in <see cref="JoypadDevices"/> are only how
    /// connected pads' input is routed.)
    /// </summary>
    public List<InputDeviceInfo> GetOwnedDevices()
    {
        if (OwningUser != null && UserOwnedDevices != null) return new List<InputDeviceInfo>(UserOwnedDevices);   // the route's
        var list = new List<InputDeviceInfo>();
        if (GetParent() is not EnhancedInput system) return list;
        foreach (var device in system.Devices)
            if (device.Owner == this || (device.Kind == InputDeviceKind.Joypad && device.IsDeviceConnected && JoypadDevices.Contains(device.Index))
                || (device.Kind == InputDeviceKind.Custom && OwnedCustomDevices.Contains(device.Id)))
                list.Add(device);
        return list;
    }

    /// <summary>The persistent ids of the devices this player owns (see <see cref="GetOwnedDevices"/>).</summary>
    public List<string> OwnedDeviceIds => GetOwnedDevices().ConvertAll(d => d.Id);

    /// <summary>
    /// The connected devices this player can use now: the keyboard and mouse if it listens to them, the
    /// touchscreen if one exists and it listens to touch, its joypads (or unowned ones it takes), and the
    /// backend devices it owns (or unowned ones it takes).
    /// </summary>
    public List<InputDeviceInfo> GetUsableDevices()
    {
        var list = new List<InputDeviceInfo>();
        if (GetParent() is not EnhancedInput system) return list;
        foreach (var device in system.Devices)
        {
            if (!device.IsDeviceConnected) continue;
            bool usable = device.Kind switch
            {
                InputDeviceKind.KeyboardMouse or InputDeviceKind.Pen => AcceptKeyboardMouse,
                InputDeviceKind.Touch => AcceptTouch,
                InputDeviceKind.Joypad => MayUseJoypad(device.Index, system),
                InputDeviceKind.Custom => OwnedCustomDevices.Contains(device.Id) || (ReceivesUnownedJoypads && OwnedCustomDevices.Count == 0),
                _ => false,
            };
            if (usable) list.Add(device);
        }
        return list;
    }

    /// <summary>
    /// Whether a mode's requirements are met by devices this player can use right now (connected, and
    /// its own or unowned): the device kinds, each required role as a separate device, and the required
    /// capabilities.
    /// </summary>
    [IgnoreMember]
    public bool RequiredDevicesAvailable(InputControlScheme mode)
    {
        if (mode == null) return false;
        if (GetParent() is EnhancedInput)
        {
            var usable = GetUsableDevices();
            foreach (var kind in new[] { InputDeviceKind.KeyboardMouse, InputDeviceKind.Joypad, InputDeviceKind.Touch, InputDeviceKind.Pen, InputDeviceKind.Custom })
                if (mode.RequiredDevices.Has(kind) && !usable.Exists(d => d.Kind == kind)) return false;
            for (int role = 0; role < 31; role++)
            {
                var flag = (DeviceRoles)(1 << role);
                if ((mode.RequiredRoles & flag) != 0 && !usable.Exists(d => (int)d.Role == role)) return false;
            }
            if (mode.RequiredFeatures != ControllerFeatures.None)
            {
                var features = ControllerFeatures.None;
                foreach (var d in usable) features |= d.Features;
                if ((features & mode.RequiredFeatures) != mode.RequiredFeatures) return false;
            }
            return true;
        }
        foreach (var kind in new[] { InputDeviceKind.KeyboardMouse, InputDeviceKind.Joypad, InputDeviceKind.Touch, InputDeviceKind.Pen, InputDeviceKind.Custom })
        {
            if (!mode.RequiredDevices.Has(kind)) continue;
            bool ok = kind switch
            {
                InputDeviceKind.KeyboardMouse or InputDeviceKind.Pen => AcceptKeyboardMouse,
                InputDeviceKind.Touch => AcceptTouch,
                // A user's pads are its route's: another user's pad is no pad of its own.
                InputDeviceKind.Joypad => JoypadDevices.Count > 0 || (OwningUser == null && Input.GetConnectedJoypads().Count > 0),
                InputDeviceKind.Custom => OwnedCustomDevices.Count > 0 || ReceivesUnownedJoypads,
                _ => true,
            };
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>
    /// A setting's value for this player: the profile's value if set, else the active mode's default,
    /// else <paramref name="fallback"/>. Modifiers and triggers read sensitivities, deadzones and timing
    /// scales through this.
    /// </summary>
    [IgnoreMember]
    public double GetSetting(string name, double fallback = 0)
    {
        if (string.IsNullOrEmpty(name)) return fallback;
        if (Profile.HasSetting(name)) return Profile.GetSetting(name);
        if (_activeMode != null && _activeMode.SettingDefaults.TryGetValue(name, out var value)) return value;
        if (Configuration != null && Configuration.DefaultSettings.TryGetValue(name, out value)) return value;
        return fallback;
    }

    /// <summary>A yes/no setting (see <see cref="GetSetting"/>).</summary>
    [IgnoreMember]
    public bool GetFlag(string name, bool fallback = false) => GetSetting(name, fallback ? 1 : 0) != 0;

    // ------------------------------------------------------------------
    //  Hold-to-toggle (accessibility)
    // ------------------------------------------------------------------

    /// <summary>The setting that turns an action from "hold" into "press to toggle": "toggle:&lt;action name&gt;".</summary>
    [IgnoreMember]
    public static string ToggleSettingName(EnhancedInputAction action) => "toggle:" + action?.Name;

    /// <summary>Makes an action toggle on each press instead of being held (stored in the profile).</summary>
    [IgnoreMember]
    public void SetHoldToToggle(EnhancedInputAction action, bool toggle) => Profile.SetFlag(ToggleSettingName(action), toggle);

    /// <summary>Whether an action toggles instead of being held.</summary>
    [IgnoreMember]
    public bool IsHoldToToggle(EnhancedInputAction action)
    {
        if (action == null) return false;
        // Cached per action name: this runs for every action on every tick.
        var name = action.Name ?? string.Empty;
        if (!_toggleNames.TryGetValue(action, out var cached) || !ReferenceEquals(cached.Name, name))
            _toggleNames[action] = cached = (name, "toggle:" + name);
        return GetFlag(cached.Setting);
    }

    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, (string Name, string Setting)> _toggleNames = new();
}

/// <summary>Ready-made accessibility and comfort settings to apply to a profile (<see cref="InputProfile.Apply"/>).</summary>
public static class AccessibilityPresets
{
    /// <summary>Taps twice as forgiving, holds half as long, repeats slower.</summary>
    public static InputProfile RelaxedTiming()
    {
        var p = new InputProfile { Name = "relaxed timing" };
        p.SetSetting(InputTrigger.TapTimeScaleSetting, 2.0);
        p.SetSetting(InputTrigger.HoldTimeScaleSetting, 0.5);
        p.SetSetting(InputTrigger.RepeatTimeScaleSetting, 1.5);
        return p;
    }

    /// <summary>No vibration at all.</summary>
    public static InputProfile NoVibration()
    {
        var p = new InputProfile { Name = "no vibration" };
        p.SetSetting("vibration_strength", 0);
        return p;
    }

    /// <summary>These actions toggle on each press instead of being held.</summary>
    public static InputProfile HoldToToggle(params EnhancedInputAction[] actions)
    {
        var p = new InputProfile { Name = "hold to toggle" };
        foreach (var action in actions) p.SetFlag(InputPlayer.ToggleSettingName(action), true);
        return p;
    }
}
