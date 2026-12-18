#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A response curve drawn on a small grid, in the style of node editors' curve fields: the identity diagonal faint, the
/// curve in its colour. As a preview (<see cref="Preview"/>) it shows what a shaping modifier does to an input from 0 to
/// 1, one line per axis that differs. As an editor (<see cref="Editor"/>) it edits a Godot <see cref="Curve"/>: drag a
/// point, click empty space to add one, right-click a point to remove it. An edit works on a copy, handed over on release
/// so it is one undo step.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class CurveView : Control
{
    private const int Samples = 48;

    /// <summary>Sampled lines (Samples+1 values over the domain) and their colours.</summary>
    public readonly List<(float[] Values, Color Colour)> Lines = new();

    /// <summary>The input range drawn (left to right).</summary>
    public Vector2 Domain = new(0, 1);

    /// <summary>The output range drawn (bottom to top).</summary>
    public Vector2 Range = new(0, 1);

    /// <summary>The curve edited, or null for a preview.</summary>
    public Curve Curve;

    /// <summary>Called with the edited copy when a point is released, added or removed.</summary>
    public Action<Curve> Committed;

    /// <summary>The colour of the edited curve.</summary>
    public Color Colour = new(0.45f, 0.85f, 0.45f);

    private Curve _working;
    private int _dragged = -1;
    private int _hovered = -1;

    private static readonly Color Back = new(0.105f, 0.105f, 0.11f);
    private static readonly Color Grid = new(1, 1, 1, 0.06f);
    private static readonly Color Diagonal = new(1, 1, 1, 0.14f);
    private static readonly Color Edge = new(0.06f, 0.06f, 0.065f);

    /// <summary>The line colours of X, Y and Z when they differ.</summary>
    public static readonly Color[] AxisColours = { new(0.93f, 0.42f, 0.42f), new(0.5f, 0.85f, 0.45f), new(0.45f, 0.62f, 0.98f) };

    /// <summary>
    /// What a shaping modifier does to an input from 0 to 1 (its response), or null when it has none to draw: only modifiers
    /// whose output depends on the input alone (curves, dead zones, remaps, clamps, steps).
    /// </summary>
    public static CurveView Preview(InputModifier modifier, ActionValueKind kind, Color colour, float height)
    {
        if (modifier is not (CurveModifier or DeadzoneModifier or AntiDeadzoneModifier or RemapModifier or ClampModifier or QuantizeModifier))
            return null;
        int axes = kind switch { ActionValueKind.Axis2D => 2, ActionValueKind.Axis3D or ActionValueKind.Axis4D => 3, _ => 1 };
        var view = new CurveView { CustomMinimumSize = new Vector2(0, height), MouseFilter = MouseFilterEnum.Pass };
        float low = 0, high = 1;
        var lines = new List<float[]>();
        try
        {
            for (int a = 0; a < axes; a++)
            {
                var context = new ModifierContext(a == 0 ? ActionValueKind.Axis1D : a == 1 ? ActionValueKind.Axis2D : ActionValueKind.Axis3D, 0, null, new ModifierMemory());
                var values = new float[Samples + 1];
                for (int i = 0; i <= Samples; i++)
                {
                    float x = i / (float)Samples;
                    var input = Vector3.Zero;
                    input[a] = x;
                    float y = modifier.Apply(new Vector4(input.X, input.Y, input.Z, 0f), context)[a];
                    if (!float.IsFinite(y)) y = 0;
                    values[i] = y;
                    low = Mathf.Min(low, y);
                    high = Mathf.Max(high, y);
                }
                lines.Add(values);
            }
        }
        catch (Exception)
        {
            return null;
        }
        // One line when the axes respond alike; one per axis, in X/Y/Z colours, when they differ.
        bool alike = true;
        for (int a = 1; a < lines.Count && alike; a++)
            for (int i = 0; i <= Samples && alike; i++)
                if (Mathf.Abs(lines[a][i] - lines[0][i]) > 0.001f) alike = false;
        if (alike) view.Lines.Add((lines[0], colour));
        else for (int a = 0; a < lines.Count; a++) view.Lines.Add((lines[a], AxisColours[a]));
        view.Range = new Vector2(low, high);
        view.TooltipText = alike ? "Its response: input 0 to 1, left to right" : "Its response per axis (X red, Y green, Z blue): input 0 to 1, left to right";
        return view;
    }

    /// <summary>An editor for a curve; <paramref name="committed"/> gets the edited copy.</summary>
    public static CurveView Editor(Curve curve, Color colour, float height, Action<Curve> committed)
    {
        var view = new CurveView
        {
            Curve = curve, Colour = colour, Committed = committed, CustomMinimumSize = new Vector2(0, height),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseDefaultCursorShape = CursorShape.Cross,
            TooltipText = "Drag a point to move it, click to add one, right-click a point to remove it",
        };
        view.Domain = new Vector2(curve.MinDomain, curve.MaxDomain);
        view.Range = new Vector2(curve.MinValue, curve.MaxValue);
        return view;
    }

    /// <summary>A straight curve from (0, 0) to (1, 1), or one of the presets: "linear", "ease in", "ease out", "smooth".</summary>
    public static Curve Made(string preset)
    {
        var curve = new Curve();
        switch (preset)
        {
            case "ease in":
                curve.AddPoint(new Vector2(0, 0), 0, 0);
                curve.AddPoint(new Vector2(1, 1), 2, 0);
                break;
            case "ease out":
                curve.AddPoint(new Vector2(0, 0), 0, 2);
                curve.AddPoint(new Vector2(1, 1), 0, 0);
                break;
            case "smooth":
                curve.AddPoint(new Vector2(0, 0), 0, 0);
                curve.AddPoint(new Vector2(1, 1), 0, 0);
                break;
            default:
                curve.AddPoint(new Vector2(0, 0), 0, 0, Curve.TangentMode.Linear, Curve.TangentMode.Linear);
                curve.AddPoint(new Vector2(1, 1), 0, 0, Curve.TangentMode.Linear, Curve.TangentMode.Linear);
                break;
        }
        return curve;
    }

    private Curve Shown => _working ?? Curve;

    private Rect2 Plot => new(new Vector2(4, 4), Size - new Vector2(8, 8));

    private Vector2 ToScreen(Vector2 p)
    {
        var plot = Plot;
        float u = Domain.Y > Domain.X ? (p.X - Domain.X) / (Domain.Y - Domain.X) : 0;
        float v = Range.Y > Range.X ? (p.Y - Range.X) / (Range.Y - Range.X) : 0;
        return new Vector2(plot.Position.X + u * plot.Size.X, plot.End.Y - v * plot.Size.Y);
    }

    private Vector2 FromScreen(Vector2 s)
    {
        var plot = Plot;
        float u = Mathf.Clamp((s.X - plot.Position.X) / Mathf.Max(1, plot.Size.X), 0, 1);
        float v = Mathf.Clamp((plot.End.Y - s.Y) / Mathf.Max(1, plot.Size.Y), 0, 1);
        return new Vector2(Mathf.Lerp(Domain.X, Domain.Y, u), Mathf.Lerp(Range.X, Range.Y, v));
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var plot = Plot;
        var whole = new StyleBoxFlat { BgColor = Back, BorderColor = Edge };
        whole.SetBorderWidthAll(1);
        whole.SetCornerRadiusAll(3);
        DrawStyleBox(whole, new Rect2(Vector2.Zero, Size));
        for (int i = 1; i < 4; i++)
        {
            float x = plot.Position.X + plot.Size.X * i / 4, y = plot.Position.Y + plot.Size.Y * i / 4;
            DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), Grid);
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), Grid);
        }
        if (Range.X < 0 && Range.Y > 0) DrawLine(ToScreen(new Vector2(Domain.X, 0)), ToScreen(new Vector2(Domain.Y, 0)), Diagonal);
        DrawDashedLine(ToScreen(new Vector2(Domain.X, Domain.X)), ToScreen(new Vector2(Domain.Y, Domain.Y)), Diagonal, 1, 3);

        var points = new Vector2[Samples + 1];
        foreach (var (values, colour) in Lines)
        {
            for (int i = 0; i <= Samples; i++)
                points[i] = ToScreen(new Vector2(Mathf.Lerp(Domain.X, Domain.Y, i / (float)Samples), Mathf.Clamp(values[i], Range.X, Range.Y)));
            DrawPolyline(points, colour, 2f, true);
        }

        var curve = Shown;
        if (curve == null) return;
        for (int i = 0; i <= Samples; i++)
        {
            float x = Mathf.Lerp(Domain.X, Domain.Y, i / (float)Samples);
            points[i] = ToScreen(new Vector2(x, Mathf.Clamp(curve.Sample(x), Range.X, Range.Y)));
        }
        DrawPolyline(points, Colour, 2f, true);
        for (int i = 0; i < curve.PointCount; i++)
        {
            var at = ToScreen(curve.GetPointPosition(i));
            bool hot = i == _dragged || (i == _hovered && _dragged < 0);
            DrawCircle(at, hot ? 5f : 4f, Back);
            DrawCircle(at, hot ? 4f : 3f, hot ? Colors.White : Colour);
        }
        int shown = _dragged >= 0 ? _dragged : _hovered;
        if (shown >= 0 && shown < curve.PointCount)
        {
            var p = curve.GetPointPosition(shown);
            var font = GetThemeDefaultFont();
            int size = Mathf.Max(9, GetThemeDefaultFontSize() - 3);
            DrawString(font, plot.Position + new Vector2(4, size + 2), $"x {Fmt.Num(p.X, Fmt.Fixed2)}   y {Fmt.Num(p.Y, Fmt.Fixed2)}", HorizontalAlignment.Left, -1, size, new Color(1, 1, 1, 0.75f));
        }
    }

    private int PointAt(Vector2 at)
    {
        var curve = Shown;
        if (curve == null) return -1;
        int best = -1;
        float nearest = 8f;
        for (int i = 0; i < curve.PointCount; i++)
        {
            float d = ToScreen(curve.GetPointPosition(i)).DistanceTo(at);
            if (d < nearest) { nearest = d; best = i; }
        }
        return best;
    }

    /// <inheritdoc/>
    public override void _GuiInput(InputEvent e)
    {
        if (Curve == null) return;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press:
            {
                _working = (Curve)Curve.Duplicate();
                _dragged = PointAt(press.Position);
                if (_dragged < 0)
                {
                    // A new point on the curve keeps its shape: its tangent is the curve's slope there.
                    var p = FromScreen(press.Position);
                    float step = (Domain.Y - Domain.X) / 100f;
                    float slope = (_working.Sample(p.X + step) - _working.Sample(p.X - step)) / (2 * step);
                    _dragged = _working.AddPoint(p, slope, slope);
                }
                QueueRedraw();
                AcceptEvent();
                break;
            }
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                if (_working != null)
                {
                    var done = _working;
                    _dragged = -1;
                    _working = null;
                    Committed?.Invoke(done);
                }
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } press:
            {
                int at = PointAt(press.Position);
                if (at >= 0 && Curve.PointCount > 2)
                {
                    var copy = (Curve)Curve.Duplicate();
                    copy.RemovePoint(at);
                    Committed?.Invoke(copy);
                }
                AcceptEvent();
                break;
            }
            case InputEventMouseMotion motion:
                if (_working != null && _dragged >= 0)
                {
                    var p = FromScreen(motion.Position);
                    _dragged = _working.SetPointOffset(_dragged, p.X);
                    _working.SetPointValue(_dragged, p.Y);
                    QueueRedraw();
                    AcceptEvent();
                }
                else
                {
                    int over = PointAt(motion.Position);
                    if (over != _hovered) { _hovered = over; QueueRedraw(); }
                }
                break;
        }
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit && _hovered >= 0) { _hovered = -1; QueueRedraw(); }
    }
}
#endif
