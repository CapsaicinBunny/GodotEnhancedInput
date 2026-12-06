using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What kind of control a captured channel is.</summary>
public enum CaptureKind
{
    /// <summary>A one-axis analog control (joypad axis, trigger, wheel, pedal, pressure).</summary>
    Axis,
    /// <summary>Two axes of a stick, combined.</summary>
    Stick,
    /// <summary>A button or key (0 or 1).</summary>
    Button,
    /// <summary>A three-axis motion sensor (gyroscope, accelerometer, gravity, magnetometer).</summary>
    Sensor,
    /// <summary>Mouse movement, position or scrolling.</summary>
    Mouse,
    /// <summary>A touch point.</summary>
    Touch,
    /// <summary>A pen.</summary>
    Pen,
    /// <summary>A joypad touchpad: finger positions (0…1 from the top-left), pressure and the number of fingers.</summary>
    Touchpad,
}

/// <summary>One sample in an <see cref="InputCapture"/> log.</summary>
public readonly struct CapturedSample
{
    /// <summary>Creates a sample.</summary>
    public CapturedSample(ulong usec, CaptureChannel channel, Vector3 value)
    {
        Usec = usec;
        Channel = channel;
        Value = value;
    }

    /// <summary>When it arrived (microseconds on the capture's clock).</summary>
    public ulong Usec { get; }
    /// <summary>The channel.</summary>
    public CaptureChannel Channel { get; }
    /// <summary>The value (unused components are zero).</summary>
    public Vector3 Value { get; }
}

/// <summary>The gaps between a channel's arrivals (milliseconds), from <see cref="CaptureChannel.Gaps"/>.</summary>
public readonly struct GapStatistics
{
    /// <summary>Creates the statistics.</summary>
    public GapStatistics(int count, float min, float median, float p95, float p99, float max)
    {
        Count = count;
        Min = min;
        Median = median;
        P95 = p95;
        P99 = p99;
        Max = max;
    }

    /// <summary>How many gaps they are computed from (0: none yet).</summary>
    public int Count { get; }
    /// <summary>The shortest gap.</summary>
    public float Min { get; }
    /// <summary>The median gap.</summary>
    public float Median { get; }
    /// <summary>95 % of the gaps are at most this long.</summary>
    public float P95 { get; }
    /// <summary>99 % of the gaps are at most this long.</summary>
    public float P99 { get; }
    /// <summary>The longest gap.</summary>
    public float Max { get; }

    /// <inheritdoc/>
    public override string ToString() => Count == 0 ? "no gaps yet"
        : string.Create(CultureInfo.InvariantCulture, $"min {Min:0.###} · median {Median:0.###} · P95 {P95:0.###} · P99 {P99:0.###} · max {Max:0.###} ms ({Count} gaps)");
}

/// <summary>A channel an <see cref="InputCapture"/> has seen, with running statistics.</summary>
public sealed class CaptureChannel
{
    private Vector3 _m2;

    internal CaptureChannel(string id, string device, string control, CaptureKind kind, int components, string unit)
    {
        Id = id;
        Device = device;
        Control = control;
        Kind = kind;
        Components = components;
        Unit = unit ?? string.Empty;
    }

    /// <summary>A stable id ("pad0/LeftX", "pad0/Left Stick", "mouse/motion", "pad1/gyroscope").</summary>
    public string Id { get; }
    /// <summary>The device ("pad0", "mouse", "keyboard", "device" for the handheld's own sensors, "touch", "pen").</summary>
    public string Device { get; }
    /// <summary>The control on the device ("LeftX", "axis 7", "A", "gyroscope").</summary>
    public string Control { get; }
    /// <summary>What kind of control it is.</summary>
    public CaptureKind Kind { get; }
    /// <summary>How many components the value has (1–3).</summary>
    public int Components { get; }
    /// <summary>The unit ("" for −1…1 or 0…1 values, "px", "px/s", "rad/s", "m/s²").</summary>
    public string Unit { get; }
    /// <summary>Samples received.</summary>
    public long Count { get; private set; }
    /// <summary>Distinct moments samples arrived at.</summary>
    public long Arrivals { get; private set; }
    /// <summary>The latest value.</summary>
    public Vector3 Last { get; private set; }
    /// <summary>The smallest value per component.</summary>
    public Vector3 Min { get; private set; } = new(float.MaxValue, float.MaxValue, float.MaxValue);
    /// <summary>The largest value per component.</summary>
    public Vector3 Max { get; private set; } = new(float.MinValue, float.MinValue, float.MinValue);
    /// <summary>The average value per component.</summary>
    public Vector3 Mean { get; private set; }
    /// <summary>When the first sample arrived (microseconds).</summary>
    public ulong FirstUsec { get; private set; }
    /// <summary>When the last sample arrived (microseconds).</summary>
    public ulong LastUsec { get; private set; }
    /// <summary>The shortest gap between two arrivals (microseconds; <see cref="ulong.MaxValue"/> when unknown).</summary>
    public ulong MinIntervalUsec { get; private set; } = ulong.MaxValue;

