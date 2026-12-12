using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Output testing for devices: runs each motor on its own, ramps, pulses, the haptic presets, trigger motors,
/// adaptive-trigger resistance, the light and the handheld vibration — straight to an
/// <see cref="IHapticsOutput"/> (in the editor, or to check a custom output), or through a user's haptics
/// (<see cref="Play(InputUser, HapticEffect)"/>) so its vibration-strength setting and device routing
/// apply. Every command sent is written to <see cref="Log"/>.
/// </summary>
public sealed class OutputTester
{
    private HapticEffect _effect;
    private int _effectDevice;
    private double _effectTime, _sinceRefresh;
    private double _lightTime;
    private int _lightDevice = -1;

    /// <summary>Tests through Godot's <c>Input</c>.</summary>
    public OutputTester() : this(new GodotHapticsOutput()) { }

    /// <summary>Tests through an output.</summary>
    public OutputTester(IHapticsOutput output) => Output = output ?? new GodotHapticsOutput();

    /// <summary>Where commands go.</summary>
    public IHapticsOutput Output { get; }

    /// <summary>The commands sent, oldest first (the last <see cref="LogLimit"/>).</summary>
    public List<string> Log { get; } = new();

    /// <summary>How many log lines are kept.</summary>
    public int LogLimit { get; set; } = 100;

    /// <summary>How often a playing effect's motor levels are sent again (seconds).</summary>
    public float RefreshSeconds { get; set; } = 0.05f;

    /// <summary>Whether an effect started with <see cref="PlayDirect"/> is running.</summary>
    public bool IsPlaying => _effect != null;

    /// <summary>Whether the light is cycling through colours.</summary>
    public bool IsCyclingLight => _lightDevice >= 0;

    /// <summary>The test patterns, by name: each motor alone, both, a ramp, pulses, and the presets.</summary>
    public static IReadOnlyList<(string Name, HapticEffect Effect)> Patterns { get; } = new List<(string, HapticEffect)>
    {
        ("Weak motor (high frequency)", HapticEffect.Constant(1f, 0f, 0.6f)),
        ("Strong motor (low frequency)", HapticEffect.Constant(0f, 1f, 0.6f)),
        ("Both motors", HapticEffect.Constant(1f, 1f, 0.6f)),
        ("Ramp up", new HapticEffect { Weak = 1f, Strong = 1f, Duration = 1.5f, Attack = 1.5f, Handheld = false }),
        ("Pulses", new HapticEffect { Weak = 0.6f, Strong = 0.8f, Duration = 0.1f, Repeats = 4, Gap = 0.15f, Handheld = false }),
        ("Tap", HapticEffect.Tap()),
        ("Click", HapticEffect.Click()),
        ("Bump", HapticEffect.Bump()),
        ("Thud", HapticEffect.Thud()),
        ("Heartbeat", HapticEffect.Heartbeat()),
        ("Explosion", HapticEffect.Explosion()),
    };

    /// <summary>A pattern by name, or null.</summary>
    public static HapticEffect Pattern(string name)
    {
        foreach (var (n, effect) in Patterns)
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return effect;
        return null;
    }

    private void Write(string line)
    {
        Log.Add(line);
        while (Log.Count > LogLimit) Log.RemoveAt(0);
    }

    /// <summary>Runs a pad's motors at fixed levels for a time.</summary>
    public void Rumble(int device, float weak, float strong, float seconds)
    {
        Output.StartJoypad(device, Mathf.Clamp(weak, 0f, 1f), Mathf.Clamp(strong, 0f, 1f), Mathf.Max(0f, seconds));
        Write($"rumble pad {device}: weak {Fmt.Num(weak, Fmt.Fixed2)} strong {Fmt.Num(strong, Fmt.Fixed2)} for {Fmt.Num(seconds, Fmt.Fixed2)} s");
    }

    /// <summary>Runs a pad's trigger motors (impulse triggers; Godot's own output has none and ignores this).</summary>
    public void TriggerRumble(int device, float left, float right, float seconds)
    {
        Output.StartTriggers(device, Mathf.Clamp(left, 0f, 1f), Mathf.Clamp(right, 0f, 1f), Mathf.Max(0f, seconds));
        Write($"trigger motors pad {device}: left {Fmt.Num(left, Fmt.Fixed2)} right {Fmt.Num(right, Fmt.Fixed2)} for {Fmt.Num(seconds, Fmt.Fixed2)} s");
    }

