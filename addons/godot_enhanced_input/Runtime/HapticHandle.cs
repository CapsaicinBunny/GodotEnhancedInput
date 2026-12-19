using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One playing <see cref="HapticEffect"/>, returned by <see cref="InputUserHaptics.Play(HapticEffect, float, bool)"/> and
/// <see cref="InputUserHaptics.Rumble(float, float, float)"/>: stop it or change its strength while it plays, from C#
/// or GDScript. Two systems that play the same effect get two handles and manage them apart.
/// <para>
/// Its lifetime: <see cref="Stop"/> stops this playback (once; again, or once it ended, it does nothing). Disposing it in
/// C# stops the playback too, so <c>using</c> works, then disposes the wrapper: every member of a disposed handle throws
/// <see cref="ObjectDisposedException"/>, as other handles do. Dropping the handle does not stop the effect: a one-shot
/// can ignore it, and a loop goes on until something stops it. An <see cref="InputScope"/> that keeps it stops it when
/// the scope ends; closing the user stops it; a disconnect stops what plays on the device that left (an effect aimed at
/// it ends, one for every device leaves it out), and it does not resume there when the device comes back.
/// </para>
/// </summary>
[GlobalClass]
public sealed partial class HapticHandle : RefCounted
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    [IgnoreMember]
    private readonly InputPlayer _runtime;
    private HashSet<int> _excludedPads;
    private HashSet<string> _excludedIds;
    private HashSet<InputDeviceInfo> _excludedDevices;

    [IgnoreMember]
    internal void Exclude(int pad) => (_excludedPads ??= new HashSet<int>()).Add(pad);
    [IgnoreMember]
    internal void Exclude(string id) => (_excludedIds ??= new HashSet<string>()).Add(id);

    // A pad by its identity, whatever index it comes back under (a disconnect: it never resumes there).
    [IgnoreMember]
    internal void Exclude(InputDeviceInfo pad) => (_excludedDevices ??= new HashSet<InputDeviceInfo>()).Add(pad);

    [IgnoreMember]
    internal bool Excludes(int pad, EnhancedInput system)
        => (_excludedPads != null && _excludedPads.Contains(pad))
           || (_excludedDevices != null && system?.GetJoypadDevice(pad) is { } info && _excludedDevices.Contains(info));

    [IgnoreMember]
    internal bool Excludes(string id) => _excludedIds != null && _excludedIds.Contains(id);

    /// <summary>For Godot only: a handle made this way plays nothing.</summary>
    public HapticHandle() => Playing = false;

    internal HapticHandle(InputPlayer runtime, HapticEffect effect, int pad, string deviceId, float strength, bool loop)
    {
        _runtime = runtime;
        Played = effect;
        Pad = pad;
        DeviceId = deviceId;
        Scale = strength;
        Loops = loop;
        if (runtime?.GetParent() is EnhancedInput host)
            _device = pad >= 0 ? host.GetJoypadDevice(pad) : deviceId != null ? host.GetDevice(deviceId) : null;
    }

    /// <summary>The handle, checked: a disposed one is no way to the playback (every member throws).</summary>
    [IgnoreMember]
    private HapticHandle Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(HapticHandle), "This haptic handle was disposed (which stopped its effect).");

    // What the runtime reads while mixing, unchecked (a disposed handle has left its list already).
    [IgnoreMember]
    internal readonly HapticEffect Played;
    [IgnoreMember]
    internal readonly bool Loops;
    [IgnoreMember]
    internal float Scale;
    [IgnoreMember]
    internal double Elapsed;
    [IgnoreMember]
    internal bool Playing = true;

    [IgnoreMember]
    private readonly InputDeviceInfo _device;

    /// <summary>The effect playing.</summary>
    [IgnoreMember]
    public HapticEffect Effect => Live.Played;

    /// <summary>The device it plays on, as the device API gives it; null when it plays on every device of the user's.</summary>
    [IgnoreMember]
    public InputDeviceInfo Device => Live._device;

    /// <summary>The joypad index it plays on, or −1 (internal: the public identity is <see cref="Device"/>).</summary>
    [IgnoreMember]
    internal int Pad { get; }

    /// <summary>The backend device id it plays on (internal: the public identity is <see cref="Device"/>).</summary>
    [IgnoreMember]
    internal string DeviceId { get; }

    /// <summary>Multiplier for the effect's strengths (0…1, clamped; NaN is 0); can be changed while playing (engine revs).</summary>
    [IgnoreMember]
    public float Strength
    {
        get => Live.Scale;
        set => Live.Scale = ClampStrength(value);
    }

    // 0…1; NaN (which Clamp passes through, and which would reach the motors) is silence.
    [IgnoreMember]
    internal static float ClampStrength(float strength) => float.IsNaN(strength) ? 0f : Mathf.Clamp(strength, 0f, 1f);

    /// <summary>Whether it repeats until stopped.</summary>
    [IgnoreMember]
    [ScriptBind("is_looping")]
    public bool IsLooping => Live.Loops;

    /// <summary>Seconds since it started.</summary>
    [IgnoreMember]
    public double Time => Live.Elapsed;

    /// <summary>
    /// Whether it is still playing: false once it finished or was stopped, once its scope ended or its user closed, and
    /// once the device it was aimed at left the user (a disconnect or a transfer).
    /// </summary>
    [IgnoreMember]
    public bool IsPlaying => Live.Playing;

    [IgnoreMember]
    internal float Intensity;

    /// <summary>Stops this effect (only this instance). Does nothing once it stopped.</summary>
    [IgnoreMember]
    public void Stop() => Live.End();

    // Stops the playback (once). Never throws: a scope ends its kept handles with it, disposed or not.
    [IgnoreMember]
    internal void End()
    {
        if (Playing && IsInstanceValid(_runtime)) _runtime.StopHaptic(this);
        Playing = false;
    }

    /// <summary>Stops the playback, then disposes the wrapper (Godot's) whatever happens, so <c>using</c> stops it.</summary>
    [IgnoreMember]
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing) End();
        }
        finally { base.Dispose(disposing); }
    }


    public override string ToString()
        => $"{Played?.ResourceName ?? "(effect)"}{(!IsInstanceValid(this) ? " (disposed handle)" : Playing ? "" : " (stopped)")}";
}
