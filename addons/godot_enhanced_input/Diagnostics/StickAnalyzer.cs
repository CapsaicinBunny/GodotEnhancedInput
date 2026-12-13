using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Measures a two-axis stick from its readings: a trail of recent positions, the outline it reaches in
/// every direction (and how far that is from a circle), the smallest step its axes report (an estimate of
/// their resolution), where it rests and how much it shakes there, and how often new readings arrived.
/// Feed it with <see cref="Add"/>; <see cref="StickVisualizer"/> draws it.
/// </summary>
public sealed class StickAnalyzer
{
    private readonly Vector2[] _trail;
    private int _head, _count;
    private readonly float[] _sectorRadius;
    private float _minStepX = float.MaxValue, _minStepY = float.MaxValue;
    private Vector2 _restMean, _restM2;
    private long _restSamples;

    /// <summary>Creates an analyzer keeping the last <paramref name="trailLength"/> positions, with the outline measured in <paramref name="sectors"/> directions.</summary>
    public StickAnalyzer(int trailLength = 2048, int sectors = 72)
    {
        _trail = new Vector2[Math.Max(2, trailLength)];
        _sectorRadius = new float[Math.Max(8, sectors)];
    }

    /// <summary>Readings closer than this to the centre, and still, count as "at rest".</summary>
    public float RestRadius { get; set; } = 0.25f;

    /// <summary>Movement between two readings up to this counts as still.</summary>
    public float StillStep { get; set; } = 0.02f;

    /// <summary>A direction counts as reached at its edge once the stick went at least this far in it.</summary>
    public float EdgeRadius { get; set; } = 0.7f;

    /// <summary>The latest position.</summary>
    public Vector2 Current { get; private set; }

    /// <summary>Readings received.</summary>
    public long Samples { get; private set; }

    /// <summary>Distinct moments readings arrived at.</summary>
    public long Arrivals { get; private set; }

    private ulong _firstUsec, _lastUsec, _minIntervalUsec = ulong.MaxValue;

    /// <summary>Readings per second over the span measured (a measured arrival rate, not the hardware polling rate).</summary>
    public double SampleRate => Arrivals < 2 || _lastUsec <= _firstUsec ? 0.0 : (Arrivals - 1) * 1_000_000.0 / (_lastUsec - _firstUsec);

    /// <summary>The fastest rate seen between two arrivals (1 / shortest gap); 0 when unknown.</summary>
    public double PeakRate => _minIntervalUsec == ulong.MaxValue ? 0.0 : 1_000_000.0 / _minIntervalUsec;

    /// <summary>How many directions the outline is measured in.</summary>
    public int Sectors => _sectorRadius.Length;

    // Which of `sectors` equal slices a direction falls in, sector 0 starting at right and turning clockwise on screen.
    // In double precision: the float atan2 of a reading straight left is π rounded down on some platforms' math
    // libraries and up on others, which put the same reading in sector 3 on one machine and 4 on another. The double
    // atan2 of an axis direction is exact everywhere (IEEE 754 special cases), so readings on a boundary land the same.
    internal static int SectorOf(Vector2 value, int sectors)
    {
        double angle = Math.Atan2(value.Y, value.X);
        if (angle < 0) angle += Math.Tau;
        return Math.Min(sectors - 1, (int)(angle / Math.Tau * sectors));
    }

    /// <summary>The furthest the stick went in one direction (sector 0 points right, then clockwise on screen).</summary>
    public float SectorRadius(int sector) => _sectorRadius[(sector % Sectors + Sectors) % Sectors];

    /// <summary>The share of directions in which the stick reached its edge (see <see cref="EdgeRadius"/>).</summary>
    public float EdgeCoverage
    {
        get
        {
            int n = 0;
            foreach (var r in _sectorRadius) if (r >= EdgeRadius) n++;
            return n / (float)Sectors;
        }
    }

