using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Receives every value written to a user's raw input channels (<see cref="InputUserDiagnostics.StartHardwareMonitor"/> attaches one).</summary>
public interface IRawInputObserver
{
    /// <summary>A channel was set to <paramref name="value"/> at <paramref name="usec"/> (microseconds on the state's clock).</summary>
    void OnChannelSet(in SourceKey key, Vector4 value, ulong usec);
}

/// <summary>
/// What an <see cref="InputChannelMonitor"/> measured for one control: the range it reached, where it rests
/// and how much it jitters there (drift and noise), and how often new values arrived.
/// <para>The sample rate is the rate at which <i>changed</i> values reached the user (Godot reports a
/// joypad axis only when it changes, and delivers events once per frame unless agile event flushing is
/// on): it is a lower bound of the hardware polling rate, not the polling rate itself, and says nothing
/// about end-to-end latency.</para>
/// </summary>
public sealed class ControlStatistics
{
    private Vector4 _restM2;
    private double _jitterSum;
    private long _jitterCount;

    /// <summary>Creates statistics for one channel.</summary>
    public ControlStatistics(SourceKey key) => Key = key;

    /// <summary>The channel.</summary>
    public SourceKey Key { get; }
    /// <summary>A readable name for the channel ("joypad 0 axis LeftX").</summary>
    public string Name => Describe(Key);
    /// <summary>Whether the control is analog (axes, sensors, pressure, backend controls) rather than a button.</summary>
    public bool IsAnalog => Key.Kind is RawKind.JoyAxis or RawKind.Motion or RawKind.DeviceControl or RawKind.PenPressure or RawKind.PenTilt or RawKind.Virtual or RawKind.JoyTouchpad;
    /// <summary>Values received.</summary>
    public long Samples { get; private set; }
    /// <summary>Distinct moments values arrived at (one event can write a channel twice, e.g. through zero when a stick changes side).</summary>
    public long Arrivals { get; private set; }
    /// <summary>When the first value arrived (microseconds).</summary>
    public ulong FirstUsec { get; private set; }
    /// <summary>When the last value arrived (microseconds).</summary>
    public ulong LastUsec { get; private set; }
    /// <summary>The shortest gap between two arrivals (microseconds).</summary>
    public ulong MinIntervalUsec { get; private set; } = ulong.MaxValue;
    /// <summary>The latest value.</summary>
    public Vector4 Current { get; private set; }
    /// <summary>The smallest value seen, per component.</summary>
    public Vector4 Min { get; private set; } = new(float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue);
    /// <summary>The largest value seen, per component.</summary>
    public Vector4 Max { get; private set; } = new(float.MinValue, float.MinValue, float.MinValue, float.MinValue);
    /// <summary>Values received while the control was at rest (within the monitor's rest radius, and still).</summary>
    public long RestSamples { get; private set; }
    /// <summary>The average resting value: a stick or pedal that does not return to zero drifts by this much.</summary>
    public Vector4 RestMean { get; private set; }

    /// <summary>The standard deviation of the resting values, per component (noise at rest).</summary>
    public Vector4 RestNoise => RestSamples < 2 ? Vector4.Zero : new Vector4(
        Mathf.Sqrt(_restM2.X / (RestSamples - 1)), Mathf.Sqrt(_restM2.Y / (RestSamples - 1)),
        Mathf.Sqrt(_restM2.Z / (RestSamples - 1)), Mathf.Sqrt(_restM2.W / (RestSamples - 1)));

    /// <summary>How far the resting value is from zero.</summary>
    public float Drift => RestMean.Length();

    /// <summary>The largest per-component noise at rest.</summary>
    public float Noise
    {
        get
        {
            var n = RestNoise;
            return Mathf.Max(Mathf.Max(n.X, n.Y), Mathf.Max(n.Z, n.W));
        }
    }

    /// <summary>The average change between two consecutive values that moved only a little (jitter).</summary>
    public float Jitter => _jitterCount == 0 ? 0f : (float)(_jitterSum / _jitterCount);

    /// <summary>Changed values per second over the span measured (measured arrival rate, see the class remarks).</summary>
    public double SampleRate => Arrivals < 2 || LastUsec <= FirstUsec ? 0.0 : (Arrivals - 1) * 1_000_000.0 / (LastUsec - FirstUsec);

    /// <summary>The fastest rate seen between two arrivals (1 / shortest gap); 0 when unknown.</summary>
    public double PeakRate => MinIntervalUsec == ulong.MaxValue ? 0.0 : 1_000_000.0 / MinIntervalUsec;

