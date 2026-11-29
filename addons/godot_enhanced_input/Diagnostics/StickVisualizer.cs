using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Draws a <see cref="StickAnalyzer"/>: the unit circle, a fading trail of recent positions, the outline the
/// stick reached in each direction, the resting point and a deadzone ring, the current position, and the
/// measurements under it (axes, circularity error, resolution estimate, drift and noise, measured rate).
/// Used by <see cref="InputScopeView"/> (the editor dock's Live input tab) and by <see cref="CalibrationWizard"/>; add it to a settings or
/// debug screen and feed its <see cref="Analyzer"/>.
/// </summary>
[Tool]
[GlobalClass]
public partial class StickVisualizer : Control
{
    private readonly List<Vector2> _trail = new();

    /// <summary>The measurements shown.</summary>
    public StickAnalyzer Analyzer { get; set; } = new();

    /// <summary>A heading ("Left Stick").</summary>
    [Export] public string Title { get; set; } = "Stick";

    /// <summary>Colour of the trail.</summary>
    [Export] public Color TrailColor { get; set; } = new(0.2f, 0.6f, 1f);

    /// <summary>Colour of the outer circle.</summary>
    [Export] public Color CircleColor { get; set; } = new(0.85f, 0.85f, 0.3f);

    /// <summary>A deadzone ring to draw (0: none).</summary>
    [Export(PropertyHint.Range, "0,0.9,0.01")] public float Deadzone { get; set; } = 0.15f;

    /// <summary>Show the measured arrival rate (off when the readings are polled once a frame, which would only show the frame rate).</summary>
    [Export] public bool ShowRate { get; set; } = true;

    /// <summary>Show the measurements under the plot.</summary>
    [Export] public bool ShowStats { get; set; } = true;

    private const float StatsHeight = 92f;

    /// <summary>Creates the visualizer.</summary>
    public StickVisualizer()
    {
        CustomMinimumSize = new Vector2(220, 300);
        ClipContents = true;
    }

    private static string F(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>The measurement lines shown under the plot.</summary>
    public List<string> StatLines()
    {
        var a = Analyzer;
        var lines = new List<string>
        {
            $"X {F(a.Current.X)}    Y {F(a.Current.Y)}",
        };
        float circle = a.CircularityError;
        // A circularity figure from part of the circle is not a measurement: say it is incomplete until 95 %.
        lines.Add(circle < 0f || a.EdgeCoverage < CalibrationResult.MinimumCoverage
            ? string.Create(CultureInfo.InvariantCulture, $"Circularity: incomplete — rotate around the edge ({a.EdgeCoverage * 100f:0}% of directions)")
            : string.Create(CultureInfo.InvariantCulture, $"Circularity error {circle * 100f:0.0}%  ({a.EdgeCoverage * 100f:0}% of directions)"));
        int bits = a.ResolutionBits;
        lines.Add(bits == 0 ? "Resolution: move slowly to estimate" : $"Resolution ≈ {bits} bits, estimated (smallest step {a.SmallestStep.X.ToString("0.#####", CultureInfo.InvariantCulture)})");
        lines.Add(a.RestSamples < 10
            ? "Drift: let go of the stick to measure"
            : string.Create(CultureInfo.InvariantCulture, $"Drift {a.Drift:0.0000}  noise ±{a.Noise:0.0000}"));
        if (ShowRate) lines.Add(string.Create(CultureInfo.InvariantCulture, $"Rate {a.SampleRate:0} /s measured (peak {a.PeakRate:0} /s)"));
        return lines;
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int fontSize = GetThemeDefaultFontSize();
        var text = new Color(0.85f, 0.85f, 0.85f);
        var dim = new Color(0.6f, 0.6f, 0.6f, 0.5f);
        var size = Size;
        float statsHeight = ShowStats ? StatsHeight : 0f;
        float titleHeight = fontSize + 6f;
        float r = Mathf.Max(10f, Mathf.Min(size.X, size.Y - statsHeight - titleHeight) * 0.5f - 6f);
        var c = new Vector2(size.X * 0.5f, titleHeight + r + 4f);

        DrawString(font, new Vector2(4, fontSize + 2), Title, HorizontalAlignment.Left, -1, fontSize, text);
        DrawCircle(c, r, new Color(0f, 0f, 0f, 0.25f));
        DrawLine(c - new Vector2(r, 0), c + new Vector2(r, 0), dim);
        DrawLine(c - new Vector2(0, r), c + new Vector2(0, r), dim);
        if (Deadzone > 0f) DrawArc(c, Deadzone * r, 0, Mathf.Tau, 48, dim, 1f);
        DrawArc(c, r, 0, Mathf.Tau, 96, CircleColor, 2f);

        var a = Analyzer;
        // The outline reached in each direction.
        if (a.EdgeCoverage > 0f)
        {
            var outline = new Color(TrailColor.Lerp(Colors.White, 0.5f), 0.7f);
            for (int s = 0; s < a.Sectors; s++)
            {
                float r0 = a.SectorRadius(s), r1 = a.SectorRadius(s + 1);
                if (r0 < a.EdgeRadius || r1 < a.EdgeRadius) continue;
                float t0 = (s + 0.5f) / a.Sectors * Mathf.Tau, t1 = (s + 1.5f) / a.Sectors * Mathf.Tau;
                DrawLine(c + Vector2.FromAngle(t0) * Mathf.Min(r0, 1.2f) * r, c + Vector2.FromAngle(t1) * Mathf.Min(r1, 1.2f) * r, outline, 1.5f);
            }
        }

        // The trail, fading towards the oldest point.
        a.CopyTrail(_trail);
        for (int i = 1; i < _trail.Count; i++)
        {
            float alpha = 0.1f + 0.9f * i / _trail.Count;
            DrawLine(c + Clamp(_trail[i - 1]) * r, c + Clamp(_trail[i]) * r, new Color(TrailColor, alpha), 2f);
        }

        if (a.RestSamples >= 10) DrawArc(c + Clamp(a.RestMean) * r, 5f, 0, Mathf.Tau, 16, new Color(0.95f, 0.25f, 0.2f), 2f);
        DrawLine(c, c + Clamp(a.Current) * r, new Color(1, 1, 1, 0.6f), 1.5f);
        DrawCircle(c + Clamp(a.Current) * r, 5f, Colors.White);

        if (!ShowStats) return;
        float y = c.Y + r + 8f + fontSize;
        foreach (var line in StatLines())
        {
            DrawString(font, new Vector2(4, y), line, HorizontalAlignment.Left, size.X - 8, fontSize - 1, text);
            y += fontSize + 2;
        }
    }

    private static Vector2 Clamp(Vector2 v) => v.Length() > 1.2f ? v.Normalized() * 1.2f : v;
}
