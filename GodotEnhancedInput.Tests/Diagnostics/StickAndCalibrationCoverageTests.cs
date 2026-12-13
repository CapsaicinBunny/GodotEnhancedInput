using System.Collections.Generic;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// TOOL-7, TOOL-8, TOOL-18, TOOL-30, TOOL-37: the stick analyzer's math at its edges (directions on screen, the minimum
/// sizes, which readings count at rest, arrivals out of order, the resolution estimate's limits, the circularity
/// threshold, the trail's order, clearing) and the calibration session's steps and result math (defaults per target,
/// steps that ignore what does not apply to them, coverage measured from the rest point, the clamps of the activation
/// point, hysteresis and deadzone, inverted pedals in a device profile).
/// </summary>
[Collection("Godot")]
public class StickAndCalibrationCoverageTests
{
    // ------------------------------------------------------------------
    //  StickAnalyzer
    // ------------------------------------------------------------------

    [Fact]
    public void StickAnalyzer_HasAtLeastTwoTrailPositionsAndEightDirections()
    {
        var a = new StickAnalyzer(trailLength: 0, sectors: 3);
        a.Sectors.Should().Be(8);
        for (int i = 0; i < 5; i++) a.Add(new Vector2(i * 0.1f, 0f), (ulong)i);
        var trail = new List<Vector2>();
        a.CopyTrail(trail).Should().Be(2);
        trail.Should().Equal(new Vector2(0.3f, 0f), new Vector2(0.4f, 0f));
    }

    [Fact]
    public void StickAnalyzer_Sectors_StartRight_AndTurnClockwiseOnScreen()
    {
        var a = new StickAnalyzer(sectors: 8);
        a.Add(new Vector2(0.9f, 0f), 0);
        a.Add(new Vector2(0f, 0.8f), 1);     // down on screen
        a.Add(new Vector2(-0.7f, 0f), 2);
        a.Add(new Vector2(0f, -0.6f), 3);    // up
        a.Add(new Vector2(0.00005f, 0f), 4); // too close to the centre to have a direction
        a.SectorRadius(0).Should().BeApproximately(0.9f, 1e-6f);
        a.SectorRadius(2).Should().BeApproximately(0.8f, 1e-6f);
        a.SectorRadius(4).Should().BeApproximately(0.7f, 1e-6f);
        a.SectorRadius(6).Should().BeApproximately(0.6f, 1e-6f);
        a.SectorRadius(-2).Should().Be(a.SectorRadius(6), "a sector index wraps both ways");
        a.SectorRadius(10).Should().Be(a.SectorRadius(2));
        a.SectorRadius(1).Should().Be(0f);
        a.EdgeCoverage.Should().Be(3f / 8f, "0.9, 0.8 and 0.7 reach the default edge of 0.7 (the edge itself counts); 0.6 does not");
    }

    [Theory]
    [InlineData(1f, 0f, 0)]
    [InlineData(0f, 1f, 2)]       // down on screen
    [InlineData(-1f, 0f, 4)]
    [InlineData(0f, -1f, 6)]      // up
    public void StickAnalyzer_ADirectionOnASectorBoundary_LandsInTheSameSectorOnEveryPlatform(float x, float y, int expected)
    {
        // The float atan2 of a reading straight left is π rounded down on some math libraries (seen on macOS arm64)
        // and up on others: the reading went to sector 3 there and 4 elsewhere.
        StickAnalyzer.SectorOf(new Vector2(x, y), 8).Should().Be(expected);
        var a = new StickAnalyzer(sectors: 8);
        a.Add(new Vector2(x, y) * 0.9f, 0);
        a.SectorRadius(expected).Should().BeGreaterThan(0f);
    }

    [Fact]
    public void StickAnalyzer_StraightLeftWithANegativeZero_IsTheSameDirection()
    {
        // atan2(−0, −1) is −π, not π: the direction is the same and so is the sector.
        StickAnalyzer.SectorOf(new Vector2(-1f, -0f), 8).Should().Be(4);
    }

    [Fact]
    public void StickAnalyzer_CircularityError_NeedsAQuarterOfTheDirections()
    {
        var a = new StickAnalyzer(sectors: 8);
        a.Add(new Vector2(0.9f, 0f), 0);
        a.CircularityError.Should().Be(-1f, "one direction of eight is less than a quarter");
        a.Add(new Vector2(0f, 1.1f), 1);
        a.CircularityError.Should().BeApproximately(0.1f, 1e-5f, "two of eight is a quarter: the mean of |1 − 0.9| and |1 − 1.1|");
        a.EdgeRadius = 1f;
        a.CircularityError.Should().Be(-1f, "only directions that reached the edge count");
    }

