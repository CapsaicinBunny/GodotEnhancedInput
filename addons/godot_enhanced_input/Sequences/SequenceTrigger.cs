using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Fires when a player performs an <see cref="InputSequence"/>: ongoing while partway, triggered on the step the
/// sequence completes. Put it on a mapping with no input (a macro) or on any mapping. Its action is evaluated at every
/// step, so presses within one frame are seen in order.
/// </summary>
[Tool]
[BuiltInStage]
public partial class SequenceTrigger : InputTrigger
{
    /// <summary>The sequence.</summary>
    [Help("The sequence to perform. Edit it in the Enhanced Input dock's Graph tab.")]
    [Export] public InputSequence Sequence { get; set; }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => true;   // raw inputs and other actions, at every step

    // The sequences being stepped for an action right now, innermost last. A sequence nested in itself (a Trigger step
    // holding a Sequence trigger that leads back to it) would step itself forever; the repeat is refused instead. The
    // same sequence used by another action's mapping (a step reading that action) is a different evaluation and runs.
    [System.ThreadStatic] private static List<(EnhancedInputAction Action, InputSequence Sequence)> _active;
    [System.ThreadStatic] private static bool _warnedNested;

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        if (Sequence == null || context.Player == null) return TriggerPhase.Idle;
        var active = _active ??= new List<(EnhancedInputAction, InputSequence)>();
        for (int i = 0; i < active.Count; i++)
        {
            if (!ReferenceEquals(active[i].Sequence, Sequence) || !ReferenceEquals(active[i].Action, context.Action)) continue;
            if (!_warnedNested)
            {
                _warnedNested = true;
                GD.PushWarning($"[GodotEnhancedInput] The macro of {context.Action} contains itself (a Trigger step's Sequence trigger leads back to it); the nested copy never fires.");
            }
            return TriggerPhase.Idle;
        }
        if (context.Memory.Custom is not SequenceRun run) context.Memory.Custom = run = new SequenceRun();
        active.Add((context.Action, Sequence));
        try { return Sequence.Step(run, new SequenceContext(context.Player, context.Action, context.Delta)); }
        finally { active.RemoveAt(active.Count - 1); }
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting) => Sequence?.CollectInputs(into, visiting);
}
