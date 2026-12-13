using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered while a 2D value (a stick, a swipe, movement) points into a sector: within
/// <see cref="SectorDegrees"/> of <see cref="Direction"/> and at least <see cref="InputTrigger.ActuationThreshold"/>
/// long — up-attacks, down-throws, a radial menu slice, 8-way gestures. With <see cref="OneShot"/>, it fires
/// for one tick when the value enters the sector. Directions follow Godot's screen convention: up is
/// (0, −1), right is (1, 0).
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "While a 2D value points into a sector (up-attack, 8-way).")]
public partial class DirectionTrigger : InputTrigger
{
    /// <summary>The sector's centre direction (need not be normalized).</summary>
    [Export] public Vector2 Direction { get; set; } = Vector2.Up;

    /// <summary>The sector's full width in degrees (90 for 4-way, 45 for 8-way).</summary>
    [Export(PropertyHint.Range, "1,360,1,suffix:°")] public float SectorDegrees { get; set; } = 90f;

    /// <summary>Fire for one tick on entering the sector, instead of every tick inside it.</summary>
    [Export] public bool OneShot { get; set; }

    /// <summary>Whether a 2D vector lies in the sector (length is not checked).</summary>
    [IgnoreMember]
    internal bool InSector(Vector2 value) => DirectionSector.Contains(Direction, SectorDegrees, value);

    // Inside all along: no entering.
    internal override void PrimeHeld(TriggerMemory memory, Vector4 value, float magnitude)
        => memory.Flag = IsActuated(magnitude) && InSector(new Vector2(value.X, value.Y));

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Flag: inside last tick
        bool inside = actuated && InSector(new Vector2(context.Value.X, context.Value.Y));
        bool entered = inside && !m.Flag;
        m.Flag = inside;
        if (!inside) return TriggerPhase.Idle;
        return !OneShot || entered ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
    }

    // A trigger saved before 1.0.0-alpha.6 names OneShot "Once".
    /// <inheritdoc/>
    public override bool _Set(StringName property, Variant value)
    {
        if (property != "Once") return base._Set(property, value);
        OneShot = value.AsBool();
        return true;
    }
}
