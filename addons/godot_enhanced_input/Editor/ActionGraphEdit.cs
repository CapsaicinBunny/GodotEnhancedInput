#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Graph tab's graph: Godot's <see cref="GraphEdit"/>, drawing its wires itself so the action graph's run down — from
/// the action on top into the bindings below — while a macro's step graph keeps left-to-right wires.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ActionGraphEdit : GraphEdit
{
    /// <summary>Wires leave and arrive vertically (the action graph) instead of sideways (a step graph).</summary>
    public bool VerticalWires { get; set; }

    /// <inheritdoc/>
    public override Vector2[] _GetConnectionLine(Vector2 fromPosition, Vector2 toPosition)
    {
        // A cubic curve whose ends point down (or across), sampled finely enough to look smooth at any zoom.
        Vector2 start, end;
        if (VerticalWires)
        {
            float reach = Mathf.Max(40f, Mathf.Abs(toPosition.Y - fromPosition.Y) * 0.5f);
            start = fromPosition + new Vector2(0, reach);
            end = toPosition - new Vector2(0, reach);
        }
        else
        {
            float reach = Mathf.Max(40f, Mathf.Abs(toPosition.X - fromPosition.X) * 0.5f);
            start = fromPosition + new Vector2(reach, 0);
            end = toPosition - new Vector2(reach, 0);
        }
        const int points = 32;
        var line = new Vector2[points + 1];
        for (int i = 0; i <= points; i++)
        {
            float t = i / (float)points, u = 1 - t;
            line[i] = u * u * u * fromPosition + 3 * u * u * t * start + 3 * u * t * t * end + t * t * t * toPosition;
        }
        return line;
    }
}
#endif
