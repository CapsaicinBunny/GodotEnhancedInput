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

    /// <summary>Plays an effect on the user's pads (or one of them), scaled by the user's vibration strength.</summary>
    [UserChange]
    public HapticHandle Play(HapticEffect effect, float strength = 1f, int device = SourceKey.AnyDevice, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return _a.Changing().PlayHaptic(effect, strength, device, loop);
    }

    /// <summary>Plays an effect on one backend device of the user's, by its id (null when the user has no such device).</summary>
    [UserChange]
    public HapticHandle PlayOn(string deviceId, HapticEffect effect, float strength = 1f, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return _a.Changing().PlayHapticOn(deviceId, effect, strength, loop);
    }

    /// <summary>Plays an effect each time an action raises one of <paramref name="events"/>, until the subscription is released.</summary>
    [UserChange]
    public ActionSubscription Bind(EnhancedInputAction action, ActionEvents events, HapticEffect effect, float strength = 1f)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(effect);
        return _a.Changing().BindHaptic(action, events, effect, strength);
    }

    /// <summary>Stops one playing effect.</summary>
    [UserChange]
    public void Stop(HapticHandle handle) => _a.Changing().StopHaptic(handle);

    /// <summary>Stops every playing instance of an effect.</summary>
    [UserChange]
    public void Stop(HapticEffect effect) => _a.Changing().StopHaptic(effect);

    /// <summary>Stops every effect.</summary>
    [UserChange]
    public void StopAll() => _a.Changing().StopAllHaptics();

    /// <summary>The effects playing now (empty once closed).</summary>
    public IReadOnlyList<HapticHandle> Playing => _a.Reading?.PlayingHaptics ?? Array.Empty<HapticHandle>();

    /// <summary>Rumbles the user's pads (or one) for <paramref name="seconds"/>.</summary>
    [UserChange]
    public HapticHandle Rumble(float weak, float strong, float seconds, int device = SourceKey.AnyDevice) => _a.Changing().Rumble(weak, strong, seconds, device);

    /// <summary>Stops rumbling the user's pads (or one).</summary>
    [UserChange]
    public void StopRumble(int device = SourceKey.AnyDevice) => _a.Changing().StopRumble(device);

    /// <summary>Stops rumbling one backend device of the user's.</summary>
    [UserChange]
    public void StopRumbleOn(string deviceId) => _a.Changing().StopRumbleOn(deviceId);

    /// <summary>Sets the light of the user's pads that have one (or one pad).</summary>
    [UserChange]
    public void SetLight(Color color, int device = SourceKey.AnyDevice) => _a.Changing().SetJoypadLight(color, device);

    /// <summary>Sets the adaptive resistance of a trigger on the user's pads that have one (or one pad).</summary>
    [UserChange]
    public void SetTriggerResistance(TriggerSide side, TriggerResistance resistance, int device = SourceKey.AnyDevice)
        => _a.Changing().SetTriggerResistance(side, resistance, device);

    /// <summary>Vibrates the handheld device the game runs on (a phone), if the user has the touchscreen.</summary>
    [UserChange]
    public void VibrateHandheld(int milliseconds = 200, float amplitude = -1f) => _a.Changing().VibrateHandheld(milliseconds, amplitude);

    /// <summary>Sets the force feedback of the user's wheels (or one), scaled by the user's force feedback strength.</summary>
    [UserChange]
    public void SetForceFeedback(ForceFeedback force, int device = SourceKey.AnyDevice) => _a.Changing().SetForceFeedback(force, device);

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
    //  GDScript: −1 for every device of the user's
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
    /// GDScript: plays an effect. False, with an error, on a closed user or without an effect. A playing instance is a
    /// C# <see cref="HapticHandle"/>: GDScript stops an effect's instances together (<see cref="stop"/>) or everything.
    /// </summary>
    [UserChange]
    public bool play(HapticEffect effect, float strength, int device, bool loop)
        => Effect(effect, "play") && Change("play", () => Play(effect, strength, device, loop));

    /// <summary>GDScript: plays an effect on one backend device; false when the user has no such device.</summary>
    [UserChange]
    public bool play_on(string device_id, HapticEffect effect, float strength, bool loop)
        => Effect(effect, "play_on") && _a.Open("play_on") && PlayOn(device_id, effect, strength, loop) != null;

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

    /// <summary>GDScript: stops every playing instance of an effect.</summary>
    [UserChange]
    public bool stop(HapticEffect effect) => Effect(effect, "stop") && Change("stop", () => Stop(effect));

    /// <summary>GDScript: stops every effect.</summary>
    [UserChange]
    public bool stop_all() => Change("stop_all", StopAll);

    /// <summary>GDScript: the playing effects, as Dictionaries (effect, device, device_id, strength, loop, time).</summary>
    [UserRead]
    public Godot.Collections.Array<Godot.Collections.Dictionary> get_playing()
    {
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        foreach (var h in Playing)
            all.Add(new Godot.Collections.Dictionary
            {
                ["effect"] = h.Effect, ["device"] = h.Device, ["device_id"] = h.DeviceId ?? string.Empty, ["strength"] = h.Strength,
                ["loop"] = h.Loop, ["time"] = h.Time,
            });
        return all;
    }

    /// <summary>GDScript: rumbles for <paramref name="seconds"/>.</summary>
    [UserChange]
    public bool rumble(float weak, float strong, float seconds, int device) => Change("rumble", () => Rumble(weak, strong, seconds, device));

    /// <summary>GDScript: stops rumbling.</summary>
    [UserChange]
    public bool stop_rumble(int device) => Change("stop_rumble", () => StopRumble(device));

    /// <summary>GDScript: stops rumbling one backend device.</summary>
    [UserChange]
    public bool stop_rumble_on(string device_id) => Change("stop_rumble_on", () => StopRumbleOn(device_id));

    /// <summary>GDScript: sets the pads' light.</summary>
    [UserChange]
    public bool set_light(Color color, int device) => Change("set_light", () => SetLight(color, device));

    /// <summary>
    /// GDScript: sets a trigger's resistance (<paramref name="side"/>: 0 left, 1 right) from a Dictionary with mode (a
    /// <see cref="TriggerResistanceMode"/>), start, end, strength and frequency; null turns it off.
    /// </summary>
    [UserChange]
    public bool set_trigger_resistance(int side, Variant resistance, int device)
    {
        _ = _a.Live;
        if (!Enum.IsDefined(typeof(TriggerSide), side))
        {
            GD.PushError($"[GodotEnhancedInput] haptics.set_trigger_resistance: no trigger side {side} (0 left, 1 right).");
            return false;
        }
        var r = TriggerResistance.Off;
        if (resistance.VariantType == Variant.Type.Dictionary)
        {
            var d = resistance.AsGodotDictionary();
            r = new TriggerResistance
            {
                Mode = d.TryGetValue("mode", out var m) && Enum.IsDefined(typeof(TriggerResistanceMode), m.AsInt32())
                    ? (TriggerResistanceMode)m.AsInt32() : TriggerResistanceMode.Feedback,
                Start = d.TryGetValue("start", out var s) ? (float)s.AsDouble() : 0f,
                End = d.TryGetValue("end", out var e) ? (float)e.AsDouble() : 1f,
                Strength = d.TryGetValue("strength", out var st) ? (float)st.AsDouble() : 0f,
                Frequency = d.TryGetValue("frequency", out var f) ? (float)f.AsDouble() : 0f,
            };
        }
        return Change("set_trigger_resistance", () => SetTriggerResistance((TriggerSide)side, r, device));
    }

    /// <summary>GDScript: vibrates the handheld device (amplitude −1: the default).</summary>
    [UserChange]
    public bool vibrate_handheld(int milliseconds, float amplitude) => Change("vibrate_handheld", () => VibrateHandheld(milliseconds, amplitude));

    /// <summary>GDScript: sets force feedback from a Dictionary with constant, spring, damper, friction, center and jolt (null: none).</summary>
    [UserChange]
    public bool set_force_feedback(Variant force, int device)
    {
        var f = ForceFeedback.None;
        if (force.VariantType == Variant.Type.Dictionary)
        {
            var d = force.AsGodotDictionary();
            float Get(string key) => d.TryGetValue(key, out var v) ? (float)v.AsDouble() : 0f;
            f = new ForceFeedback { Constant = Get("constant"), Spring = Get("spring"), Damper = Get("damper"), Friction = Get("friction"), Center = Get("center"), Jolt = Get("jolt") };
        }
        return Change("set_force_feedback", () => SetForceFeedback(f, device));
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
