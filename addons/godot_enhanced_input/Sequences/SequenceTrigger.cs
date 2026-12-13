using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Fires when a user performs an <see cref="InputSequence"/>: ongoing while partway, triggered on the step the
/// sequence completes. Put it on a mapping with no input (a macro) or on any mapping. Its action is evaluated at every
/// step, so presses within one frame are seen in order.
/// </summary>
[Tool]
[BuiltInStage("Other actions and conditions", "A macro or combo: a graph of presses, chords, stick motions, waits and events, edited in the Graph tab.")]
public partial class SequenceTrigger : InputTrigger
{
    /// <summary>The sequence.</summary>
    [Help("The sequence to perform. Edit it in the Enhanced Input dock's Graph tab.")]
    [Export] public InputSequence Sequence { get; set; }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => true;   // raw inputs and other actions, at every step

    // The sequences being stepped for an action right now (ReentryGuard, scoped by the action). A sequence nested in
    // itself (a Trigger step holding a Sequence trigger that leads back to it) would step itself forever; the repeat is
    // refused instead. The same sequence used by another action's mapping (a step reading that action) is a different
    // evaluation and runs.
    [System.ThreadStatic] private static bool _warnedNested;

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        if (Sequence == null || context.Player == null) return TriggerPhase.Idle;
        var sequence = Sequence;
        if (!ReentryGuard<InputSequence>.Enter(sequence, context.Action))
        {
            if (WarnOnce.First(ref _warnedNested))
                GD.PushWarning($"[GodotEnhancedInput] The macro of {context.Action} contains itself (a Trigger step's Sequence trigger leads back to it), or macros nest more than {ReentryGuard.MaxDepth} deep; the nested copy never fires.");
            return TriggerPhase.Idle;
        }
        try
        {
            var run = context.Memory.GetCustom<SequenceRun>();
            return sequence.Step(run, new SequenceContext(context.Player, context.Action, context.Delta));
        }
        finally { ReentryGuard<InputSequence>.Leave(); }
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting) => Sequence?.CollectInputs(into, visiting);
}