    /// <summary>Sets an adaptive trigger's resistance; false when the output cannot (it is not an <see cref="IAdaptiveTriggerOutput"/>).</summary>
    public bool SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
    {
        if (Output is not IAdaptiveTriggerOutput adaptive)
        {
            Write($"trigger resistance pad {device} {side}: not supported by this output");
            return false;
        }
        adaptive.SetTriggerResistance(device, side, resistance);
        Write($"trigger resistance pad {device} {side}: {resistance.Mode} from {Fmt.Num(resistance.Start, Fmt.Fixed2)} strength {Fmt.Num(resistance.Strength, Fmt.Fixed2)}");
        return true;
    }

    /// <summary>Colours a pad's light.</summary>
    public void SetLight(int device, Color color)
    {
        Output.SetJoypadLight(device, color);
        Write($"light pad {device}: #{color.ToHtml(false)}");
    }

    /// <summary>Cycles a pad's light through the colour wheel (advance with <see cref="Update"/>); a negative device stops.</summary>
    public void CycleLight(int device)
    {
        _lightDevice = device;
        _lightTime = 0;
        if (device >= 0) SetLight(device, LightColorAt(0));
    }

    /// <summary>The colour of the light cycle at a time (one turn every four seconds).</summary>
    public static Color LightColorAt(double seconds) => Color.FromHsv((float)(seconds / 4.0 % 1.0), 1f, 1f);

    /// <summary>Vibrates the handheld device (phones, handheld consoles).</summary>
    public void Handheld(int milliseconds = 300, float amplitude = -1f)
    {
        Output.VibrateHandheld(milliseconds, amplitude);
        Write($"handheld vibration: {milliseconds} ms{(amplitude >= 0f ? $" at {Fmt.Num(amplitude, Fmt.Fixed2)}" : "")}");
    }

    /// <summary>Stops a pad's motors, an effect playing on it, and its light cycle.</summary>
    public void Stop(int device)
    {
        if (_effect != null && _effectDevice == device) _effect = null;
        if (_lightDevice == device) _lightDevice = -1;
        Output.StopJoypad(device);
        Write($"stop pad {device}");
    }

    /// <summary>Plays an effect straight to the output (no player): call <see cref="Update"/> every frame.</summary>
    public void PlayDirect(HapticEffect effect, int device)
    {
        _effect = effect;
        _effectDevice = device;
        _effectTime = 0;
        _sinceRefresh = double.MaxValue;
        if (effect != null) Write($"play {(string.IsNullOrEmpty(effect.ResourceName) ? "effect" : effect.ResourceName)} on pad {device} ({Fmt.Num((float)effect.TotalSeconds, Fmt.Fixed2)} s)");
    }

    /// <summary>
    /// Plays an effect through a user's haptics (its vibration strength, device routing and the output owner of a
    /// shared device apply). Null for no user or effect, or a closed user.
    /// </summary>
    public HapticHandle Play(InputUser user, HapticEffect effect)
    {
        if (user == null || !GodotObject.IsInstanceValid(user) || !user.IsOpen || effect == null) return null;
        Write($"play through {user.Name} on its devices");
        return user.Haptics.Play(effect);
    }

    /// <summary>Plays an effect through a user's haptics on one of its devices (null as well when the user cannot use it).</summary>
    public HapticHandle Play(InputUser user, HapticEffect effect, InputDeviceInfo device)
    {
        if (user == null || !GodotObject.IsInstanceValid(user) || !user.IsOpen || effect == null || device == null) return null;
        Write($"play through {user.Name} on {device.Name}");
        return user.Haptics.Play(effect, device);
    }

    /// <summary>Advances a direct effect and the light cycle.</summary>
    public void Update(double delta)
    {
        if (_lightDevice >= 0)
        {
            _lightTime += delta;
            Output.SetJoypadLight(_lightDevice, LightColorAt(_lightTime));
        }
        if (_effect == null) return;
        _effectTime += delta;
        _sinceRefresh += delta;
        float level = _effect.Sample(_effectTime, out bool done);
        if (done)
        {
            Output.StopJoypad(_effectDevice);
            Write($"effect done on pad {_effectDevice}");
            _effect = null;
            return;
        }
        if (_sinceRefresh + 1e-6 < RefreshSeconds) return;   // tolerant: float settings, double time
        _sinceRefresh = 0;
        // Each send lasts a little longer than the refresh so the motors do not stutter between sends.
        Output.StartJoypad(_effectDevice, _effect.Weak * level, _effect.Strong * level, RefreshSeconds * 2f);
        if (_effect.TriggerLeft > 0f || _effect.TriggerRight > 0f)
            Output.StartTriggers(_effectDevice, _effect.TriggerLeft * level, _effect.TriggerRight * level, RefreshSeconds * 2f);
    }
}
