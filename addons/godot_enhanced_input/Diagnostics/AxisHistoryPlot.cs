using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// What several <see cref="AxisHistoryPlot"/>s share so they line up: one clock, one time window, one cursor
/// (hovering a graph shows the same moment in all of them), and one view position (zoomed out, or panned back
/// through history, every graph shows the same span).
/// </summary>
public sealed class PlotGroup
{
    private double? _cursor;
    private double _window = 5.0;
    private double? _viewEnd;

    /// <summary>Raised when the cursor, window or view position changes (the plots redraw).</summary>
    public event Action Changed;

    /// <summary>The live clock (seconds), set by the owner every frame; the newest moment shown while live.</summary>
    public double Clock { get; set; }

    /// <summary>The moment under the mouse in any graph (seconds on <see cref="Clock"/>), or null.</summary>
    public double? Cursor
    {
        get => _cursor;
        set
        {
            if (Nullable.Equals(_cursor, value)) return;
            _cursor = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Seconds shown.</summary>
    public double WindowSeconds
    {
        get => _window;
        set
        {
            value = Math.Clamp(value, 0.05, 600.0);
            if (_window == value) return;
            _window = value;
            Changed?.Invoke();
        }
    }

    /// <summary>The newest moment shown when frozen or panned back (null: live, following <see cref="Clock"/>).</summary>
    public double? ViewEnd
    {
        get => _viewEnd;
        set
        {
            if (Nullable.Equals(_viewEnd, value)) return;
            _viewEnd = value;
            Changed?.Invoke();
        }
    }

    /// <summary>A moment marked in every graph (where a triggered capture fired), or null.</summary>
    public double? Marker
    {
        get => _marker;
        set
        {
            if (Nullable.Equals(_marker, value)) return;
            _marker = value;
            Changed?.Invoke();
        }
    }
    private double? _marker;

    /// <summary>Whether the view is frozen (or panned back) rather than following the clock.</summary>
    public bool Frozen => _viewEnd.HasValue;

    /// <summary>The newest moment shown.</summary>
    public double Now => _viewEnd ?? Clock;
}

/// <summary>
/// A scrolling graph of one to four values over time — stick axes, triggers, pedals, a wheel, a gyroscope's or
/// accelerometer's three axes, mouse movement — with a value scale, a time axis, and a readout of every channel
/// under the mouse. Optionally, per channel, its current value (<see cref="ShowValues"/>) or its full statistics
/// (<see cref="ShowStats"/>). Ctrl + mouse wheel zooms the time window; dragging pans back through the history
/// kept (<see cref="HistorySeconds"/>) and freezes the graph; double-click returns to live. Graphs that share a
/// <see cref="Group"/> share their clock, window, cursor and view. Used by <see cref="InputScopeView"/>, the
/// editor dock and <see cref="CalibrationWizard"/>; feed it with <see cref="Add(int, float, double)"/>.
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
    private int _compare, _selected;   // comparing: the components (raw channels first, then the corrected ones)
    private readonly List<(Rect2 Rect, int Component)> _chips = new();
    private readonly List<double> _times = new();
    private float _hoverX = -1f;
    private double _pausedAt = double.NaN;
    private double _window = 5.0;
    private PlotGroup _group;
    private bool _dragging;
    private static readonly Color[] Palette =
    {
        new(0.2f, 0.6f, 1f), new(0.95f, 0.55f, 0.15f), new(0.3f, 0.8f, 0.4f), new(0.85f, 0.4f, 0.85f),
    };

    /// <summary>Seconds shown (the group's when in a <see cref="Group"/>).</summary>
    [Export(PropertyHint.Range, "0.05,600,0.05,suffix:s")]
    public double WindowSeconds
    {
        get => _group?.WindowSeconds ?? _window;
        set
        {
            if (_group != null) _group.WindowSeconds = value;
            else _window = Math.Clamp(value, 0.05, 600.0);
            QueueRedraw();
        }
    }

    /// <summary>
    /// Seconds of history kept for zooming out and panning back (0: only the window). The window grows to at most
    /// this when zooming out.
    /// </summary>
    [Export(PropertyHint.Range, "0,600,1,suffix:s")] public double HistorySeconds { get; set; }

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

    /// <summary>When <see cref="ShowStats"/> is off: show each channel's name and current value next to the graph.</summary>
    [Export] public bool ShowValues { get; set; } = true;

    /// <summary>
    /// Keep the fixed range (<see cref="RangeMin"/> … <see cref="RangeMax"/>) but grow it to whatever the window
    /// holds outside it (a trigger graphed 0…1 whose raw reading rests at −1).
    /// </summary>
    [Export] public bool ExpandRange { get; set; }

    /// <summary>Colour of the text: the title, scales and readouts.</summary>
    [Export] public Color TextColor { get; set; } = new(0.85f, 0.85f, 0.85f);

    /// <summary>Colour of the grid lines.</summary>
    [Export] public Color GridColor { get; set; } = new(0.6f, 0.6f, 0.6f, 0.35f);

    /// <summary>Colour behind the graph.</summary>
    [Export] public Color PlateColor { get; set; } = new(0f, 0f, 0f, 0.25f);

    /// <summary>Comparing (see <see cref="SetComparison"/>): the raw reading's line.</summary>
    [Export] public Color RawColor { get; set; } = new(0.2f, 0.6f, 1f);

    /// <summary>Comparing: the corrected reading's line.</summary>
    [Export] public Color CorrectedColor { get; set; } = new(0.3f, 0.8f, 0.4f);

    /// <summary>Comparing: the shading between the two, which shows the correction's offset.</summary>
    [Export] public Color OffsetColor { get; set; } = new(0.95f, 0.55f, 0.15f);

    /// <summary>Whether the graph compares raw and corrected readings (see <see cref="SetComparison"/>).</summary>
    public bool Comparing => _compare > 0;

    /// <summary>Comparing several components: the one shown (the others are picked from the legend).</summary>
    public int SelectedComponent
    {
        get => _selected;
        set
        {
            _selected = Math.Clamp(value, 0, Math.Max(0, _compare - 1));
            QueueRedraw();
        }
    }

    /// <summary>Graphs sharing a group share their clock, window, cursor and view (see <see cref="PlotGroup"/>).</summary>
    public PlotGroup Group
    {
        get => _group;
        set
        {
            if (_group != null) _group.Changed -= OnGroupChanged;
            _group = value;
            if (_group != null) _group.Changed += OnGroupChanged;
            QueueRedraw();
        }
    }

    [IgnoreMember]
    private void OnGroupChanged()
    {
        if (IsInstanceValid(this)) QueueRedraw();
    }

    /// <summary>Stop scrolling (new values are still kept); the graph stays on the moment it was paused.</summary>
    public bool Paused
    {
        get => _group?.Frozen ?? !double.IsNaN(_pausedAt);
        set
        {
            if (_group != null) _group.ViewEnd = value ? _group.Clock : null;
            else _pausedAt = value ? LatestTime() : double.NaN;
            QueueRedraw();
        }
    }

    /// <summary>Creates the plot.</summary>
    public AxisHistoryPlot()
    {
        CustomMinimumSize = new Vector2(280, 150);
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Pass;
        TooltipText = "Hover: values at that moment in every graph. Ctrl + wheel: zoom time. Drag: pan back (freezes). Double-click: back to live.";
    }

    /// <summary>How many channels are shown (comparing: how many components, each raw and corrected).</summary>
    public int ChannelCount => _compare > 0 ? _compare : _channels.Count;

    /// <summary>A channel's name.</summary>
    [IgnoreMember]
    public string ChannelName(int channel) => channel >= 0 && channel < _channels.Count ? _channels[channel].Name : string.Empty;

    /// <summary>Sets the channels shown (forgets their history).</summary>
    [IgnoreMember]
    public void SetChannels(params string[] names)
    {
        _channels.Clear();
        _compare = _selected = 0;
        for (int i = 0; i < names.Length && i < 4; i++) _channels.Add(new Channel { Name = names[i], Color = Palette[i] });
        QueueRedraw();
    }

    /// <summary>
    /// Compares a reading with its correction, in one graph per component: the raw line (<see cref="RawColor"/>),
    /// the corrected line (<see cref="CorrectedColor"/>) and the offset between them shaded
    /// (<see cref="OffsetColor"/>); hovering reads all three. With several components ("X", "Y", "Z"), one is shown
    /// at a time and the legend picks it. Feed it with <see cref="Add(Vector4, Vector4, double)"/>. Forgets the history.
    /// </summary>
    [IgnoreMember]
    public void SetComparison(params string[] components)
    {
        _channels.Clear();
        int n = Math.Min(components.Length, 4);
        for (int i = 0; i < n; i++) _channels.Add(new Channel { Name = components[i], Color = RawColor });
        for (int i = 0; i < n; i++) _channels.Add(new Channel { Name = components[i] + " corrected", Color = CorrectedColor });
        _compare = n;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Comparing: adds a reading and its correction at a time (seconds), components in order.</summary>
    [IgnoreMember]
    public void Add(Vector4 raw, Vector4 corrected, double time)
    {
        if (_compare == 0)
        {
            Add(raw, time);
            return;
        }
        for (int i = 0; i < _compare; i++)
        {
            Add(i, raw[i], time);
            Add(_compare + i, corrected[i], time);
        }
    }

    /// <summary>Comparing: a component's corrected value at a time, or null.</summary>
    public float? CorrectedAt(int component, double time) => _compare > 0 && component >= 0 && component < _compare ? ValueAt(_compare + component, time) : null;

    /// <summary>Forgets the history and statistics (keeps the channels).</summary>
    [IgnoreMember]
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
    [IgnoreMember]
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
        // Keep the window or the history (and, while paused, the paused window).
        double keep = Math.Max(WindowSeconds, HistorySeconds);
        double anchor = !double.IsNaN(_pausedAt) ? Math.Min(time, _pausedAt) : time;
        double keepFrom = anchor - keep;
        int drop = 0;
        while (drop < c.Points.Count - 2 && c.Points[drop + 1].Time < keepFrom) drop++;
        if (drop > 0) c.Points.RemoveRange(0, drop);
    }

    /// <summary>Adds a value to every channel at once (components in channel order).</summary>
    [IgnoreMember]
    public void Add(Vector4 values, double time)
    {
        for (int i = 0; i < ChannelCount; i++) Add(i, values[i], time);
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
    [IgnoreMember]
    public int PointCount(int channel) => channel >= 0 && channel < _channels.Count ? _channels[channel].Points.Count : 0;

    /// <summary>A channel's value at a time (the last value at or before it), or null.</summary>
    public float? ValueAt(int channel, double time)
    {
        if (channel < 0 || channel >= _channels.Count) return null;
        var points = _channels[channel].Points;
        // Binary search: the last point at or before the time.
        int lo = 0, hi = points.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (points[mid].Time <= time) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found < 0 ? null : points[found].Value;
    }

    [IgnoreMember]
    private double LatestTime()
    {
        double now = double.MinValue;
        foreach (var c in _channels)
            if (c.Points.Count > 0) now = Math.Max(now, c.Points[^1].Time);
        return now == double.MinValue ? 0 : now;
    }

    /// <summary>The newest time shown (the group's clock or view; the pause moment while paused; else the latest sample).</summary>
    [IgnoreMember]
    public double Now()
    {
        if (_group != null) return _group.Now;
        return !double.IsNaN(_pausedAt) ? _pausedAt : LatestTime();
    }

    /// <summary>The value range the graph shows now (fixed, or fitted to the window with <see cref="AutoRange"/>).</summary>
    public (float Min, float Max) VisibleRange()
    {
        if (!AutoRange && !ExpandRange) return (RangeMin, RangeMax);
        double now = Now(), from = now - WindowSeconds;
        float lo = AutoRange ? 0f : RangeMin, hi = AutoRange ? 0f : RangeMax;
        for (int i = 0; i < _channels.Count; i++)
        {
            if (!Shown(i)) continue;
            foreach (var p in _channels[i].Points)
                if (p.Time >= from && p.Time <= now)
                {
                    lo = Mathf.Min(lo, p.Value);
                    hi = Mathf.Max(hi, p.Value);
                }
        }
        if (!AutoRange)
        {
            // Grown past the fixed range: a little room beyond what was reached.
            float room = (hi - lo) * 0.05f;
            return (lo < RangeMin ? lo - room : lo, hi > RangeMax ? hi + room : hi);
        }
        if (hi - lo < 1e-3f) { lo -= 1f; hi += 1f; }
        float pad = (hi - lo) * 0.08f;
        return (lo < 0f ? lo - pad : lo, hi > 0f ? hi + pad : hi);
    }

    // Comparing several components, only the selected one is drawn.
    [IgnoreMember]
    private bool Shown(int channel) => _compare == 0 || channel % _compare == _selected;

    // The legend's component button under a point, or -1.
    [IgnoreMember]
    private int ChipAt(Vector2 position)
    {
        foreach (var (rect, component) in _chips)
            if (rect.HasPoint(position)) return component;
        return -1;
    }

    // Layout: computed in _Draw and kept for mouse handling.
    private Rect2 _plot;

    [IgnoreMember]
    private double TimeAtX(float x) => Now() - (_plot.End.X - x) / Mathf.Max(1f, _plot.Size.X) * WindowSeconds;

    /// <inheritdoc/>
    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true, CtrlPressed: true } wheel:
                double max = Math.Max(WindowSeconds, HistorySeconds > 0 ? HistorySeconds : WindowSeconds * 4);
                WindowSeconds = Math.Clamp(WindowSeconds * (wheel.ButtonIndex == MouseButton.WheelUp ? 0.8 : 1.25), 0.05, max);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press when ChipAt(press.Position) >= 0:
                SelectedComponent = ChipAt(press.Position);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true }:
                Paused = false;
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } button:
                _dragging = button.Pressed;
                break;
            case InputEventMouseMotion motion:
                if (_dragging && motion.Relative.X != 0f)
                {
                    // Pan: the view freezes and moves back (or forward, up to live) through the history kept.
                    double shift = -motion.Relative.X / Mathf.Max(1f, _plot.Size.X) * WindowSeconds;
                    double end = Now() + shift;
                    double latest = _group?.Clock ?? LatestTime();
                    if (_group != null) _group.ViewEnd = Math.Min(end, latest);
                    else _pausedAt = Math.Min(end, latest);
                }
                _hoverX = motion.Position.X;
                if (_group != null) _group.Cursor = _hoverX >= _plot.Position.X && _hoverX <= _plot.End.X ? TimeAtX(_hoverX) : null;
                QueueRedraw();
                break;
        }
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && _group != null)
        {
            // A freed graph must not stay subscribed to the group it shared.
            _group.Changed -= OnGroupChanged;
            _group = null;
            return;
        }
        if (what == NotificationMouseExit)
        {
            _hoverX = -1f;
            _dragging = false;
            if (_group != null) _group.Cursor = null;
            QueueRedraw();
        }
    }

    [IgnoreMember]
    private static string Seconds(double s)
    {
        double a = Math.Abs(s);
        return a < 1 ? (s * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms" : s.ToString(a < 10 ? "0.##" : "0.#", CultureInfo.InvariantCulture) + " s";
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int fontSize = Math.Max(10, GetThemeDefaultFontSize() - 2);
        var size = Size;
        var text = TextColor;
        var dim = GridColor;
        bool comparing = _compare > 0;
        float legendWidth = comparing ? (ShowValues || _compare > 1 ? 150f : 0f) : ShowStats ? 210f : ShowValues ? 118f : 0f;
        const float scaleWidth = 52f;
        // A title row of its own, then room for the top scale label: the title never overlaps the scale.
        float titleRow = string.IsNullOrEmpty(Title) ? 0f : fontSize + 6f;
        float top = titleRow + fontSize * 0.7f + 2f;
        float bottom = fontSize + 8f;
        var plot = new Rect2(scaleWidth, top, Mathf.Max(20f, size.X - legendWidth - scaleWidth - 8f), Mathf.Max(20f, size.Y - top - bottom));
        _plot = plot;
        if (titleRow > 0f)
        {
            string state = Paused ? (_group != null && _group.ViewEnd < _group.Clock - 1e-3 ? "  (frozen, panned back)" : "  (frozen)") : "";
            DrawString(font, new Vector2(4, fontSize + 1), Title + state, HorizontalAlignment.Left, size.X - 8, fontSize + 1, text);
        }
        DrawRect(plot, PlateColor);

        var (lo, hi) = VisibleRange();
        float span = Mathf.Max(1e-6f, hi - lo);
        float YOf(float v) => plot.End.Y - (Mathf.Clamp(v, lo, hi) - lo) / span * plot.Size.Y;
        double now = Now(), window = WindowSeconds;
        float XOf(double t) => plot.End.X - (float)((now - t) / window) * plot.Size.X;

        // Value scale: top, bottom, zero (or the middle) and quarters.
        for (int i = 0; i <= 4; i++)
        {
            float v = lo + span * i / 4f;
            float y = YOf(v);
            DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), i is 0 or 4 ? dim : new Color(dim, dim.A * 0.43f));
            DrawString(font, new Vector2(2, y + fontSize * 0.35f), Fmt.Compact(v), HorizontalAlignment.Right, scaleWidth - 6, fontSize, text);
        }
        if (lo < 0f && hi > 0f) DrawLine(new Vector2(plot.Position.X, YOf(0f)), new Vector2(plot.End.X, YOf(0f)), new Color(text, 0.45f));

        // Time axis: time before the newest moment shown; labels centred on their tick and never overlapping.
        float lastRight = float.MinValue;
        for (int i = 0; i <= 4; i++)
        {
            double back = window * (4 - i) / 4.0;
            float x = plot.Position.X + plot.Size.X * i / 4f;
            DrawLine(new Vector2(x, plot.Position.Y), new Vector2(x, plot.End.Y), new Color(dim, dim.A * 0.43f));
            string label = back == 0 ? (Paused ? "frozen" : "now") : "-" + Seconds(back);
            float w = font.GetStringSize(label, HorizontalAlignment.Left, -1, fontSize).X;
            float left = Mathf.Clamp(x - w / 2f, plot.Position.X, plot.End.X - w);
            if (left < lastRight + 6f) continue;
            DrawString(font, new Vector2(left, plot.End.Y + fontSize + 3), label, HorizontalAlignment.Left, -1, fontSize, text);
            lastRight = left + w;
        }

        // Comparing: the offset between the raw and the corrected reading, shaded under the lines.
        if (comparing) DrawOffset(_selected, _compare + _selected, now, window, XOf, YOf, plot);

        for (int order = 0; order < _channels.Count; order++)
        {
            // Comparing: the corrected line first, wider, then the raw line over it, so both show where they meet
            // (before calibrating, the preview is the raw reading).
            int index = comparing ? (order + _compare) % _channels.Count : order;
            if (!Shown(index)) continue;
            var c = _channels[index];
            bool corrected = comparing && index >= _compare;
            var colour = comparing ? (corrected ? CorrectedColor : RawColor) : c.Color;
            float width = corrected ? 3.5f : 1.5f;
            if (c.Rest is float rest)
                for (float x = plot.Position.X; x < plot.End.X; x += 10f)
                    DrawLine(new Vector2(x, YOf(rest)), new Vector2(Mathf.Min(x + 5f, plot.End.X), YOf(rest)), new Color(colour, 0.5f), 1f);
            Point? previous = null;
            double from = now - window;
            foreach (var p in c.Points)
            {
                if (p.Time > now) break;
                if (p.Time < from) { previous = p; continue; }
                if (previous is { } q)
                {
                    float x0 = Mathf.Max(plot.Position.X, XOf(q.Time)), x1 = XOf(p.Time);
                    if (x1 >= plot.Position.X)
                    {
                        // A value holds until the next one (steps, not slopes: readings arrive as changes).
                        DrawLine(new Vector2(x0, YOf(q.Value)), new Vector2(x1, YOf(q.Value)), colour, width);
                        DrawLine(new Vector2(x1, YOf(q.Value)), new Vector2(x1, YOf(p.Value)), colour, width);
                    }
                }
                previous = p;
            }
            if (previous is { } last && XOf(last.Time) <= plot.End.X)
                DrawLine(new Vector2(Mathf.Max(plot.Position.X, XOf(last.Time)), YOf(last.Value)), new Vector2(plot.End.X, YOf(last.Value)), colour, width);
        }

        if (_group?.Marker is double mark && mark >= now - window && mark <= now)
        {
            float mx = XOf(mark);
            DrawLine(new Vector2(mx, plot.Position.Y), new Vector2(mx, plot.End.Y), new Color(1f, 0.35f, 0.3f), 1.5f);
        }

        // Cursor: the moment under the mouse here or in any graph of the group, with every channel's value then.
        double? cursorTime = _group?.Cursor;
        if (cursorTime == null && _hoverX >= plot.Position.X && _hoverX <= plot.End.X) cursorTime = TimeAtX(_hoverX);
        if (cursorTime is double t && t >= now - window && t <= now)
        {
            float cx = XOf(t);
            DrawDashedLine(new Vector2(cx, plot.Position.Y), new Vector2(cx, plot.End.Y), new Color(0.93f, 0.8f, 0.2f), 1.5f, 4f);
            var lines = new List<(string Text, Color Colour)> { ("t = -" + Seconds(now - t), text) };
            if (comparing)
            {
                float? raw = ValueAt(_selected, t), fixedValue = ValueAt(_compare + _selected, t);
                string name = _compare > 1 ? _channels[_selected].Name + " " : "";
                lines.Add(($"{name}raw  {(raw.HasValue ? Fmt.Compact(raw.Value) : "—")}", RawColor));
                lines.Add(($"{name}corrected  {(fixedValue.HasValue ? Fmt.Compact(fixedValue.Value) : "—")}", CorrectedColor));
                lines.Add(($"offset  {(raw.HasValue && fixedValue.HasValue ? Fmt.SignedCompact(fixedValue.Value - raw.Value) : "—")}", OffsetColor));
                // Where the cursor crosses each line.
                if (raw.HasValue) DrawCircle(new Vector2(cx, YOf(raw.Value)), 3.5f, RawColor);
                if (fixedValue.HasValue) DrawCircle(new Vector2(cx, YOf(fixedValue.Value)), 3.5f, CorrectedColor);
            }
            else
                for (int index = 0; index < _channels.Count; index++)
                {
                    var v = ValueAt(index, t);
                    lines.Add(($"{_channels[index].Name} {(v.HasValue ? Fmt.Compact(v.Value) : "—")}", _channels[index].Color));
                }
            const float boxWidth = 160f;
            float boxX = cx + 6 + boxWidth > plot.End.X ? cx - boxWidth - 6 : cx + 6;
            DrawRect(new Rect2(boxX - 2, plot.Position.Y + 2, boxWidth + 2, (fontSize + 1) * lines.Count + 8), new Color(0, 0, 0, 0.75f));
            float y = plot.Position.Y + fontSize + 2;
            foreach (var (line, colour) in lines)
            {
                // The readout's box is always dark: keep its text light whatever the theme.
                DrawString(font, new Vector2(boxX, y), line, HorizontalAlignment.Left, boxWidth - 4, fontSize, colour == text ? new Color(0.9f, 0.9f, 0.9f) : colour.Lightened(0.15f));
                y += fontSize + 1;
            }
        }

        _chips.Clear();
        if (legendWidth <= 0f) return;
        float legendX = plot.End.X + 8f, legendY = top + fontSize * 0.4f;
        string unit = Unit.Length > 0 ? " " + Unit : "";
        if (comparing)
        {
            DrawComparisonLegend(font, fontSize, legendX, legendY, legendWidth, now);
            return;
        }
        for (int i = 0; i < _channels.Count; i++)
        {
            var c = _channels[i];
            float? shown = ValueAt(i, now);
            string current = shown.HasValue ? Fmt.Compact(shown.Value) : "—";
            DrawString(font, new Vector2(legendX, legendY), $"{c.Name}  {current}{(ShowStats ? unit : "")}", HorizontalAlignment.Left, legendWidth, fontSize + 1, c.Color);
            legendY += fontSize + 2;
            if (!ShowStats) continue;
            var (mean, sd, count, rate) = StatsOf(i);
            if (c.Min <= c.Max)
            {
                DrawString(font, new Vector2(legendX, legendY), $"  range {Fmt.Compact(c.Min)} … {Fmt.Compact(c.Max)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
                DrawString(font, new Vector2(legendX, legendY), $"  mean {Fmt.Compact(mean)}  σ {Fmt.Compact(sd)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
                DrawString(font, new Vector2(legendX, legendY), string.Create(CultureInfo.InvariantCulture, $"  {count} samples, {rate:0.#}/s arrived"), HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
            }
            if (c.Rest is float restValue)
            {
                DrawString(font, new Vector2(legendX, legendY), $"  rest {Fmt.Compact(restValue)}", HorizontalAlignment.Left, legendWidth, fontSize, text);
                legendY += fontSize + 1;
            }
            legendY += 4;
        }
    }

    // The raw and corrected readings over the window, with the space between them shaded at every moment either changed.
    private void DrawOffset(int raw, int corrected, double now, double window, Func<double, float> xOf, Func<float, float> yOf, Rect2 plot)
    {
        double from = now - window;
        _times.Clear();
        _times.Add(from);
        foreach (int channel in new[] { raw, corrected })
            foreach (var p in _channels[channel].Points)
            {
                if (p.Time > now) break;
                if (p.Time > from) _times.Add(p.Time);
            }
        _times.Sort();
        var shade = new Color(OffsetColor, 0.3f);
        for (int i = 0; i < _times.Count; i++)
        {
            double t0 = _times[i], t1 = i + 1 < _times.Count ? _times[i + 1] : now;
            if (t1 <= t0) continue;
            float? r = ValueAt(raw, t0), c = ValueAt(corrected, t0);
            if (r is not float rv || c is not float cv) continue;
            float y0 = yOf(rv), y1 = yOf(cv);
            if (Mathf.Abs(y1 - y0) < 0.5f) continue;
            float x0 = Mathf.Max(plot.Position.X, xOf(t0)), x1 = Mathf.Min(plot.End.X, xOf(t1));
            if (x1 > x0) DrawRect(new Rect2(x0, Mathf.Min(y0, y1), x1 - x0, Mathf.Abs(y1 - y0)), shade);
        }
    }

    // Comparing: the component buttons (several components), then raw, corrected and offset now.
    [IgnoreMember]
    private void DrawComparisonLegend(Font font, int fontSize, float x, float y, float width, double now)
    {
        if (_compare > 1)
        {
            float chipX = x, chipH = fontSize + 8f, chipY = y - fontSize * 0.4f;
            for (int i = 0; i < _compare; i++)
            {
                string name = _channels[i].Name;
                float w = font.GetStringSize(name, HorizontalAlignment.Left, -1, fontSize).X + 14f;
                if (chipX + w > x + width && chipX > x)
                {
                    chipX = x;
                    chipY += chipH + 4f;
                }
                var rect = new Rect2(chipX, chipY, w, chipH);
                bool selected = i == _selected;
                DrawRect(rect, selected ? new Color(RawColor, 0.3f) : new Color(TextColor, 0.06f));
                DrawRect(rect, selected ? RawColor : new Color(TextColor, 0.2f), false, 1f);
                DrawString(font, new Vector2(chipX + 7f, chipY + fontSize + 2f), name, HorizontalAlignment.Left, -1, fontSize, selected ? TextColor : new Color(TextColor, 0.7f));
                _chips.Add((rect, i));
                chipX += w + 4f;
            }
            y = chipY + chipH + fontSize + 6f;
        }
        float? raw = ValueAt(_selected, now), corrected = ValueAt(_compare + _selected, now);
        string unit = Unit.Length > 0 ? " " + Unit : "";
        DrawString(font, new Vector2(x, y), $"Raw  {(raw.HasValue ? Fmt.Compact(raw.Value) : "—")}{unit}", HorizontalAlignment.Left, width, fontSize + 1, RawColor);
        y += fontSize + 3;
        DrawString(font, new Vector2(x, y), $"Corrected  {(corrected.HasValue ? Fmt.Compact(corrected.Value) : "—")}{unit}", HorizontalAlignment.Left, width, fontSize + 1, CorrectedColor);
        y += fontSize + 3;
        DrawString(font, new Vector2(x, y), $"Offset  {(raw.HasValue && corrected.HasValue ? Fmt.SignedCompact(corrected.Value - raw.Value) : "—")}{unit}", HorizontalAlignment.Left, width, fontSize + 1, OffsetColor);
        if (_channels[_selected].Rest is float rest)
        {
            y += fontSize + 3;
            DrawString(font, new Vector2(x, y), $"rest {Fmt.Compact(rest)}{unit}", HorizontalAlignment.Left, width, fontSize, new Color(TextColor, 0.7f));
        }
    }
}
