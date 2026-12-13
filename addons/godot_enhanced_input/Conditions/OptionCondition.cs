using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>True while an <see cref="ActionValueKind.Enum"/> action's option is a given one: "fire mode is burst".</summary>
[Tool]
[BuiltInStage("Other actions", "An Enum action has an option (fire mode is burst).")]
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
        if (ActionConditions.Evaluated(context, Action) is not { } player) return false;
        return player.ReadOptionId(Action) == Option;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe() => $"{NameOf(Action)} is {(string.IsNullOrEmpty(Option) ? "(no option)" : Option)}";
}