    [Fact]
    public void StickAnalyzer_AtRest_CountsOnlyStillReadingsNearTheCentre()
    {
        var a = new StickAnalyzer();
        a.Add(new Vector2(0.1f, 0f), 0);        // the first reading is still
        a.Add(new Vector2(0.2f, 0f), 1);        // moved 0.1: not still
        a.Add(new Vector2(0.2f, 0f), 2);        // still
        a.Add(new Vector2(0.5f, 0f), 3);        // moved, and outside the rest radius
        a.Add(new Vector2(0.5f, 0f), 4);        // still, but outside the rest radius
        a.RestSamples.Should().Be(2);
        a.RestMean.Should().Be(new Vector2(0.15f, 0f));
        a.Drift.Should().BeApproximately(0.15f, 1e-6f);
        a.Noise.Should().BeApproximately(Mathf.Sqrt(0.005f), 1e-5f, "the sample deviation of 0.1 and 0.2");

        var single = new StickAnalyzer();
        single.Add(new Vector2(0.1f, 0.1f), 0);
        single.Noise.Should().Be(0f, "one reading has no spread");
    }

    [Fact]
    public void StickAnalyzer_CountsDistinctArrivals_AndIgnoresOnesOutOfOrder()
    {
        var a = new StickAnalyzer();
        a.Add(Vector2.Zero, 100);
        a.SampleRate.Should().Be(0.0, "one arrival has no rate");
        a.PeakRate.Should().Be(0.0);
        a.Add(Vector2.Zero, 100);   // the same moment
        a.Add(Vector2.Zero, 50);    // earlier than the latest
        a.Arrivals.Should().Be(1);
        a.Samples.Should().Be(3);
        a.Add(Vector2.Zero, 300);
        a.Add(Vector2.Zero, 1_300);
        a.Arrivals.Should().Be(3);
        a.SampleRate.Should().BeApproximately(2 * 1_000_000.0 / 1_200, 1e-9, "two gaps over 1.2 ms");
        a.PeakRate.Should().BeApproximately(1_000_000.0 / 200, 1e-9, "the shortest gap was 200 µs");
    }

    [Fact]
    public void StickAnalyzer_Resolution_IsLimitedToOneToTwentyFourBits_AndIgnoresTinySteps()
    {
        var coarse = new StickAnalyzer();
        coarse.Add(new Vector2(-1f, 0f), 0);
        coarse.Add(new Vector2(1f, 0f), 1);
        coarse.SmallestStep.Should().Be(new Vector2(2f, 0f), "no step on Y yet");
        coarse.ResolutionBits.Should().Be(1, "a step across the whole range is still one bit");

        var fine = new StickAnalyzer();
        fine.Add(Vector2.Zero, 0);
        fine.Add(new Vector2(1e-8f, 0f), 1);
        fine.SmallestStep.Should().Be(Vector2.Zero, "changes below 1e-7 are noise in the float, not a step");
        fine.ResolutionBits.Should().Be(0, "unknown");
        fine.Add(new Vector2(1e-8f, 1e-6f), 2);
        fine.ResolutionBits.Should().Be(21, "log2(2 / 1e-6) ≈ 20.9");
    }

    [Fact]
    public void StickAnalyzer_Clear_ForgetsRatesAndTheOutlineToo()
    {
        var a = new StickAnalyzer();
        a.Add(new Vector2(1f, 0f), 0);
        a.Add(new Vector2(0f, 1f), 100);
        a.Clear();
        (a.Samples, a.Arrivals, a.RestSamples).Should().Be((0L, 0L, 0L));
        (a.SampleRate, a.PeakRate).Should().Be((0.0, 0.0));
        (a.EdgeCoverage, a.Current, a.SmallestStep).Should().Be((0f, Vector2.Zero, Vector2.Zero));
        a.Add(new Vector2(0.1f, 0f), 5_000);
        a.Arrivals.Should().Be(1, "the first reading after a clear starts a new span");
    }

    // ------------------------------------------------------------------
    //  CalibrationSession
    // ------------------------------------------------------------------

