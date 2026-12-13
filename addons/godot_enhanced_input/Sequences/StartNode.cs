using Godot;

namespace GodotEnhancedInput;

/// <summary>Where a sequence begins. Every sequence has one; the nodes linked from it are the first inputs.</summary>
[Tool]
[BuiltInStage("Events", "Where the sequence begins.")]
public partial class StartNode : SequenceNode
{
    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool IsInstant => true;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Done;

    /// <inheritdoc/>
    public override string Describe() => "Start";
}
