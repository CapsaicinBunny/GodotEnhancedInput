using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>A press captured while recording a sequence: what was pressed and when (seconds from the first).</summary>
public readonly struct RecordedPress
{
    /// <summary>A press.</summary>
    public RecordedPress(InputSource input, double at, Vector2 direction = default)
    {
        Input = input;
        At = at;
        Direction = direction;
    }

    /// <summary>The key, button or stick.</summary>
    public InputSource Input { get; }

    /// <summary>When, in seconds from the first press.</summary>
    public double At { get; }

    /// <summary>For a stick: the direction it was pushed (zero for buttons).</summary>
    public Vector2 Direction { get; }
}

/// <summary>Builds sequences: from a combo, or from presses recorded while someone performed it.</summary>
public static class SequenceBuilder
{
    /// <summary>
    /// The sequence a combo stands for: each step a step on its action, waiting for the event it completes on (Started,
    /// Completed or Canceled as that moment; Triggered, several, Ongoing or none as Any Of, which counts its events at
    /// every step they happen in as the combo did, a held action's Triggered included), within its time limit; the
    /// cancel actions cancel it (Cancel When); its tolerance becomes <see cref="InputSequence.ToleranceSeconds"/>, and
    /// restarting on a step out of turn (<see cref="ComboTrigger.IgnoreOutOfOrder"/> off) <see cref="InputSequence.StrictOrder"/>;
    /// a first step on the moment a run times out starts a new one (<see cref="InputSequence.RestartWithLatePress"/>).
    /// An empty step (no step, or one without an action) stays an empty step, with no action to wait for: an incomplete
    /// combo never fired, and neither does its macro.
    /// </summary>
    public static InputSequence FromCombo(ComboTrigger combo)
    {
        var steps = new List<SequenceNode>();
        if (combo?.Steps != null)
            foreach (var step in combo.Steps)
            {
                if (step?.Action == null)
                {
                    // Left to fill in, as in the combo: the macro waits here, so it never fires until it is.
                    var empty = PressNode.Of((EnhancedInputAction)null);
                    if (steps.Count > 0 && step != null) empty.MaxSeconds = step.TimeLimit;
                    steps.Add(empty);
                    continue;
                }
                // The combo step's event as the step's moment; Triggered (counted by the combo at every step the action
                // stays triggered, where the Triggered moment waits for a fresh trigger), several, Ongoing or none as Any Of.
                var on = step.CompletesOn;
                var node = on switch
                {
                    ActionEvents.Completed => PressNode.Of(step.Action, ActionStepMoment.Completed),
                    ActionEvents.Started => PressNode.Of(step.Action, ActionStepMoment.Started),
                    ActionEvents.Canceled => PressNode.Of(step.Action, ActionStepMoment.Canceled),
                    _ => new PressNode { Source = StepSource.Action, Action = step.Action, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = on },
                };
                if (steps.Count > 0) node.MaxSeconds = step.TimeLimit;
                steps.Add(node);
            }
        var sequence = InputSequence.Chain(steps.ToArray());
        if (combo != null)
        {
            sequence.StrictOrder = !combo.IgnoreOutOfOrder;
            sequence.ToleranceSeconds = combo.ToleranceSeconds;
            sequence.RestartWithLatePress = true;   // a combo timing out counts that moment's first step
        }
        if (combo?.CancelActions != null && combo.CancelActions.Count > 0)
        {
            var any = new AnyOfCondition();
            foreach (var action in combo.CancelActions)
                if (action != null) any.Conditions.Add(ActionEventCondition.Of(action));   // at the step it triggers, as a combo cancels
            if (any.Conditions.Count > 0) sequence.CancelWhen = any;
        }
        return sequence;
    }

    /// <summary>
    /// A chain of the recorded presses, each within a window around the gap it was performed with: from
    /// <c>gap × (1 − slack)</c> to <c>gap × (1 + slack) + 0.15 s</c>. Stick pushes become direction steps.
    /// </summary>
    public static InputSequence FromRecording(IReadOnlyList<RecordedPress> presses, float slack = 0.5f)
    {
        var steps = new List<SequenceNode>();
        for (int i = 0; i < (presses?.Count ?? 0); i++)
        {
            var press = presses[i];
            SequenceNode node = press.Direction != Vector2.Zero
                ? MotionNode.Of(press.Input, MotionKind.Direction, press.Direction.Normalized())
                : PressNode.Of(press.Input);
            if (i > 0)
            {
                double gap = press.At - presses[i - 1].At;
                node.MinSeconds = (float)System.Math.Max(0, gap * (1 - slack));
                node.MaxSeconds = (float)(gap * (1 + slack) + 0.15);
            }
            steps.Add(node);
        }
        return InputSequence.Chain(steps.ToArray());
    }
}
