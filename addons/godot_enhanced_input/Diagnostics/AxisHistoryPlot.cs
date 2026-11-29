using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A scrolling graph of one to four values over time — stick axes, triggers, pedals, a wheel, a gyroscope's or
/// accelerometer's three axes, mouse movement — with a value scale, a time axis, a readout of every channel
/// under the mouse, and per channel its current value, range, mean, standard deviation and the rate samples
/// arrived at. Used by <see cref="InputScopeView"/>, the editor dock and <see cref="CalibrationWizard"/>;
/// feed it with <see cref="Add(int, float, double)"/>.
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
        public long Count, Arrivals;
        public double Mean, M2, First, Last = double.NegativeInfinity;
    }

    private readonly List<Channel> _channels = new();
    private float _hoverX = -1f;
    private double _pausedAt = double.NaN;
    private static readonly Color[] Palette =
    {
        new(0.2f, 0.6f, 1f), new(0.95f, 0.55f, 0.15f), new(0.3f, 0.8f, 0.4f), new(0.85f, 0.4f, 0.85f),
    };

    /// <summary>Seconds shown.</summary>
    [Export(PropertyHint.Range, "0.5,120,0.5,suffix:s")] public double WindowSeconds { get; set; } = 5.0;

    /// <summary>The value at the bottom of the graph (unless <see cref="AutoRange"/>).</summary>
    [Export] public float RangeMin { get; set; } = -1f;

    /// <summary>The value at the top of the graph (unless <see cref="AutoRange"/>).</summary>
    [Export] public float RangeMax { get; set; } = 1f;

    /// <summary>Fit the value scale to what is in the window (for pixels, m/s², rad/s), keeping zero in view.</summary>
    [Export] public bool AutoRange { get; set; }

    /// <summary>A heading.</summary>
    [Export] public string Title { get; set; } = string.Empty;

    /// <summary>The unit shown with values ("rad/s", "px").</summary>
    [Export] public string Unit { get; set; } = string.Empty;

    /// <summary>Show the per-channel statistics next to the graph.</summary>
    [Export] public bool ShowStats { get; set; } = true;

    /// <summary>Stop scrolling (new values are still kept); the graph stays on the moment it was paused.</summary>
    public bool Paused
    {
        get => !double.IsNaN(_pausedAt);
        set
        {
            _pausedAt = value ? Now() : double.NaN;
            QueueRedraw();
        }
    }

    /// <summary>Creates the plot.</summary>
    public AxisHistoryPlot()
    {
        CustomMinimumSize = new Vector2(280, 150);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Pass;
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

    /// <summary>Forgets the history and statistics (keeps the channels).</summary>
    public void Clear()
    {
        foreach (var c in _channels)
        {
            c.Points.Clear();
            c.Min = float.MaxValue;
            c.Max = float.MinValue;
            c.Rest = null;
            c.Count = c.Arrivals = 0;
            c.Mean = c.M2 = c.First = 0;
            c.Last = double.NegativeInfinity;
        }
        _pausedAt = double.NaN;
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
        if (c.Count == 0) { c.First = time; c.Arrivals = 1; }
        else if (time > c.Last) c.Arrivals++;
        c.Last = Math.Max(c.Last, time);
        c.Count++;
        double d = value - c.Mean;
        c.Mean += d / c.Count;
        c.M2 += d * (value - c.Mean);
        // Keep the window (and, while paused, everything after the pause plus the paused window).
        double keepFrom = (Paused ? Math.Min(time, _pausedAt) : time) - WindowSeconds;
        int drop = 0;
        while (drop < c.Points.Count - 2 && c.Points[drop + 1].Time < keepFrom) drop++;
        if (drop > 0) c.Points.RemoveRange(0, drop);
    }

    /// <summary>Adds a value to every channel at once (components in channel order).</summary>
    public void Add(Vector4 values, double time)
    {
        for (int i = 0; i < _channels.Count; i++) Add(i, values[i], time);
    }

    /// <summary>The smallest and largest value a channel showed since the last <see cref="Clear"/>.</summary>
    public (float Min, float Max) RangeOf(int channel) => channel >= 0 && channel < _channels.Count ? (_channels[channel].Min, _channels[channel].Max) : (0f, 0f);

    /// <summary>A channel's mean, standard deviation, sample count and arrival rate (per second) since the last <see cref="Clear"/>.</summary>
    public (double Mean, double StdDev, long Count, double Rate) StatsOf(int channel)
    {
        if (channel < 0 || channel >= _channels.Count) return (0, 0, 0, 0);
        var c = _channels[channel];
        double sd = c.Count < 2 ? 0 : Math.Sqrt(c.M2 / (c.Count - 1));
        double rate = c.Arrivals < 2 || c.Last <= c.First ? 0 : (c.Arrivals - 1) / (c.Last - c.First);
        return (c.Mean, sd, c.Count, rate);
    }

    /// <summary>The points of a channel kept (for tests and tools).</summary>
    public int PointCount(int channel) => channel >= 0 && channel < _channels.Count ? _channels[channel].Points.Count : 0;

    /// <summary>A channel's value at a time (the last value at or before it), or null.</summary>
    public float? ValueAt(int channel, double time)
    {
        if (channel < 0 || channel >= _channels.Count) return null;
        var points = _channels[channel].Points;
        float? value = null;
        for (int i = 0; i < points.Count && points[i].Time <= time; i++) value = points[i].Value;
        return value;
    }

    /// <summary>The newest time shown (the pause moment while paused).</summary>
    public double Now()
    {
        if (!double.IsNaN(_pausedAt)) return _pausedAt;
        double now = double.MinValue;
        foreach (var c in _channels)
            if (c.Points.Count > 0) now = Math.Max(now, c.Points[^1].Time);
        return now == double.MinValue ? 0 : now;
    }

    /// <summary>The value range the graph shows now (fixed, or fitted to the window with <see cref="AutoRange"/>).</summary>
    public (float Min, float Max) VisibleRange()
    {
        if (!AutoRange) return (RangeMin, RangeMax);
        double now = Now(), from = now - WindowSeconds;
        float lo = 0f, hi = 0f;
        foreach (var c in _channels)
            foreach (var p in c.Points)
                if (p.Time >= from && p.Time <= now)
                {
                    lo = Mathf.Min(lo, p.Value);
                    hi = Mathf.Max(hi, p.Value);
                }
        if (hi - lo < 1e-3f) { lo -= 1f; hi += 1f; }
        float pad = (hi - lo) * 0.08f;
        return (lo < 0f ? lo - pad : lo, hi > 0f ? hi + pad : hi);
    }

    /// <inheritdoc/>
    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion motion)
        {
            _hoverX = motion.Position.X;
            QueueRedraw();
        }
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationMouseExit)
        {
            _hoverX = -1f;
            QueueRedraw();
        }
    }

    private static string F(double v)
    {
        double a = Math.Abs(v);
        string format = a >= 1000 ? "0" : a >= 100 ? "0.0" : a >= 10 ? "0.00" : "0.000";
        return v.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int fontSize = Math.Max(10, GetThemeDefaultFontSize() - 2);
        var size = Size;
        var text = new Color(0.85f, 0.85f, 0.85f);
        var dim = new Color(0.6f, 0.6f, 0.6f, 0.35f);
        float legendWidth = ShowStats ? 210f : 0f;
        const float scaleWidth = 52f;
        float top = string.IsNullOrEmpty(Title) ? 4f : fontSize + 8f;
        float bottom = fontSize + 6f;
        var plot = new Rect2(scaleWidth, top, Mathf.Max(20f, size.X - legendWidth - scaleWidth - 8f), Mathf.Max(20f, size.Y - top - bottom));
        if (!string.IsNullOrEmpty(Title))
            DrawString(font, new Vector2(4, fontSize + 3), Paused ? Title + "  (paused)" : Title, HorizontalAlignment.Left, size.X - 8, fontSize + 1, text);
        DrawRect(plot, new Color(0, 0, 0, 0.25f));

        var (lo, hi) = VisibleRange();
        float span = Mathf.Max(1e-6f, hi - lo);
        float YOf(float v) => plot.End.Y - (Mathf.Clamp(v, lo, hi) - lo) / span * plot.Size.Y;
        double now = Now();
        float XOf(double t) => plot.End.X - (float)((now - t) / WindowSeconds) * plot.Size.X;
        double TimeOf(float x) => now - (plot.End.X - x) / plot.Size.X * WindowSeconds;

        // Value scale: top, bottom, zero (or the middle) and quarters.
        for (int i = 0; i <= 4; i++)
        {
            float v = lo + span * i / 4f;
            float y = YOf(v);
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), i is 0 or 4 ? dim : new Color(dim, 0.15f));
            DrawString(font, new Vector2(2, y + fontSize * 0.35f), F(v), HorizontalAlignment.Right, scaleWidth - 6, fontSize, text);
        }
        if (lo < 0f && hi > 0f) DrawLine(new Vector2(plot.Position.X, YOf(0f)), new Vector2(plot.End.X, YOf(0f)), new Color(0.8f, 0.8f, 0.8f, 0.45f));

        // Time axis: seconds before the newest sample.
        for (int i = 0; i <= 4; i++)
        {
            double back = WindowSeconds * (4 - i) / 4.0;
            float x = plot.Position.X + plot.Size.X * i / 4f;
            DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), new Color(dim, 0.15f));
            string label = back == 0 ? (Paused ? "paused" : "now") : "-" + back.ToString(back < 1 ? "0.##" : "0.#", CultureInfo.InvariantCulture) + " s";
            DrawString(font, new Vector2(Mathf.Clamp(x - 18, plot.Position.X, plot.End.X - 40), plot.End.Y + fontSize + 2), label, HorizontalAlignment.Left, -1, fontSize, text);
        }

        foreach (var c in _channels)
        {
            if (c.Rest is float rest)
                for (float x = plot.Position.X; x < plot.End.X; x += 10f)
                    DrawLine(new Vector2(x, YOf(rest)), new Vector2(Mathf.Min(x + 5f, plot.End.X), YOf(rest)), new Color(c.Color, 0.5f), 1f);
            Point? previous = null;
            foreach (var p in c.Points)
            {
                if (p.Time > now) break;
                if (previous is { } q)
                {
                    float x0 = Mathf.Max(plot.Position.X, XOf(q.Time)), x1 = XOf(p.Time);
                    if (x1 >= plot.Position.X)
                    {
                        // A value holds until the next one (steps, not slopes: readings arrive as changes).
                        DrawLine(new Vector2(x0, YOf(q.Value)), new Vector2(x1, YOf(q.Value)), c.Color, 1.5f);
                        DrawLine(new Vector2(x1, YOf(q.Value)), new Vector2(x1, YOf(p.Value)), c.Color, 1.5f);
                    }
                }
                previous = p;
            }
            if (previous is { } last && XOf(last.Time) <= plot.End.X)
                DrawLine(new Vector2(Mathf.Max(plot.Position.X, XOf(last.Time)), YOf(last.Value)), new Vector2(plot.End.X, YOf(last.Value)), c.Color, 1.5f);
        }

        // Readout under the mouse.
        if (_hoverX >= plot.Position.X && _hoverX <= plot.End.X)
        {
            DrawLine(new Vector2(_hoverX, plot.Position.Y), new Vector2(_hoverX, plot.End.Y), new Color(0.93f, 0.55f, 0.1f), 1f);
            double t = TimeOf(_hoverX);
            float y = plot.Position.Y + fontSize + 2;
            float boxX = _hoverX + 6 + 150 > plot.End.X ? _hoverX - 156 : _hoverX + 6;
            DrawRect(new Rect2(boxX - 2, plot.Position.Y + 2, 152, fontSize * (_channels.Count + 1) + 8), new Color(0, 0, 0, 0.7f));
            DrawString(font, new Vector2(boxX, y), string.Create(CultureInfo.InvariantCulture, $"{(t - now) * 1000.0:0} ms"), HorizontalAlignment.Left, 148, fontSize, text);
            foreach (var c in _channels)
            {
                y += fontSize + 1;
                int index = _channels.IndexOf(c);
                var v = ValueAt(index, t);
                DrawString(font, new Vector2(boxX, y), $"{c.Name} {(v.HasValue ? F(v.Value) : "—")}", HorizontalAlignment.Left, 148, fontSize, c.Color);
            }
        }

        if (!ShowStats) return;
        float legendX = plot.End.X + 8f, legendY = top + fontSize;
        string unit = Unit.Length > 0 ? " " + Unit : "";
        for (int i = 0; i < _channels.Count; i++)
        {
            var c = _channels[i];
            var (mean, sd, count, rate) = StatsOf(i);
            string current = c.Points.Count > 0 ? F(c.Points[^1].Value) : "—";
            DrawString(font, new Vector2(legendX, legendY), $"{c.Name}  {current}{unit}", HorizontalAlignment.Left, legendWidth, fontSize + 1, c.Color);
            legendY += fontSize + 2;
            if (c.Min <= c.Max)
            {
                DrawString(font, new Vector2(legendX, legendY), $"  range {F(c.Min)} … {F(c.Max)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
                DrawString(font, new Vector2(legendX, legendY), $"  mean {F(mean)}  σ {F(sd)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
                DrawString(font, new Vector2(legendX, legendY), string.Create(CultureInfo.InvariantCulture, $"  {count} samples, {rate:0.#}/s"), HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
            }
            if (c.Rest is float restValue)
            {
                DrawString(font, new Vector2(legendX, legendY), $"  rest {F(restValue)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
            }
            legendY += 4;
        }
    }
}
