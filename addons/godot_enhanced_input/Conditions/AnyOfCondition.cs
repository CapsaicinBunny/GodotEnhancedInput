using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>True when at least one condition is: "LB or RB held".</summary>
[Tool]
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
    public override bool Evaluate(in ConditionContext context)
    {
        for (int i = 0; i < Conditions.Count; i++)
            if (Conditions[i] != null && Conditions[i].Evaluate(context)) return true;
        return false;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => CompositeConditions.ReadOtherActions(Conditions);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => CompositeConditions.Collect(Conditions, into);

    /// <inheritdoc/>
    public override string Describe() => CompositeConditions.Describe("any of", Conditions);
}
