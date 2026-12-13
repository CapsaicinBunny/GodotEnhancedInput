using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Regressions from the review of the built-in modifiers and triggers (December 2026).</summary>
[Collection("Godot")]
public class ModifierTriggerReviewTests
{
    private static Vector4 Run(InputModifier m, Vector4 v, ActionValueKind kind, ModifierMemory memory, double dt = 0.1, ValueNature nature = ValueNature.State)
        => m.Run(v, new ModifierContext(kind, dt, memory, nature));

    private static TriggerPhase[] Phases(InputTrigger trigger, double dt, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, dt, memory))).ToArray();
    }

    // ------------------------------------------------------------------
    //  Gyro calibration: a bias taken while moving no longer sticks
    // ------------------------------------------------------------------

    [Fact]
    public void GyroCalibration_MovingAtTheStart_IsNotTakenAsTheBias()
    {
        var gyro = new GyroCalibrationModifier();
        var memory = new ModifierMemory();
        Run(gyro, new Vector4(1f, 0f, 0f, 0f), ActionValueKind.Axis3D, memory).Should().Be(new Vector4(1f, 0f, 0f, 0f), "no bias is known yet");
        Vector4 last = default;
        for (int i = 0; i < 20; i++) last = Run(gyro, Vector4.Zero, ActionValueKind.Axis3D, memory);
        last.Should().Be(Vector4.Zero, "the device at rest reads zero, not minus the moving reading");
    }

    [Fact]
    public void GyroCalibration_LearnsTheBias_OnceTheReadingHoldsSteadyForRestSeconds()
    {
        var gyro = new GyroCalibrationModifier { RestSeconds = 0.25f };
        var memory = new ModifierMemory();
        var drift = new Vector4(0.03f, 0f, 0f, 0f);
        Run(gyro, drift, ActionValueKind.Axis3D, memory).Should().Be(drift);   // steady 0
        Run(gyro, drift, ActionValueKind.Axis3D, memory).Should().Be(drift);   // 0.1
        Run(gyro, drift, ActionValueKind.Axis3D, memory).Should().Be(drift);   // 0.2
        Run(gyro, drift, ActionValueKind.Axis3D, memory).Should().Be(Vector4.Zero, "0.3 s steady: the bias is taken");
        Run(gyro, new Vector4(0.53f, 0f, 0f, 0f), ActionValueKind.Axis3D, memory).X.Should().BeApproximately(0.5f, 1e-5f);
    }

    [Fact]
    public void GyroCalibration_ABrokenReading_IsNeverTheBias()
    {
        var gyro = new GyroCalibrationModifier { RestSeconds = 0f };
        var memory = new ModifierMemory();
        Run(gyro, new Vector4(float.NaN, 0f, 0f, 0f), ActionValueKind.Axis3D, memory);
        Run(gyro, new Vector4(0.5f, 0f, 0f, 0f), ActionValueKind.Axis3D, memory).X.Should().Be(0.5f);
    }

    // ------------------------------------------------------------------
    //  One NaN no longer stays in a modifier's memory
    // ------------------------------------------------------------------

    // Made by name: Godot resources cannot be created while the tests are being discovered.
    private static InputModifier Make(string name) => name switch
    {
        "exponential" => new SmoothingModifier { Mode = SmoothingMode.Exponential },
        "highpass" => new SmoothingModifier { Mode = SmoothingMode.HighPass },
        "ratelimit" => new SmoothingModifier { Mode = SmoothingMode.RateLimit },
        "adaptive" => new SmoothingModifier { Mode = SmoothingMode.Adaptive },
        "average" => new SmoothingModifier { Mode = SmoothingMode.Average },
        "median" => new SmoothingModifier { Mode = SmoothingMode.Median },
        "predict" => new SmoothingModifier { Mode = SmoothingMode.Exponential, Predict = 0.05f },
        "integrate" => new IntegrateModifier(),
        "adaptive-deadzone" => new DeadzoneModifier { Adaptive = true, RestSeconds = 0f },
        "hysteresis" => new HysteresisModifier(),
        "peak" => new LatchModifier { Mode = LatchMode.Peak },
        "last" => new LatchModifier { Mode = LatchMode.LastNonZero },
        "differentiate" => new DifferentiateModifier(),
        "rate" => new DifferentiateModifier { PerSecond = true },
        _ => new GyroCalibrationModifier(),
    };

    [Theory]
    [InlineData("exponential")]
    [InlineData("highpass")]
    [InlineData("ratelimit")]
    [InlineData("adaptive")]
    [InlineData("average")]
    [InlineData("median")]
    [InlineData("predict")]
    [InlineData("integrate")]
    [InlineData("adaptive-deadzone")]
    [InlineData("hysteresis")]
    [InlineData("peak")]
    [InlineData("last")]
    [InlineData("differentiate")]
    [InlineData("rate")]
    [InlineData("gyro")]
    public void StatefulModifiers_RecoverFromANonFiniteSample(string name)
    {
        var modifier = Make(name);
        var memory = new ModifierMemory();
        Run(modifier, new Vector4(0.5f, 0.5f, 0f, 0f), ActionValueKind.Axis2D, memory);
        Run(modifier, new Vector4(float.NaN, float.PositiveInfinity, 0f, 0f), ActionValueKind.Axis2D, memory);
        Vector4 last = default;
        for (int i = 0; i < 40; i++) last = Run(modifier, new Vector4(0.5f, 0.5f, 0f, 0f), ActionValueKind.Axis2D, memory);
        float.IsFinite(last.X).Should().BeTrue($"{modifier.GetType().Name} gave {last}");
        float.IsFinite(last.Y).Should().BeTrue($"{modifier.GetType().Name} gave {last}");
    }

    [Fact]
    public void Smoothing_ABrokenRotation_IsNoRotation()
    {
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential };
        var memory = new ModifierMemory();
        var turn = ActionValue.FromQuaternion(new Quaternion(Vector3.Up, 0.5f));
        Run(smooth, turn, ActionValueKind.Quaternion, memory);
        Run(smooth, new Vector4(float.NaN, 0f, 0f, 1f), ActionValueKind.Quaternion, memory);
        var after = Run(smooth, turn, ActionValueKind.Quaternion, memory);
        float.IsFinite(after.X + after.Y + after.Z + after.W).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  Distance: no flicker in frames without motion
    // ------------------------------------------------------------------

    [Fact]
    public void Distance_StaysTriggered_ThroughFramesWithoutMotion()
        => Phases(new DistanceTrigger { Distance = 10f, ResetSeconds = 0.15f }, 1.0 / 240, 4, 4, 4, 0, 4, 0, 4)
            .Should().Equal(Ongoing, Ongoing, Triggered, Triggered, Triggered, Triggered, Triggered);

    [Fact]
    public void Distance_StillGoesIdle_AfterTheResetTime()
        => Phases(new DistanceTrigger { Distance = 10f, ResetSeconds = 0.15f }, 0.1, 6, 6, 0, 0, 3)
            .Should().Equal(Ongoing, Triggered, Triggered, Idle, Ongoing);

    [Fact]
    public void Distance_OneShot_IsUnchanged()
        => Phases(new DistanceTrigger { Distance = 10f, ResetSeconds = 0.15f, OneShot = true }, 1.0 / 240, 6, 6, 0, 6)
            .Should().Equal(Ongoing, Triggered, Idle, Idle);

    // ------------------------------------------------------------------
    //  Sensitivity scales a rotation's angle
    // ------------------------------------------------------------------

    [Fact]
    public void Sensitivity_OnARotation_ScalesItsAngle()
    {
        var quarter = ActionValue.FromQuaternion(new Quaternion(Vector3.Up, Mathf.Pi / 2f));
        var halved = Run(new SensitivityModifier { Scale = new Vector3(0.5f, 9f, 9f) }, quarter, ActionValueKind.Quaternion, new ModifierMemory());
        var q = ActionValue.ToQuaternion(halved).Normalized();
        Mathf.RadToDeg(q.GetAngle()).Should().BeApproximately(45f, 1e-3f);
        q.GetAxis().Y.Should().BeApproximately(1f, 1e-4f, "the axis stays");
    }

    [Fact]
    public void Sensitivity_OnARotation_InvertMirrorsTheTurn()
    {
        using var rig = new Rig();
        rig.Player.Profile.SetSetting("inv", 1);
        var turn = ActionValue.FromQuaternion(new Quaternion(Vector3.Up, 0.4f));
        var inverted = new SensitivityModifier { InvertYSetting = "inv" }
            .Run(turn, new ModifierContext(ActionValueKind.Quaternion, 0.1, rig.Player, new ModifierMemory()));
        ActionValue.ToQuaternion(inverted).Normalized().IsEqualApprox(new Quaternion(Vector3.Up, -0.4f)).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  Acceleration: a held value gains the same at any frame rate
    // ------------------------------------------------------------------

    [Fact]
    public void Acceleration_OnAHeldValue_DoesNotDependOnTheFrameRate()
    {
        var accel = new AccelerationModifier { Acceleration = 0.5f, MaxGain = 4f };
        float at60 = Run(accel, new Vector4(0.5f, 0f, 0f, 0f), ActionValueKind.Axis1D, new ModifierMemory(), 1.0 / 60).X;
        float at240 = Run(accel, new Vector4(0.5f, 0f, 0f, 0f), ActionValueKind.Axis1D, new ModifierMemory(), 1.0 / 240).X;
        at60.Should().BeApproximately(0.625f, 1e-5f, "speed 0.5, gain 1 + 0.5 · 0.5");
        at240.Should().BeApproximately(at60, 1e-6f);
    }

    [Fact]
    public void Acceleration_OnMotion_StillMeasuresPerSecond()
    {
        var accel = new AccelerationModifier { Acceleration = 0.01f, MaxGain = 4f };
        Run(accel, new Vector4(1f, 0f, 0f, 0f), ActionValueKind.Axis1D, new ModifierMemory(), 0.01, ValueNature.Delta).X
            .Should().BeApproximately(2f, 1e-5f, "1 per 0.01 s is 100 per second: gain 2");
    }

    // ------------------------------------------------------------------
    //  Release velocity (Motion): a frame without motion is a pause, not a release
    // ------------------------------------------------------------------

    [Fact]
    public void ReleaseVelocity_Motion_APauseWithinTheGrace_IsNotARelease()
    {
        var fling = new ReleaseVelocityTrigger { Measure = VelocityMeasure.Motion, MinSpeed = 100f, ActuationThreshold = 0.01f, ReleaseGraceSeconds = 0.02f };
        // A 125 Hz mouse at 240 fps: every other frame has no motion. Then the motion stops for good.
        Phases(fling, 1.0 / 240, 5, 0, 5, 0, 5, 0, 0, 0, 0, 0, 0)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Triggered, Idle);
    }

    [Fact]
    public void ReleaseVelocity_Motion_TheWindowEndsWhereTheMotionStopped()
    {
        // Fast, then stopped: the grace time does not push the fast motion out of the window.
        var fling = new ReleaseVelocityTrigger { Measure = VelocityMeasure.Motion, MinSpeed = 100f, ActuationThreshold = 0.01f, WindowSeconds = 0.05f, ReleaseGraceSeconds = 0.1f };
        var phases = Phases(fling, 0.01, 5, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        phases[^3].Should().Be(Ongoing, "0.1 s without motion is still within the grace");
        phases[^2].Should().Be(Triggered, "released 0.11 s after the fast motion, which the 0.05 s window still sees");
        phases[^1].Should().Be(Idle);
    }

    [Fact]
    public void ReleaseVelocity_Motion_CountsTheFirstFramesMotion()
    {
        // One frame of fast motion, then it stops: a fling made in a single frame still counts.
        var fling = new ReleaseVelocityTrigger { Measure = VelocityMeasure.Motion, MinSpeed = 100f, ActuationThreshold = 0.01f, ReleaseGraceSeconds = 0f };
        Phases(fling, 0.01, 5, 0).Should().Equal(Ongoing, Triggered);
    }

    // ------------------------------------------------------------------
    //  Inspector: Rate is shown where rotations use it
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(SmoothingMode.Average, true)]
    [InlineData(SmoothingMode.Median, true)]
    [InlineData(SmoothingMode.Adaptive, true)]
    [InlineData(SmoothingMode.Exponential, true)]
    [InlineData(SmoothingMode.RateLimit, false)]
    public void Smoothing_ShowsRate_InEveryModeARotationFollowsIt(SmoothingMode mode, bool shown)
    {
        var smoothing = new SmoothingModifier { Mode = mode };
        var property = new Godot.Collections.Dictionary { ["name"] = nameof(SmoothingModifier.Rate), ["usage"] = (int)PropertyUsageFlags.Default };
        smoothing._ValidateProperty(property);
        (((PropertyUsageFlags)property["usage"].AsInt32() & PropertyUsageFlags.Editor) != 0).Should().Be(shown);
    }

    // ------------------------------------------------------------------
    //  One NaN no longer stays in a trigger's memory
    // ------------------------------------------------------------------

    [Fact]
    public void Dwell_ABrokenPosition_IsNoPosition_NotASpotThatEverythingIsNear()
    {
        var dwell = new DwellTrigger { Radius = 0.1f, DwellSeconds = 0.5f };
        var memory = new TriggerMemory();
        TriggerPhase At(float x) => dwell.Evaluate(new TriggerContext(new Vector3(x, 0.5f, 0f), ActionValueKind.Axis2D, 0.1, memory));
        At(float.NaN).Should().Be(Idle, "a broken reading is no position");
        // Sweeping across the screen, never staying anywhere: no dwell.
        var phases = Enumerable.Range(0, 10).Select(i => At(0.05f + 0.1f * i)).ToArray();
        phases.Should().NotContain(Triggered);
    }

    [Fact]
    public void Distance_ABrokenMotion_IsNoMotion()
    {
        var distance = new DistanceTrigger { Distance = 20f };
        var memory = new TriggerMemory();
        TriggerPhase Move(float x) => distance.Evaluate(new TriggerContext(new Vector3(x, 0f, 0f), ActionValueKind.Axis2D, 0.01, memory));
        Move(float.NaN).Should().Be(Idle);
        Move(float.PositiveInfinity).Should().Be(Idle);
        Move(5f).Should().Be(Ongoing, "5 px of the 20: the broken samples added nothing");
        Move(15f).Should().Be(Triggered);
    }

    [Fact]
    public void Distance_OfAPosition_ABrokenSampleBreaksNoLaterStep()
    {
        var distance = new DistanceTrigger { Distance = 20f, Field = ValueField.Position };
        var memory = new TriggerMemory();
        TriggerPhase At(float x) => distance.Evaluate(new TriggerContext(
            ActionValue.FromTouch(new TouchContact { Position = new Vector2(x, 0f), Phase = ContactPhase.Moved }), new Vector4(x, 0f, 0f, 0f), 0.01, memory));
        At(0f).Should().Be(Idle);
        At(float.NaN).Should().Be(Idle);
        At(5f).Should().Be(Idle, "the broken sample is no position to measure from");
        At(10f).Should().Be(Ongoing);
        At(30f).Should().Be(Triggered);
    }

    [Fact]
    public void Pulse_Skip_ALongFrameEndingOnABeat_FiresTheNextPulseOneIntervalLater()
    {
        // 0.1 s is not exact in binary: 4 s left a remainder a hair under the interval, so the next frame pulsed again.
        var pulse = new PulseTrigger { IntervalSeconds = 0.1f, MissedPulses = MissedPulses.Skip };
        var memory = new TriggerMemory();
        TriggerPhase Hold(double dt) => pulse.Evaluate(new TriggerContext(new Vector3(1f, 0f, 0f), ActionValueKind.Axis1D, dt, memory));
        Hold(0.016).Should().Be(Triggered, "the press");
        Hold(4.0).Should().Be(Triggered, "one pulse for the long frame, which ends on a beat");
        Enumerable.Range(0, 6).Select(_ => Hold(0.016)).ToArray().Should().AllBeEquivalentTo(Ongoing, "the next beat is 0.1 s on");
        Hold(0.016).Should().Be(Triggered);
    }
}
