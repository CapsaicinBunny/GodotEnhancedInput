using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>True while an <see cref="ActionValueKind.Enum"/> action's option is a given one: "fire mode is burst".</summary>
[Tool]
[BuiltInStage]
public partial class OptionCondition : InputCondition
{
    /// <summary>The Enum action.</summary>
    [Help("The Enum action (a fire mode, a gear, a stance).")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The option's id.</summary>
    [Help("The id of the option it must have.")]
    [Export] public string Option { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (Action == null || context.Player == null) return false;
        context.Player.GetPhaseThisTick(Action);
        return context.Player.ReadOptionId(Action) == Option;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Action != null) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Action != null) into.Add(Action);
    }

    /// <inheritdoc/>
    public override string Describe() => $"{NameOf(Action)} is {(string.IsNullOrEmpty(Option) ? "(no option)" : Option)}";
}
