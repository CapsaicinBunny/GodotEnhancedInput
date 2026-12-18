using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The action timeline of <see cref="InputProfilerView"/>: three lanes over input time — the raw input read
/// from the sources, the modified (final) value and the phase — with a marker per input event and a cursor
/// that can be clicked or dragged to inspect a moment.
/// </summary>
[Tool]
public partial class InputProfilerTimeline : Control
{
    private List<ProfilerSample> _samples = new();
    private double _start, _end;

    /// <summary>Emitted when the cursor is moved by the mouse, with the index of the sample under it.</summary>
    [Signal] public delegate void CursorMovedEventHandler(int index);

    /// <summary>The sample the cursor is on (−1 when none).</summary>
    public int Cursor { get; private set; } = -1;

    /// <summary>How many seconds the lanes show (ending at the newest sample); 0 shows every sample.</summary>
    public double WindowSeconds { get; set; } = 2.0;

    /// <summary>Colours of the lanes.</summary>
    public Color RawColor { get; set; } = new(0.42f, 0.5f, 0.62f);
    /// <inheritdoc cref="RawColor"/>
    public Color ModifiedColor { get; set; } = new(0.05f, 0.6f, 0.55f);
    /// <inheritdoc cref="RawColor"/>
    public Color TriggeredColor { get; set; } = new(0.2f, 0.68f, 0.32f);
    /// <inheritdoc cref="RawColor"/>
    public Color CursorColor { get; set; } = new(0.93f, 0.55f, 0.1f);

    private const float LabelWidth = 90f;
    private const float AxisHeight = 18f;

    /// <summary>Creates the timeline.</summary>
    public InputProfilerTimeline()
    {
        CustomMinimumSize = new Vector2(320, 150);
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
    }

    /// <summary>Shows these samples (keeps the cursor on the same moment when it can).</summary>
    public void SetSamples(List<ProfilerSample> samples, bool followLatest)
    {
        double cursorTime = Cursor >= 0 && Cursor < _samples.Count ? _samples[Cursor].Time : double.NaN;
        _samples = samples ?? new List<ProfilerSample>();
        if (_samples.Count == 0)
        {
            Cursor = -1;
            _start = _end = 0;
        }
        else
        {
            _end = _samples[^1].Time;
            _start = WindowSeconds > 0 ? Math.Max(_samples[0].Time, _end - WindowSeconds) : _samples[0].Time;
            if (_end <= _start) _end = _start + 0.001;
            Cursor = followLatest || double.IsNaN(cursorTime) ? _samples.Count - 1 : IndexAt(cursorTime);
        }
        QueueRedraw();
    }

    /// <summary>Puts the cursor on a sample.</summary>
    [IgnoreMember]
    public void SetCursor(int index)
    {
        Cursor = _samples.Count == 0 ? -1 : Math.Clamp(index, 0, _samples.Count - 1);
        QueueRedraw();
    }

    /// <summary>The index of the last sample at or before a time.</summary>
    [IgnoreMember]
    public int IndexAt(double time)
    {
        if (_samples.Count == 0) return -1;
        int lo = 0, hi = _samples.Count - 1, found = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_samples[mid].Time <= time) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    [IgnoreMember]
    private float XOf(double time, float width) => LabelWidth + (float)((time - _start) / (_end - _start)) * (width - LabelWidth - 8f);

    [IgnoreMember]
    private double TimeAt(float x, float width) => _start + (x - LabelWidth) / Math.Max(1f, width - LabelWidth - 8f) * (_end - _start);

