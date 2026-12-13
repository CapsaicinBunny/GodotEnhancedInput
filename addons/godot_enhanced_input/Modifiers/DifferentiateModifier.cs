using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Absolute to relative: outputs how much the value changed since the previous evaluation — a pointer or
/// tracked position into movement, a wheel angle into turning speed (all four components of a 4D value). With
/// <see cref="PerSecond"/> the output is a rate: the change divided by the time it took. Changes that arrive in
/// evaluations where no time passes (input events within a tick) are added up and divided by the time that passes
/// next, so every change counts once and the unit stays per second; meanwhile the last rate is kept. The first
/// evaluation outputs zero (it sets the baseline).
/// </summary>
[Tool]
[BuiltInStage("Position and movement", "Absolute to relative: how much the value changed since the last tick.")]
public partial class DifferentiateModifier : InputModifier
{
    /// <summary>Divide the change by the time it took (a rate per second).</summary>
    [Export] public bool PerSecond { get; set; }

    // PerSecond: the change not yet divided by time, the time it covers so far, and the last rate given.
    private sealed class Pending
    {
        public Vector4 Change;
        public double Seconds;
        public Vector4 Rate;
    }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        // The same differentiation as for four components (called directly, the three-component form must not skip it).
        var result = Apply(new Vector4(value.X, value.Y, value.Z, 0f), context);
        return new Vector3(result.X, result.Y, result.Z);
    }

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var m = context.Memory;
        // A broken sample (NaN, an infinity) is skipped: no change, and the baseline stays (as zero it would be a jump).
        if (ModifierMath.Finite(value) != value) return Vector4.Zero;
        if (!m.HasPrevious)
        {
            m.Previous4 = value;
            m.HasPrevious = true;
            m.Custom = null;
            return Vector4.Zero;
        }
        var change = value - m.Previous4;
        m.Previous4 = value;
        if (!PerSecond) return change;

        var pending = m.GetCustom<Pending>();
        pending.Change += change;
        pending.Seconds += System.Math.Max(0.0, context.Delta);
        if (pending.Seconds <= 0) return pending.Rate;   // no time has passed yet: the change waits for it
        pending.Rate = pending.Change / (float)pending.Seconds;
        pending.Change = Vector4.Zero;
        pending.Seconds = 0;
        return pending.Rate;
    }
}