    /// <summary>
    /// How far the outline the stick reached is from a unit circle: the average of |1 − radius| over the
    /// directions where it reached its edge, as a fraction (0.03 = 3 %). Negative until at least a quarter of
    /// the directions were reached — rotate the stick around its edge to measure it.
    /// </summary>
    public float CircularityError
    {
        get
        {
            float sum = 0f;
            int n = 0;
            foreach (var r in _sectorRadius)
                if (r >= EdgeRadius) { sum += Mathf.Abs(1f - r); n++; }
            return n < Sectors / 4 ? -1f : sum / n;
        }
    }

    /// <summary>The smallest non-zero change seen on the X and Y axes (0 when none yet).</summary>
    public Vector2 SmallestStep => new(_minStepX == float.MaxValue ? 0f : _minStepX, _minStepY == float.MaxValue ? 0f : _minStepY);

    /// <summary>
    /// An estimate of the axes' resolution in bits, from the smallest step either axis reported over its
    /// −1…1 range (move the stick slowly to find it). A lower bound when movement was coarse; 0 when unknown.
    /// </summary>
    public int ResolutionBits
    {
        get
        {
            float step = Mathf.Min(_minStepX, _minStepY);
            if (step == float.MaxValue || step <= 0f) return 0;
            return Math.Clamp((int)Math.Round(Math.Log2(2.0 / step)), 1, 24);
        }
    }

    /// <summary>The average resting position (where a centred stick really sits).</summary>
    public Vector2 RestMean => _restMean;

    /// <summary>How far the resting position is from the centre.</summary>
    public float Drift => _restMean.Length();

    /// <summary>The larger standard deviation of the two axes at rest.</summary>
    public float Noise => _restSamples < 2 ? 0f : Mathf.Sqrt(Mathf.Max(_restM2.X, _restM2.Y) / (_restSamples - 1));

    /// <summary>Readings taken at rest.</summary>
    public long RestSamples => _restSamples;

    /// <summary>Adds a reading that arrived at <paramref name="usec"/> (microseconds).</summary>
    public void Add(Vector2 value, ulong usec)
    {
        if (Samples > 0)
        {
            float dx = Mathf.Abs(value.X - Current.X), dy = Mathf.Abs(value.Y - Current.Y);
            if (dx > 1e-7f) _minStepX = Mathf.Min(_minStepX, dx);
            if (dy > 1e-7f) _minStepY = Mathf.Min(_minStepY, dy);
            if (usec > _lastUsec)
            {
                _minIntervalUsec = Math.Min(_minIntervalUsec, usec - _lastUsec);
                Arrivals++;
            }
        }
        else
        {
            _firstUsec = usec;
            Arrivals = 1;
        }
        bool still = Samples == 0 || (value - Current).Length() <= StillStep;
        _lastUsec = Math.Max(_lastUsec, usec);
        Samples++;
        Current = value;

        _trail[_head] = value;
        _head = (_head + 1) % _trail.Length;
        if (_count < _trail.Length) _count++;

        float radius = value.Length();
        if (radius > 1e-4f)
        {
            int sector = SectorOf(value, Sectors);
            if (radius > _sectorRadius[sector]) _sectorRadius[sector] = radius;
        }

        if (still && radius <= RestRadius)
        {
            _restSamples++;
            var d = value - _restMean;
            _restMean += d / _restSamples;
            var d2 = value - _restMean;
            _restM2 += new Vector2(d.X * d2.X, d.Y * d2.Y);
        }
    }

    /// <summary>The trail, oldest first.</summary>
    public int CopyTrail(List<Vector2> into)
    {
        into.Clear();
        for (int i = 0; i < _count; i++) into.Add(_trail[(_head - _count + i + _trail.Length) % _trail.Length]);
        return _count;
    }

    /// <summary>Forgets everything measured.</summary>
    public void Clear()
    {
        _head = _count = 0;
        Array.Clear(_sectorRadius);
        _minStepX = _minStepY = float.MaxValue;
        _restMean = _restM2 = Vector2.Zero;
        _restSamples = 0;
        Samples = Arrivals = 0;
        _firstUsec = _lastUsec = 0;
        _minIntervalUsec = ulong.MaxValue;
        Current = Vector2.Zero;
    }
}
