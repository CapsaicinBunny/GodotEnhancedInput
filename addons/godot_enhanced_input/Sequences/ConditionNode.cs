using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Waits until a condition holds ("until Aim is held", "until on the ground"), within its window.</summary>
[Tool]
[BuiltInStage]
public partial class ConditionNode : SequenceNode
{
    /// <summary>The condition to wait for.</summary>
    [Help("The condition to wait for.")]
    [Export] public InputCondition Condition { get; set; }

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
        => Condition != null && Condition.Check(new ConditionContext(context.Player, context.Action, context.Delta)) ? NodeResult.Done : NodeResult.Waiting;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Condition != null && Condition.ReadsActions()) || base.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        Condition?.GatherActions(into);
        base.CollectActions(into);
    }

    /// <inheritdoc/>
    public override string Describe() => Condition == null ? "Until (no condition)" : $"Until {Condition.DescribeSafely()}";
}
