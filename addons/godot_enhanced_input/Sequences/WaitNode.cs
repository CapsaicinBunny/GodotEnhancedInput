using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>Waits for a time to pass ("wait 3 s"), then the sequence moves on.</summary>
[Tool]
[BuiltInStage("Timing", "Wait a time before the next step can count.")]
public partial class WaitNode : SequenceNode
{
    /// <summary>How long to wait.</summary>
    [Help("How long to wait before the next step can count.")]
    [Export(PropertyHint.Range, "0,30,0.01,or_greater,suffix:s")] public float Seconds { get; set; } = 1f;

    /// <summary>A wait.</summary>
    public static WaitNode For(float seconds) => new() { Seconds = seconds };

    /// <inheritdoc/>
    public override bool HasWindow => false;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
        => run.Elapsed + 1e-6 >= Seconds ? NodeResult.Done : NodeResult.Waiting;

    /// <inheritdoc/>
    public override string Describe() => string.Create(CultureInfo.InvariantCulture, $"Wait {Seconds:0.##} s");
}
