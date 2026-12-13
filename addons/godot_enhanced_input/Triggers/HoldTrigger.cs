using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Ongoing while the value has been actuated for less than <see cref="HoldSeconds"/>, then triggered —
/// on every tick after that, or only once with <see cref="OneShot"/> (then idle until released).
/// Releasing early returns to idle, which cancels the action.
/// <para>With <see cref="FireOnRelease"/> it is a charge: ongoing while held, triggered for one tick on release if
/// it was held at least <see cref="HoldSeconds"/> (and, with <see cref="MaxSeconds"/>, no longer than that: held too
/// long, the charge fizzles and the trigger goes idle until released).</para>
/// </summary>
[Tool]
[BuiltInStage("Timing", "After being held for a time, once or every tick; or on release, a charge.")]
public partial class HoldTrigger : InputTrigger
{
    /// <summary>How long the value must stay actuated.</summary>
    [Help("How long the input must be held.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float HoldSeconds { get; set; } = 0.5f;

    /// <summary>Trigger only on the first tick the hold time is reached (not with <see cref="FireOnRelease"/>).</summary>
    [Help("Fire once when the hold time is reached, not at every step after it.")]
    [Export] public bool OneShot { get; set; }

    /// <summary>Trigger on release, if the value was held long enough, instead of while held.</summary>
    [Help("Fire when let go, if it was held long enough (a charge), instead of while held.")]
    [Export] public bool FireOnRelease { get; set; }

    /// <summary>
    /// With <see cref="FireOnRelease"/>: the longest hold whose release still fires (0: no limit). Scaled like
    /// <see cref="HoldSeconds"/>.
    /// </summary>
    [Help("With Fire On Release: the longest hold that still fires (0: no limit). Held longer, the charge fizzles.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float MaxSeconds { get; set; }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => FireOnRelease ? UpdateRelease(context, actuated, wasActuated) : UpdateHold(context, actuated);

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        // Held so far, of the hold (with Fire On Release, of the charge that a release fires).
        progress = new TriggerProgress(context.Memory.Timer, Scaled(context, HoldSeconds, HoldTimeScaleSetting));
        return true;
    }

    private TriggerPhase UpdateHold(in TriggerContext context, bool actuated)
    {
        var memory = context.Memory;
        if (!actuated)
        {
            memory.Timer = 0;
            memory.Flag = false;
            return TriggerPhase.Idle;
        }

        memory.Timer += context.Delta;
        if (memory.Timer + TimeEpsilon < Scaled(context, HoldSeconds, HoldTimeScaleSetting)) return TriggerPhase.Ongoing;

        if (OneShot && memory.Flag) return TriggerPhase.Idle;
        memory.Flag = true;
        return TriggerPhase.Triggered;
    }

    private TriggerPhase UpdateRelease(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var memory = context.Memory;
        double max = MaxSeconds > 0f ? Scaled(context, MaxSeconds, HoldTimeScaleSetting) + TimeEpsilon : double.PositiveInfinity;
        if (actuated)
        {
            memory.Timer += context.Delta;
            return memory.Timer > max ? TriggerPhase.Idle : TriggerPhase.Ongoing;
        }

        bool fire = wasActuated && memory.Timer <= max && memory.Timer + TimeEpsilon >= Scaled(context, HoldSeconds, HoldTimeScaleSetting);
        memory.Timer = 0;
        return fire ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }
}
