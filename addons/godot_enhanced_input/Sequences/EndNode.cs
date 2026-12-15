using Godot;

namespace GodotEnhancedInput;

/// <summary>Where a sequence is complete: its action fires, and the sequence starts over.</summary>
[Tool]
[BuiltInStage]
public partial class EndNode : SequenceNode
{
    /// <inheritdoc/>
    internal override bool IsInstant => true;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Done;

    /// <inheritdoc/>
    public override string Describe() => "Done: the action fires";
}
