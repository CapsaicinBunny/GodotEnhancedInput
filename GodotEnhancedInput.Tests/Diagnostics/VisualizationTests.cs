using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-18 … TOOL-20: stick analysis, its plot, and the history graph.</summary>
[Collection("Godot")]
public class VisualizationTests
{
    private static void Rotate(StickAnalyzer a, Func<float, float> radius, ref ulong usec, int steps = 720)
    {
        for (int i = 0; i <= steps; i++)
        {
            float angle = Mathf.Tau * i / steps;
            a.Add(Vector2.FromAngle(angle) * radius(angle), usec);
            usec += 1_000;
        }
    }

    [Fact]
    public void StickAnalyzer_MeasuresCircularity_ForARoundAndASquareGate()
    {
        ulong usec = 0;
        var round = new StickAnalyzer();
        round.CircularityError.Should().BeNegative("nothing reached yet");
        Rotate(round, _ => 1f, ref usec);
        round.EdgeCoverage.Should().Be(1f);
        round.CircularityError.Should().BeLessThan(0.002f, "a round gate reaching 1 everywhere");

        // A square gate clamped per axis reaches √2 in the corners.
        var square = new StickAnalyzer();
        Rotate(square, angle => 1f / Mathf.Max(Mathf.Abs(Mathf.Cos(angle)), Mathf.Abs(Mathf.Sin(angle))), ref usec);
        square.CircularityError.Should().BeGreaterThan(0.1f);
        square.SectorRadius(9).Should().BeApproximately(Mathf.Sqrt2, 0.05f, "sector 9 of 72 is the 45° corner");

        // A worn stick that only reaches 0.9.
        var worn = new StickAnalyzer();
        Rotate(worn, _ => 0.9f, ref usec);
        worn.CircularityError.Should().BeApproximately(0.1f, 0.002f);
    }

    [Fact]
    public void StickAnalyzer_EstimatesResolution_DriftNoiseAndRate()
    {
        var a = new StickAnalyzer(trailLength: 100);
        ulong usec = 1_000_000;
        // A 12-bit axis: steps of 2 / 4096 over −1…1, resting near (0.03, −0.02) with one step of jitter.
        float step = 2f / 4096f;
        for (int i = 0; i < 200; i++)
        {
            a.Add(new Vector2(0.03f + (i % 2) * step, -0.02f), usec);
            usec += 4_000;   // 250 readings per second
        }
        a.ResolutionBits.Should().Be(12);
        a.SmallestStep.X.Should().BeApproximately(step, 1e-6f);
        a.RestMean.X.Should().BeApproximately(0.03f + step / 2f, 1e-4f);
        a.Drift.Should().BeApproximately(new Vector2(0.03f, -0.02f).Length(), 0.002f);
        a.Noise.Should().BeApproximately(step / 2f, 1e-4f);
        a.SampleRate.Should().BeApproximately(250.0, 0.5, "measured from arrival times");
        a.PeakRate.Should().BeApproximately(250.0, 0.5);

        var trail = new List<Vector2>();
        a.CopyTrail(trail).Should().Be(100, "the trail keeps the last 100 positions");
        trail[^1].Should().Be(a.Current);

        a.Clear();
        a.Samples.Should().Be(0);
        a.ResolutionBits.Should().Be(0);
        a.CopyTrail(trail).Should().Be(0);
    }

    [Fact]
    public void StickVisualizer_ReportsWhatItMeasured()
    {
        var view = new StickVisualizer { Title = "Left Stick" };
        try
        {
            view.StatLines().Should().Contain(l => l.StartsWith("Circularity: incomplete"));
            ulong usec = 0;
            Rotate(view.Analyzer, _ => 0.95f, ref usec);
            var lines = view.StatLines();
            lines.Should().Contain(l => l.StartsWith("Circularity error 5.0%"));
            lines.Should().Contain(l => l.StartsWith("Rate ") && l.Contains("measured"));
            view.ShowRate = false;
            view.StatLines().Should().NotContain(l => l.StartsWith("Rate "));
        }
        finally { view.Free(); }
    }

