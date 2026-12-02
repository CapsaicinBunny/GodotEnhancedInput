#if TOOLS
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Graph tab's graph: Godot's <see cref="GraphEdit"/>, plus wires it draws itself. Godot's own wires only leave a
/// node's sides, so the action graph's wires — between the bottom of the action's node and the top of each binding's
/// node — are drawn here, under the nodes, following them as they move, scroll and zoom. They show ownership, not
/// order: each binding is a source of the action's input, so the arrows point from the binding up into the action.
/// Godot's wires (a macro's events, a step graph) curve across as usual.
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
        float width = Mathf.Max(1.25f, 2f * Zoom);
        float port = Mathf.Max(3.5f, 5f * Zoom);
        foreach (var (from, to, index, count, colour) in DropWires)
        {
            if (!IsInstanceValid(from) || !IsInstanceValid(to) || !from.Visible || !to.Visible) continue;
            var a = Placed(from);
            var b = Placed(to);
            var start = new Vector2(a.Position.X + a.Size.X * (index + 1) / (count + 1), a.End.Y);
            var end = new Vector2(b.Position.X + b.Size.X / 2, b.Position.Y);
            float reach = Mathf.Max(30f * Zoom, Mathf.Abs(end.Y - start.Y) * 0.5f);
            var line = Curve(start, start + new Vector2(0, reach), end - new Vector2(0, reach), end);
            DrawPolyline(line, colour, width, true);
            // The binding feeds the action: the wire leaves the binding's port and points into the action, with a
            // chevron halfway along saying which way it goes. Only the arrows say so; the layout stays as it is.
            Port(end, port, colour);
            int mid = line.Length / 2;
            Chevron(line[mid], (line[mid - 1] - line[mid + 1]).Normalized(), port * 1.1f, colour, width);
            Arrowhead(start, Vector2.Up, port * 1.6f, colour);
        }
    }

    // A filled arrowhead whose tip touches a node's edge, pointing along `direction`.
    private void Arrowhead(Vector2 tip, Vector2 direction, float size, Color colour)
    {
        var side = new Vector2(-direction.Y, direction.X) * size * 0.6f;
        var back = tip - direction * size;
        DrawColoredPolygon(new[] { tip, back + side, back - side }, colour);
    }

    // An open chevron on a wire, pointing along `direction`.
    private void Chevron(Vector2 at, Vector2 direction, float size, Color colour, float width)
    {
        if (direction == Vector2.Zero) return;
        var side = new Vector2(-direction.Y, direction.X) * size * 0.75f;
        var tip = at + direction * size * 0.5f;
        var back = at - direction * size * 0.5f;
        DrawPolyline(new[] { back + side, tip, back - side }, colour, width, true);
    }

    // A flow port: a ring in the wire's colour around a filled dot, on the node's edge.
    private void Port(Vector2 at, float radius, Color colour)
    {
        DrawCircle(at, radius + 1.5f, new Color(0.137f, 0.137f, 0.145f));
        DrawArc(at, radius, 0, Mathf.Tau, 24, colour, Mathf.Max(1.25f, radius * 0.35f), true);
        DrawCircle(at, radius * 0.45f, colour);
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
