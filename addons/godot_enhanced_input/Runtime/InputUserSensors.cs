using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's motion sensors (api-proposal.md §2.3, module "Sensors"): polling, and the orientation fused from its pads'
/// gyroscopes and accelerometers. A handle under the lifecycle contract of the user's feature objects: on a closed
/// user, reads answer neutral and changes throw <see cref="ObjectDisposedException"/>; a disposed handle throws on
/// every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserSensors : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserSensors() => _a = new FeatureAccess(this, null, nameof(InputUserSensors));

    internal InputUserSensors(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserSensors));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>Whether the motion sensors of the user's pads are polled each tick.</summary>
    public bool Poll
    {
        get => _a.Reading?.PollMotionSensors ?? false;
        set => _a.Changing().PollMotionSensors = value;
    }

    /// <summary>How fast the fused orientation is pulled back to gravity, per second.</summary>
    public float OrientationGravityRate
    {
        get => _a.Reading?.OrientationGravityRate ?? 0f;
        set => _a.Changing().OrientationGravityRate = value;
    }

    /// <summary>Sets a pad's fused orientation back to the identity (any device: all).</summary>
    [UserChange]
    public void ResetOrientation(int device = SourceKey.AnyDevice) => _a.Changing().ResetOrientation(device);

    /// <summary>A pad's fused orientation (the identity when there is none).</summary>
    [UserRead]
    public Quaternion GetOrientation(int device) => _a.Reading?.GetOrientation(device) ?? Quaternion.Identity;

    /// <summary>Whether the user may read a joypad (its route gives it).</summary>
    [UserRead]
    public bool MayUseJoypad(int device) => _a.Reading is { } runtime && runtime.MayUseJoypad(device, _a.State.Host);

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: whether the sensors are polled.</summary>
    [UserRead]
    public bool get_poll() => Poll;

    /// <summary>GDScript: polls the sensors or not. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_poll(bool poll)
    {
        if (!_a.Open("set_poll")) return false;
        Poll = poll;
        return true;
    }

    /// <summary>GDScript: the orientation's pull to gravity, per second.</summary>
    [UserRead]
    public float get_orientation_gravity_rate() => OrientationGravityRate;

    /// <summary>GDScript: sets the orientation's pull to gravity. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool set_orientation_gravity_rate(float rate)
    {
        if (!_a.Open("set_orientation_gravity_rate")) return false;
        OrientationGravityRate = rate;
        return true;
    }

    /// <summary>GDScript: a pad's fused orientation.</summary>
    [UserRead]
    public Quaternion get_orientation(int device) => GetOrientation(device);

    /// <summary>GDScript: resets a pad's orientation (−1: all). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool reset_orientation(int device)
    {
        if (!_a.Open("reset_orientation")) return false;
        ResetOrientation(device);
        return true;
    }

    /// <summary>GDScript: whether the user may read a joypad.</summary>
    [UserRead]
    public bool may_use_joypad(int device) => MayUseJoypad(device);
}
