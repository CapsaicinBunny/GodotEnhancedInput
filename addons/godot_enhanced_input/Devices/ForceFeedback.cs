using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A force-feedback state for wheels and force-feedback sticks: a constant force plus spring, damper
/// and friction conditions. Godot has no force-feedback API, so these reach hardware only through an
/// <see cref="InputBackend"/> or <see cref="IForceFeedbackOutput"/> that talks to a native library;
/// without one they are ignored.
/// </summary>
public struct ForceFeedback
{
    /// <summary>A steady push, −1 (left / back) … 1 (right / forward).</summary>
    public float Constant;

    /// <summary>Pull toward <see cref="Center"/>, 0…1.</summary>
    public float Spring;

    /// <summary>Resistance proportional to speed, 0…1.</summary>
    public float Damper;

    /// <summary>Constant resistance to movement, 0…1.</summary>
    public float Friction;

    /// <summary>Where the spring pulls to, −1…1.</summary>
    public float Center;

    /// <summary>A short jolt added on top (kerbs, collisions), −1…1, for one update.</summary>
    public float Jolt;

    /// <summary>No force: releases the wheel.</summary>
    public static ForceFeedback None => default;

    /// <summary>A typical self-centring wheel.</summary>
    public static ForceFeedback Centering(float spring = 0.5f, float damper = 0.2f) => new() { Spring = spring, Damper = damper };

    /// <summary>Scaled by a strength (the user's vibration/force setting).</summary>
    public ForceFeedback Scaled(float k) => new()
    {
        Constant = Constant * k, Spring = Spring * k, Damper = Damper * k, Friction = Friction * k, Center = Center, Jolt = Jolt * k,
    };
}

/// <summary>Optional extra for an <see cref="IHapticsOutput"/> that can drive force feedback on joypad devices.</summary>
public interface IForceFeedbackOutput
{
    /// <summary>Applies forces to a joypad-device wheel.</summary>
    void SetForceFeedback(int device, ForceFeedback force);
}

internal partial class InputPlayer
{
    /// <summary>Profile setting scaling force feedback (1 when unset; 0 turns it off). Default "force_feedback_strength".</summary>
    public string ForceFeedbackStrengthSetting { get; set; } = "force_feedback_strength";

    /// <summary>
    /// Sets the force feedback of this user's wheels: backend devices it owns (through
    /// <see cref="InputBackend.SetForceFeedback"/>) and joypads (when <see cref="HapticsOutput"/> also
    /// implements <see cref="IForceFeedbackOutput"/>). Call it whenever the forces change (e.g. every
    /// physics step while driving); pass <see cref="ForceFeedback.None"/> to release the wheel.
    /// </summary>
    /// <returns>How many devices the command went to.</returns>
    public int SetForceFeedback(ForceFeedback force, int device = SourceKey.AnyDevice)
    {
        if (_releasingHaptics) return 0;
        int sent = 0;
        RetryHapticStops();
        var scaled = force.Scaled(ForceScale);
        _appliedForceScale = ForceScale;
        if (HapticsOutput is IForceFeedbackOutput ff)
        {
            foreach (var d in OutputPads())
            {
                if ((device >= 0 && d != device) || HasPendingHapticStop(d)) continue;
                if (!DrivesJoypad(d)) continue;   // a shared pad's outputs are its output owner's
                _padForces[d] = force;   // the driver can apply force before reporting failure
                try { ff.SetForceFeedback(d, scaled); }
                catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Output, ff, nameof(IForceFeedbackOutput.SetForceFeedback), e, this); continue; }   // still recorded: released at the end
                sent++;
                if (!ReferenceEquals(ff, HapticsOutput)) break;
            }
        }
        if (device >= 0 || GetParent() is not EnhancedInput system) return sent;
        foreach (var id in OwnedCustomDevices)
        {
            if (!DrivesCustom(id)) continue;
            var info = system.GetDevice(id);
            if (info?.Backend == null || !info.IsDeviceConnected || HasPendingHapticStop(id)) continue;
            _deviceForces[id] = force;
            try { info.Backend.SetForceFeedback(info, scaled); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Output, info.Backend, nameof(InputBackend.SetForceFeedback), e, this); continue; }
            sent++;
        }
        return sent;
    }

    /// <summary>The user's force-feedback strength setting, 0…2.</summary>
    [IgnoreMember]
    private float ForceScale => Mathf.Clamp((float)GetSetting(ForceFeedbackStrengthSetting, 1.0), 0f, 2f);
}
