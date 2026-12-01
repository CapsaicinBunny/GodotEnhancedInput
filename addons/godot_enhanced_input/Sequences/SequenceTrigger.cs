using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Fires when a player performs an <see cref="InputSequence"/>: ongoing while partway, triggered on the step the
/// sequence completes. Put it on a mapping with no input (a macro) or on any mapping. Its action is evaluated at every
/// step, so presses within one frame are seen in order.
/// </summary>
[Tool]
public partial class SequenceTrigger : InputTrigger
{
    /// <summary>The sequence.</summary>
    [Help("The sequence to perform. Edit it in the Enhanced Input dock's Sequences tab.")]
    [Export] public InputSequence Sequence { get; set; }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => true;   // raw inputs and other actions, at every step

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        if (Sequence == null || context.Player == null) return TriggerPhase.Idle;
        if (context.Memory.Custom is not SequenceRun run) context.Memory.Custom = run = new SequenceRun();
        return Sequence.Step(run, new SequenceContext(context.Player, context.Action, context.Delta));
    }
}
