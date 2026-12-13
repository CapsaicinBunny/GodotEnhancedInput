using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Draws a <see cref="StickAnalyzer"/>: the unit circle, a fading trail of recent positions, the outline the
/// stick reached in each direction, the resting point and a deadzone ring, the current position, and the
/// measurements under it (axes, circularity error, resolution estimate, drift and noise, measured rate).
/// Optionally a ring of segments around the circle shows which directions were covered, and the outline is traced
/// as one line (as the calibration wizard draws it).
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

    /// <summary>Width of the outer circle (scaled by <see cref="LineScale"/>).</summary>
    [Export(PropertyHint.Range, "0.5,8,0.5")] public float CircleWidth { get; set; } = 2f;

    /// <summary>Width of the traced outline (scaled by <see cref="LineScale"/>; see <see cref="TraceOutline"/>).</summary>
    [Export(PropertyHint.Range, "0.5,8,0.5")] public float OutlineWidth { get; set; } = 2.5f;

    /// <summary>A deadzone ring to draw (0: none).</summary>
    [Export(PropertyHint.Range, "0,0.9,0.01")] public float Deadzone { get; set; } = 0.15f;

    /// <summary>Show the measured arrival rate (off when the readings are polled once a frame, which would only show the frame rate).</summary>
    [Export] public bool ShowRate { get; set; } = true;

    /// <summary>Show the measurements under the plot.</summary>
    [Export] public bool ShowStats { get; set; } = true;

    /// <summary>Draw <see cref="Title"/> above the plot (off when a panel around it carries the heading).</summary>
    [Export] public bool ShowTitle { get; set; } = true;

    /// <summary>Draw the fading trail of recent positions.</summary>
    [Export] public bool ShowTrail { get; set; } = true;

    /// <summary>Fade the trail towards its oldest point (off: every reading kept is drawn at full strength).</summary>
    [Export] public bool TrailFade { get; set; } = true;

    /// <summary>Width of the trail (scaled by <see cref="LineScale"/>).</summary>
    [Export(PropertyHint.Range, "0.5,8,0.5")] public float TrailWidth { get; set; } = 2f;

    /// <summary>Draw a line from the centre to the current position.</summary>
    [Export] public bool ShowPointer { get; set; } = true;

    /// <summary>Mark the measured resting point with a small red ring.</summary>
    [Export] public bool ShowRestMarker { get; set; } = true;

    /// <summary>
    /// Trace the outline the stick reached as one line through every direction it went (in <see cref="OutlineColor"/>);
    /// off, the outline is drawn only where it reached the edge, in a lighter <see cref="TrailColor"/>.
    /// </summary>
    [Export] public bool TraceOutline { get; set; }

    /// <summary>Draw the outline the stick reached at all (off: a clean circle, as for a correction not checked yet).</summary>
    [Export] public bool ShowOutline { get; set; } = true;

    /// <summary>Colour of the traced outline (see <see cref="TraceOutline"/>).</summary>
    [Export] public Color OutlineColor { get; set; } = new(0.44f, 0.62f, 0.98f);

    /// <summary>
    /// Draw a ring of segments around the circle, one per direction, in <see cref="CoveredColor"/> where the stick
    /// reached its edge and <see cref="UncoveredColor"/> elsewhere.
    /// </summary>
    [Export] public bool ShowCoverageRing { get; set; }

    /// <summary>Colour of a covered direction on the coverage ring.</summary>
    [Export] public Color CoveredColor { get; set; } = new(0.4f, 0.8f, 0.6f);

    /// <summary>Colour of a direction not covered yet on the coverage ring.</summary>
    [Export] public Color UncoveredColor { get; set; } = new(0.5f, 0.52f, 0.56f, 0.6f);

    /// <summary>
    /// Whether the coverage ring shows the direction at an angle (radians, 0 pointing right, then clockwise on
    /// screen) as covered; null: where <see cref="Analyzer"/> reached its edge.
    /// </summary>
    public System.Func<float, bool> Covered { get; set; }

    /// <summary>Draw the deadzone dashed, around <see cref="DeadzoneCenter"/> (and at least a few pixels wide, as a rest marker).</summary>
    [Export] public bool DashedDeadzone { get; set; }

    /// <summary>Where the dashed deadzone is drawn (see <see cref="DashedDeadzone"/>): the resting point, or the centre.</summary>
    public Vector2 DeadzoneCenter { get; set; }

    /// <summary>Colour of the text (title and measurements).</summary>
    [Export] public Color TextColor { get; set; } = new(0.85f, 0.85f, 0.85f);

    /// <summary>Colour of the measurements under the plot.</summary>
    [Export] public Color StatsColor { get; set; } = new(0.85f, 0.85f, 0.85f);

    /// <summary>Colour of the cross and the deadzone ring.</summary>
    [Export] public Color GridColor { get; set; } = new(0.6f, 0.6f, 0.6f, 0.5f);

    /// <summary>Colour behind the circle.</summary>
    [Export] public Color PlateColor { get; set; } = new(0f, 0f, 0f, 0.25f);

    /// <summary>Colour of the current position's dot.</summary>
    [Export] public Color DotColor { get; set; } = Colors.White;

    /// <summary>Scales line widths, dots and the coverage ring (the editor's display scale).</summary>
    [Export(PropertyHint.Range, "0.5,4,0.05")] public float LineScale { get; set; } = 1f;

    /// <summary>Creates the visualizer.</summary>
    public StickVisualizer()
    {
        CustomMinimumSize = new Vector2(220, 300);
        ClipContents = true;
    }

    /// <summary>The measurement lines shown under the plot.</summary>
    public List<string> StatLines()
    {
        var a = Analyzer;
        var lines = new List<string>
        {
            $"X {Fmt.Num(a.Current.X, Fmt.Fixed4)}    Y {Fmt.Num(a.Current.Y, Fmt.Fixed4)}",
        };
        float circle = a.CircularityError;
        // A circularity figure from part of the circle is not a measurement: say it is incomplete until 95 %.
        lines.Add(circle < 0f || a.EdgeCoverage < CalibrationResult.MinimumCoverage
            ? string.Create(CultureInfo.InvariantCulture, $"Circularity: incomplete ({a.EdgeCoverage * 100f:0}% of dirs)")
            : string.Create(CultureInfo.InvariantCulture, $"Circularity error {circle * 100f:0.0}% ({a.EdgeCoverage * 100f:0}% of dirs)"));
        int bits = a.ResolutionBits;
        lines.Add(bits == 0 ? "Resolution: move slowly" : $"Resolution ≈ {bits} bits (est.)");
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
        int statsSize = Mathf.Max(8, fontSize - 1);
        float k = Mathf.Max(0.5f, LineScale);
        var size = Size;
        var stats = ShowStats ? StatLines() : null;
        float statsHeight = stats == null ? 0f : stats.Count * (statsSize + 2f) + 10f;
        float titleHeight = ShowTitle ? fontSize + 6f : 0f;
        float ring = ShowCoverageRing ? 13f * k : 0f;
        float r = Mathf.Max(10f, Mathf.Min(size.X, size.Y - statsHeight - titleHeight) * 0.5f - 6f - ring);
        var c = new Vector2(size.X * 0.5f, titleHeight + ring + r + 4f);

        if (ShowTitle) DrawString(font, new Vector2(4, fontSize + 2), Title, HorizontalAlignment.Left, -1, fontSize, TextColor);
        DrawCircle(c, r, PlateColor);
        DrawLine(c - new Vector2(r, 0), c + new Vector2(r, 0), GridColor, k);
        DrawLine(c - new Vector2(0, r), c + new Vector2(0, r), GridColor, k);
        if (ShowCoverageRing) DrawCoverageRing(c, r + 7f * k + 3f * k, 6f * k);
        if (DashedDeadzone) DrawDashedCircle(c + Clamp(DeadzoneCenter) * r, Mathf.Max(Deadzone * r, 8f * k), new Color(TextColor, 0.7f), 1.5f * k);
        else if (Deadzone > 0f) DrawArc(c, Deadzone * r, 0, Mathf.Tau, 48, GridColor, k);
        DrawArc(c, r, 0, Mathf.Tau, 96, CircleColor, CircleWidth * k, true);

        var a = Analyzer;
        if (!ShowOutline) { }
        else if (TraceOutline) DrawTracedOutline(c, r, OutlineWidth * k);
        else if (a.EdgeCoverage > 0f)
        {
            // The outline reached in each direction.
            var outline = new Color(TrailColor.Lerp(Colors.White, 0.5f), 0.7f);
            for (int s = 0; s < a.Sectors; s++)
            {
                float r0 = a.SectorRadius(s), r1 = a.SectorRadius(s + 1);
                if (r0 < a.EdgeRadius || r1 < a.EdgeRadius) continue;
                float t0 = (s + 0.5f) / a.Sectors * Mathf.Tau, t1 = (s + 1.5f) / a.Sectors * Mathf.Tau;
                DrawLine(c + Vector2.FromAngle(t0) * Mathf.Min(r0, 1.2f) * r, c + Vector2.FromAngle(t1) * Mathf.Min(r1, 1.2f) * r, outline, 1.5f * k);
            }
        }

        if (ShowTrail)
        {
            // The trail, fading towards the oldest point.
            a.CopyTrail(_trail);
            for (int i = 1; i < _trail.Count; i++)
            {
                float alpha = TrailFade ? 0.1f + 0.9f * i / _trail.Count : TrailColor.A;
                DrawLine(c + Clamp(_trail[i - 1]) * r, c + Clamp(_trail[i]) * r, new Color(TrailColor, alpha), TrailWidth * k, true);
            }
        }

        if (ShowRestMarker && a.RestSamples >= 10) DrawArc(c + Clamp(a.RestMean) * r, 5f * k, 0, Mathf.Tau, 16, new Color(0.95f, 0.25f, 0.2f), 2f * k);
        if (ShowPointer) DrawLine(c, c + Clamp(a.Current) * r, new Color(DotColor, 0.6f), 1.5f * k);
        DrawCircle(c + Clamp(a.Current) * r, 5f * k, DotColor);

        if (stats == null) return;
        float y = c.Y + r + ring + 8f + statsSize;
        foreach (var line in stats)
        {
            DrawString(font, new Vector2(4, y), line, HorizontalAlignment.Left, size.X - 8, statsSize, StatsColor);
            y += statsSize + 2;
        }
    }

    // One segment per direction just outside the circle: covered or not.
    [IgnoreMember]
    private void DrawCoverageRing(Vector2 c, float radius, float width)
    {
        var a = Analyzer;
        int count = Covered != null ? 64 : a.Sectors;
        float step = Mathf.Tau / count, gap = step * 0.14f;
        for (int i = 0; i < count; i++)
        {
            float t0 = i * step, mid = t0 + step * 0.5f;
            bool covered = Covered?.Invoke(mid) ?? a.SectorRadius(i) >= a.EdgeRadius;
            DrawArc(c, radius, t0 + gap, t0 + step - gap, 4, covered ? CoveredColor : UncoveredColor, width);
        }
    }

    // The furthest the stick went in each direction, joined where it went there at all.
    [IgnoreMember]
    private void DrawTracedOutline(Vector2 c, float r, float width)
    {
        var a = Analyzer;
        const float least = 0.2f;
        for (int s = 0; s < a.Sectors; s++)
        {
            float r0 = a.SectorRadius(s), r1 = a.SectorRadius(s + 1);
            if (r0 < least || r1 < least) continue;
            float t0 = (s + 0.5f) / a.Sectors * Mathf.Tau, t1 = (s + 1.5f) / a.Sectors * Mathf.Tau;
            DrawLine(c + Vector2.FromAngle(t0) * Mathf.Min(r0, 1.2f) * r, c + Vector2.FromAngle(t1) * Mathf.Min(r1, 1.2f) * r, OutlineColor, width, true);
        }
    }

    [IgnoreMember]
    private void DrawDashedCircle(Vector2 c, float radius, Color colour, float width)
    {
        const int dashes = 10;
        float step = Mathf.Tau / dashes;
        for (int i = 0; i < dashes; i++) DrawArc(c, radius, i * step, i * step + step * 0.55f, 6, colour, width, true);
    }

    [IgnoreMember]
    private static Vector2 Clamp(Vector2 v) => v.Length() > 1.2f ? v.Normalized() * 1.2f : v;
}
