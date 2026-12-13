using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// True while a user setting is on (a flag) or within a range: "precision mode on" (an accessibility option),
/// "sensitivity at least 1.5". See <see cref="InputUserSettings.GetValue"/>.
/// </summary>
[Tool]
[BuiltInStage("Player", "A player setting or flag (precision mode on).")]
public partial class SettingCondition : InputCondition
{
    /// <summary>The setting's name.</summary>
    [Help("The player setting's name, from the player's profile or the config's default settings.")]
    [Export] public string Setting { get; set; } = string.Empty;

    /// <summary>How the setting is compared; <see cref="ValueComparison.Above"/> with a level of 1 reads a flag.</summary>
    [Help("Above or Below one level; Between or Outside the range from Level to Upper Level.")]
    [Export] public ValueComparison Comparison { get; set; } = ValueComparison.Above;

    /// <summary>The level (1: a flag that is on).</summary>
    [Help("The level to compare with. Above with 1: a flag that is on.")]
    [Export] public float Level { get; set; } = 1f;

    /// <summary>The upper level, for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>.</summary>
    [Help("The upper end of the range, for Between and Outside.")]
    [Export] public float UpperLevel { get; set; } = 1f;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (context.Player == null || string.IsNullOrEmpty(Setting)) return false;
        double v = context.Player.GetSetting(Setting, 0);
        return ActionConditions.Compare(v, Comparison, Level, UpperLevel);
    }

    /// <inheritdoc/>
    public override string Describe() => string.IsNullOrEmpty(Setting) ? "(no setting)" : Comparison == ValueComparison.Above && Level == 1f ? $"{Setting} on" : string.Create(CultureInfo.InvariantCulture, $"{Setting} {Comparison} {Level:0.###}");
}