    internal void Add(Vector4 value, ulong usec, float restRadius, float jitterBand)
    {
        // At rest: near zero and still (moving no more than jitter since the last value).
        bool still = Samples == 0 || (value - Current).Length() <= jitterBand;
        if (Samples == 0)
        {
            FirstUsec = usec;
            Arrivals = 1;
        }
        else
        {
            if (usec > LastUsec)
            {
                MinIntervalUsec = Math.Min(MinIntervalUsec, usec - LastUsec);
                Arrivals++;
            }
            float step = (value - Current).Length();
            if (step > 0f && step <= jitterBand) { _jitterSum += step; _jitterCount++; }
        }
        LastUsec = usec;
        Samples++;
        Current = value;
        Min = new Vector4(Mathf.Min(Min.X, value.X), Mathf.Min(Min.Y, value.Y), Mathf.Min(Min.Z, value.Z), Mathf.Min(Min.W, value.W));
        Max = new Vector4(Mathf.Max(Max.X, value.X), Mathf.Max(Max.Y, value.Y), Mathf.Max(Max.Z, value.Z), Mathf.Max(Max.W, value.W));
        if (still && value.Length() <= restRadius)
        {
            // Welford's running mean and variance.
            RestSamples++;
            var delta = value - RestMean;
            RestMean += delta / RestSamples;
            var delta2 = value - RestMean;
            _restM2 += new Vector4(delta.X * delta2.X, delta.Y * delta2.Y, delta.Z * delta2.Z, delta.W * delta2.W);
        }
    }

    /// <summary>A readable name for a channel.</summary>
    public static string Describe(in SourceKey key)
    {
        string device = key.Device == SourceKey.AnyDevice ? "" : key.Device == SourceKey.Handheld ? "handheld " : $"#{key.Device} ";
        return key.Kind switch
        {
            RawKind.JoyAxis => $"joypad {device}axis {(JoyAxis)key.Code}",
            RawKind.JoyButton => $"joypad {device}button {(JoyButton)key.Code}",
            RawKind.Motion => $"{device}sensor {(MotionSensor)key.Code}",
            RawKind.PhysicalKey or RawKind.LogicalKey or RawKind.KeyLabel => $"key {key.KeyCode}",
            RawKind.MouseButton => $"mouse button {(MouseButton)key.Code}",
            RawKind.DeviceControl => $"{key.Name} {device}".TrimEnd(),
            RawKind.Virtual => $"virtual {key.Name}",
            _ => $"{key.Kind} {device}{key.Code}".TrimEnd(),
        };
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        var text = new StringBuilder(Name);
        text.Append(CultureInfo.InvariantCulture, $": {Samples} values, {SampleRate:0.#}/s measured");
        if (IsAnalog && Samples > 0)
        {
            text.Append(CultureInfo.CurrentCulture, $", range x {Fmt.Num(Min.X, Fmt.Brief)}…{Fmt.Num(Max.X, Fmt.Brief)}");
            if (Max.Y > Min.Y || Min.Y != 0f) text.Append(CultureInfo.CurrentCulture, $", y {Fmt.Num(Min.Y, Fmt.Brief)}…{Fmt.Num(Max.Y, Fmt.Brief)}");
            if (RestSamples > 0) text.Append(CultureInfo.CurrentCulture, $", rest {Fmt.Num(RestMean.X, Fmt.Brief)}/{Fmt.Num(RestMean.Y, Fmt.Brief)} (drift {Fmt.Num(Drift, Fmt.Brief)}, noise {Fmt.Num(Noise, Fmt.Brief)})");
        }
        return text.ToString();
    }
}

/// <summary>
/// Hardware diagnostics: watches every value a user's devices write (attach with
/// <see cref="InputUserDiagnostics.StartHardwareMonitor"/>, or feed it yourself with <see cref="Observe"/>) and keeps
/// per-control statistics — range reached, resting offset (drift), noise and jitter at rest, and the
/// measured rate new values arrived at — plus a list of <see cref="Findings"/> (a drifting stick, a noisy
/// axis, a pedal that never reached its end).
/// </summary>
public sealed class InputChannelMonitor : IRawInputObserver
{
    private readonly Dictionary<SourceKey, ControlStatistics> _stats = new();

    /// <summary>While false, values are ignored.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Analog values within this distance of zero, and moving no more than <see cref="JitterBand"/> since the last, count as "at rest" (for drift and noise).</summary>
    public float RestRadius { get; set; } = 0.25f;

    /// <summary>Changes up to this size between two values count as jitter rather than movement.</summary>
    public float JitterBand { get; set; } = 0.05f;

    /// <summary>A resting offset above this is reported as drift.</summary>
    public float DriftThreshold { get; set; } = 0.05f;

    /// <summary>Noise at rest above this is reported.</summary>
    public float NoiseThreshold { get; set; } = 0.02f;

    /// <summary>Only watch channels of these kinds (null: every kind).</summary>
    public HashSet<RawKind> Kinds { get; set; }