    private const double Dt = 0.1;

    private static void Rest(CalibrationSession session, Vector4 at, double seconds)
    {
        for (double t = 0; t < seconds; t += Dt) session.Update(at, Dt);
    }

    [Theory]
    [InlineData(CalibrationTarget.Stick, new[] { 0, 1 }, 2, 0.08f)]
    [InlineData(CalibrationTarget.Trigger, new[] { 4 }, 1, 0.08f)]
    [InlineData(CalibrationTarget.Pedal, new[] { 1 }, 1, 0.08f)]
    [InlineData(CalibrationTarget.Wheel, new[] { 0 }, 1, 0.08f)]
    [InlineData(CalibrationTarget.Axis, new[] { 0 }, 1, 0.08f)]
    [InlineData(CalibrationTarget.Gyroscope, new int[0], 3, 0.08f)]
    [InlineData(CalibrationTarget.Accelerometer, new int[0], 3, 0.5f)]
    [InlineData(CalibrationTarget.Magnetometer, new int[0], 3, 5f)]
    [InlineData(CalibrationTarget.PenPressure, new int[0], 1, 0.02f)]
    [InlineData(CalibrationTarget.Touchpad, new int[0], 2, 0.08f)]
    public void ASession_HasDefaultsForItsTarget(CalibrationTarget target, int[] axes, int components, float stillTolerance)
    {
        var session = new CalibrationSession(target);
        session.Axes.Should().Equal(axes);
        session.Components.Should().Be(components);
        session.StillTolerance.Should().Be(stillTolerance);
        session.Stage.Should().Be(CalibrationStage.Idle);
        session.Progress.Should().Be(0f);
        session.Coverage.Should().Be(0f);
        session.Instructions.Should().Be("Press Start to calibrate.");
    }

    [Fact]
    public void ExplicitAxes_AreKept_AndAtMostFourAreComponents()
    {
        new CalibrationSession(CalibrationTarget.Stick, 0, 2, 3).Axes.Should().Equal(2, 3);
        new CalibrationSession(CalibrationTarget.Axis, 0, 0, 1, 2, 3, 4, 5).Components.Should().Be(4);
        new CalibrationSession(CalibrationTarget.Stick, 0, null).Axes.Should().Equal(new[] { 0, 1 }, "no axes: the target's defaults");
    }

    [Fact]
    public void Steps_IgnoreWhatDoesNotApplyToThem()
    {
        var session = new CalibrationSession(CalibrationTarget.Trigger);
        var stages = new List<CalibrationStage>();
        session.StageChanged += stages.Add;

        session.Update(new Vector4(0.5f, 0, 0, 0), Dt);
        session.Stage.Should().Be(CalibrationStage.Idle, "nothing is measured before Start");
        session.Reading.Should().Be(new Vector4(0.5f, 0, 0, 0), "the reading is still shown");
        session.Cancel();
        session.Finish();
        session.Stage.Should().Be(CalibrationStage.Idle, "neither Cancel nor Finish starts anything");

        session.Start();
        session.Finish();
        session.Stage.Should().Be(CalibrationStage.Rest, "Finish only accepts a range being measured");
        session.Update(Vector4.Zero, -5);
        session.StageSeconds.Should().Be(0, "time never runs backwards");
        session.Update(Vector4.Zero, 0.75);
        session.Progress.Should().BeApproximately(0.5f, 1e-6f, "0.75 of 1.5 s");
        session.Update(Vector4.Zero, 0.75);
        session.Stage.Should().Be(CalibrationStage.Range);
        session.Instructions.Should().StartWith("Squeeze the trigger");

        session.Update(new Vector4(0.9f, 0, 0, 0), Dt);
        session.Stage.Should().Be(CalibrationStage.Done, "0.9 of a 0…1 trigger is full travel");
        session.Progress.Should().Be(1f);
        session.Cancel();
        session.Stage.Should().Be(CalibrationStage.Done, "a finished calibration is not canceled");
        stages.Should().Equal(CalibrationStage.Rest, CalibrationStage.Range, CalibrationStage.Done);

        session.Start();
        session.Result.Should().BeNull("starting again drops the last result");
        session.RestRestarts.Should().Be(0);
    }

