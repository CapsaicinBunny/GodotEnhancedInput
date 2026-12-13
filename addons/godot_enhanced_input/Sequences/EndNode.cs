using Godot;

namespace GodotEnhancedInput;

/// <summary>Where a sequence is complete: its action fires, and the sequence starts over.</summary>
[Tool]
[BuiltInStage("Events", "Done: the macro's action fires.")]
public partial class EndNode : SequenceNode
{
    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool IsInstant => true;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Done;

    /// <inheritdoc/>
    public override string Describe() => "Done: the action fires";
}