    /// <summary>The statistics of every channel seen.</summary>
    public IReadOnlyCollection<ControlStatistics> Controls => _stats.Values;

    /// <summary>The statistics of a channel, or null when it was not seen.</summary>
    public ControlStatistics Get(in SourceKey key) => _stats.TryGetValue(key, out var s) ? s : null;

    /// <summary>Forgets everything measured.</summary>
    public void Clear() => _stats.Clear();

    /// <inheritdoc/>
    public void OnChannelSet(in SourceKey key, Vector4 value, ulong usec) => Observe(key, value, usec);

    /// <summary>Counts one value of a channel that arrived at <paramref name="usec"/>.</summary>
    public void Observe(in SourceKey key, Vector4 value, ulong usec)
    {
        if (!Enabled || (Kinds != null && !Kinds.Contains(key.Kind))) return;
        if (!_stats.TryGetValue(key, out var stats)) _stats[key] = stats = new ControlStatistics(key);
        stats.Add(value, usec, RestRadius, JitterBand);
    }

    /// <summary>Feeds a Godot event (joypad axes and buttons, keys, mouse buttons) — for tools without a user.</summary>
    public void Observe(InputEvent @event, ulong usec)
    {
        switch (@event)
        {
            case InputEventJoypadMotion m: Observe(SourceKey.ForJoyAxis(m.Axis, m.Device), new Vector4(m.AxisValue, 0f, 0f, 0f), usec); break;
            case InputEventJoypadButton b: Observe(SourceKey.ForJoyButton(b.ButtonIndex, b.Device), new Vector4(b.Pressed ? 1f : 0f, 0f, 0f, 0f), usec); break;
            case InputEventKey { Echo: false } k: Observe(SourceKey.ForKey(InputEvents.EffectiveKey(k)), new Vector4(k.Pressed ? 1f : 0f, 0f, 0f, 0f), usec); break;
            case InputEventMouseButton mb: Observe(SourceKey.ForMouseButton(mb.ButtonIndex), new Vector4(mb.Pressed ? 1f : 0f, 0f, 0f, 0f), usec); break;
        }
    }

    /// <summary>What looks wrong: drifting or noisy controls at rest, and axes that did not reach their ends.</summary>
    public List<string> Findings() => Findings(null);

    /// <summary>The findings about the controls a filter keeps (null: every control).</summary>
    public List<string> Findings(Func<ControlStatistics, bool> filter)
    {
        var findings = new List<string>();
        foreach (var s in Sorted())
        {
            if (filter != null && !filter(s)) continue;
            if (!s.IsAnalog || s.Key.Kind == RawKind.Motion) continue;   // sensors are judged by the gyroscope bias step of calibration
            if (s.RestSamples >= 10 && s.Drift > DriftThreshold)
                findings.Add(string.Create(CultureInfo.InvariantCulture, $"{s.Name} drifts: rests at {s.RestMean.X:0.###}, {s.RestMean.Y:0.###} (offset {s.Drift:0.###}); calibrate it or raise its deadzone."));
            if (s.RestSamples >= 10 && s.Noise > NoiseThreshold)
                findings.Add(string.Create(CultureInfo.InvariantCulture, $"{s.Name} is noisy at rest (±{s.Noise:0.###}); a deadzone of at least {Mathf.Min(0.5f, s.Drift + s.Noise * 4f):0.##} hides it."));
            if (s.Key.Kind == RawKind.JoyAxis && s.Samples >= 20 && s.Max.X < 0.95f && s.Min.X > -0.95f && s.Max.X - s.Min.X > 0.3f)
                findings.Add(string.Create(CultureInfo.InvariantCulture, $"{s.Name} only reached {s.Min.X:0.##}…{s.Max.X:0.##}: move it to its ends, or calibrate its range."));
        }
        return findings;
    }

    /// <summary>The controls in a stable order (by kind, device, code).</summary>
    public List<ControlStatistics> Sorted()
    {
        var list = new List<ControlStatistics>(_stats.Values);
        list.Sort(static (a, b) =>
        {
            int c = a.Key.Kind.CompareTo(b.Key.Kind);
            if (c == 0) c = a.Key.Device.CompareTo(b.Key.Device);
            if (c == 0) c = a.Key.Code.CompareTo(b.Key.Code);
            if (c == 0) c = string.CompareOrdinal(a.Key.Name, b.Key.Name);
            return c;
        });
        return list;
    }

    /// <summary>Every control's statistics and the findings, as text.</summary>
    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine("Controls (sample rates are measured arrival rates of changed values, not hardware polling rates):");
        foreach (var s in Sorted()) text.AppendLine("  " + s);
        var findings = Findings();
        if (findings.Count > 0)
        {
            text.AppendLine("Findings:");
            foreach (var f in findings) text.AppendLine("  - " + f);
        }
        return text.ToString();
    }
}