    [Fact]
    public void ARestStepOfNoTime_EndsAtTheFirstReading()
    {
        var session = new CalibrationSession(CalibrationTarget.Wheel) { RestSeconds = 0 };
        session.Start();
        session.Progress.Should().Be(1f, "nothing to wait for");
        session.Update(new Vector4(0.02f, 0, 0, 0), 0);
        session.Stage.Should().Be(CalibrationStage.Range);
    }

    [Fact]
    public void StickCoverage_IsMeasuredFromTheRestPoint()
    {
        var session = new CalibrationSession(CalibrationTarget.Stick);
        session.Start();
        Rest(session, new Vector4(0.1f, 0f, 0f, 0f), 1.6);
        session.Stage.Should().Be(CalibrationStage.Range);
        session.Instructions.Should().StartWith("Rotate the stick");

        session.Update(new Vector4(0.9f, 0f, 0f, 0f), Dt);
        session.SectorCovered(0).Should().BeFalse("0.8 from a rest point at 0.1 is short of the 0.85 edge");
        session.Update(new Vector4(0.96f, 0f, 0f, 0f), Dt);
        session.SectorCovered(0).Should().BeTrue();
        session.Update(new Vector4(0.1f, 0.9f, 0f, 0f), Dt);   // down on screen
        session.SectorCovered(session.CoverageSectors / 4).Should().BeTrue("sectors turn clockwise on screen");
        session.SectorCovered(-session.CoverageSectors).Should().Be(session.SectorCovered(0), "a sector index wraps");
        session.Coverage.Should().Be(2f / session.CoverageSectors);
        session.Progress.Should().Be(session.Coverage);

        session.Finish();
        var result = session.Result;
        result.RangeMeasured.Should().BeFalse("two directions of sixteen are not enough");
        result.CalibrationOf(0).Should().Be(new Vector3(-1f, result.Rest.X, 1f), "an unmeasured range stays nominal around the measured centre");
        result.Warning.Should().StartWith("Incomplete: the stick reached its edge in");
    }

    [Fact]
    public void TriggerAndWheelCoverage_FollowTheTravelExpectedFromRest()
    {
        var lowRest = new CalibrationSession(CalibrationTarget.Trigger) { AutoFinish = false };
        lowRest.Start();
        Rest(lowRest, new Vector4(-1f, 0, 0, 0), 1.6);
        lowRest.Update(new Vector4(0f, 0, 0, 0), Dt);
        lowRest.Coverage.Should().BeApproximately(1f / (2f * 0.9f), 1e-5f, "a trigger resting at −1 has two to travel");
        lowRest.Update(new Vector4(0.85f, 0, 0, 0), Dt);
        lowRest.Coverage.Should().Be(1f);
        lowRest.Stage.Should().Be(CalibrationStage.Range, "without AutoFinish it waits for Finish");

        var wheel = new CalibrationSession(CalibrationTarget.Wheel);
        wheel.Start();
        Rest(wheel, Vector4.Zero, 1.6);
        wheel.Update(new Vector4(1f, 0, 0, 0), Dt);
        wheel.Coverage.Should().Be(0f, "a wheel must reach both ends: the smaller travel counts");
        wheel.Update(new Vector4(-0.45f, 0, 0, 0), Dt);
        wheel.Coverage.Should().BeApproximately(0.5f, 1e-5f);
        wheel.Update(new Vector4(-0.9f, 0, 0, 0), Dt);
        wheel.Stage.Should().Be(CalibrationStage.Done);
        wheel.Result.Asymmetry.Should().BeApproximately(1f / 0.9f, 1e-5f, "1 to the right over 0.9 to the left");
    }

    // ------------------------------------------------------------------
    //  CalibrationResult math
    // ------------------------------------------------------------------

    private static CalibrationResult Result(CalibrationTarget target, Vector4 rest, Vector4 min, Vector4 max, Vector4 noise = default, float coverage = 1f, params int[] axes)
        => new(target, 0, axes.Length > 0 ? axes : new[] { 0, 1 }, rest, noise, min, max, coverage, 100);

