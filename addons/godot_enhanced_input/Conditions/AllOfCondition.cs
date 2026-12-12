using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>True when every condition is (an empty list is never true): "Aim held and a gamepad in use".</summary>
[Tool]
[BuiltInStage]
public partial class AllOfCondition : InputCondition
{
    /// <summary>The conditions, asked in order until one is false.</summary>
    [Help("Every one of these must hold (an empty list never holds).")]
    [Export] public Array<InputCondition> Conditions { get; set; } = new();

    /// <summary>A condition that needs all of these.</summary>
    public static AllOfCondition Of(params InputCondition[] conditions)
    {
        var all = new AllOfCondition();
        foreach (var c in conditions) all.Conditions.Add(c);
        return all;
    }

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        // A cycle (this condition inside itself) never holds.
        if (!ConditionGuard.Enter(this, context.Player, context.Action)) return false;
        bool result;
        try
        {
            result = Holds(context);
        }
        finally
        {
            if (ConditionGuard.Exit()) result = false;
        }
        return result;
    }

    private bool Holds(in ConditionContext context)
    {
        bool any = false;
        var conditions = Conditions;   // settable to null, like Collect and Describe allow
        if (conditions == null) return false;
        for (int i = 0; i < conditions.Count; i++)
        {
            var condition = conditions[i];
            if (condition == null) continue;
            if (!condition.Evaluate(context)) return false;
            any = true;
        }
        return any;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (CompositeConditions.ReadOtherActions(this, Conditions)) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => CompositeConditions.Collect(this, Conditions, into);

    /// <inheritdoc/>
    public override void CollectConditions(List<InputCondition> into) => CompositeConditions.Children(Conditions, into);

    /// <inheritdoc/>
    public override string Describe() => CompositeConditions.Describe(this, "all of", Conditions);
}

/// <summary>Shared parts of the conditions that combine others.</summary>
internal static class CompositeConditions
{
    // Each walk enters the condition first: a cycle stops at the repeat (it reads nothing more, adds nothing more, and
    // is described as "…").
    public static bool ReadOtherActions(InputCondition self, Array<InputCondition> conditions)
    {
        if (conditions == null || !ConditionGuard.Enter(self, ConditionGuard.Reads)) return false;
        try
        {
            foreach (var c in conditions)
                if (c != null && c.ReadsOtherActions) return true;
            return false;
        }
        finally
        {
            ConditionGuard.Exit();
        }
    }

    public static void Collect(InputCondition self, Array<InputCondition> conditions, List<EnhancedInputAction> into)
    {
        if (conditions == null || !ConditionGuard.Enter(self, into)) return;
        try
        {
            foreach (var c in conditions) c?.CollectActions(into);
        }
        finally
        {
            ConditionGuard.Exit();
        }
    }

    public static void Children(Array<InputCondition> conditions, List<InputCondition> into)
    {
        if (conditions == null) return;
        foreach (var c in conditions) into.Add(c);
    }

    public static string Describe(InputCondition self, string word, Array<InputCondition> conditions)
    {
        if (!ConditionGuard.Enter(self, ConditionGuard.Describing)) return $"{word} (…)";
        try
        {
            var parts = new List<string>();
            if (conditions != null)
                foreach (var c in conditions)
                    if (c != null) parts.Add(c.Describe());
            return $"{word} ({string.Join(", ", parts)})";
        }
        finally
        {
            ConditionGuard.Exit();
        }
    }
}