    /// <summary>The standard deviation per component.</summary>
    public Vector3 StdDev => Count < 2 ? Vector3.Zero : new Vector3(Mathf.Sqrt(_m2.X / (Count - 1)), Mathf.Sqrt(_m2.Y / (Count - 1)), Mathf.Sqrt(_m2.Z / (Count - 1)));

    /// <summary>Samples per second over the span measured (a measured arrival rate; polled sensors show the polling rate).</summary>
    public double Rate => Arrivals < 2 || LastUsec <= FirstUsec ? 0.0 : (Arrivals - 1) * 1_000_000.0 / (LastUsec - FirstUsec);

    /// <summary>Whether the channel's values were polled once a frame (sensors) rather than delivered as events.</summary>
    public bool Polled => Kind == CaptureKind.Sensor;

    /// <summary>The root mean square per component (the typical size of the value, around zero rather than the mean).</summary>
    public Vector3 Rms => Count == 0 ? Vector3.Zero : new Vector3(Mathf.Sqrt((float)(_sumSquares.X / Count)), Mathf.Sqrt((float)(_sumSquares.Y / Count)), Mathf.Sqrt((float)(_sumSquares.Z / Count)));

    /// <summary>How many arrival gaps <see cref="Gaps"/> is computed from (the most recent ones, up to <see cref="GapHistory"/>).</summary>
    public int GapCount => (int)Math.Min(_gapTotal, GapHistory);

    /// <summary>How many of the latest arrival gaps are kept for <see cref="Gaps"/>.</summary>
    public const int GapHistory = 2048;

    /// <summary>
    /// The gaps between arrivals (milliseconds) over the latest <see cref="GapHistory"/>: smallest, median, 95th and
    /// 99th percentile, largest. Measured when events reached Godot, not the device's polling interval; for polled
    /// sensors it is the frame interval.
    /// </summary>
    public GapStatistics Gaps()
    {
        int n = GapCount;
        if (n == 0) return default;
        var sorted = new float[n];
        Array.Copy(_gaps, sorted, n);
        Array.Sort(sorted);
        float At(double q) => sorted[Math.Clamp((int)Math.Ceiling(q * n) - 1, 0, n - 1)];
        return new GapStatistics(n, sorted[0], At(0.5), At(0.95), At(0.99), sorted[n - 1]);
    }

    private Vector3D _sumSquares;
    private float[] _gaps;
    private long _gapTotal;

    private struct Vector3D
    {
        public double X, Y, Z;
    }

    internal void Add(Vector3 value, ulong usec)
    {
        if (Count == 0)
        {
            FirstUsec = usec;
            Arrivals = 1;
        }
        else if (usec > LastUsec)
        {
            ulong gap = usec - LastUsec;
            MinIntervalUsec = Math.Min(MinIntervalUsec, gap);
            Arrivals++;
            _gaps ??= new float[GapHistory];
            _gaps[_gapTotal % GapHistory] = gap / 1000f;
            _gapTotal++;
        }
        _sumSquares.X += (double)value.X * value.X;
        _sumSquares.Y += (double)value.Y * value.Y;
        _sumSquares.Z += (double)value.Z * value.Z;
        LastUsec = Math.Max(LastUsec, usec);
        Count++;
        Last = value;
        Min = new Vector3(Mathf.Min(Min.X, value.X), Mathf.Min(Min.Y, value.Y), Mathf.Min(Min.Z, value.Z));
        Max = new Vector3(Mathf.Max(Max.X, value.X), Mathf.Max(Max.Y, value.Y), Mathf.Max(Max.Z, value.Z));
        var d = value - Mean;
        Mean += d / Count;
        var d2 = value - Mean;
        _m2 += new Vector3(d.X * d2.X, d.Y * d2.Y, d.Z * d2.Z);
    }

