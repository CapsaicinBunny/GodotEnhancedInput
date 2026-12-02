#if TOOLS
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Graph tab's graph: Godot's <see cref="GraphEdit"/>, plus wires it draws itself. Godot's own wires only leave a
/// node's sides, so the action graph's wires — from the bottom of the action's node down into the top of each binding's
/// node — are drawn here, under the nodes, following them as they move, scroll and zoom. Godot's wires (a macro's
/// events, a step graph) curve across as usual.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ActionGraphEdit : GraphEdit
{
    /// <summary>Whether the drop wires are drawn (the action graph).</summary>
    public bool VerticalWires { get; set; }

    /// <summary>The wires drawn here: from the bottom of <c>From</c> (spread by <c>Index</c> of <c>Count</c>) to the top of <c>To</c>, in <c>Colour</c>.</summary>
    public readonly List<(GraphNode From, GraphNode To, int Index, int Count, Color Colour)> DropWires = new();

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        // Nodes move, scroll and zoom without telling the graph's own drawing: redraw while there are wires to follow.
        if (VerticalWires && DropWires.Count > 0 && IsVisibleInTree()) QueueRedraw();
    }

    // Where a node is drawn, in the graph's own coordinates (elements are placed and scaled by the graph).
    private static Rect2 Placed(GraphNode node) => new(node.Position, node.Size * node.Scale);

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (!VerticalWires) return;
        float width = Mathf.Max(1.5f, 3f * Zoom);
        foreach (var (from, to, index, count, colour) in DropWires)
        {
            if (!IsInstanceValid(from) || !IsInstanceValid(to) || !from.Visible || !to.Visible) continue;
            var a = Placed(from);
            var b = Placed(to);
            var start = new Vector2(a.Position.X + a.Size.X * (index + 1) / (count + 1), a.End.Y);
            var end = new Vector2(b.Position.X + b.Size.X / 2, b.Position.Y);
            float reach = Mathf.Max(30f * Zoom, Mathf.Abs(end.Y - start.Y) * 0.5f);
            DrawPolyline(Curve(start, start + new Vector2(0, reach), end - new Vector2(0, reach), end), colour, width, true);
            DrawCircle(start, width * 1.6f, colour);
            DrawCircle(end, width * 1.6f, colour);
        }
    }

    /// <inheritdoc/>
    public override Vector2[] _GetConnectionLine(Vector2 fromPosition, Vector2 toPosition)
    {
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