    [Fact]
    public void HistoryPlot_KeepsItsWindow_AndRanges()
    {
        var plot = new AxisHistoryPlot { WindowSeconds = 1.0 };
        try
        {
            plot.SetChannels("Left", "Right");
            plot.ChannelCount.Should().Be(2);
            for (int i = 0; i <= 300; i++) plot.Add(new Vector4(i / 300f, 1f - i / 300f, 0f, 0f), i / 100.0);
            plot.PointCount(0).Should().BeInRange(100, 103, "only the last second (plus the point before it) is kept");
            plot.RangeOf(0).Should().Be((0f, 1f), "the range covers everything since the last clear");
            plot.SetRest(1, 0f);
            plot.Clear();
            plot.PointCount(1).Should().Be(0);
            plot.Add(5, 1f, 0);   // no such channel: ignored
        }
        finally { plot.Free(); }
    }

    [Fact]
    public void HistoryPlot_ComparesRawAndCorrected_InOneGraph()
    {
        var plot = new AxisHistoryPlot { WindowSeconds = 5.0, RangeMin = 0f, RangeMax = 1f, ExpandRange = true };
        try
        {
            plot.SetComparison("X", "Y");
            plot.Comparing.Should().BeTrue();
            plot.ChannelCount.Should().Be(2, "each component is one channel, shown raw and corrected");
            plot.Add(new Vector4(0.1f, 0.2f, 0f, 0f), new Vector4(0f, 0.25f, 0f, 0f), 1.0);
            plot.Add(new Vector4(0.9f, -0.4f, 0f, 0f), new Vector4(1f, 0f, 0f, 0f), 2.0);
            plot.ValueAt(0, 1.5).Should().Be(0.1f, "the raw value holds until the next one");
            plot.CorrectedAt(0, 1.5).Should().Be(0f);
            plot.CorrectedAt(1, 2.0).Should().Be(0f);
            plot.CorrectedAt(2, 2.0).Should().BeNull("there is no third component");
            plot.VisibleRange().Max.Should().Be(1f);
            plot.VisibleRange().Min.Should().Be(0f, "only the shown component (X) counts towards the range");
            plot.SelectedComponent = 1;
            plot.VisibleRange().Min.Should().BeLessThan(-0.4f, "Y's raw reading went below the fixed range, which grows to show it");
            plot.SelectedComponent = 7;
            plot.SelectedComponent.Should().Be(1, "clamped to the components there are");

            plot.SetChannels("Left");
            plot.Comparing.Should().BeFalse();
            plot.ChannelCount.Should().Be(1);
        }
        finally { plot.Free(); }
    }

    [Fact]
    public void Wizard_ShowsTheStickPlotOrTheGraph_ForItsTarget()
    {
        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Stick, RestSeconds = 0.2 };
        try
        {
            wizard.Begin();
            wizard.StickView.Visible.Should().BeTrue();
            wizard.HistoryView.Visible.Should().BeFalse();
            for (int i = 0; i < 20; i++) wizard.Feed(new Vector4(0.05f, 0f, 0f, 0f), 1.0 / 60.0);
            for (int i = 0; i <= 180; i++)
                wizard.Feed(new Vector4(Mathf.Cos(Mathf.Tau * i / 180), Mathf.Sin(Mathf.Tau * i / 180), 0f, 0f), 1.0 / 60.0);
            wizard.Result.Should().NotBeNull();
            wizard.StickView.Analyzer.EdgeCoverage.Should().Be(1f, "the plot traced the same readings");
            wizard.StickView.Deadzone.Should().Be(wizard.Result.SuggestedDeadzone);

            wizard.Target = CalibrationTarget.Gyroscope;
            wizard.Begin();
            wizard.StickView.Visible.Should().BeFalse();
            wizard.HistoryView.Visible.Should().BeTrue();
            wizard.HistoryView.ChannelCount.Should().Be(3);
            wizard.Feed(new Vector4(0.01f, 0.02f, 0.03f, 0f), 1.0 / 60.0);
            wizard.HistoryView.PointCount(2).Should().Be(1);
        }
        finally { wizard.Free(); }
    }
}