    internal void Reset()
    {
        Count = Arrivals = 0;
        Last = Mean = _m2 = Vector3.Zero;
        Min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        FirstUsec = LastUsec = 0;
        MinIntervalUsec = ulong.MaxValue;
        _sumSquares = default;
        _gapTotal = 0;
    }

    /// <summary>Whether a button, key or mouse button channel: an on/off value that can be left held.</summary>
    public bool IsOnOff => Kind == CaptureKind.Button;

    /// <summary>A value as short text for narrow columns (fewer decimals for larger numbers, no unit).</summary>
    public string FormatCompact(Vector3 v)
    {
        static string F(float x)
        {
            float a = Math.Abs(x);
            return x.ToString(a >= 1000f ? "0" : a >= 100f ? "0.0" : a >= 10f ? "0.00" : "0.000", CultureInfo.InvariantCulture);
        }
        return Components switch { 1 => F(v.X), 2 => $"{F(v.X)}, {F(v.Y)}", _ => $"{F(v.X)}, {F(v.Y)}, {F(v.Z)}" };
    }

    /// <summary>A value as text with this channel's components and unit.</summary>
    public string Format(Vector3 v)
    {
        static string F(float x) => x.ToString("0.0000", CultureInfo.InvariantCulture);
        string text = Components switch { 1 => F(v.X), 2 => $"{F(v.X)}, {F(v.Y)}", _ => $"{F(v.X)}, {F(v.Y)}, {F(v.Z)}" };
        return Unit.Length > 0 ? $"{text} {Unit}" : text;
    }

    /// <inheritdoc/>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{Id}: {Count} samples, {Rate:0.#}/s {(Polled ? "polled" : "measured")}, last {Format(Last)}, range {Format(Min)} … {Format(Max)}, mean {Format(Mean)}, σ {Format(StdDev)}");
}

/// <summary>
/// Captures raw input from every kind of device — joypad axes (including wheel and pedal axes beyond the six
/// standard ones) and buttons, both sticks as pairs, the motion sensors of pads and of the handheld device,
/// the mouse (movement, velocity, position, scrolling, buttons), keys, touch and pens — into per-channel
/// statistics and a log of samples with their arrival times, for inspecting and exporting (CSV, JSON). Feed it
/// events with <see cref="Observe"/> and poll sensors with <see cref="PollMotionSensors"/>;
/// <see cref="InputScopeView"/> shows it. Rates of event channels are measured arrival rates; sensors are
/// polled once a frame, so theirs is the polling rate.
/// </summary>
public sealed class InputCapture
{
    private readonly Dictionary<string, CaptureChannel> _channels = new(StringComparer.Ordinal);
    private CapturedSample[] _log;
    private int _head, _count;
    private readonly Dictionary<int, Vector2> _leftSticks = new(), _rightSticks = new();
    private ulong _startUsec;

    /// <summary>Creates a capture keeping the last <paramref name="logCapacity"/> samples in its log.</summary>
    public InputCapture(int logCapacity = 100_000) => _log = new CapturedSample[Math.Max(16, logCapacity)];

    /// <summary>While false, nothing is captured.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Keep samples in the log (statistics are kept either way).</summary>
    public bool Logging { get; set; } = true;

    /// <summary>Also capture key presses (one channel per key).</summary>
    public bool CaptureKeys { get; set; } = true;

    /// <summary>Raised for every sample captured.</summary>
    public event Action<CaptureChannel, Vector3, ulong> Sampled;

    /// <summary>How many samples the log holds.</summary>
    public int LogCount => _count;

