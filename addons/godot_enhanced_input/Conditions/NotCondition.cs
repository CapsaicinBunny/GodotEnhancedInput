using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>True when the condition is not: "LB not held". Without a condition it is false.</summary>
[Tool]
[BuiltInStage("Combine", "The condition does not hold.")]
public partial class NotCondition : InputCondition
{
    /// <summary>The condition to invert.</summary>
    [Help("The condition to invert: this holds while that one does not.")]
    [Export] public InputCondition Condition { get; set; }

    /// <summary>The opposite of a condition.</summary>
    public static NotCondition Of(InputCondition condition) => new() { Condition = condition };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        // A cycle (this condition inside itself) never holds.
        if (Condition == null || !ConditionGuard.Enter(this, context.Player, context.Action)) return false;
        bool result;
        try
        {
            result = !Condition.IsMet(context);
        }
        finally
        {
            if (ConditionGuard.Exit()) result = false;
        }
        return result;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions
    {
        get
        {
            if (BuiltInTypes.MayReadOtherActions(this)) return true;   // a project's subclass: what it reads is not known
            if (Condition == null || !ConditionGuard.Enter(this, ConditionGuard.Reads)) return false;
            try { return GuardedMembers.ReadsOtherActions(Condition); }
            finally { ConditionGuard.Exit(); }
        }
    }

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Condition == null || !ConditionGuard.Enter(this, into)) return;
        try { Condition.CollectActions(into); }
        finally { ConditionGuard.Exit(); }
    }

    /// <inheritdoc/>
    public override void CollectConditions(List<InputCondition> into)
    {
        if (Condition != null) into.Add(Condition);
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        if (Condition == null) return "not (nothing)";
        if (!ConditionGuard.Enter(this, ConditionGuard.Describing)) return "not (…)";
        try { return $"not {Condition.Describe()}"; }
        finally { ConditionGuard.Exit(); }
    }
}
