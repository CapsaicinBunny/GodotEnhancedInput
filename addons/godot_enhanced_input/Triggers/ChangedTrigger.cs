using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered on every tick the value differs from the previous tick's (by more than
/// <see cref="Tolerance"/> on any component) — including the tick it returns to zero, so a "value
/// changed" callback also hears the stop. The actuation threshold is not used.
/// </summary>
[Tool]
public partial class ChangedTrigger : InputTrigger
{
    /// <summary>Smallest change per component that counts.</summary>
    [Export(PropertyHint.Range, "0,1,0.0001,or_greater")] public float Tolerance { get; set; }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var memory = context.Memory;
        if (context.IsStructured)
        {
            // A structured value changes when any field, flag or its phase does: a controller turned without
            // moving, a contact that ends where it was, tracking that is lost.
            var sample = context.Sample;
            bool changedSample = memory.HasPreviousSample
                ? !SameWithin(sample, memory.PreviousSample, Tolerance)
                : sample.IsPresent;
            memory.PreviousSample = sample;
            memory.HasPreviousSample = true;
            return changedSample ? TriggerPhase.Triggered : TriggerPhase.Idle;
        }
        var delta = (context.Value4 - memory.PreviousValue4).Abs();
        memory.PreviousValue4 = context.Value4;
        memory.PreviousValue = context.Value;
        bool changed = Tolerance <= 0f ? delta != Vector4.Zero : delta.X > Tolerance || delta.Y > Tolerance || delta.Z > Tolerance || delta.W > Tolerance;
        return changed ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    private static bool SameWithin(in ActionValue a, in ActionValue b, float tolerance)
    {
        if (a.Kind != b.Kind || a.Flags != b.Flags || a.Phase != b.Phase) return false;
        return Near(a.Raw, b.Raw, tolerance) && Near(a.Lane1, b.Lane1, tolerance) && Near(a.Lane2, b.Lane2, tolerance) && Near(a.Lane3, b.Lane3, tolerance);
    }

    private static bool Near(Vector4 a, Vector4 b, float tolerance)
    {
        var d = (a - b).Abs();
        return tolerance <= 0f ? d == Vector4.Zero : d.X <= tolerance && d.Y <= tolerance && d.Z <= tolerance && d.W <= tolerance;
    }
}
