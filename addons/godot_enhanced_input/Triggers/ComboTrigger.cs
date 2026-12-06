using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Fires when a sequence of other actions is performed in order, each within its time limit.
/// Ongoing while partway through; triggered on the tick the last step completes. The combo starts
/// over when a step's time runs out, when one of its step actions completes out of order, or when
/// a <see cref="CancelActions"/> action triggers. The binding's own value is not used, so the binding
/// can have any source (or none).
/// <para>For fighting-game input, <see cref="ToleranceSeconds"/> lets steps that come within that time of
/// each other arrive in either order (the button a moment before the last direction, two directions of a
/// rolled motion), and <see cref="IgnoreOutOfOrder"/> keeps a stray step action from breaking the combo.</para>
/// <para>Superseded by macros (a <see cref="SequenceTrigger"/>, edited in the dock's Graph tab): combos still load and
/// work, a combo's card has *Convert to macro* and the Problems tab *Convert combos to macros…* for the whole project
/// (<see cref="SequenceBuilder.FromCombo"/>, whose macro behaves exactly as the combo: the tolerance as
/// <see cref="InputSequence.ToleranceSeconds"/>, the restart on a step out of turn as <see cref="InputSequence.StrictOrder"/>,
/// a step on Triggered or on several events as a step's Any Of; never on their own), and *Add trigger* no longer offers
/// them.</para>
/// </summary>
[Tool]
[Superseded(typeof(SequenceTrigger))]
public partial class ComboTrigger : InputTrigger
{
    /// <inheritdoc/>
    public override bool ReadsOtherActions => true;

    /// <summary>The steps, in order.</summary>
    [Export] public Array<ComboStep> Steps { get; set; } = new();

    /// <summary>Actions that break the combo when they trigger.</summary>
    [Export] public Array<EnhancedInputAction> CancelActions { get; set; } = new();

    /// <summary>
    /// Steps completed up to this long before their turn still count, so near-simultaneous steps may come in
    /// either order. 0: strict order.
    /// </summary>
    [Export(PropertyHint.Range, "0,0.5,0.005,suffix:s")] public float ToleranceSeconds { get; set; }

    /// <summary>When on, a step action completing out of turn is ignored instead of restarting the combo.</summary>
    [Export] public bool IgnoreOutOfOrder { get; set; }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var player = context.Player;
        var memory = context.Memory; // Count = index of the next step; Timer = time since last step; Custom = progress (ages of step completions).
        if (player == null || Steps.Count == 0) return TriggerPhase.Idle;
        var progress = Progress(memory);
        // A combo with an empty step (no step, or a step without an action) can never be performed: it stays idle,
        // without progress, until the slot is filled (the validator reports it).
        if (!IsComplete())
        {
            memory.Count = 0;
            memory.Timer = 0;
            return TriggerPhase.Idle;
        }
        var ages = Ages(progress, context.Delta, player);

        foreach (var cancel in CancelActions)
        {
            if (cancel != null && (player.GetEventsThisTick(cancel) & ActionEvents.Triggered) != 0)
            {
                memory.Count = 0;
                memory.Timer = 0;
                return TriggerPhase.Idle;
            }
        }

        if (memory.Count > 0)
        {
            memory.Timer += context.Delta;
            var limit = Steps[memory.Count].TimeLimit;
            if (limit > 0f && memory.Timer > limit + TimeEpsilon)
            {
                memory.Count = 0;
                memory.Timer = 0;
            }
        }

        var expected = Steps[memory.Count];
        if (Completed(player, expected))
        {
            // Each completion counts for one step only: the one just used is no longer remembered for later steps
            // of the same action (one press never completes "A, A").
            Consume(ages, expected.Action);
            memory.Count++;
            memory.Timer = 0;
            // Later steps that already came within the tolerance count now.
            while (ToleranceSeconds > 0f && memory.Count < Steps.Count && ages[memory.Count] <= ToleranceSeconds + TimeEpsilon)
            {
                Consume(ages, Steps[memory.Count].Action);
                memory.Count++;
            }
            if (memory.Count >= Steps.Count)
            {
                memory.Count = 0;
                ResetAges(ages);
                return TriggerPhase.Triggered;
            }
            return TriggerPhase.Ongoing;
        }

        // Another step's action completing out of order breaks the combo; it may start a new one.
        for (int i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            if (step == null || step.Action == expected?.Action || !Completed(player, step)) continue;
            if (IgnoreOutOfOrder || (ToleranceSeconds > 0f && i > memory.Count)) continue;   // remembered, or ignored
            memory.Count = 0;
            memory.Timer = 0;
            if (Completed(player, Steps[0]))
            {
                Consume(ages, Steps[0].Action);   // it starts the new combo, and counts for nothing else
                memory.Count = 1;
            }
            break;
        }

        return memory.Count > 0 ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }

    // A player's progress: the steps it was made for, and how long ago each step's action last completed.
    private sealed class ComboProgress
    {
        public ComboStep[] Steps = System.Array.Empty<ComboStep>();
        public double[] Ages = System.Array.Empty<double>();
    }

    // The progress for this memory; when the step list changed (a step added, removed or replaced) it starts over.
    private ComboProgress Progress(TriggerMemory memory)
    {
        if (memory.Custom is not ComboProgress progress) memory.Custom = progress = new ComboProgress();
        bool same = progress.Steps.Length == Steps.Count;
        for (int i = 0; same && i < progress.Steps.Length; i++) same = ReferenceEquals(progress.Steps[i], Steps[i]);
        if (!same)
        {
            progress.Steps = new ComboStep[Steps.Count];
            for (int i = 0; i < progress.Steps.Length; i++) progress.Steps[i] = Steps[i];
            progress.Ages = new double[Steps.Count];
            ResetAges(progress.Ages);
            memory.Count = 0;
            memory.Timer = 0;
        }
        return progress;
    }

    // Whether every step has an action.
    private bool IsComplete()
    {
        for (int i = 0; i < Steps.Count; i++)
            if (Steps[i]?.Action == null) return false;
        return true;
    }

    // How long ago each step's action last completed (infinity: not recently, or already used for a step).
    private double[] Ages(ComboProgress progress, double delta, InputPlayer player)
    {
        var ages = progress.Ages;
        for (int i = 0; i < ages.Length; i++)
            ages[i] = Completed(player, Steps[i]) ? 0.0 : ages[i] + delta;
        return ages;
    }

    // A completion of an action used for a step: every step of that action remembers the same one, so all forget it.
    private void Consume(double[] ages, EnhancedInputAction action)
    {
        for (int i = 0; i < ages.Length; i++)
            if (Steps[i]?.Action == action) ages[i] = double.PositiveInfinity;
    }

    private static void ResetAges(double[] ages)
    {
        for (int i = 0; i < ages.Length; i++) ages[i] = double.PositiveInfinity;
    }

    private static bool Completed(InputPlayer player, ComboStep step)
        => step?.Action != null && (player.GetEventsThisTick(step.Action) & step.CompletesOn) != 0;
}
