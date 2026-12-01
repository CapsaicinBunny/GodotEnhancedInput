using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>True when every condition is (an empty list is never true): "Aim held and a gamepad in use".</summary>
[Tool]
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
        bool any = false;
        for (int i = 0; i < Conditions.Count; i++)
        {
            var condition = Conditions[i];
            if (condition == null) continue;
            if (!condition.Evaluate(context)) return false;
            any = true;
        }
        return any;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => CompositeConditions.ReadOtherActions(Conditions);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => CompositeConditions.Collect(Conditions, into);

    /// <inheritdoc/>
    public override string Describe() => CompositeConditions.Describe("all of", Conditions);
}

/// <summary>Shared parts of the conditions that combine others.</summary>
internal static class CompositeConditions
{
    public static bool ReadOtherActions(Array<InputCondition> conditions)
    {
        if (conditions == null) return false;
        foreach (var c in conditions)
            if (c != null && c.ReadsOtherActions) return true;
        return false;
    }

    public static void Collect(Array<InputCondition> conditions, List<EnhancedInputAction> into)
    {
        if (conditions == null) return;
        foreach (var c in conditions) c?.CollectActions(into);
    }

    public static string Describe(string word, Array<InputCondition> conditions)
    {
        var parts = new List<string>();
        if (conditions != null)
            foreach (var c in conditions)
                if (c != null) parts.Add(c.Describe());
        return $"{word} ({string.Join(", ", parts)})";
    }
}
