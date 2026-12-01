using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>True when the condition is not: "LB not held". Without a condition it is false.</summary>
[Tool]
public partial class NotCondition : InputCondition
{
    /// <summary>The condition to invert.</summary>
    [Export] public InputCondition Condition { get; set; }

    /// <summary>The opposite of a condition.</summary>
    public static NotCondition Of(InputCondition condition) => new() { Condition = condition };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context) => Condition != null && !Condition.Evaluate(context);

    /// <inheritdoc/>
    public override bool ReadsOtherActions => Condition != null && Condition.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => Condition?.CollectActions(into);

    /// <inheritdoc/>
    public override string Describe() => Condition == null ? "not (nothing)" : $"not {Condition.Describe()}";
}