    /// <summary>How many samples the log can hold.</summary>
    public int LogCapacity => _log.Length;

    /// <summary>Samples logged since the last <see cref="Clear"/>, including those the full log has since overwritten.</summary>
    public long LogTotal { get; private set; }

    /// <summary>Samples the full log overwrote (the oldest go first once it holds <see cref="LogCapacity"/>).</summary>
    public long Overwritten => Math.Max(0, LogTotal - _count);

    /// <summary>
    /// Records every held button, key and mouse button as released (call when the window loses focus: their
    /// releases go elsewhere, and the readings would otherwise stay held). Returns how many were released.
    /// </summary>
    public int ReleaseHeld(ulong usec)
    {
        var held = new List<CaptureChannel>();
        foreach (var c in _channels.Values)
            if (c.IsOnOff && c.Last.X != 0f) held.Add(c);
        foreach (var c in held) Record(c.Device, c.Control, c.Kind, c.Components, c.Unit, Vector3.Zero, usec);
        return held.Count;
    }

    /// <summary>When the first sample since the last <see cref="Clear"/> arrived (microseconds; 0 when none).</summary>
    public ulong StartUsec => _startUsec;

    /// <summary>Every channel seen, in a stable order (by device, then control).</summary>
    public List<CaptureChannel> Channels()
    {
        var list = new List<CaptureChannel>(_channels.Values);
        list.Sort(static (a, b) =>
        {
            int c = string.CompareOrdinal(a.Device, b.Device);
            return c != 0 ? c : string.CompareOrdinal(a.Control, b.Control);
        });
        return list;
    }

    /// <summary>A channel by id, or null.</summary>
    public CaptureChannel Get(string id) => _channels.TryGetValue(id, out var c) ? c : null;

    /// <summary>Forgets every sample, channel and statistic.</summary>
    public void Clear()
    {
        _channels.Clear();
        _leftSticks.Clear();
        _rightSticks.Clear();
        _head = _count = 0;
        _startUsec = 0;
        LogTotal = 0;
    }

    /// <summary>Forgets the samples and statistics but keeps the channels (so views keep their lanes).</summary>
    public void ResetStatistics()
    {
        foreach (var c in _channels.Values) c.Reset();
        _head = _count = 0;
        _startUsec = 0;
        LogTotal = 0;
    }

    /// <summary>Records one sample of a channel (made on first use).</summary>
    public CaptureChannel Record(string device, string control, CaptureKind kind, int components, string unit, Vector3 value, ulong usec)
    {
        if (!Enabled) return null;
        string id = device + "/" + control;
        if (!_channels.TryGetValue(id, out var channel)) _channels[id] = channel = new CaptureChannel(id, device, control, kind, components, unit);
        channel.Add(value, usec);
        if (_startUsec == 0 || usec < _startUsec) _startUsec = usec;
        if (Logging)
        {
            _log[_head] = new CapturedSample(usec, channel, value);
            _head = (_head + 1) % _log.Length;
            if (_count < _log.Length) _count++;
            LogTotal++;
        }
        Sampled?.Invoke(channel, value, usec);
        return channel;
    }

    private static string Pad(int device) => "pad" + device.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of a joypad axis ("LeftX"…, "axis 7" for axes past the standard six — wheels, pedals, throttles).</summary>
    public static string AxisName(int axis) => axis is >= 0 and <= 5 ? ((JoyAxis)axis).ToString() : "axis " + axis.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of a joypad button ("A", "DpadUp"…, "button 25").</summary>
    public static string ButtonName(int button) => button is >= 0 and <= (int)JoyButton.Touchpad ? ((JoyButton)button).ToString() : "button " + button.ToString(CultureInfo.InvariantCulture);

