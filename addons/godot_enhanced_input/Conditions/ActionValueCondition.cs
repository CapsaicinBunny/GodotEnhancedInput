using System.Collections.Generic;
using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// Compares another action's value with a level: "Brake above 50 %", "stick tilted less than a third". Reads the
/// magnitude of a field (for numeric actions: of the whole value), or one component of it.
/// </summary>
[Tool]
[BuiltInStage("Other actions", "Another action's value, or one field of it, is above, below or between levels (Brake above 50 %, touch pressure above 0.75).")]
public partial class ActionValueCondition : InputCondition
{
    /// <summary>The action whose value is compared.</summary>
    [Help("The action whose value is compared.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>How the value is compared.</summary>
    [Help("Above or Below one level; Between or Outside the range from Level to Upper Level.")]
    [Export] public ValueComparison Comparison { get; set; } = ValueComparison.Above;

    /// <summary>The level (the lower one for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>).</summary>
    [Help("The level to compare with (the lower end for Between and Outside).")]
    [Export] public float Level { get; set; } = 0.5f;

    /// <summary>The upper level, for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>.</summary>
    [Help("The upper end of the range, for Between and Outside.")]
    [Export] public float UpperLevel { get; set; } = 1f;

    /// <summary>The field of a structured value to read (numeric actions: the whole value).</summary>
    [Help("For structured values (poses, contacts, pens): the field to read. Primary: the kind's main field.")]
    [Export] public ValueField Field { get; set; } = ValueField.Primary;

    /// <summary>Which component to read (0 X … 3 W); −1: the magnitude.</summary>
    [Help("Which part of the value to read: -1 its strength (a stick's length), 0 x, 1 y, 2 z, 3 w.")]
    [Export(PropertyHint.Range, "-1,3,1")] public int Component { get; set; } = -1;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (ActionConditions.Evaluated(context, Action) is not { } player) return false;
        var field = player.GetValue(Action).GetField(Field);
        float v = Component is >= 0 and <= 3 ? field[Component] : field.Length();
        return ActionConditions.Compare(v, Comparison, Level, UpperLevel);
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe()
    {
        string what = Component is >= 0 and <= 3 ? $"{NameOf(Action)}.{"xyzw"[Component]}" : NameOf(Action);
        return Comparison switch
        {
            ValueComparison.Below => string.Create(CultureInfo.InvariantCulture, $"{what} ≤ {Level:0.###}"),
            ValueComparison.Between => string.Create(CultureInfo.InvariantCulture, $"{what} in {Level:0.###}…{UpperLevel:0.###}"),
            ValueComparison.Outside => string.Create(CultureInfo.InvariantCulture, $"{what} outside {Level:0.###}…{UpperLevel:0.###}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{what} ≥ {Level:0.###}"),
        };
    }
}
