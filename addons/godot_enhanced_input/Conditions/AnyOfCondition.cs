using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>True when at least one condition is: "LB or RB held".</summary>
[Tool]
[BuiltInStage("Combine", "At least one condition holds.")]
public partial class AnyOfCondition : InputCondition
{
    /// <summary>The conditions, asked in order until one is true.</summary>
    [Help("At least one of these must hold.")]
    [Export] public Array<InputCondition> Conditions { get; set; } = new();

    /// <summary>A condition that needs any of these.</summary>
    public static AnyOfCondition Of(params InputCondition[] conditions)
    {
        var any = new AnyOfCondition();
        foreach (var c in conditions) any.Conditions.Add(c);
        return any;
    }

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context) => CompositeConditions.Evaluate(this, Conditions, context, every: false);

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (CompositeConditions.ReadOtherActions(this, Conditions)) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => CompositeConditions.Collect(this, Conditions, into);

    /// <inheritdoc/>
    public override void CollectConditions(List<InputCondition> into) => CompositeConditions.Children(Conditions, into);

    /// <inheritdoc/>
    public override string Describe() => CompositeConditions.Describe(this, "any of", Conditions);
}
