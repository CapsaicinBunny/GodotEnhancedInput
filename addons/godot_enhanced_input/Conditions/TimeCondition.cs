using System;
using System.Collections.Generic;
using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// True while an action's time is within a range: "held longer than 500 ms", "started firing less than a second ago". Times
/// come from the action's state (see <see cref="ActionSnapshot"/>), in the user's input time, so they pause with the
/// game and replay exactly.
/// </summary>
[Tool]
[BuiltInStage("Other actions", "An action held, triggered or idle for a time (held longer than 500 ms).")]
public partial class TimeCondition : InputCondition
{
    /// <summary>The action whose time is measured (empty: the action asking).</summary>
    [Help("The action whose time is measured. Empty: the action this condition is on.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>Which time is measured.</summary>
    [Help("Held: time under way (ongoing or triggered). Triggered: time firing. Since Triggered: time since it last started firing.")]
    [Export] public TimeMeasure Measure { get; set; } = TimeMeasure.Held;

    /// <summary>The shortest time that counts, in seconds.</summary>
    [Help("The shortest time that counts.")]
    [Export(PropertyHint.Range, "0,30,0.01,or_greater,suffix:s")] public float MinSeconds { get; set; } = 0.5f;

    /// <summary>The longest time that counts, in seconds (0: no limit).</summary>
    [Help("The longest time that counts (0: no limit).")]
    [Export(PropertyHint.Range, "0,30,0.01,or_greater,suffix:s")] public float MaxSeconds { get; set; }

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        var player = context.Player;
        var action = Action ?? context.Action;
        if (player == null || action == null) return false;
        if (Action != null) player.GetPhaseThisTick(Action);
        var state = player.GetState(action);
        double seconds = Measure switch
        {
            TimeMeasure.Triggered => state.IsTriggered ? state.TriggeredSeconds : 0,
            TimeMeasure.SinceTriggered => double.IsNegativeInfinity(state.LastTriggeredTime) ? double.PositiveInfinity : context.InputTime - state.LastTriggeredTime,
            _ => state.Phase == TriggerPhase.Idle ? 0 : state.ElapsedSeconds,
        };
        if (Measure != TimeMeasure.SinceTriggered && state.Phase == TriggerPhase.Idle) return false;
        // Triggered measures only a triggered action: one still Ongoing (a hold charging) has not triggered for 0 s.
        if (Measure == TimeMeasure.Triggered && !state.IsTriggered) return false;
        const double epsilon = 1e-6;
        return seconds + epsilon >= MinSeconds && (MaxSeconds <= 0f || seconds <= MaxSeconds + epsilon);
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe()
    {
        string who = Action == null ? "this action" : NameOf(Action);
        string range = MaxSeconds > 0f ? string.Create(CultureInfo.InvariantCulture, $"{MinSeconds:0.###}…{MaxSeconds:0.###} s") : string.Create(CultureInfo.InvariantCulture, $"≥ {MinSeconds:0.###} s");
        return Measure switch
        {
            TimeMeasure.Triggered => $"{who} triggered for {range}",
            TimeMeasure.SinceTriggered => $"{who} started firing {range} ago",
            _ => $"{who} held for {range}",
        };
    }
}
