using Godot;

namespace GodotEnhancedInput;

/// <summary>Which crossings <see cref="ThresholdTrigger"/> reports.</summary>
public enum CrossingDirection
{
    /// <summary>Going above the threshold.</summary>
    Rising,
    /// <summary>Going below it.</summary>
    Falling,
    /// <summary>Either way.</summary>
    Both,
    /// <summary>
    /// Not a crossing: triggered for as long as the value is above, turning on at the band's top edge and off only
    /// below its bottom edge (or at zero), so an analog trigger hovering near the threshold does not flicker.
    /// </summary>
    WhileAbove,
}

/// <summary>
/// Triggered for one tick when the value's magnitude crosses <see cref="Threshold"/> — e.g. "the
/// throttle passed 80 %" or "the trigger was let go below 20 %" — or, with
/// <see cref="CrossingDirection.WhileAbove"/>, for as long as it stays above. A <see cref="Band"/> around the
/// threshold keeps a noisy value from crossing back and forth: it turns on at <c>Threshold + Band / 2</c> and off
/// at <c>Threshold - Band / 2</c>.
/// </summary>
[Tool]
[BuiltInStage("Press and release", "When the value crosses a threshold (rising, falling, both), or while it is above: no flicker.")]
public partial class ThresholdTrigger : InputTrigger
{
    /// <summary>The magnitude to cross.</summary>
    [Help("The level to cross.")]
    [Export(PropertyHint.Range, "0,1,0.01,or_greater")] public float Threshold { get; set; } = 0.5f;

    /// <summary>Width of the dead band around the threshold.</summary>
    [Help("A band around the threshold: on at Threshold + Band/2, off at Threshold - Band/2, so a noisy value does not flicker.")]
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float Band { get; set; } = 0.05f;

    /// <summary>Which way the crossing counts.</summary>
    [Help("Rising, Falling or Both: fire once at the crossing. While Above: fire for as long as the value is above.")]
    [Export] public CrossingDirection Direction { get; set; } = CrossingDirection.Rising;

    /// <summary>
    /// Whether a value that is below turns on: at or above the band's top edge (the edge itself counts as above). A
    /// value at rest (zero) never does.
    /// </summary>
    [IgnoreMember]
    private bool TurnsOn(float magnitude) => magnitude > 0f && magnitude >= Threshold + Band * 0.5f;

    /// <summary>
    /// Whether a value that is above turns off: strictly below the band's bottom edge, or back at rest (zero). The edge
    /// itself stays above, so a value resting exactly on a threshold without a band crosses once, not every sample.
    /// </summary>
    [IgnoreMember]
    private bool TurnsOff(float magnitude) => magnitude < Threshold - Band * 0.5f || magnitude == 0f;

    // Above all along: no rising crossing.
    internal override void PrimeHeld(TriggerMemory memory, Vector4 value, float magnitude) => memory.Flag = TurnsOn(magnitude);

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Flag: currently above
        float magnitude = context.Magnitude;
        bool crossedUp = !m.Flag && TurnsOn(magnitude);
        bool crossedDown = m.Flag && TurnsOff(magnitude);
        if (crossedUp) m.Flag = true;
        if (crossedDown) m.Flag = false;

        bool report = Direction switch
        {
            CrossingDirection.Rising => crossedUp,
            CrossingDirection.Falling => crossedDown,
            CrossingDirection.WhileAbove => m.Flag,
            _ => crossedUp || crossedDown,
        };
        return report ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    /// <inheritdoc/>
    public override bool SupportsFieldTargeting => true;
}
