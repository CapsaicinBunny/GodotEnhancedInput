using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's haptics and force feedback (api-proposal.md §2.3, module "Haptics"): effects, rumble, lights, adaptive
/// trigger resistance and force feedback, sent only to the devices the user's route gives it. Outputs stop when the user
/// closes or loses a device, through the world's ownership of the device. A device several users share has one output
/// owner, the first of them in creation order: only its outputs reach the device; another user's effects there wait
/// (they start when it becomes the owner), and its stops, trigger resistance and force feedback there do nothing. A
/// handle under the lifecycle contract of the
/// user's feature objects: on a closed user, reads answer empty and changes throw <see cref="ObjectDisposedException"/>.
/// </summary>
[GlobalClass]
public sealed partial class InputUserHaptics : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserHaptics() => _a = new FeatureAccess(this, null, nameof(InputUserHaptics));

    internal InputUserHaptics(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserHaptics));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    // Every command has two forms: without a device it reaches every device of the user's (its route's pads and backend
    // devices); with an InputDeviceInfo, as the device API gives it, only that device. A pad is addressed by its current
    // index (it can come back under another one), a backend device by its id; neither is part of this API. A device that
    // is disconnected, not the user's to use, or another host's is skipped: never sent to whatever now has its old index,
    // nor to every device. The device forms return whether the request was accepted for the device, not whether the
    // hardware applied it (a pad without a light, or one another user drives, takes the request and shows nothing).

    /// <summary>
    /// Plays an effect on every device of the user's, scaled by the user's vibration strength. Returns the playing
    /// instance: stop it (<see cref="HapticHandle.Stop"/>) or change its strength while it plays.
    /// </summary>
    [UserChange]
    public HapticHandle Play(HapticEffect effect, float strength = 1f, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return _a.Changing().PlayHaptic(effect, strength, SourceKey.AnyDevice, loop);
    }

    /// <summary>
    /// Plays an effect on one of the user's devices: a pad, or a backend device. Null when the device is disconnected,
    /// is not the user's to use, belongs to another host, or is neither a pad nor a backend device.
    /// </summary>
    [UserChange]
    public HapticHandle Play(HapticEffect effect, InputDeviceInfo device, float strength = 1f, bool loop = false)
    {
        var runtime = _a.Changing();   // a closed user rejects the change before its arguments are looked at
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(effect);
        if (PadOf(runtime, device) is { } pad) return runtime.PlayHaptic(effect, strength, pad, loop);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, effect, strength, loop) : null;
    }

    /// <summary>Plays an effect each time an action raises one of <paramref name="events"/>, until the subscription is released.</summary>
    [UserChange]
    public ActionSubscription Bind(EnhancedInputAction action, ActionEvents events, HapticEffect effect, float strength = 1f)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(effect);
        return _a.Changing().BindHaptic(action, events, effect, strength);
    }

    /// <summary>Stops one playing effect (the same as <see cref="HapticHandle.Stop"/>).</summary>
    [UserChange]
    public void Stop(HapticHandle handle) => _a.Changing().StopHaptic(handle);

    /// <summary>Stops every playing instance of an effect, whoever played it.</summary>
    [UserChange]
    public void StopEffect(HapticEffect effect) => _a.Changing().StopHaptic(effect);

    /// <summary>Stops every effect.</summary>
    [UserChange]
    public void StopAll() => _a.Changing().StopAllHaptics();

    /// <summary>The effects playing now (empty once closed).</summary>
    public IReadOnlyList<HapticHandle> Playing => _a.Reading?.PlayingHaptics ?? Array.Empty<HapticHandle>();

    /// <summary>Rumbles every device of the user's for <paramref name="seconds"/>.</summary>
    [UserChange]
    public HapticHandle Rumble(float weak, float strong, float seconds) => _a.Changing().Rumble(weak, strong, seconds, SourceKey.AnyDevice);

    /// <summary>
    /// Rumbles one of the user's devices (a pad, or a backend device) for <paramref name="seconds"/>. Null when the
    /// device is disconnected, is not the user's to use, belongs to another host, or is neither a pad nor a backend device.
    /// </summary>
    [UserChange]
    public HapticHandle Rumble(float weak, float strong, float seconds, InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) return runtime.Rumble(weak, strong, seconds, pad);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, HapticEffect.Constant(weak, strong, seconds)) : null;
    }

    /// <summary>Stops rumbling every device of the user's.</summary>
    [UserChange]
    public void StopRumble() => _a.Changing().StopRumble(SourceKey.AnyDevice);

    /// <summary>Stops rumbling one of the user's devices (a pad, or a backend device). False when the device is skipped.</summary>
    [UserChange]
    public bool StopRumble(InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) runtime.StopRumble(pad);
        else if (IsBackendOf(runtime, device)) runtime.StopRumbleOn(device.Id);
        else return false;
        return true;
    }

    /// <summary>Sets the light of every pad of the user's that has one.</summary>
    [UserChange]
    public void SetLight(Color color) => _a.Changing().SetJoypadLight(color, SourceKey.AnyDevice);

    /// <summary>Sets the light of one of the user's pads. False when it is not a connected pad of the user's.</summary>
    [UserChange]
    public bool SetLight(Color color, InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is not { } pad) return false;
        runtime.SetJoypadLight(color, pad);
        return true;
    }

    /// <summary>Sets the adaptive resistance of a trigger on every pad of the user's that has one.</summary>
    [UserChange]
    public void SetTriggerResistance(TriggerSide side, TriggerResistance resistance)
        => _a.Changing().SetTriggerResistance(side, resistance, SourceKey.AnyDevice);

    /// <summary>Sets the adaptive resistance of a trigger on one of the user's pads. False when it is not a connected pad of the user's.</summary>
    [UserChange]
    public bool SetTriggerResistance(TriggerSide side, TriggerResistance resistance, InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is not { } pad) return false;
        runtime.SetTriggerResistance(side, resistance, pad);
        return true;
    }

    /// <summary>Vibrates the handheld device the game runs on (a phone), if the user has the touchscreen.</summary>
    [UserChange]
    public void VibrateHandheld(int milliseconds = 200, float amplitude = -1f) => _a.Changing().VibrateHandheld(milliseconds, amplitude);

    /// <summary>Sets the force feedback of every wheel of the user's, scaled by the user's force feedback strength.</summary>
    [UserChange]
    public void SetForceFeedback(ForceFeedback force) => _a.Changing().SetForceFeedback(force, SourceKey.AnyDevice);

    /// <summary>
    /// Sets the force feedback of one of the user's wheels, which Godot sees as joypads. False when it is not a connected
    /// joypad of the user's.
    /// </summary>
    [UserChange]
    public bool SetForceFeedback(ForceFeedback force, InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is not { } pad) return false;
        runtime.SetForceFeedback(force, pad);
        return true;
    }

    // The device's current pad index, when it is a connected pad of the user's host that the user may use.
    private int? PadOf(InputPlayer runtime, InputDeviceInfo device)
        => device.IsJoypad && device.IsDeviceConnected && device.Index >= 0 && IsOfHost(device) && runtime.MayUseJoypad(device.Index, _a.State.Host)
            ? device.Index : null;

    // Whether the device is a connected backend device of the user's host that the user owns.
    private bool IsBackendOf(InputPlayer runtime, InputDeviceInfo device)
        => device.Backend != null && device.IsDeviceConnected && IsOfHost(device) && runtime.OwnedCustomDevices.Contains(device.Id);

    // A device object of another host can carry the same index or id as one of this host's: it is never this host's.
    private bool IsOfHost(InputDeviceInfo device) => _a.State.Host is not { } host || host.IsOwnDevice(device);

    /// <summary>Where effects are sent (Godot's joypad vibration by default; tests and tools can capture them). C# only.</summary>
    public IHapticsOutput Output
    {
        get => _a.Reading?.HapticsOutput;
        set => _a.Changing().HapticsOutput = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The user setting that scales vibration.</summary>
    public string VibrationStrengthSetting
    {
        get => _a.Reading?.VibrationStrengthSetting ?? string.Empty;
        set => _a.Changing().VibrationStrengthSetting = value;
    }

    /// <summary>The user setting that scales force feedback.</summary>
    public string ForceFeedbackStrengthSetting
    {
        get => _a.Reading?.ForceFeedbackStrengthSetting ?? string.Empty;
        set => _a.Changing().ForceFeedbackStrengthSetting = value;
    }

    /// <summary>How often a slowly changing effect is sent again, in seconds.</summary>
    public float RefreshSeconds
    {
        get => _a.Reading?.HapticRefreshSeconds ?? 0f;
        set => _a.Changing().HapticRefreshSeconds = value;
    }

    /// <summary>The backend devices the user's effects can reach (its route's).</summary>
    public IReadOnlyCollection<string> OwnedCustomDevices => _a.Reading is { } runtime ? new List<string>(runtime.OwnedCustomDevices) : new List<string>();

    // ------------------------------------------------------------------
    //  GDScript: a command reaches every device of the user's; its _on form, one InputDeviceInfo (null is an error)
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

    /// <summary>
    /// GDScript: plays an effect on every device of the user's. Returns the playing instance (a <see cref="HapticHandle"/>
    /// to stop or adjust), or null, with an error, on a closed user or without an effect.
    /// </summary>
    [UserChange]
    public HapticHandle play(HapticEffect effect, float strength, bool loop)
        => Effect(effect, "play") && _a.Open("play") ? Play(effect, strength, loop) : null;

    /// <summary>GDScript: plays an effect on one device of the user's; null when the device is skipped.</summary>
    [UserChange]
    public HapticHandle play_on(InputDeviceInfo device, HapticEffect effect, float strength, bool loop)
        => Effect(effect, "play_on") && DeviceArg(device, "play_on") ? Play(effect, device, strength, loop) : null;

    /// <summary>GDScript: plays an effect on an action's events (a name, an array of names, or flags) until the subscription is released.</summary>
    [UserChange]
    public ActionSubscription bind(Variant action, Variant events, HapticEffect effect, float strength)
    {
        if (!Effect(effect, "bind") || !_a.Open("bind") || _a.Action(action, "bind") is not { } a) return null;
        if (ScriptReads.Events(events) is not { } flags || flags == ActionEvents.None)
        {
            GD.PushError("[GodotEnhancedInput] haptics.bind: events must be a name, an array of names, or flags.");
            return null;
        }
        return Bind(a, flags, effect, strength);
    }

    private bool Effect(HapticEffect effect, string method)
    {
        _ = _a.Live;
        if (effect != null) return true;
        GD.PushError($"[GodotEnhancedInput] haptics.{method}: no effect.");
        return false;
    }

    /// <summary>GDScript: stops one playing effect (the same as the handle's <c>stop()</c>).</summary>
    [UserChange]
    public bool stop(HapticHandle handle) => Change("stop", () => Stop(handle));

    /// <summary>GDScript: stops every playing instance of an effect, whoever played it.</summary>
    [UserChange]
    public bool stop_effect(HapticEffect effect) => Effect(effect, "stop_effect") && Change("stop_effect", () => StopEffect(effect));

    /// <summary>GDScript: stops every effect.</summary>
    [UserChange]
    public bool stop_all() => Change("stop_all", StopAll);

    /// <summary>GDScript: the playing effects, as <see cref="HapticHandle"/>s.</summary>
    [UserRead]
    public Godot.Collections.Array<HapticHandle> get_playing() => new(Playing);

    /// <summary>GDScript: rumbles every device of the user's for <paramref name="seconds"/>; the playing instance, or null.</summary>
    [UserChange]
    public HapticHandle rumble(float weak, float strong, float seconds)
        => _a.Open("rumble") ? Rumble(weak, strong, seconds) : null;

    /// <summary>GDScript: rumbles one device of the user's; null when the device is skipped.</summary>
    [UserChange]
    public HapticHandle rumble_on(InputDeviceInfo device, float weak, float strong, float seconds)
        => DeviceArg(device, "rumble_on") ? Rumble(weak, strong, seconds, device) : null;

    /// <summary>GDScript: stops rumbling every device of the user's.</summary>
    [UserChange]
    public bool stop_rumble() => Change("stop_rumble", StopRumble);

    /// <summary>GDScript: stops rumbling one device of the user's; false when the device is skipped.</summary>
    [UserChange]
    public bool stop_rumble_on(InputDeviceInfo device) => DeviceArg(device, "stop_rumble_on") && StopRumble(device);

    /// <summary>GDScript: sets the light of every pad of the user's.</summary>
    [UserChange]
    public bool set_light(Color color) => Change("set_light", () => SetLight(color));

    /// <summary>GDScript: sets one pad's light; false when it is not a connected pad of the user's.</summary>
    [UserChange]
    public bool set_light_on(InputDeviceInfo device, Color color) => DeviceArg(device, "set_light_on") && SetLight(color, device);

    /// <summary>
    /// GDScript: sets a trigger's resistance on every pad of the user's (<paramref name="side"/>: 0 left, 1 right) from a
    /// Dictionary with mode (a <see cref="TriggerResistanceMode"/>), start, end, strength and frequency; null turns it off.
    /// </summary>
    [UserChange]
    public bool set_trigger_resistance(int side, Variant resistance)
        => _a.Open("set_trigger_resistance") && Resistance(side, resistance, "set_trigger_resistance", out var s, out var r)
           && Change("set_trigger_resistance", () => SetTriggerResistance(s, r));

    /// <summary>GDScript: sets a trigger's resistance on one pad (as <see cref="set_trigger_resistance"/>); false when it is not a connected pad of the user's.</summary>
    [UserChange]
    public bool set_trigger_resistance_on(InputDeviceInfo device, int side, Variant resistance)
        => DeviceArg(device, "set_trigger_resistance_on") && Resistance(side, resistance, "set_trigger_resistance_on", out var s, out var r)
           && SetTriggerResistance(s, r, device);

    private static bool Resistance(int side, Variant resistance, string method, out TriggerSide s, out TriggerResistance r)
    {
        s = (TriggerSide)side;
        r = TriggerResistance.Off;
        if (!Enum.IsDefined(typeof(TriggerSide), side))
        {
            GD.PushError($"[GodotEnhancedInput] haptics.{method}: no trigger side {side} (0 left, 1 right).");
            return false;
        }
        if (resistance.VariantType == Variant.Type.Dictionary)
        {
            var d = resistance.AsGodotDictionary();
            r = new TriggerResistance
            {
                Mode = d.TryGetValue("mode", out var m) && Enum.IsDefined(typeof(TriggerResistanceMode), m.AsInt32())
                    ? (TriggerResistanceMode)m.AsInt32() : TriggerResistanceMode.Feedback,
                Start = d.TryGetValue("start", out var st) ? (float)st.AsDouble() : 0f,
                End = d.TryGetValue("end", out var e) ? (float)e.AsDouble() : 1f,
                Strength = d.TryGetValue("strength", out var sg) ? (float)sg.AsDouble() : 0f,
                Frequency = d.TryGetValue("frequency", out var f) ? (float)f.AsDouble() : 0f,
            };
        }
        return true;
    }

    /// <summary>GDScript: vibrates the handheld device (amplitude −1: the default).</summary>
    [UserChange]
    public bool vibrate_handheld(int milliseconds, float amplitude) => Change("vibrate_handheld", () => VibrateHandheld(milliseconds, amplitude));

    /// <summary>GDScript: sets the force feedback of every wheel of the user's from a Dictionary with constant, spring, damper, friction, center and jolt (null: none).</summary>
    [UserChange]
    public bool set_force_feedback(Variant force) => Change("set_force_feedback", () => SetForceFeedback(Force(force)));

    /// <summary>GDScript: sets one wheel's force feedback (as <see cref="set_force_feedback"/>); false when it is not a connected joypad of the user's.</summary>
    [UserChange]
    public bool set_force_feedback_on(InputDeviceInfo device, Variant force)
        => DeviceArg(device, "set_force_feedback_on") && SetForceFeedback(Force(force), device);

    private static ForceFeedback Force(Variant force)
    {
        if (force.VariantType != Variant.Type.Dictionary) return ForceFeedback.None;
        var d = force.AsGodotDictionary();
        float Get(string key) => d.TryGetValue(key, out var v) ? (float)v.AsDouble() : 0f;
        return new ForceFeedback { Constant = Get("constant"), Spring = Get("spring"), Damper = Get("damper"), Friction = Get("friction"), Center = Get("center"), Jolt = Get("jolt") };
    }

    // A GDScript device argument: an InputDeviceInfo. Null is an error, never "every device": a failed device lookup must
    // not reach every pad (the commands without _on do that). A closed or disposed handle is reported first.
    private bool DeviceArg(InputDeviceInfo device, string method)
    {
        if (!_a.Open(method)) return false;
        if (device != null) return true;
        GD.PushError($"[GodotEnhancedInput] haptics.{method}: no device (null); the command without _on reaches every device of the user's.");
        return false;
    }

    /// <summary>GDScript: the vibration strength setting's name.</summary>
    [UserRead]
    public string get_vibration_strength_setting() => VibrationStrengthSetting;

    /// <summary>GDScript: sets the vibration strength setting's name.</summary>
    [UserChange]
    public bool set_vibration_strength_setting(string name) => Change("set_vibration_strength_setting", () => VibrationStrengthSetting = name);

    /// <summary>GDScript: the force feedback strength setting's name.</summary>
    [UserRead]
    public string get_force_feedback_strength_setting() => ForceFeedbackStrengthSetting;

    /// <summary>GDScript: sets the force feedback strength setting's name.</summary>
    [UserChange]
    public bool set_force_feedback_strength_setting(string name) => Change("set_force_feedback_strength_setting", () => ForceFeedbackStrengthSetting = name);

    /// <summary>GDScript: the refresh period of slow effects, in seconds.</summary>
    [UserRead]
    public float get_refresh_seconds() => RefreshSeconds;

    /// <summary>GDScript: sets the refresh period of slow effects.</summary>
    [UserChange]
    public bool set_refresh_seconds(float seconds) => Change("set_refresh_seconds", () => RefreshSeconds = seconds);

    /// <summary>GDScript: the backend devices the user's effects can reach.</summary>
    [UserRead]
    public string[] get_owned_custom_devices() => new List<string>(OwnedCustomDevices).ToArray();
}
