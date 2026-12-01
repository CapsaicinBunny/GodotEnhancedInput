#if TOOLS
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Graph tab's graph: Godot's <see cref="GraphEdit"/>, drawing its wires itself. In the action graph the wires from the
/// action to its bindings drop from the bottom of the action's node into the top of each binding's node (Godot puts ports
/// on the sides only, so those wires leave their ports and are drawn between the nodes instead); other wires curve across.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ActionGraphEdit : GraphEdit
{
    /// <summary>Wires curve vertically (the action graph) instead of sideways (a step graph).</summary>
    public bool VerticalWires { get; set; }

    /// <summary>The action-to-binding wires: drawn from the bottom of <c>From</c> (spread by <c>Index</c> of <c>Count</c>) to the top of <c>To</c>.</summary>
    public readonly List<(GraphNode From, GraphNode To, int Index, int Count)> DropWires = new();

    // A node's rectangle in the space wires are drawn in (zoomed, before scrolling), or where it is on screen.
    private Rect2 Placed(GraphNode node, bool scrolled)
        => new(scrolled ? node.Position : node.PositionOffset * Zoom, node.Size * Zoom);

    /// <inheritdoc/>
    public override Vector2[] _GetConnectionLine(Vector2 fromPosition, Vector2 toPosition)
    {
        if (VerticalWires)
            foreach (var (from, to, index, count) in DropWires)
            {
                if (!IsInstanceValid(from) || !IsInstanceValid(to)) continue;
                foreach (bool scrolled in new[] { false, true })
                {
                    var a = Placed(from, scrolled).Grow(6);
                    var b = Placed(to, scrolled).Grow(6);
                    if (!a.HasPoint(fromPosition) || !b.HasPoint(toPosition)) continue;
                    var start = new Vector2(a.Position.X + a.Size.X * (index + 1) / (count + 1), a.End.Y - 6);
                    var end = new Vector2(b.Position.X + b.Size.X / 2, b.Position.Y + 6);
                    float reach = Mathf.Max(30f, (end.Y - start.Y) * 0.5f);
                    return Curve(start, start + new Vector2(0, reach), end - new Vector2(0, reach), end);
                }
            }
        float across = Mathf.Max(40f, Mathf.Abs(toPosition.X - fromPosition.X) * 0.5f);
        return Curve(fromPosition, fromPosition + new Vector2(across, 0), toPosition - new Vector2(across, 0), toPosition);
    }

    private static Vector2[] Curve(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
    {
        const int points = 32;
        var line = new Vector2[points + 1];
        for (int i = 0; i <= points; i++)
        {
            float t = i / (float)points, u = 1 - t;
            line[i] = u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
        }
        return line;
    }
}
#endif
