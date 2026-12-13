using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's haptics and force feedback: effects, rumble, lights, adaptive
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
    /// <exception cref="ArgumentNullException">No effect.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An effect whose Duration, Attack, Release or Gap is NaN or infinite (<see cref="HapticEffect.Loop"/> plays until stopped).</exception>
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
    public HapticHandle Play(InputDeviceInfo device, HapticEffect effect, float strength = 1f, bool loop = false)
    {
        var runtime = OnDevice(device, out var pad);
        ArgumentNullException.ThrowIfNull(effect);
        effect.ThrowIfDurationsNotFinite(nameof(effect));   // refused whatever the device
        if (pad is { } index) return runtime.PlayHaptic(effect, strength, index, loop);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, effect, strength, loop) : null;
    }

    /// <summary>Plays an effect each time an action raises one of <paramref name="events"/>, until the subscription is released.</summary>
    /// <exception cref="ArgumentNullException">No action or no effect.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="events"/> is none, or has bits that are no <see cref="ActionEvents"/>
    /// (the effect would never play); or an effect whose durations are not finite.</exception>
    [UserChange]
    public ActionSubscription Bind(EnhancedInputAction action, ActionEvents events, HapticEffect effect, float strength = 1f)
    {
        var runtime = _a.Changing();   // a closed user or a disposed feature first, as every change
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(effect);
        if (events == ActionEvents.None || (events & ~ActionEvents.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(events), events, "Expected one or more ActionEvents: the effect would never play.");
        return runtime.BindHaptic(action, events, effect, strength);
    }

    /// <summary>Stops one playing effect (the same as <see cref="HapticHandle.Stop"/>). Null, a handle that ended or another user's stops nothing.</summary>
    [UserChange]
    public void Stop(HapticHandle handle) => _a.Changing().StopHaptic(handle);

    /// <summary>Stops every playing instance of an effect, whoever played it (null stops nothing).</summary>
    [UserChange]
    public void StopEffect(HapticEffect effect) => _a.Changing().StopHaptic(effect);

    /// <summary>Stops every effect.</summary>
    [UserChange]
    public void StopAll() => _a.Changing().StopAllHaptics();

    /// <summary>
    /// The effects playing now (empty once closed): a copy, so stopping handles while walking it is safe.
    /// </summary>
    public IReadOnlyList<HapticHandle> Playing
        => _a.Reading is { } runtime && runtime.PlayingHaptics.Count > 0 ? new List<HapticHandle>(runtime.PlayingHaptics) : Array.Empty<HapticHandle>();

    /// <summary>Rumbles every device of the user's for <paramref name="seconds"/> (0: until stopped).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is NaN or infinite.</exception>
    [UserChange]
    public HapticHandle Rumble(float weak, float strong, float seconds) => _a.Changing().Rumble(weak, strong, seconds, SourceKey.AnyDevice);

    /// <summary>
    /// Rumbles one of the user's devices (a pad, or a backend device) for <paramref name="seconds"/>. Null when the
    /// device is disconnected, is not the user's to use, belongs to another host, or is neither a pad nor a backend device.
    /// </summary>
    [UserChange]
    public HapticHandle Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
    {
        var runtime = OnDevice(device, out var pad);
        float length = HapticEffect.RumbleSeconds(seconds, nameof(seconds));   // refused whatever the device
        if (pad is { } index) return runtime.Rumble(weak, strong, seconds, index);
        return IsBackendOf(runtime, device) ? runtime.PlayHapticOn(device.Id, HapticEffect.Constant(HapticHandle.ClampStrength(weak), HapticHandle.ClampStrength(strong), length)) : null;   // clamped as on a pad
    }

    /// <summary>Stops rumbling every device of the user's.</summary>
    [UserChange]
    public void StopRumble() => _a.Changing().StopRumble(SourceKey.AnyDevice);

    /// <summary>Stops rumbling one of the user's devices (a pad, or a backend device). False when the device is skipped.</summary>
    [UserChange]
    public bool StopRumble(InputDeviceInfo device)
    {
        var runtime = OnDevice(device, out var pad);
        if (pad is { } index) runtime.StopRumble(index);
        else if (IsBackendOf(runtime, device)) runtime.StopRumbleOn(device.Id);
        else return false;
        return true;
    }

    // The output commands below share one contract (docs/sources-and-devices.md, "What a command's result means"): the device, when
    // there is one, comes first; the result says whether the command went to at least one output that reports the
    // capability (a pad with a light, adaptive triggers, a wheel), never that the hardware confirmed it.

    /// <summary>
    /// Sets the light of every pad of the user's that has one. True when it went to at least one pad; false when none of
    /// the user's pads reports a light (or there is no output).
    /// </summary>
    [UserChange]
    public bool SetLight(Color color) => _a.Changing().SetJoypadLight(color, SourceKey.AnyDevice) > 0;

    /// <summary>
    /// Sets the light of one of the user's pads. False when it is not a connected pad of the user's, or reports no light.
    /// </summary>
    [UserChange]
    public bool SetLight(InputDeviceInfo device, Color color) => OnPad(device, (runtime, pad) => runtime.SetJoypadLight(color, pad) > 0);

    /// <summary>
    /// Sets the adaptive resistance of a trigger on every pad of the user's that has adaptive triggers. True when it went
    /// to at least one; false when none has them or the output cannot drive them (<see cref="IAdaptiveTriggerOutput"/>).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">An undefined side or mode, or a position, strength or frequency that is NaN or infinite.</exception>
    [UserChange]
    public bool SetTriggerResistance(TriggerSide side, TriggerResistance resistance)
    {
        var runtime = _a.Changing();
        CheckResistance(side, resistance);
        return runtime.SetTriggerResistance(side, resistance, SourceKey.AnyDevice) > 0;
    }

    /// <summary>
    /// Sets the adaptive resistance of a trigger on one of the user's pads. False when it is not a connected pad of the
    /// user's, has no adaptive triggers, or the output cannot drive them.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">As <see cref="SetTriggerResistance(TriggerSide, TriggerResistance)"/>, whatever the device.</exception>
    [UserChange]
    public bool SetTriggerResistance(InputDeviceInfo device, TriggerSide side, TriggerResistance resistance)
    {
        var runtime = OnDevice(device, out var pad);
        CheckResistance(side, resistance);   // refused whatever the device
        return pad is { } index && runtime.SetTriggerResistance(side, resistance, index) > 0;
    }

    // What no output can be sent: an undefined enum value (a cast int), or a number that is not finite.
    private static void CheckResistance(TriggerSide side, TriggerResistance resistance)
    {
        if (!Enum.IsDefined(side)) throw new ArgumentOutOfRangeException(nameof(side), side, "Expected TriggerSide.Left or Right.");
        if (!Enum.IsDefined(resistance.Mode)) throw new ArgumentOutOfRangeException(nameof(resistance), resistance.Mode, "Expected a TriggerResistanceMode.");
        if (!float.IsFinite(resistance.Start) || !float.IsFinite(resistance.End) || !float.IsFinite(resistance.Strength) || !float.IsFinite(resistance.Frequency))
            throw new ArgumentOutOfRangeException(nameof(resistance), "A trigger resistance's start, end, strength and frequency must be finite.");
    }

    private static void CheckForce(ForceFeedback force)
    {
        if (!float.IsFinite(force.Constant) || !float.IsFinite(force.Spring) || !float.IsFinite(force.Damper) || !float.IsFinite(force.Friction)
            || !float.IsFinite(force.Center) || !float.IsFinite(force.Jolt))
            throw new ArgumentOutOfRangeException(nameof(force), "A force feedback's constant, spring, damper, friction, center and jolt must be finite.");
    }

    /// <summary>
    /// Vibrates the handheld device the game runs on (a phone), if the user has the touchscreen. False when the user has
    /// no touchscreen, the vibration strength setting is 0, or there is no output.
    /// </summary>
    [UserChange]
    public bool VibrateHandheld(int milliseconds = 200, float amplitude = -1f) => _a.Changing().VibrateHandheld(milliseconds, amplitude);

    /// <summary>
    /// Sets the force feedback of every wheel of the user's, scaled by the user's force feedback strength. True when it
    /// went to at least one wheel (a joypad through an <see cref="IForceFeedbackOutput"/>, or a backend device).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A field that is NaN or infinite.</exception>
    [UserChange]
    public bool SetForceFeedback(ForceFeedback force)
    {
        var runtime = _a.Changing();
        CheckForce(force);
        return runtime.SetForceFeedback(force, SourceKey.AnyDevice) > 0;
    }

    /// <summary>
    /// Sets the force feedback of one of the user's wheels, which Godot sees as joypads. False when it is not a connected
    /// joypad of the user's, or the output cannot drive force feedback.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A field that is NaN or infinite, whatever the device.</exception>
    [UserChange]
    public bool SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
    {
        var runtime = OnDevice(device, out var pad);
        CheckForce(force);   // refused whatever the device
        return pad is { } index && runtime.SetForceFeedback(force, index) > 0;
    }

    // The runtime a command for one device goes through, with the device's pad index when it is a pad the user may use
    // (null otherwise). A closed user rejects the change before its arguments are looked at.
    private InputPlayer OnDevice(InputDeviceInfo device, out int? pad)
    {
        var runtime = _a.Changing();
        ArgumentNullException.ThrowIfNull(device);
        pad = PadOf(runtime, device);
        return runtime;
    }

    // A command only a pad takes: sent when the device is one the user may use, else false.
    private bool OnPad(InputDeviceInfo device, Func<InputPlayer, int, bool> send)
    {
        var runtime = OnDevice(device, out var pad);
        return pad is { } index && send(runtime, index);
    }

    // The device's current pad index, when it is a connected pad of the user's host that the user may use.
    private int? PadOf(InputPlayer runtime, InputDeviceInfo device)
        => device.IsJoypad && device.IsDeviceConnected && device.Index >= 0 && IsOfHost(device) && runtime.MayUseJoypad(device.Index, _a.State.Host)
            ? device.Index : null;

    // Whether the device is a connected backend device of the user's host that the user owns.
    [IgnoreMember]
    private bool IsBackendOf(InputPlayer runtime, InputDeviceInfo device)
        => device.Backend != null && device.IsDeviceConnected && IsOfHost(device) && runtime.OwnedCustomDevices.Contains(device.Id);

    // A device object of another host can carry the same index or id as one of this host's: it is never this host's.
    [IgnoreMember]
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
    internal IReadOnlyCollection<string> OwnedCustomDevices => _a.Reading is { } runtime ? new List<string>(runtime.OwnedCustomDevices) : new List<string>();

    /// <summary>
    /// GDScript: plays an effect on every device of the user's. Returns the playing instance (a <see cref="HapticHandle"/>
    /// to stop or adjust), or null, with an error, on a closed user or without an effect.
    /// </summary>
    [UserChange]
    public HapticHandle play(HapticEffect effect, float strength, bool loop)
        => Effect(effect, "play") ? _a.Answer("play", () => Play(effect, strength, loop), null) : null;

    /// <summary>GDScript: plays an effect on one device of the user's; null when the device is skipped.</summary>
    [UserChange]
    public HapticHandle play_on(InputDeviceInfo device, HapticEffect effect, float strength, bool loop)
        => Effect(effect, "play_on") ? OnDevice("play_on", device, () => Play(device, effect, strength, loop), null) : null;

    /// <summary>GDScript: plays an effect on an action's events (a name, an array of names, or flags) until the subscription is released.</summary>
    [UserChange]
    public ActionSubscription bind(Variant action, Variant events, HapticEffect effect, float strength)
    {
        if (!Effect(effect, "bind") || !_a.Open("bind") || _a.Action(action, "bind") is not { } a) return null;
        if (ScriptReads.Events(events) is not { } flags)
        {
            _a.Error("bind", "events must be a name (started, ongoing, triggered, completed, canceled), an array of names, or flags.");
            return null;
        }
        return _a.Answer("bind", () => Bind(a, flags, effect, strength), null);
    }

    [IgnoreMember]
    private bool Effect(HapticEffect effect, string method) => _a.Present(method, effect, "effect");

    /// <summary>GDScript: stops one playing effect (the same as the handle's <c>stop()</c>; null, or a handle that ended, stops nothing, as in C#).</summary>
    [UserChange]
    public bool stop(HapticHandle handle) => _a.Change("stop", () => Stop(handle));

    /// <summary>GDScript: stops every playing instance of an effect, whoever played it (null stops nothing, as in C#).</summary>
    [UserChange]
    public bool stop_effect(HapticEffect effect) => _a.Change("stop_effect", () => StopEffect(effect));

    /// <summary>GDScript: stops every effect.</summary>
    [UserChange]
    public bool stop_all() => _a.Change("stop_all", StopAll);

    /// <summary>GDScript: rumbles every device of the user's for <paramref name="seconds"/>; the playing instance, or null.</summary>
    [UserChange]
    public HapticHandle rumble(float weak, float strong, float seconds)
        => _a.Answer("rumble", () => Rumble(weak, strong, seconds), null);

    /// <summary>GDScript: rumbles one device of the user's; null when the device is skipped.</summary>
    [UserChange]
    public HapticHandle rumble_on(InputDeviceInfo device, float weak, float strong, float seconds)
        => OnDevice("rumble_on", device, () => Rumble(device, weak, strong, seconds), null);

    /// <summary>GDScript: stops rumbling every device of the user's.</summary>
    [UserChange]
    public bool stop_rumble() => _a.Change("stop_rumble", StopRumble);

    /// <summary>GDScript: stops rumbling one device of the user's; false when the device is skipped.</summary>
    [UserChange]
    public bool stop_rumble_on(InputDeviceInfo device) => OnDevice("stop_rumble_on", device, () => StopRumble(device), false);

    /// <summary>GDScript: sets the light of every pad of the user's; false when none has a light (as <see cref="SetLight(Color)"/>).</summary>
    [UserChange]
    public bool set_light(Color color) => _a.Answer("set_light", () => SetLight(color), false);

    /// <summary>GDScript: sets one pad's light; false when it is not a connected pad of the user's or has no light.</summary>
    [UserChange]
    public bool set_light_on(InputDeviceInfo device, Color color) => OnDevice("set_light_on", device, () => SetLight(device, color), false);

    /// <summary>
    /// GDScript: sets a trigger's resistance on every pad of the user's (<paramref name="side"/>: 0 left, 1 right) from a
    /// Dictionary with mode (a <see cref="TriggerResistanceMode"/> as an int, Feedback when missing), start, end, strength
    /// and frequency (numbers); null turns it off. False, with an error, for another key or a value of the wrong type.
    /// </summary>
    [UserChange]
    public bool set_trigger_resistance(int side, Variant resistance)
        => _a.Open("set_trigger_resistance") && Resistance(side, resistance, "set_trigger_resistance", out var s, out var r)
           && _a.Answer("set_trigger_resistance", () => SetTriggerResistance(s, r), false);

    /// <summary>GDScript: sets a trigger's resistance on one pad (as <see cref="set_trigger_resistance"/>); false when it is not a connected pad of the user's.</summary>
    [UserChange]
    public bool set_trigger_resistance_on(InputDeviceInfo device, int side, Variant resistance)
        => DeviceArg(device, "set_trigger_resistance_on") && Resistance(side, resistance, "set_trigger_resistance_on", out var s, out var r)
           && _a.Answer("set_trigger_resistance_on", () => SetTriggerResistance(device, s, r), false);

    private bool Resistance(int side, Variant resistance, string method, out TriggerSide trigger, out TriggerResistance r)
    {
        r = TriggerResistance.Off;
        if (!_a.Defined(method, side, out trigger)) return false;
        if (!_a.Options(method, resistance, ResistanceKeys, out var d)) return false;
        if (d == null) return true;
        int mode = d.Integer("mode", (int)TriggerResistanceMode.Feedback);
        r = new TriggerResistance
        {
            Start = (float)d.Number("start", 0.0), End = (float)d.Number("end", 1.0),
            Strength = (float)d.Number("strength", 0.0), Frequency = (float)d.Number("frequency", 0.0),
        };
        return _a.Done(method, d) && _a.Defined(method, mode, out r.Mode);
    }

    private static readonly string[] ResistanceKeys = { "mode", "start", "end", "strength", "frequency" };

    /// <summary>GDScript: vibrates the handheld device (amplitude −1: the default).</summary>
    [UserChange]
    public bool vibrate_handheld(int milliseconds, float amplitude) => _a.Answer("vibrate_handheld", () => VibrateHandheld(milliseconds, amplitude), false);

    /// <summary>GDScript: sets the force feedback of every wheel of the user's from a Dictionary with constant, spring, damper, friction, center and jolt (numbers; null: none). False, with an error, for another key or a value of the wrong type.</summary>
    [UserChange]
    public bool set_force_feedback(Variant force)
        => _a.Open("set_force_feedback") && Force(force, "set_force_feedback", out var f) && _a.Answer("set_force_feedback", () => SetForceFeedback(f), false);

    /// <summary>GDScript: sets one wheel's force feedback (as <see cref="set_force_feedback"/>); false when it is not a connected joypad of the user's.</summary>
    [UserChange]
    public bool set_force_feedback_on(InputDeviceInfo device, Variant force)
        => DeviceArg(device, "set_force_feedback_on") && Force(force, "set_force_feedback_on", out var f)
           && _a.Answer("set_force_feedback_on", () => SetForceFeedback(device, f), false);

    private bool Force(Variant force, string method, out ForceFeedback f)
    {
        f = ForceFeedback.None;
        if (!_a.Options(method, force, ForceKeys, out var d)) return false;
        if (d == null) return true;
        float Get(string key) => (float)d.Number(key, 0.0);
        f = new ForceFeedback { Constant = Get("constant"), Spring = Get("spring"), Damper = Get("damper"), Friction = Get("friction"), Center = Get("center"), Jolt = Get("jolt") };
        return _a.Done(method, d);
    }

    private static readonly string[] ForceKeys = { "constant", "spring", "damper", "friction", "center", "jolt" };

    // A GDScript device argument: an InputDeviceInfo. Null is an error, never "every device": a failed device lookup must
    // not reach every pad (the commands without _on do that). A closed or disposed handle is reported first.
    // The result says whether the request was accepted for the device: a connected device of the user's host that the
    // user may use. It does not confirm the hardware output (a pad without a light, or one another user drives).
    [IgnoreMember]
    private bool DeviceArg(InputDeviceInfo device, string method)
    {
        if (!_a.Open(method)) return false;
        if (device != null) return true;
        _a.Error(method, "no device (null); the command without _on reaches every device of the user's.");
        return false;
    }

    // An _on command with nothing else to check: the device argument, then the change.
    private T OnDevice<T>(string method, InputDeviceInfo device, Func<T> work, T refused)
        => DeviceArg(device, method) ? _a.Answer(method, work, refused) : refused;

    /// <summary>GDScript: sets the vibration strength setting's name.</summary>
    [UserChange]
    public bool set_vibration_strength_setting(string name) => _a.Change("set_vibration_strength_setting", () => VibrationStrengthSetting = name);

    /// <summary>GDScript: sets the force feedback strength setting's name.</summary>
    [UserChange]
    public bool set_force_feedback_strength_setting(string name) => _a.Change("set_force_feedback_strength_setting", () => ForceFeedbackStrengthSetting = name);

    /// <summary>GDScript: sets the refresh period of slow effects.</summary>
    [UserChange]
    public bool set_refresh_seconds(float seconds) => _a.Change("set_refresh_seconds", () => RefreshSeconds = seconds);
}
