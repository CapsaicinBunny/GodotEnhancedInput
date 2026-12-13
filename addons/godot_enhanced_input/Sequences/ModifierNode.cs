using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A modifier in a sequence's graph: wired into a step's value (<see cref="InputSequence.ValueLinks"/>), it changes
/// what that step reads — a deadzone on a stick before a rotation, an inverted axis, a scale. Several chain: the one
/// furthest from the step runs first. It is not a step: the sequence never waits on it.
/// </summary>
[Tool]
[BuiltInStage("Inputs", "A modifier wired into a step's value: a deadzone, an inverted axis, a scale.")]
public partial class ModifierNode : SequenceNode
{
    /// <summary>The modifier (any; ones that cannot apply to the step's value are skipped).</summary>
    [Help("The modifier applied to the value of the step it is wired into.")]
    [Export] public InputModifier Modifier { get; set; }

    /// <summary>A node for a modifier.</summary>
    public static ModifierNode Of(InputModifier modifier) => new() { Modifier = modifier };

    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool IsStep => false;

    /// <inheritdoc/>
    public override bool HasWindow => false;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Waiting;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => Modifier != null && Modifier.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) { }

    /// <inheritdoc/>
    public override string Describe() => Modifier == null ? "(no modifier)" : BindingEditing.ShortName(Modifier);

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(Only), true);
    }
}