    [Fact]
    public void ActivationPointHysteresisAndDeadzone_StayWithinTheirLimits()
    {
        var quiet = Result(CalibrationTarget.Trigger, Vector4.Zero, Vector4.Zero, new Vector4(1, 0, 0, 0), axes: new[] { 4 });
        quiet.ActivationPoint.Should().BeApproximately(0.02f, 1e-6f, "no noise: the margin alone");
        quiet.ReleaseHysteresis.Should().BeApproximately(0.02f, 1e-6f);
        quiet.SuggestedDeadzone.Should().Be(0.03f, "never below 0.03");
        quiet.Drift.Should().Be(0f, "a trigger has no drift");

        var noisy = Result(CalibrationTarget.Trigger, Vector4.Zero, Vector4.Zero, new Vector4(0.2f, 0, 0, 0), new Vector4(0.2f, 0, 0, 0), axes: new[] { 4 });
        noisy.ActivationPoint.Should().Be(0.5f, "never past half the travel");
        noisy.ReleaseHysteresis.Should().Be(0.2f, "never more than 0.2");
        noisy.SuggestedDeadzone.Should().Be(0.4f, "never above 0.4");

        var stick = Result(CalibrationTarget.Stick, new Vector4(0.3f, 0.4f, 0, 0), new Vector4(-1, -1, 0, 0), new Vector4(1, 1, 0, 0));
        stick.Drift.Should().BeApproximately(0.5f, 1e-6f, "both axes of a stick");
        (stick.ActivationPoint, stick.ReleaseHysteresis).Should().Be((0f, 0f), "only one-sided controls have them");
        stick.DownAxis.Should().Be(-1);
        stick.GyroBias.Should().Be(Vector3.Zero);
        stick.SensorScale.Should().Be(Vector3.One);

        var wheel = Result(CalibrationTarget.Wheel, new Vector4(-0.2f, 0, 0, 0), new Vector4(-0.2f, 0, 0, 0), new Vector4(1, 0, 0, 0), axes: new[] { 0 });
        wheel.Drift.Should().BeApproximately(0.2f, 1e-6f);
        wheel.Asymmetry.Should().Be(1f, "no travel to the low end: no ratio");
        Result(CalibrationTarget.Trigger, Vector4.Zero, Vector4.Zero, Vector4.One).Asymmetry.Should().Be(1f, "only wheels and axes");
    }

    [Fact]
    public void AnInvertedPedal_IsAddedToTheProfilesInvertedAxes_AndANormalOneTakenOut()
    {
        var profile = new DeviceProfile { InvertedAxes = new[] { 7 } };
        var resting = Result(CalibrationTarget.Pedal, new Vector4(1f, 0, 0, 0), new Vector4(-1f, 0, 0, 0), new Vector4(1f, 0, 0, 0), axes: new[] { 1 });
        resting.Inverted.Should().BeTrue("pressing moves it down from rest");
        resting.CalibrationOf(0).Should().Be(new Vector3(-1f, 1f, 1f), "rest maps to 0, the pressed end to −1");
        resting.ApplyTo(profile);
        profile.InvertedAxes.Should().Equal(7, 1);
        resting.ApplyTo(profile);
        profile.InvertedAxes.Should().Equal(7, 1).And.HaveCount(2, "applying twice adds it once");

        var normal = Result(CalibrationTarget.Pedal, new Vector4(0f, 0, 0, 0), new Vector4(0f, 0, 0, 0), new Vector4(1f, 0, 0, 0), axes: new[] { 1 });
        normal.Inverted.Should().BeFalse();
        normal.ApplyTo(profile);
        profile.InvertedAxes.Should().Equal(7);
        profile.AxisCalibration[1].Should().Be(new Vector3(0f, 0f, 1f));
        normal.CreateModifiers().Should().ContainSingle().Which.Should().BeOfType<CalibrationModifier>("a pedal reading upwards needs no negation");
        resting.CreateModifiers().Should().HaveCount(2);
        resting.CreateModifiers()[1].Should().BeOfType<NegateModifier>();
    }

    [Fact]
    public void SensorsAndPens_DoNotWriteIntoADeviceProfile()
    {
        var profile = new DeviceProfile();
        Result(CalibrationTarget.Accelerometer, new Vector4(0, 0, 9.8f, 0), new Vector4(-9.8f, -9.8f, -9.8f, 0), new Vector4(9.8f, 9.8f, 9.8f, 0)).ApplyTo(profile);
        Result(CalibrationTarget.PenPressure, Vector4.Zero, Vector4.Zero, new Vector4(1, 0, 0, 0)).ApplyTo(profile);
        Result(CalibrationTarget.Touchpad, Vector4.Zero, Vector4.Zero, Vector4.One).ApplyTo(profile);
        profile.AxisCalibration.Should().BeEmpty();
        profile.InvertedAxes.Should().BeEmpty();
    }
}
