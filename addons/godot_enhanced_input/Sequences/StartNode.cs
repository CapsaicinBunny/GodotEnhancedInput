using Godot;

namespace GodotEnhancedInput;

/// <summary>Where a sequence begins. Every sequence has one; the nodes linked from it are the first inputs.</summary>
[Tool]
[BuiltInStage]
public partial class StartNode : SequenceNode
{
    /// <inheritdoc/>
    internal override bool IsInstant => true;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Done;

    /// <inheritdoc/>
    public override string Describe() => "Start";
}