    /// <inheritdoc/>
    public override void _GuiInput(InputEvent @event)
    {
        bool drag = @event is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Left) != 0;
        bool click = @event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true };
        if ((!drag && !click) || _samples.Count == 0) return;
        var position = ((InputEventMouse)@event).Position;
        if (position.X < LabelWidth) return;
        SetCursor(IndexAt(TimeAt(position.X, Size.X)));
        EmitSignal(SignalName.CursorMoved, Cursor);
        AcceptEvent();
    }

    [IgnoreMember]
    private static float Signed(Vector4 v)
    {
        float m = v.Length();
        return Mathf.Abs(v.X) >= Mathf.Abs(v.Y) && v.X < 0f ? -m : m;
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int fontSize = GetThemeDefaultFontSize();
        var size = Size;
        float laneHeight = (size.Y - AxisHeight) / 3f;
        string[] names = { "Raw input", "Modified", "Triggered" };
        Color[] colors = { RawColor, ModifiedColor, TriggeredColor };
        var dim = new Color(0.5f, 0.5f, 0.5f, 0.35f);
        var text = new Color(0.8f, 0.8f, 0.8f);

        for (int lane = 0; lane < 3; lane++)
        {
            float top = lane * laneHeight;
            float baseline = top + laneHeight * (lane == 2 ? 0.85f : 0.5f);
            DrawString(font, new Vector2(4, top + laneHeight * 0.5f + fontSize * 0.35f), names[lane], HorizontalAlignment.Left, LabelWidth - 6, fontSize, text);
            DrawLine(new Vector2(LabelWidth, baseline), new Vector2(size.X - 8, baseline), dim, 1f);
            if (_samples.Count == 0) continue;

            Vector2? previous = null;
            for (int i = 0; i < _samples.Count; i++)
            {
                var s = _samples[i];
                if (s.Time < _start) continue;
                float x = XOf(s.Time, size.X);
                float y = lane switch
                {
                    0 => baseline - Mathf.Clamp(Signed(s.Input), -1f, 1f) * laneHeight * 0.42f,
                    1 => baseline - Mathf.Clamp(Signed(s.Value), -1f, 1f) * laneHeight * 0.42f,
                    _ => baseline - (s.Phase == TriggerPhase.Triggered ? 0.7f : s.Phase == TriggerPhase.Ongoing ? 0.35f : 0f) * laneHeight,
                };
                var point = new Vector2(x, y);
                if (previous is { } p)
                {
                    if (lane == 2) DrawLine(p, new Vector2(x, p.Y), colors[lane], 2f);   // a phase holds until the next step
                    DrawLine(lane == 2 ? new Vector2(x, p.Y) : p, point, colors[lane], 2f);
                }
                previous = point;
            }
        }

        if (_samples.Count == 0)
        {
            DrawString(font, new Vector2(LabelWidth, size.Y - 4), "No samples yet.", HorizontalAlignment.Left, -1, fontSize, text);
            return;
        }

        // Steps where something happened (events raised) get a tick mark under the lanes.
        foreach (var s in _samples)
            if (s.Time >= _start && s.Events != ActionEvents.None)
            {
                float x = XOf(s.Time, size.X);
                DrawLine(new Vector2(x, size.Y - AxisHeight), new Vector2(x, size.Y - AxisHeight + 5), CursorColor.Lerp(text, 0.5f), 1f);
            }

        // Axis: time relative to the newest sample.
        for (int i = 0; i <= 2; i++)
        {
            double t = _start + (_end - _start) * i / 2.0;
            float x = XOf(t, size.X);
            string label = string.Create(CultureInfo.InvariantCulture, $"{(t - _end) * 1000.0:0} ms");
            DrawString(font, new Vector2(Mathf.Clamp(x - 20, LabelWidth, size.X - 60), size.Y - 3), label, HorizontalAlignment.Left, -1, fontSize - 2, text);
        }

        if (Cursor >= 0 && Cursor < _samples.Count && _samples[Cursor].Time >= _start)
        {
            float x = XOf(_samples[Cursor].Time, size.X);
            for (float y = 0; y < size.Y - AxisHeight; y += 8) DrawLine(new Vector2(x, y), new Vector2(x, Mathf.Min(y + 4, size.Y - AxisHeight)), CursorColor, 2f);
        }
    }
}
