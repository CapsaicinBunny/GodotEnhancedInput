using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True at the step another action raises one of the chosen events: it starts, is ongoing, triggers, completes or is
/// canceled there ("the moment Block triggers"). It holds only at the steps the events are raised in, so as a macro's
/// <see cref="InputSequence.CancelWhen"/> it cancels at the step the other action triggers. An action that stays
/// triggered (no triggers, or Down, held) raises Triggered at every step, so there it holds as an
/// <see cref="ActionTriggeredCondition"/> does; they differ for a one-shot trigger, whose action still reads as triggered
/// in the later steps of the frame it fired in, with no new event there.
/// </summary>
[Tool]
[BuiltInStage("Other actions", "Another action starts, triggers, completes or is canceled at this very step (the moment Block triggers).")]
public partial class ActionEventCondition : InputCondition
{
    /// <summary>The action whose events are watched.</summary>
    [Help("The other action whose events are watched.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The events that make it hold, any one of them.</summary>
    [Help("The events that make it hold at the step they happen in, any one of them.")]
    [Export(PropertyHint.Flags, "Started:1,Ongoing:2,Triggered:4,Completed:8,Canceled:16")]
    public ActionEvents Events { get; set; } = ActionEvents.Triggered;

    /// <summary>A condition on an action raising one of <paramref name="events"/> at this step.</summary>
    public static ActionEventCondition Of(EnhancedInputAction action, ActionEvents events = ActionEvents.Triggered)
        => new() { Action = action, Events = events };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
        => Action != null && context.Player != null && (context.Player.GetEventsThisTick(Action) & Events) != 0;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe()
    {
        var words = new List<string>(5);
        if ((Events & ActionEvents.Started) != 0) words.Add("starts");
        if ((Events & ActionEvents.Ongoing) != 0) words.Add("is ongoing");
        if ((Events & ActionEvents.Triggered) != 0) words.Add("triggers");
        if ((Events & ActionEvents.Completed) != 0) words.Add("completes");
        if ((Events & ActionEvents.Canceled) != 0) words.Add("is canceled");
        return words.Count == 0 ? $"{NameOf(Action)}: no event (never)" : $"{NameOf(Action)} {string.Join(" or ", words)}";
    }
}
