using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered on every tick the value differs from the previous tick's (by more than
/// <see cref="Tolerance"/> on any component) — including the tick it returns to zero, so a "value
/// changed" callback also hears the stop. The actuation threshold is not used.
/// </summary>
[Tool]
[BuiltInStage("Press and release", "Every tick the value changes, its return to zero too.")]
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
            // A structured value changes when any field, flag, its phase or its record does: a controller turned
            // without moving, a contact that ends where it was, tracking that is lost, a new skeleton or device record
            // with the same numbers. A sample that is only newer is no change.
            var sample = context.Sample;
            bool changedSample = memory.HasPreviousSample
                ? !sample.ContentEqualsWithin(memory.PreviousSample, Tolerance)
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
}
