using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Compares another action's value with a level: "Brake above 50 %", "stick tilted less than a third". Reads the
/// magnitude of a field (for numeric actions: of the whole value), or one component of it.
/// </summary>
[Tool]
public partial class ActionValueCondition : InputCondition
{
    /// <summary>The action whose value is compared.</summary>
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>How the value is compared.</summary>
    [Export] public ValueComparison Comparison { get; set; } = ValueComparison.Above;

    /// <summary>The level (the lower one for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>).</summary>
    [Export] public float Level { get; set; } = 0.5f;

    /// <summary>The upper level, for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>.</summary>
    [Export] public float UpperLevel { get; set; } = 1f;

    /// <summary>The field of a structured value to read (numeric actions: the whole value).</summary>
    [Export] public ValueField Field { get; set; } = ValueField.Primary;

    /// <summary>Which component to read (0 X … 3 W); −1: the magnitude.</summary>
    [Export(PropertyHint.Range, "-1,3,1")] public int Component { get; set; } = -1;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (Action == null || context.Player == null) return false;
        context.Player.GetPhaseThisTick(Action);
        var field = context.Player.GetValue(Action).GetField(Field);
        float v = Component is >= 0 and <= 3 ? field[Component] : field.Length();
        return Comparison switch
        {
            ValueComparison.Below => v <= Level,
            ValueComparison.Between => v >= Level && v <= UpperLevel,
            ValueComparison.Outside => v < Level || v > UpperLevel,
            _ => v >= Level,
        };
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => Action != null;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Action != null) into.Add(Action);
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        string what = Component is >= 0 and <= 3 ? $"{NameOf(Action)}.{"xyzw"[Component]}" : NameOf(Action);
        return Comparison switch
        {
            ValueComparison.Below => $"{what} ≤ {Level:0.###}",
            ValueComparison.Between => $"{what} in {Level:0.###}…{UpperLevel:0.###}",
            ValueComparison.Outside => $"{what} outside {Level:0.###}…{UpperLevel:0.###}",
            _ => $"{what} ≥ {Level:0.###}",
        };
    }
}
