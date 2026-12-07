using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>A press captured while recording a sequence: what was pressed and when (seconds from the first).</summary>
public readonly struct RecordedPress
{
    /// <summary>A press.</summary>
    public RecordedPress(InputSource input, double at, Vector2 direction = default)
    {
        Input = input;
        At = at;
        Direction = direction;
    }

    /// <summary>The key, button or stick.</summary>
    public InputSource Input { get; }

    /// <summary>When, in seconds from the first press.</summary>
    public double At { get; }

    /// <summary>For a stick: the direction it was pushed (zero for buttons).</summary>
    public Vector2 Direction { get; }
}

/// <summary>Builds sequences from presses recorded while someone performed them.</summary>
public static class SequenceBuilder
{
    /// <summary>
    /// A chain of the recorded presses, each within a window around the gap it was performed with: from
    /// <c>gap × (1 − slack)</c> to <c>gap × (1 + slack) + 0.15 s</c>. Stick pushes become direction steps.
    /// </summary>
    public static InputSequence FromRecording(IReadOnlyList<RecordedPress> presses, float slack = 0.5f)
    {
        var steps = new List<SequenceNode>();
        for (int i = 0; i < (presses?.Count ?? 0); i++)
        {
            var press = presses[i];
            SequenceNode node = press.Direction != Vector2.Zero
                ? MotionNode.Of(press.Input, MotionKind.Direction, press.Direction.Normalized())
                : PressNode.Of(press.Input);
            if (i > 0)
            {
                double gap = press.At - presses[i - 1].At;
                node.MinSeconds = (float)System.Math.Max(0, gap * (1 - slack));
                node.MaxSeconds = (float)(gap * (1 + slack) + 0.15);
            }
            steps.Add(node);
        }
        return InputSequence.Chain(steps.ToArray());
    }
}
