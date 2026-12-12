using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One playing <see cref="HapticEffect"/>, returned by <see cref="InputUserHaptics.Play(HapticEffect, float, bool)"/> and
/// <see cref="InputUserHaptics.Rumble(float, float, float)"/>: stop it or change its strength while it plays, from C#
/// or GDScript. Two systems that play the same effect get two handles and manage them apart. Dropping the handle does
/// not stop the effect (a one-shot can ignore it); an <see cref="InputScope"/> that keeps it stops it when the scope ends.
/// </summary>
[GlobalClass]
public sealed partial class HapticHandle : RefCounted
{
    private readonly InputPlayer _runtime;
    private HashSet<int> _excludedPads;
    private HashSet<string> _excludedIds;

    internal void Exclude(int pad) => (_excludedPads ??= new HashSet<int>()).Add(pad);
    internal void Exclude(string id) => (_excludedIds ??= new HashSet<string>()).Add(id);
    internal bool Excludes(int pad) => _excludedPads != null && _excludedPads.Contains(pad);
    internal bool Excludes(string id) => _excludedIds != null && _excludedIds.Contains(id);

    /// <summary>For Godot only: a handle made this way plays nothing.</summary>
    public HapticHandle() => IsPlaying = false;

    internal HapticHandle(InputPlayer runtime, HapticEffect effect, int pad, string deviceId, float strength, bool loop)
    {
        _runtime = runtime;
        Effect = effect;
        Pad = pad;
        DeviceId = deviceId;
        _strength = strength;
        Loop = loop;
        if (runtime?.GetParent() is EnhancedInput host)
            Device = pad >= 0 ? host.GetJoypadDevice(pad) : deviceId != null ? host.GetDevice(deviceId) : null;
    }

    /// <summary>The effect playing.</summary>
    public HapticEffect Effect { get; }

    /// <summary>The device it plays on, as the device API gives it; null when it plays on every device of the user's.</summary>
    public InputDeviceInfo Device { get; }

    /// <summary>The joypad index it plays on, or −1 (internal: the public identity is <see cref="Device"/>).</summary>
    internal int Pad { get; }

    /// <summary>The backend device id it plays on (internal: the public identity is <see cref="Device"/>).</summary>
    internal string DeviceId { get; }

    private float _strength;

    /// <summary>Multiplier for the effect's strengths (0…1, clamped; NaN is 0); can be changed while playing (engine revs).</summary>
    public float Strength
    {
        get => _strength;
        set => _strength = ClampStrength(value);
    }

    // 0…1; NaN (which Clamp passes through, and which would reach the motors) is silence.
    internal static float ClampStrength(float strength) => float.IsNaN(strength) ? 0f : Mathf.Clamp(strength, 0f, 1f);

    /// <summary>Whether it repeats until stopped.</summary>
    public bool Loop { get; }

    /// <summary>Seconds since it started.</summary>
    public double Time { get; internal set; }

    /// <summary>Whether it is still playing: false once it finished, was stopped, or its device left the user.</summary>
    public bool IsPlaying { get; internal set; } = true;

    internal float Intensity;

    /// <summary>Stops this effect (only this instance). Does nothing once it stopped.</summary>
    public void Stop()
    {
        if (IsPlaying && IsInstanceValid(_runtime)) _runtime.StopHaptic(this);
        IsPlaying = false;
    }

    /// <summary>GDScript: stops this effect (<see cref="Stop"/>).</summary>
    public void stop() => Stop();

    /// <summary>GDScript: whether it is still playing.</summary>
    public bool is_playing() => IsPlaying;

    /// <summary>GDScript: the strength multiplier.</summary>
    public float get_strength() => Strength;

    /// <summary>GDScript: changes the strength multiplier while it plays (0…1).</summary>
    public void set_strength(float strength) => Strength = strength;

    /// <summary>GDScript: the effect.</summary>
    public HapticEffect get_effect() => Effect;

    /// <summary>GDScript: the device it plays on (null: every device of the user's).</summary>
    public InputDeviceInfo get_device() => Device;

    /// <summary>GDScript: whether it repeats until stopped.</summary>
    public bool is_looping() => Loop;

    /// <summary>GDScript: seconds since it started.</summary>
    public double get_time() => Time;

    public override string ToString() => $"{Effect?.ResourceName ?? "(effect)"}{(IsPlaying ? "" : " (stopped)")}";
}
