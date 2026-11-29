using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A scrolling graph of one to four values over time — triggers, pedals, a wheel, a gyroscope's three
/// axes — with each channel's current value, smallest and largest value seen and resting value. Used by the
/// editor dock and <see cref="CalibrationWizard"/>; feed it with <see cref="Add"/>.
/// </summary>
[Tool]
[GlobalClass]
public partial class AxisHistoryPlot : Control
{
    private readonly struct Point
    {
        public Point(double time, float value)
        {
            Time = time;
            Value = value;
        }

        public double Time { get; }
        public float Value { get; }
    }

    private sealed class Channel
    {
        public string Name = string.Empty;
        public Color Color;
        public readonly List<Point> Points = new();
        public float Min = float.MaxValue, Max = float.MinValue;
        public float? Rest;
    }

    private readonly List<Channel> _channels = new();
    private static readonly Color[] Palette =
    {
        new(0.2f, 0.6f, 1f), new(0.95f, 0.55f, 0.15f), new(0.3f, 0.8f, 0.4f), new(0.85f, 0.4f, 0.85f),
    };

    /// <summary>Seconds shown.</summary>
    [Export(PropertyHint.Range, "0.5,60,0.5,suffix:s")] public double WindowSeconds { get; set; } = 5.0;

    /// <summary>The value at the bottom of the graph.</summary>
    [Export] public float RangeMin { get; set; } = -1f;

    /// <summary>The value at the top of the graph.</summary>
    [Export] public float RangeMax { get; set; } = 1f;

    /// <summary>A heading.</summary>
    [Export] public string Title { get; set; } = string.Empty;

    /// <summary>Creates the plot.</summary>
    public AxisHistoryPlot()
    {
        CustomMinimumSize = new Vector2(240, 140);
        ClipContents = true;
    }

    /// <summary>How many channels are shown.</summary>
    public int ChannelCount => _channels.Count;

    /// <summary>Sets the channels shown (forgets their history).</summary>
    public void SetChannels(params string[] names)
    {
        _channels.Clear();
        for (int i = 0; i < names.Length && i < 4; i++) _channels.Add(new Channel { Name = names[i], Color = Palette[i] });
        QueueRedraw();
    }

    /// <summary>Forgets the history (keeps the channels).</summary>
    public void Clear()
    {
        foreach (var c in _channels)
        {
            c.Points.Clear();
            c.Min = float.MaxValue;
            c.Max = float.MinValue;
            c.Rest = null;
        }
        QueueRedraw();
    }

    /// <summary>Marks a channel's resting value (a dashed line), or clears it with null.</summary>
    public void SetRest(int channel, float? value)
    {
        if (channel >= 0 && channel < _channels.Count) _channels[channel].Rest = value;
    }

    /// <summary>Adds a value of a channel at a time (seconds).</summary>
    public void Add(int channel, float value, double time)
    {
        if (channel < 0 || channel >= _channels.Count) return;
        var c = _channels[channel];
        c.Points.Add(new Point(time, value));
        c.Min = Mathf.Min(c.Min, value);
        c.Max = Mathf.Max(c.Max, value);
        int drop = 0;
        while (drop < c.Points.Count - 2 && c.Points[drop + 1].Time < time - WindowSeconds) drop++;
        if (drop > 0) c.Points.RemoveRange(0, drop);
    }

    /// <summary>Adds a value to every channel at once (components in channel order).</summary>
    public void Add(Vector4 values, double time)
    {
        for (int i = 0; i < _channels.Count; i++) Add(i, values[i], time);
    }

    /// <summary>The smallest and largest value a channel showed since the last <see cref="Clear"/>.</summary>
    public (float Min, float Max) RangeOf(int channel) => channel >= 0 && channel < _channels.Count ? (_channels[channel].Min, _channels[channel].Max) : (0f, 0f);

    /// <summary>The points of a channel within the window (for tests and tools).</summary>
    public int PointCount(int channel) => channel >= 0 && channel < _channels.Count ? _channels[channel].Points.Count : 0;

    private static string F(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int fontSize = GetThemeDefaultFontSize() - 1;
        var size = Size;
        var text = new Color(0.85f, 0.85f, 0.85f);
        var dim = new Color(0.6f, 0.6f, 0.6f, 0.4f);
        const float legendWidth = 190f;
        float top = string.IsNullOrEmpty(Title) ? 4f : fontSize + 8f;
        var plot = new Rect2(4, top, Mathf.Max(20f, size.X - legendWidth - 12f), Mathf.Max(20f, size.Y - top - 4f));
        if (!string.IsNullOrEmpty(Title)) DrawString(font, new Vector2(4, fontSize + 2), Title, HorizontalAlignment.Left, -1, fontSize + 1, text);
        DrawRect(plot, new Color(0, 0, 0, 0.25f));
        float span = Mathf.Max(1e-4f, RangeMax - RangeMin);
        float YOf(float v) => plot.End.Y - (Mathf.Clamp(v, RangeMin, RangeMax) - RangeMin) / span * plot.Size.Y;
        if (RangeMin < 0f && RangeMax > 0f) DrawLine(new Vector2(plot.Position.X, YOf(0f)), new Vector2(plot.End.X, YOf(0f)), dim);

        double now = double.MinValue;
        foreach (var c in _channels)
            if (c.Points.Count > 0) now = Math.Max(now, c.Points[^1].Time);
        if (now == double.MinValue) now = 0;
        float XOf(double t) => plot.End.X - (float)((now - t) / WindowSeconds) * plot.Size.X;

        float legendY = top + fontSize;
        foreach (var c in _channels)
        {
            if (c.Rest is float rest)
                for (float x = plot.Position.X; x < plot.End.X; x += 10f)
                    DrawLine(new Vector2(x, YOf(rest)), new Vector2(Mathf.Min(x + 5f, plot.End.X), YOf(rest)), new Color(c.Color, 0.5f), 1f);
            for (int i = 1; i < c.Points.Count; i++)
            {
                var p0 = c.Points[i - 1];
                var p1 = c.Points[i];
                float x0 = Mathf.Max(plot.Position.X, XOf(p0.Time)), x1 = XOf(p1.Time);
                // A value holds until the next one (steps, not slopes: readings arrive as changes).
                DrawLine(new Vector2(x0, YOf(p0.Value)), new Vector2(x1, YOf(p0.Value)), c.Color, 1.5f);
                DrawLine(new Vector2(x1, YOf(p0.Value)), new Vector2(x1, YOf(p1.Value)), c.Color, 1.5f);
            }
            if (c.Points.Count > 0)
            {
                var last = c.Points[^1];
                DrawLine(new Vector2(XOf(last.Time), YOf(last.Value)), new Vector2(plot.End.X, YOf(last.Value)), c.Color, 1.5f);
            }

            string current = c.Points.Count > 0 ? F(c.Points[^1].Value) : "—";
            DrawString(font, new Vector2(plot.End.X + 8f, legendY), $"{c.Name} {current}", HorizontalAlignment.Left, legendWidth, fontSize, c.Color);
            legendY += fontSize + 2;
            string range = c.Min <= c.Max ? $"  {F(c.Min)} … {F(c.Max)}" : "  —";
            if (c.Rest is float restValue) range += $"  rest {F(restValue)}";
            DrawString(font, new Vector2(plot.End.X + 8f, legendY), range, HorizontalAlignment.Left, legendWidth, fontSize - 1, text);
            legendY += fontSize + 6;
        }
    }
}
