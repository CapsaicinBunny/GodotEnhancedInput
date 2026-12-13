using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Look (or point) and hold still to select: ongoing while a position stays within <see cref="Radius"/>
/// of where it settled, triggered once it has stayed there for <see cref="DwellSeconds"/> (once, until it
/// moves away). Made for eye-gaze control and head pointers; also works with any pointer or stick.
/// The value is a position (e.g. "gaze" from <see cref="EyeTrackerBackend"/>). When the gaze is lost
/// (blinking, looking away) the tracker clears it and the dwell starts over. A structured value (a touch contact, a
/// pose, a ray…) says itself whether it is there: a finger down or a tracked pose dwells anywhere, the origin included,
/// and lifting it or losing tracking starts over. A plain number has no such flag, so there an all-zero position
/// counts as no position, and so does one that is not a finite number. Dwell time scales with the user's "hold_time_scale" setting.
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "Holding still on a spot selects it (eye gaze, head pointers).")]
public partial class DwellTrigger : InputTrigger
{
    /// <summary>How far the position may wander while dwelling (in the value's units: 0…1 screen, pixels…).</summary>
    [Export(PropertyHint.Range, "0,500,0.001,or_greater")] public float Radius { get; set; } = 0.04f;

    /// <summary>How long to dwell before triggering.</summary>
    [Export(PropertyHint.Range, "0.05,5,0.01,suffix:s")] public float DwellSeconds { get; set; } = 0.8f;

    /// <summary>Trigger again after another full dwell while still looking at the same spot.</summary>
    [Export] public bool Repeat { get; set; }

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        var m = context.Memory;   // Count 0: not settled anywhere
        progress = new TriggerProgress(m.Count == 0 ? 0.0 : m.Timer, Scaled(context, DwellSeconds, HoldTimeScaleSetting));
        return true;
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;
        var position = context.Value;
        // Structured values carry their presence (contact, tracking) in their flags; a plain number only its coordinates.
        bool present = context.IsStructured ? actuated : position != Vector3.Zero;
        // A broken reading (NaN, an infinity) is no position: everything would be within the radius of it.
        if (!float.IsFinite(position.LengthSquared())) present = false;
        if (!present)
        {
            m.Timer = 0;
            m.Flag = false;
            m.Count = 0;
            return TriggerPhase.Idle;
        }
        if (m.Count == 0 || position.DistanceTo(m.PreviousValue) > Radius)
        {
            // Settled somewhere new: start dwelling here.
            m.PreviousValue = position;
            m.Count = 1;
            m.Timer = 0;
            m.Flag = false;
            return TriggerPhase.Ongoing;
        }
        m.Timer += context.Delta;
        if (m.Timer + TimeEpsilon < Scaled(context, DwellSeconds, HoldTimeScaleSetting)) return TriggerPhase.Ongoing;
        if (m.Flag && !Repeat) return TriggerPhase.Idle;
        m.Flag = true;
        if (Repeat) m.Timer = 0;
        return TriggerPhase.Triggered;
    }
}
