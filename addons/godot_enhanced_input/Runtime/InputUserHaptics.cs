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

    // Device overloads: a device as the routing API gives it, rather than a joypad index or a backend id. A pad is
    // addressed by its current index (it can come back under another one), a backend device by its id. A device that is
    // disconnected, or not the user's to use, is skipped: never sent to whatever now has its old index, nor to every pad.

    /// <summary>
    /// Plays an effect on one of the user's devices: a pad, or a backend device. Null when the device is disconnected,
    /// is not the user's to use, or is neither a pad nor a backend device.
    /// </summary>
    [UserChange]
    public HapticHandle Play(InputDeviceInfo device, HapticEffect effect, float strength = 1f, bool loop = false)
    {
        var runtime = _a.Changing();   // a closed user rejects the change before its arguments are looked at
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(effect);
        if (PadOf(runtime, device) is { } pad) return runtime.PlayHaptic(effect, strength, pad, loop);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, effect, strength, loop) : null;
    }

    /// <summary>
    /// Rumbles one of the user's devices (a pad, or a backend device) for <paramref name="seconds"/>. Null when the
    /// device is disconnected, is not the user's to use, or is neither a pad nor a backend device.
    /// </summary>
    [UserChange]
    public HapticHandle Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) return runtime.Rumble(weak, strong, seconds, pad);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, HapticEffect.Constant(weak, strong, seconds)) : null;
    }

    /// <summary>Stops rumbling one of the user's devices (a pad, or a backend device).</summary>
    [UserChange]
    public void StopRumble(InputDeviceInfo device)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) runtime.StopRumble(pad);
        else if (IsBackendOf(runtime, device)) runtime.StopRumbleOn(device.Id);
    }

    /// <summary>Sets the light of one of the user's pads (nothing when it is not a connected pad of the user's).</summary>
    [UserChange]
    public void SetLight(InputDeviceInfo device, Color color)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) runtime.SetJoypadLight(color, pad);
    }

    /// <summary>Sets the adaptive resistance of a trigger on one of the user's pads (nothing when it is not a connected pad of the user's).</summary>
    [UserChange]
    public void SetTriggerResistance(InputDeviceInfo device, TriggerSide side, TriggerResistance resistance)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) runtime.SetTriggerResistance(side, resistance, pad);
    }

    /// <summary>
    /// Sets the force feedback of one of the user's wheels, which Godot sees as joypads (nothing when it is not a
    /// connected joypad of the user's).
    /// </summary>
    [UserChange]
    public void SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        if (PadOf(runtime, device) is { } pad) runtime.SetForceFeedback(force, pad);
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

    // Whether a device overload reaches the device (for the GDScript forms' results).
    private bool Reaches(InputDeviceInfo device, bool backendToo)
        => _a.Reading is { } runtime && (PadOf(runtime, device) != null || (backendToo && IsBackendOf(runtime, device)));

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
    public bool play(HapticEffect effect, float strength, Variant device, bool loop)
        => Effect(effect, "play") && DeviceArg(device, "play", out var index, out var info)
           && (info != null ? _a.Open("play") && Play(info, effect, strength, loop) != null
                            : Change("play", () => Play(effect, strength, index, loop)));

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
    public bool rumble(float weak, float strong, float seconds, Variant device)
        => DeviceArg(device, "rumble", out var index, out var info)
           && (info != null ? _a.Open("rumble") && Rumble(info, weak, strong, seconds) != null
                            : Change("rumble", () => Rumble(weak, strong, seconds, index)));

    /// <summary>GDScript: stops rumbling.</summary>
    [UserChange]
    public bool stop_rumble(Variant device)
        => DeviceArg(device, "stop_rumble", out var index, out var info)
           && Change("stop_rumble", () => { if (info != null) StopRumble(info); else StopRumble(index); })
           && (info == null || Reaches(info, backendToo: true));

    /// <summary>GDScript: stops rumbling one backend device.</summary>
    [UserChange]
    public bool stop_rumble_on(string device_id) => Change("stop_rumble_on", () => StopRumbleOn(device_id));

    /// <summary>GDScript: sets the pads' light.</summary>
    [UserChange]
    public bool set_light(Color color, Variant device)
        => DeviceArg(device, "set_light", out var index, out var info)
           && Change("set_light", () => { if (info != null) SetLight(info, color); else SetLight(color, index); })
           && (info == null || Reaches(info, backendToo: false));

    /// <summary>
    /// GDScript: sets a trigger's resistance (<paramref name="side"/>: 0 left, 1 right) from a Dictionary with mode (a
    /// <see cref="TriggerResistanceMode"/>), start, end, strength and frequency; null turns it off.
    /// </summary>
    [UserChange]
    public bool set_trigger_resistance(int side, Variant resistance, Variant device)
    {
        _ = _a.Live;
        if (!DeviceArg(device, "set_trigger_resistance", out var index, out var info)) return false;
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
        return Change("set_trigger_resistance", () =>
        {
            if (info != null) SetTriggerResistance(info, (TriggerSide)side, r);
            else SetTriggerResistance((TriggerSide)side, r, index);
        }) && (info == null || Reaches(info, backendToo: false));
    }

    /// <summary>GDScript: vibrates the handheld device (amplitude −1: the default).</summary>
    [UserChange]
    public bool vibrate_handheld(int milliseconds, float amplitude) => Change("vibrate_handheld", () => VibrateHandheld(milliseconds, amplitude));

    /// <summary>GDScript: sets force feedback from a Dictionary with constant, spring, damper, friction, center and jolt (null: none).</summary>
    [UserChange]
    public bool set_force_feedback(Variant force, Variant device)
    {
        if (!DeviceArg(device, "set_force_feedback", out var index, out var info)) return false;
        var f = ForceFeedback.None;
        if (force.VariantType == Variant.Type.Dictionary)
        {
            var d = force.AsGodotDictionary();
            float Get(string key) => d.TryGetValue(key, out var v) ? (float)v.AsDouble() : 0f;
            f = new ForceFeedback { Constant = Get("constant"), Spring = Get("spring"), Damper = Get("damper"), Friction = Get("friction"), Center = Get("center"), Jolt = Get("jolt") };
        }
        return Change("set_force_feedback", () => { if (info != null) SetForceFeedback(info, f); else SetForceFeedback(f, index); })
            && (info == null || Reaches(info, backendToo: false));
    }

    // A GDScript device argument: a joypad index (−1: every pad of the user's) or an InputDeviceInfo; null is an error.
    // With a device the result says whether the request was accepted for it: a connected device of the user's host that
    // the user may use. It does not confirm the hardware output (a pad without a light, or one another user drives).
    private bool DeviceArg(Variant device, string method, out int index, out InputDeviceInfo info)
    {
        index = SourceKey.AnyDevice;
        info = null;
        if (!_a.Open(method)) return false;   // a closed or disposed handle is reported first, whatever the device
        switch (device.VariantType)
        {
            case Variant.Type.Int:
                index = device.AsInt32();
                return true;
            case Variant.Type.Nil:
                // A failed device lookup must not turn into "every pad": that takes an explicit -1.
                GD.PushError($"[GodotEnhancedInput] haptics.{method}: no device (null); pass -1 for every pad of the user's.");
                return false;
            case Variant.Type.Object when device.AsGodotObject() is InputDeviceInfo d:
                info = d;
                return true;
            default:
                GD.PushError($"[GodotEnhancedInput] haptics.{method}: expected a joypad index or an InputDeviceInfo; got {device.VariantType}.");
                return false;
        }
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
