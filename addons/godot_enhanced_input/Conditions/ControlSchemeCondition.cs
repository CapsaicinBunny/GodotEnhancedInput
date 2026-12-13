using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True while the player's control scheme is a given one — "keyboard and mouse", "gamepad" — that is, while that
/// <see cref="InputControlScheme"/> is active (a configuration's control schemes become the player's modes).
/// </summary>
[Tool]
[BuiltInStage]
public partial class ControlSchemeCondition : InputCondition
{
    /// <summary>The control scheme's (input mode's) id or name.</summary>
    [Help("The control scheme (input mode) that must be active, by id or name: \"gamepad\", \"keyboard_mouse\".")]
    [Export] public string Scheme { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        var mode = context.Player?.ActiveMode;
        return mode != null && !string.IsNullOrEmpty(Scheme) && (mode.Id == Scheme || mode.Name == Scheme);
    }

    /// <inheritdoc/>
    public override string Describe() => $"scheme {(string.IsNullOrEmpty(Scheme) ? "(none)" : Scheme)}";
}
