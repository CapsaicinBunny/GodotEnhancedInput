using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>True when every condition is (an empty list is never true): "Aim held and a gamepad in use".</summary>
[Tool]
[BuiltInStage("Combine", "Every condition holds.")]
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
    public override bool Evaluate(in ConditionContext context) => CompositeConditions.Evaluate(this, Conditions, context, every: true);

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
    /// <summary>
    /// Whether every condition holds (<paramref name="every"/>; an empty list never does) or any does, each asked in order
    /// until the answer is known. A cycle (the condition inside itself) never holds.
    /// </summary>
    public static bool Evaluate(InputCondition self, Array<InputCondition> conditions, in ConditionContext context, bool every)
    {
        if (conditions == null) return false;   // settable to null, like Collect and Describe allow
        if (!ConditionGuard.Enter(self, context.Player, context.Action)) return false;
        bool result;
        try
        {
            result = every ? All(conditions, context) : Any(conditions, context);
        }
        finally
        {
            if (ConditionGuard.Exit()) result = false;
        }
        return result;
    }

    private static bool Any(Array<InputCondition> conditions, in ConditionContext context)
    {
        for (int i = 0; i < conditions.Count; i++)
            if (conditions[i] != null && conditions[i].Evaluate(context)) return true;
        return false;
    }

    private static bool All(Array<InputCondition> conditions, in ConditionContext context)
    {
        bool any = false;
        for (int i = 0; i < conditions.Count; i++)
        {
            var condition = conditions[i];
            if (condition == null) continue;
            if (!condition.Evaluate(context)) return false;
            any = true;
        }
        return any;
    }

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
