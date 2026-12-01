using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True while a player setting is on (a flag) or within a range: "precision mode on" (an accessibility option),
/// "sensitivity at least 1.5". See <see cref="InputPlayer.GetSetting"/>.
/// </summary>
[Tool]
public partial class SettingCondition : InputCondition
{
    /// <summary>The setting's name.</summary>
    [Export] public string Setting { get; set; } = string.Empty;

    /// <summary>How the setting is compared; <see cref="ValueComparison.Above"/> with a level of 1 reads a flag.</summary>
    [Export] public ValueComparison Comparison { get; set; } = ValueComparison.Above;

    /// <summary>The level (1: a flag that is on).</summary>
    [Export] public float Level { get; set; } = 1f;

    /// <summary>The upper level, for <see cref="ValueComparison.Between"/> and <see cref="ValueComparison.Outside"/>.</summary>
    [Export] public float UpperLevel { get; set; } = 1f;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (context.Player == null || string.IsNullOrEmpty(Setting)) return false;
        double v = context.Player.GetSetting(Setting, 0);
        return Comparison switch
        {
            ValueComparison.Below => v <= Level,
            ValueComparison.Between => v >= Level && v <= UpperLevel,
            ValueComparison.Outside => v < Level || v > UpperLevel,
            _ => v >= Level,
        };
    }

    /// <inheritdoc/>
    public override string Describe() => string.IsNullOrEmpty(Setting) ? "(no setting)" : Comparison == ValueComparison.Above && Level == 1f ? $"{Setting} on" : $"{Setting} {Comparison} {Level:0.###}";
}