    /// <summary>Captures what an input event carries. Returns how many samples it recorded.</summary>
    public int Observe(InputEvent @event, ulong usec)
    {
        if (!Enabled || @event == null) return 0;
        switch (@event)
        {
            case InputEventJoypadMotion m:
            {
                int axis = (int)m.Axis;
                Record(Pad(m.Device), AxisName(axis), CaptureKind.Axis, 1, "", new Vector3(m.AxisValue, 0f, 0f), usec);
                if (axis <= 3)
                {
                    var sticks = axis <= 1 ? _leftSticks : _rightSticks;
                    sticks.TryGetValue(m.Device, out var s);
                    if (axis % 2 == 0) s.X = m.AxisValue; else s.Y = m.AxisValue;
                    sticks[m.Device] = s;
                    Record(Pad(m.Device), axis <= 1 ? "Left Stick" : "Right Stick", CaptureKind.Stick, 2, "", new Vector3(s.X, s.Y, 0f), usec);
                    return 2;
                }
                return 1;
            }
            case InputEventJoypadButton b:
                Record(Pad(b.Device), ButtonName((int)b.ButtonIndex), CaptureKind.Button, 1, "", new Vector3(b.Pressed ? 1f : 0f, 0f, 0f), usec);
                return 1;
            case InputEventMouseMotion mm:
            {
                int n = 0;
                if (mm.PenInverted || (mm.Pressure > 0f && mm.Pressure < 1f) || mm.Tilt != Vector2.Zero)
                {
                    Record("pen", "pressure", CaptureKind.Pen, 1, "", new Vector3(mm.Pressure, 0f, 0f), usec);
                    Record("pen", "tilt", CaptureKind.Pen, 2, "", new Vector3(mm.Tilt.X, mm.Tilt.Y, 0f), usec);
                    n += 2;
                }
                Record("mouse", "motion", CaptureKind.Mouse, 2, "px", new Vector3(mm.Relative.X, mm.Relative.Y, 0f), usec);
                Record("mouse", "screen_motion", CaptureKind.Mouse, 2, "px", new Vector3(mm.ScreenRelative.X, mm.ScreenRelative.Y, 0f), usec);
                Record("mouse", "velocity", CaptureKind.Mouse, 2, "px/s", new Vector3(mm.Velocity.X, mm.Velocity.Y, 0f), usec);
                Record("mouse", "position", CaptureKind.Mouse, 2, "px", new Vector3(mm.Position.X, mm.Position.Y, 0f), usec);
                return n + 4;
            }
            case InputEventMouseButton mb:
                if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight)
                {
                    if (!mb.Pressed) return 0;
                    float f = mb.Factor > 0f ? mb.Factor : 1f;
                    var wheel = mb.ButtonIndex switch
                    {
                        MouseButton.WheelUp => new Vector3(0f, f, 0f),
                        MouseButton.WheelDown => new Vector3(0f, -f, 0f),
                        MouseButton.WheelLeft => new Vector3(-f, 0f, 0f),
                        _ => new Vector3(f, 0f, 0f),
                    };
                    Record("mouse", "wheel", CaptureKind.Mouse, 2, "notches", wheel, usec);
                    return 1;
                }
                Record("mouse", mb.ButtonIndex.ToString(), CaptureKind.Button, 1, "", new Vector3(mb.Pressed ? 1f : 0f, 0f, 0f), usec);
                return 1;
            case InputEventPanGesture pan:
                Record("touchpad", "pan", CaptureKind.Mouse, 2, "", new Vector3(pan.Delta.X, pan.Delta.Y, 0f), usec);
                return 1;
            case InputEventMagnifyGesture magnify:
                Record("touchpad", "magnify", CaptureKind.Mouse, 1, "", new Vector3(magnify.Factor, 0f, 0f), usec);
                return 1;
            case InputEventKey k:
                if (!CaptureKeys || k.Echo) return 0;
                var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
                Record("keyboard", key.ToString(), CaptureKind.Button, 1, "", new Vector3(k.Pressed ? 1f : 0f, 0f, 0f), usec);
                return 1;
            case InputEventScreenTouch t:
                Record("touch", "finger " + t.Index.ToString(CultureInfo.InvariantCulture), CaptureKind.Touch, 3, "px", new Vector3(t.Position.X, t.Position.Y, t.Pressed ? 1f : 0f), usec);
                return 1;
            case InputEventScreenDrag d:
                Record("touch", "finger " + d.Index.ToString(CultureInfo.InvariantCulture), CaptureKind.Touch, 3, "px", new Vector3(d.Position.X, d.Position.Y, 1f), usec);
                Record("touch", "drag " + d.Index.ToString(CultureInfo.InvariantCulture), CaptureKind.Touch, 2, "px", new Vector3(d.Relative.X, d.Relative.Y, 0f), usec);
                return 2;
        }
        return 0;
    }

    /// <summary>Records a motion sensor reading of a pad (device ≥ 0) or of the handheld device (<see cref="SourceKey.Handheld"/>) when it changed.</summary>
    public bool RecordSensor(int device, MotionSensor sensor, Vector3 value, ulong usec)
    {
        string dev = device == SourceKey.Handheld ? "device" : Pad(device);
        string control = sensor.ToString().ToLowerInvariant();
        if (_channels.TryGetValue(dev + "/" + control, out var existing) && existing.Count > 0 && existing.Last == value) return false;
        string unit = sensor switch
        {
            MotionSensor.Gyroscope => "rad/s",
            MotionSensor.Magnetometer => "µT",
            _ => "m/s²",
        };
        Record(dev, control, CaptureKind.Sensor, 3, unit, value, usec);
        return true;
    }

    /// <summary>XR controller inputs read by <see cref="PollXR"/> (the names OpenXR action maps use).</summary>
    public static readonly string[] XRInputs =
    {
        "trigger", "grip", "primary", "secondary", "trigger_click", "grip_click", "primary_click", "secondary_click",
        "primary_touch", "ax_button", "by_button", "menu_button",
    };

    /// <summary>XR poses read by <see cref="PollXR"/>.</summary>
    public static readonly string[] XRPoses = { "default", "aim", "grip" };

    /// <summary>
    /// Polls XR trackers (once a frame): every pose's position (m) and rotation (rad) while tracked, every controller
    /// input that reports a value, and whether hands are tracked (with the palm's position). Devices are named
    /// "xr:&lt;tracker&gt;". Only changed values are recorded. Returns how many trackers were read (0 without XR).
    /// </summary>
    public int PollXR(ulong usec)
    {
        int count = 0;
        var trackers = XRServer.GetTrackers((int)XRServer.TrackerType.Any);
        foreach (var pair in trackers)
        {
            if (pair.Value.AsGodotObject() is not XRTracker tracker) continue;
            count++;
            string device = "xr:" + tracker.Name;
            switch (tracker)
            {
                case XRHandTracker hand:
                    RecordChanged(device, "tracked", CaptureKind.Button, 1, "", new Vector3(hand.HasTrackingData ? 1f : 0f, 0f, 0f), usec);
                    if (hand.HasTrackingData)
                        RecordChanged(device, "palm position", CaptureKind.Sensor, 3, "m", hand.GetHandJointTransform(XRHandTracker.HandJoint.Palm).Origin, usec);
                    break;
                case XRPositionalTracker positional:
                    foreach (var poseName in XRPoses)
                    {
                        if (!positional.HasPose(poseName)) continue;
                        var pose = positional.GetPose(poseName);
                        RecordChanged(device, poseName + " tracked", CaptureKind.Button, 1, "", new Vector3(pose != null && pose.HasTrackingData ? 1f : 0f, 0f, 0f), usec);
                        if (pose == null || !pose.HasTrackingData) continue;
                        RecordChanged(device, poseName + " position", CaptureKind.Sensor, 3, "m", pose.Transform.Origin, usec);
                        RecordChanged(device, poseName + " rotation", CaptureKind.Sensor, 3, "rad", pose.Transform.Basis.GetEuler(), usec);
                    }
                    if (positional is not XRControllerTracker controller) break;
                    foreach (var input in XRInputs)
                    {
                        // get_input lives on the controller tracker; the C# binding only has the old, obsolete one.
                        var value = controller.Call("get_input", input);
                        switch (value.VariantType)
                        {
                            case Variant.Type.Float:
                                RecordChanged(device, input, CaptureKind.Axis, 1, "", new Vector3((float)value.AsDouble(), 0f, 0f), usec);
                                break;
                            case Variant.Type.Bool:
                                RecordChanged(device, input, CaptureKind.Button, 1, "", new Vector3(value.AsBool() ? 1f : 0f, 0f, 0f), usec);
                                break;
                            case Variant.Type.Vector2:
                                var v = value.AsVector2();
                                RecordChanged(device, input, CaptureKind.Stick, 2, "", new Vector3(v.X, v.Y, 0f), usec);
                                break;
                        }
                    }
                    break;
            }
        }
        return count;
    }

    /// <summary>Records a polled value only when it changed (or is the channel's first).</summary>
    private void RecordChanged(string device, string control, CaptureKind kind, int components, string unit, Vector3 value, ulong usec)
    {
        // A channel emptied by ResetStatistics records its next reading, even an unchanged one.
        if (_channels.TryGetValue(device + "/" + control, out var channel) && channel.Count > 0 && channel.Last == value) return;
        Record(device, control, kind, components, unit, value, usec);
    }

    /// <summary>
    /// Polls motion sensors once (call every frame): the gyroscope and accelerometer of every connected pad
    /// that has them (turning its sensors on), and the handheld device's gyroscope, accelerometer, gravity and
    /// magnetometer when they report anything. Only changed readings are recorded.
    /// </summary>
    public void PollMotionSensors(ulong usec, bool joypads = true, bool handheld = true)
    {
        if (!Enabled) return;
        if (joypads)
            foreach (int pad in Input.GetConnectedJoypads())
            {
                if (!Input.HasJoyMotionSensors(pad)) continue;
                if (!Input.IsJoyMotionSensorsEnabled(pad)) Input.SetJoyMotionSensorsEnabled(pad, true);
                RecordSensor(pad, MotionSensor.Gyroscope, Input.GetJoyGyroscope(pad), usec);
                RecordSensor(pad, MotionSensor.Accelerometer, Input.GetJoyAccelerometer(pad), usec);
            }
        if (joypads)
            foreach (int pad in Input.GetConnectedJoypads()) PollTouchpads(pad, usec);
        if (!handheld) return;
        TryHandheld(MotionSensor.Gyroscope, Input.GetGyroscope(), usec);
        TryHandheld(MotionSensor.Accelerometer, Input.GetAccelerometer(), usec);
        TryHandheld(MotionSensor.Gravity, Input.GetGravity(), usec);
        TryHandheld(MotionSensor.Magnetometer, Input.GetMagnetometer(), usec);
    }

    /// <summary>
    /// Records a joypad's touchpads (Godot 4.8): "touchpad fingers" (how many touch it), and per finger touching
    /// "touchpad finger N" (position, 0…1 from the top-left) and "touchpad pressure N". A lifted finger keeps its
    /// last position (the count tells it lifted). Only changes are recorded.
    /// </summary>
    public void PollTouchpads(int pad, ulong usec)
    {
        int touchpads = Input.GetJoyNumTouchpads(pad);
        for (int t = 0; t < touchpads; t++)
        {
            string prefix = t == 0 ? "touchpad" : $"touchpad{t}";
            var fingers = Input.GetJoyTouchpadFingers(pad, t);
            RecordChanged(Pad(pad), prefix + " fingers", CaptureKind.Touchpad, 1, "", new Vector3(fingers.Length, 0f, 0f), usec);
            for (int slot = 0; slot < fingers.Length && slot < 4; slot++)
            {
                var position = Input.GetJoyTouchpadFingerPosition(pad, t, fingers[slot]);
                float pressure = Input.GetJoyTouchpadFingerPressure(pad, t, fingers[slot]);
                RecordChanged(Pad(pad), $"{prefix} finger {slot + 1}", CaptureKind.Touchpad, 2, "", new Vector3(position.X, position.Y, 0f), usec);
                if (pressure >= 0f) RecordChanged(Pad(pad), $"{prefix} pressure {slot + 1}", CaptureKind.Touchpad, 1, "", new Vector3(pressure, 0f, 0f), usec);
            }
        }
    }

    private void TryHandheld(MotionSensor sensor, Vector3 value, ulong usec)
    {
        // Desktops report zeros for sensors they do not have: only start a channel once something is there.
        if (value == Vector3.Zero && !_channels.ContainsKey("device/" + sensor.ToString().ToLowerInvariant())) return;
        RecordSensor(SourceKey.Handheld, sensor, value, usec);
    }

    /// <summary>Copies the log (oldest first), optionally only channels whose id contains <paramref name="filter"/>, at most the newest <paramref name="max"/> samples.</summary>
    public int CopyLog(List<CapturedSample> into, string filter = null, int max = int.MaxValue)
    {
        into.Clear();
        for (int i = _count - 1; i >= 0 && into.Count < max; i--)
        {
            var s = _log[(_head - _count + i + _log.Length) % _log.Length];
            if (string.IsNullOrEmpty(filter) || s.Channel.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)) into.Add(s);
        }
        into.Reverse();
        return into.Count;
    }

    /// <summary>Per-channel statistics as text.</summary>
    public string Summary()
    {
        var text = new StringBuilder();
        text.AppendLine("Input capture — event channels show measured arrival rates (not hardware polling rates); sensors are polled once a frame.");
        foreach (var c in Channels()) text.AppendLine("  " + c);
        return text.ToString();
    }

    /// <summary>The log as CSV: time (s from the first sample), the gap since the channel's previous sample (ms), device, control, x, y, z, unit.</summary>
    public string ToCsv(string filter = null)
    {
        var samples = new List<CapturedSample>();
        CopyLog(samples, filter);
        var previous = new Dictionary<CaptureChannel, ulong>();
        var text = new StringBuilder("time_s,gap_ms,device,control,x,y,z,unit\n");
        foreach (var s in samples)
        {
            string gap = previous.TryGetValue(s.Channel, out var p) ? ((s.Usec - p) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) : "";
            previous[s.Channel] = s.Usec;
            text.Append(CultureInfo.InvariantCulture, $"{(s.Usec - _startUsec) / 1_000_000.0:0.000000},{gap},{Csv(s.Channel.Device)},{Csv(s.Channel.Control)},{s.Value.X:0.######},{s.Value.Y:0.######},{s.Value.Z:0.######},{Csv(s.Channel.Unit)}\n");
        }
        return text.ToString();
    }

    /// <summary>A CSV field: quoted, with quotes doubled (device and control names can hold commas — XR trackers).</summary>
    private static string Csv(string field) => "\"" + (field ?? string.Empty).Replace("\"", "\"\"") + "\"";

    /// <summary>The channels' statistics and the log as JSON.</summary>
    public string ToJson(string filter = null)
    {
        var channels = new JsonArray();
        foreach (var c in Channels())
            channels.Add(new JsonObject
            {
                ["id"] = c.Id, ["device"] = c.Device, ["control"] = c.Control, ["kind"] = c.Kind.ToString(), ["components"] = c.Components,
                ["unit"] = c.Unit, ["samples"] = c.Count, ["rate"] = Math.Round(c.Rate, 2), ["rate_kind"] = c.Polled ? "polled" : "measured_arrival",
                ["min"] = new JsonArray(c.Min.X, c.Min.Y, c.Min.Z), ["max"] = new JsonArray(c.Max.X, c.Max.Y, c.Max.Z),
                ["mean"] = new JsonArray(c.Mean.X, c.Mean.Y, c.Mean.Z), ["stddev"] = new JsonArray(c.StdDev.X, c.StdDev.Y, c.StdDev.Z),
            });
        var samples = new List<CapturedSample>();
        CopyLog(samples, filter);
        var log = new JsonArray();
        foreach (var s in samples)
            log.Add(new JsonArray(Math.Round((s.Usec - _startUsec) / 1_000_000.0, 6), s.Channel.Id, s.Value.X, s.Value.Y, s.Value.Z));
        return new JsonObject { ["format"] = 1, ["channels"] = channels, ["log"] = log }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>Saves the log: CSV when the path ends in ".csv", JSON otherwise.</summary>
    public Error Save(string path, string filter = null)
    {
        var folder = path.GetBaseDir();
        if (!string.IsNullOrEmpty(folder)) DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder));
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null) return FileAccess.GetOpenError();
        file.StoreString(path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? ToCsv(filter) : ToJson(filter));
        return Error.Ok;
    }
}
