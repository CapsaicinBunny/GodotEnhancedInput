using Godot;

namespace GodotEnhancedInput;

/// <summary>True while a mapping context is active on the user: "the vehicle context is active".</summary>
[Tool]
[BuiltInStage("Player", "A mapping context is active (the vehicle context).")]
public partial class ContextCondition : InputCondition
{
    /// <summary>The context (when set, it wins over <see cref="ContextId"/>).</summary>
    [Help("The mapping context that must be active on the player.")]
    [Export] public EnhancedInputMappingContext Context { get; set; }

    /// <summary>The context's id or name, when it is not given as a resource (a configuration's context).</summary>
    [Help("Or the context's id or name, for one that is not a file here (Context wins when both are set).")]
    [Export(PropertyHint.PlaceholderText, EnhancedInputHints.ContextId)] public string ContextId { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        var player = context.Player;
        if (player == null) return false;
        var target = Context ?? (string.IsNullOrEmpty(ContextId) ? null : player.FindContext(ContextId));
        return target != null && player.HasContext(target);
    }

    /// <inheritdoc/>
    public override string Describe() => $"{(Context != null ? Context.Name : string.IsNullOrEmpty(ContextId) ? "(no context)" : ContextId)} active";
}
