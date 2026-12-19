using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's motion sensors: polling, and the orientation fused from its pads'
/// gyroscopes and accelerometers. A handle under the lifecycle contract of the user's feature objects: on a closed
/// user, reads answer neutral and changes throw <see cref="ObjectDisposedException"/>; a disposed handle throws on
/// every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserSensors : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserSensors() => _a = new FeatureAccess(this, null, nameof(InputUserSensors));

    internal InputUserSensors(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserSensors));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>Whether the motion sensors of the user's pads are polled each tick.</summary>
    [IgnoreMember]
    public bool Poll
    {
        get => _a.Reading?.PollMotionSensors ?? false;
        set => _a.Changing().PollMotionSensors = value;
    }

    /// <summary>How fast the fused orientation is pulled back to gravity, per second.</summary>
    [IgnoreMember]
    public float OrientationGravityRate
    {
        get => _a.Reading?.OrientationGravityRate ?? 0f;
        set => _a.Changing().OrientationGravityRate = value;
    }

    /// <summary>Sets a pad's fused orientation back to the identity (any device: all).</summary>
    [IgnoreMember]
    [UserChange]
    public void ResetOrientation(int device = SourceKey.AnyDevice) => _a.Changing().ResetOrientation(device);

    /// <summary>A pad's fused orientation (the identity when there is none).</summary>
    [IgnoreMember]
    [UserRead]
    public Quaternion GetOrientation(int device) => _a.Reading?.GetOrientation(device) ?? Quaternion.Identity;

    /// <summary>Whether the user may read a joypad (its route gives it).</summary>
    [IgnoreMember]
    [UserRead]
    internal bool MayUseJoypad(int device) => _a.Reading is { } runtime && runtime.MayUseJoypad(device, _a.State.Host);
}
