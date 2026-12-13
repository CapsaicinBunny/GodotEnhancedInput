using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True while another action is triggered this step (its triggers have fired): "Sprint activated". What a chord
/// waits for (see <see cref="ConditionTrigger"/>).
/// </summary>
[Tool]
[BuiltInStage("Other actions", "Another action is triggered (Sprint activated).")]
public partial class ActionTriggeredCondition : InputCondition
{
    /// <summary>The action that must be triggered.</summary>
    [Help("The other action that must be firing at this step: the modifier key of a chord, Sprint for a sprint jump.")]
    [Export]
    public EnhancedInputAction Action
    {
        get => _action;
        set
        {
            if (ReferenceEquals(_action, value)) return;
            _action = value;
            InputPlayer.ChordResourceEdited();   // the action a chord prompt names
        }
    }

    [IgnoreMember]
    private EnhancedInputAction _action;

    /// <summary>A condition on an action being triggered.</summary>
    public static ActionTriggeredCondition Of(EnhancedInputAction action) => new() { Action = action };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
        => Action != null && context.Player != null && context.Player.GetPhaseThisTick(Action) == TriggerPhase.Triggered;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe() => $"{NameOf(Action)} triggered";
}
