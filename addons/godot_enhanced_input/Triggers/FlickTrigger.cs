using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered for one tick when a stick (or any vector) goes from rest to nearly full travel within
/// <see cref="MaxSeconds"/> — a flick; with a <see cref="Direction"/>, only a flick that way (flick right to dodge).
/// Slow pushes and flicks the wrong way do not count. Read the direction from the value on the triggering tick. It
/// re-arms once the value returns to rest, and a stick already pushed when the trigger starts watching (its context
/// opened while the stick was held) must come back to rest first. A macro's Flick step recognizes flicks the same way.
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "A stick pushed from rest to full travel quickly.")]
public partial class FlickTrigger : InputTrigger
{
    /// <summary>Below this magnitude the value is at rest.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float RestRadius { get; set; } = 0.2f;

    /// <summary>The magnitude a flick must reach.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float FlickRadius { get; set; } = 0.9f;

    /// <summary>The longest time from leaving rest to reaching <see cref="FlickRadius"/>.</summary>
    [Export(PropertyHint.Range, "0.01,1,0.01,suffix:s")] public float MaxSeconds { get; set; } = 0.12f;

    /// <summary>The way a flick must go, in X and Y (zero: any way). Screen-style: Y down is (0, 1).</summary>
    [Help("The way a flick must go (zero: any way). Right is (1, 0); for a stick, down is (0, 1).")]
    [Export]
    public Vector2 Direction
    {
        get => _direction;
        set { _direction = value; NotifyPropertyListChanged(); }
    }

    [IgnoreMember]
    private Vector2 _direction;

    /// <summary>With a <see cref="Direction"/>: how wide the cone of accepted directions is, in degrees.</summary>
    [Help("With a direction: the width of the cone of directions that count.")]
    [Export(PropertyHint.Range, "5,360,1,suffix:°")] public float SectorDegrees { get; set; } = 90f;

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Count: the recognizer's state · Timer: time since leaving rest
        var value = context.Value;
        return FlickRecognizer.Step(ref m.Count, ref m.Timer, context.Magnitude, new Vector2(value.X, value.Y), context.Delta,
            RestRadius, FlickRadius, MaxSeconds, Direction, SectorDegrees);
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(SectorDegrees), Direction == Vector2.Zero);
    }

    /// <inheritdoc/>
    public override bool SupportsFieldTargeting => true;
}

/// <summary>
/// The flick <see cref="FlickTrigger"/> and a macro's Flick step (<see cref="MotionKind.Flick"/>) both recognize: from
/// rest to nearly full travel within a time, optionally towards a direction. A value already pushed when watching starts
/// must come back to rest first; after a flick, or a push that was too slow or went the wrong way, it waits for rest
/// again.
/// </summary>
internal static class FlickRecognizer
{
    /// <summary>States: not yet seen at rest; at rest, ready; on its way out from rest; done until back at rest.</summary>
    public const int NeedsRest = 0, Ready = 1, Moving = 2, Spent = 3;

    /// <summary>
    /// One sample: Triggered when it completes a flick, Ongoing while one is under way in time, Idle otherwise.
    /// <paramref name="state"/> and <paramref name="timer"/> are the caller's memory (both 0 to start).
    /// </summary>
    public static TriggerPhase Step(ref int state, ref double timer, float magnitude, Vector2 value, double delta,
        float restRadius, float flickRadius, float maxSeconds, Vector2 direction, float sectorDegrees)
    {
        if (magnitude <= restRadius)
        {
            state = Ready;
            timer = 0;
            return TriggerPhase.Idle;
        }
        if (state is NeedsRest or Spent) return TriggerPhase.Idle;
        if (state == Ready)
        {
            state = Moving;
            timer = 0;
        }
        else timer += delta;

        bool inTime = timer <= maxSeconds + 1e-6;
        if (magnitude >= flickRadius)
        {
            state = Spent;
            return inTime && Towards(value, direction, sectorDegrees) ? TriggerPhase.Triggered : TriggerPhase.Idle;
        }
        if (inTime) return TriggerPhase.Ongoing;
        state = Spent;
        return TriggerPhase.Idle;
    }

    /// <summary>Whether a value points into the cone around a direction (any value, without a direction).</summary>
    public static bool Towards(Vector2 value, Vector2 direction, float sectorDegrees)
        => direction == Vector2.Zero
           || (value != Vector2.Zero && Mathf.Abs(Mathf.RadToDeg(direction.AngleTo(value))) <= sectorDegrees * 0.5f + 1e-4f);
}
