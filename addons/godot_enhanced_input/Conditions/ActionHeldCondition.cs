using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True while another action's input is held — its input is non-zero this step, whatever its own triggers decide (an
/// action that only fires on the press is still held afterwards). "Aim is held", "LB is held".
/// </summary>
[Tool]
[BuiltInStage]
public partial class ActionHeldCondition : InputCondition
{
    /// <summary>The action whose input must be held.</summary>
    [Help("The other action whose input must be held (pressed, or pushed past zero), whatever its own triggers say.")]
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

    private EnhancedInputAction _action;

    /// <summary>A condition on an action being held.</summary>
    public static ActionHeldCondition Of(EnhancedInputAction action) => new() { Action = action };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (Action == null || context.Player == null) return false;
        context.Player.GetPhaseThisTick(Action);   // evaluates it first at this step, if needed
        return context.Player.GetState(Action).InputValue.IsNonZero;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Action != null) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Action != null) into.Add(Action);
    }

    /// <inheritdoc/>
    public override string Describe() => $"{NameOf(Action)} held";
}
