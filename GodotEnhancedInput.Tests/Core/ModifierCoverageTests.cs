using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// MOD-1, MOD-2, MOD-4, MOD-5, MOD-6, MOD-8, MOD-9, MOD-14, MDX-1 … MDX-11: every branch of the built-in modifiers that
/// work on their own value — boundaries exactly at their thresholds, degenerate settings (a zero step, an empty range,
/// fewer than two directions, a zero sample count), the 4D and rotation paths, and the memory a modifier keeps between
/// evaluations.
/// </summary>
[Collection("Godot")]
public class ModifierCoverageTests
{
    private const double Dt = 0.25;   // exact in binary, so times add up without rounding

    private static Vector3 Run(InputModifier modifier, Vector3 value, double delta = Dt, ModifierMemory memory = null,
        InputPlayer player = null, ValueNature nature = ValueNature.State, ActionValueKind kind = ActionValueKind.Axis3D)
        => modifier.Run(value, new ModifierContext(kind, delta, player, memory ?? new ModifierMemory(), nature));

    private static Vector4 Run4(InputModifier modifier, Vector4 value, ActionValueKind kind, double delta = Dt, ModifierMemory memory = null, InputPlayer player = null)
        => modifier.Run(value, new ModifierContext(kind, delta, player, memory ?? new ModifierMemory()));

    private static void Near(Vector3 actual, Vector3 expected, float tolerance = 1e-4f)
    {
        actual.X.Should().BeApproximately(expected.X, tolerance);
        actual.Y.Should().BeApproximately(expected.Y, tolerance);
        actual.Z.Should().BeApproximately(expected.Z, tolerance);
    }

    private static void Near(Vector4 actual, Vector4 expected, float tolerance = 1e-4f)
    {
        actual.X.Should().BeApproximately(expected.X, tolerance);
        actual.Y.Should().BeApproximately(expected.Y, tolerance);
        actual.Z.Should().BeApproximately(expected.Z, tolerance);
        actual.W.Should().BeApproximately(expected.W, tolerance);
    }

    private static Vector4 Rotation(Vector3 axis, float angle) => ActionValue.FromQuaternion(new Quaternion(axis.Normalized(), angle));

    // ------------------------------------------------------------------
    //  Deadzone
    // ------------------------------------------------------------------

    [Fact]
    public void Deadzone_Axial_AtExactlyLower_IsZero_AndRescalesBetweenLowerAndUpper_KeepingTheSign()
    {
        var dz = new DeadzoneModifier { Shape = DeadzoneShape.Axial, Lower = 0.25f, Upper = 0.75f };
        Near(Run(dz, new Vector3(0.25f, -0.5f, 0.75f)), new Vector3(0f, -0.5f, 1f));
        Near(Run(dz, new Vector3(-0.2f, 1f, -2f)), new Vector3(0f, 1f, -1f));
    }

    [Fact]
    public void Deadzone_Radial_WithoutRescale_KeepsTheLengthAboveLower_AndCapsItAtUpper()
    {
        var dz = new DeadzoneModifier { Shape = DeadzoneShape.Radial, RescaleRadial = false, Lower = 0.2f, Upper = 0.8f };
        Near(Run(dz, new Vector3(0.1f, 0f, 0f)), Vector3.Zero);
        Near(Run(dz, new Vector3(0.5f, 0f, 0f)), new Vector3(0.5f, 0f, 0f), 1e-6f);
        Near(Run(dz, new Vector3(0.6f, 0.8f, 0f)), new Vector3(0.48f, 0.64f, 0f));
    }

    [Fact]
    public void Deadzone_UpperNotAboveLower_SnapsAnythingPastLowerToFull()
    {
        var radial = new DeadzoneModifier { Lower = 0.5f, Upper = 0.5f };
        Near(Run(radial, new Vector3(0.6f, 0f, 0f)), new Vector3(1f, 0f, 0f));
        Near(Run(radial, new Vector3(0.4f, 0f, 0f)), Vector3.Zero);
        var axial = new DeadzoneModifier { Shape = DeadzoneShape.Axial, Lower = 0.5f, Upper = 0.2f };
        Near(Run(axial, new Vector3(-0.7f, 0.3f, 0f)), new Vector3(-1f, 0f, 0f));
    }

    [Fact]
    public void Deadzone_LowerSetting_ReadsThePlayersSetting_AndFallsBackToLower()
    {
        using var rig = new Rig();
        var dz = new DeadzoneModifier { Lower = 0.1f, Upper = 1f, LowerSetting = "stick_deadzone" };
        var value = new Vector3(0.3f, 0f, 0f);
        Run(dz, value, player: rig.Player).X.Should().BeApproximately((0.3f - 0.1f) / 0.9f, 1e-5f, "not set: Lower");
        Run(dz, value).X.Should().BeApproximately((0.3f - 0.1f) / 0.9f, 1e-5f, "no player: Lower");
        rig.Player.Profile.SetSetting("stick_deadzone", 0.5);
        Run(dz, value, player: rig.Player).Should().Be(Vector3.Zero, "the setting's 0.5 swallows 0.3");
        Run(dz, new Vector3(0.75f, 0f, 0f), player: rig.Player).X.Should().BeApproximately(0.5f, 1e-5f);
    }

    [Fact]
    public void Deadzone_OnAQuaternion_IgnoresSmallRotations_AndRescalesTheAngle()
    {
        var dz = new DeadzoneModifier { Lower = 0.2f, Upper = 1f };
        Run4(dz, Rotation(Vector3.Up, 0.1f * Mathf.Pi), ActionValueKind.Quaternion).Should().Be(Vector4.Zero);
        var turned = Run4(dz, Rotation(Vector3.Up, 0.6f * Mathf.Pi), ActionValueKind.Quaternion);
        // Magnitude 0.6 of a half turn, rescaled from 0.2…1 to (0.6 - 0.2) / 0.8 = 0.5: a quarter turn about the same axis.
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, turned).Should().BeApproximately(0.5f, 1e-4f);
        Near(turned, Rotation(Vector3.Up, 0.5f * Mathf.Pi));
        Run4(dz, Vector4.Zero, ActionValueKind.Quaternion).Should().Be(Vector4.Zero);
    }

    [Fact]
    public void Deadzone_Axis4D_RadialMeasuresAllFourComponents_AxialEachOne()
    {
        var radial = new DeadzoneModifier { Lower = 0.2f, Upper = 1f };
        Near(Run4(radial, new Vector4(0f, 0f, 0f, 0.6f), ActionValueKind.Axis4D), new Vector4(0f, 0f, 0f, 0.5f));
        Near(Run4(radial, new Vector4(0.1f, 0f, 0f, 0.1f), ActionValueKind.Axis4D), Vector4.Zero);
        var axial = new DeadzoneModifier { Shape = DeadzoneShape.Axial, Lower = 0.2f, Upper = 1f };
        Near(Run4(axial, new Vector4(0.1f, 0.6f, -0.6f, -1f), ActionValueKind.Axis4D), new Vector4(0f, 0.5f, -0.5f, -1f));
    }

    [Fact]
    public void Deadzone_Adaptive_LearnsTheRestingCentre_AndMeasuresFromIt()
    {
        var dz = new DeadzoneModifier { Adaptive = true, MinDeadzone = 0.05f, MaxDeadzone = 0.3f, RestSeconds = 0.5f, LearnRate = 0.5f, Upper = 1f };
        var memory = new ModifierMemory();
        dz.CurrentDeadzone(memory).Should().Be(0.05f, "nothing learned yet: the smallest deadzone");
        for (int i = 0; i < 600; i++) Run(dz, new Vector3(0.1f, 0f, 0.7f), delta: 0.1, memory: memory);
        var centre = DeadzoneModifier.LearnedCenter(memory);
        centre.X.Should().BeApproximately(0.1f, 1e-3f);
        centre.Y.Should().BeApproximately(0f, 1e-6f);
        dz.CurrentDeadzone(memory).Should().BeApproximately(0.05f, 1e-3f, "a still stick has no jitter");
        Near(Run(dz, new Vector3(0.1f, 0f, 0.7f), delta: 0.1, memory: memory), new Vector3(0f, 0f, 0.7f), 1e-6f);
        // 0.5 past the learned centre, less the 0.05 deadzone, over Upper - 0.05.
        Run(dz, new Vector3(0.6f, 0f, 0f), delta: 0.1, memory: memory).X.Should().BeApproximately(0.45f / 0.95f, 2e-3f);

        DeadzoneModifier.Reset(memory);
        DeadzoneModifier.LearnedCenter(memory).Should().Be(Vector2.Zero);
        DeadzoneModifier.LearnedCenter(null).Should().Be(Vector2.Zero);
        FluentActions.Invoking(() => DeadzoneModifier.Reset(null)).Should().NotThrow();
    }

    [Fact]
    public void Deadzone_Adaptive_FreezeLearning_KeepsTheCentre_AndNoTimePassingLearnsNothing()
    {
        var frozen = new DeadzoneModifier { Adaptive = true, FreezeLearning = true, MinDeadzone = 0.05f, RestSeconds = 0f, Upper = 1f };
        var memory = new ModifierMemory();
        for (int i = 0; i < 100; i++) Run(frozen, new Vector3(0.1f, 0f, 0f), delta: 0.1, memory: memory);
        DeadzoneModifier.LearnedCenter(memory).Should().Be(Vector2.Zero);
        Run(frozen, new Vector3(0.1f, 0f, 0f), delta: 0.1, memory: memory).X.Should().BeApproximately(0.05f / 0.95f, 1e-5f);

        var learning = new DeadzoneModifier { Adaptive = true, RestSeconds = 0f };
        var still = new ModifierMemory();
        for (int i = 0; i < 100; i++) Run(learning, new Vector3(0.1f, 0f, 0f), delta: 0, memory: still);
        still.HasPrevious.Should().BeFalse("an evaluation in which no time passes neither rests nor learns");
        DeadzoneModifier.LearnedCenter(still).Should().Be(Vector2.Zero);
    }

    [Fact]
    public void Deadzone_Adaptive_NeverMovesTheCentreFurtherThanMaxCenterOffset()
    {
        var dz = new DeadzoneModifier { Adaptive = true, RestSeconds = 0f, LearnRate = 10f, LearnRadius = 0.5f, MaxCenterOffset = 0.2f };
        var memory = new ModifierMemory();
        for (int i = 0; i < 200; i++) Run(dz, new Vector3(0f, 0.4f, 0f), delta: 0.1, memory: memory);
        DeadzoneModifier.LearnedCenter(memory).Y.Should().BeApproximately(0.2f, 1e-5f);
    }

    // ------------------------------------------------------------------
    //  Negate, swizzle
    // ------------------------------------------------------------------

    [Fact]
    public void Negate_FlipsWOnA4DValue_ButNeverTheWOfARotation()
    {
        var all = new NegateModifier();
        Run4(all, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(-1, -2, -3, -4));
        Run4(all, new Vector4(0.1f, 0.2f, 0.3f, 0.9f), ActionValueKind.Quaternion).Should().Be(new Vector4(-0.1f, -0.2f, -0.3f, 0.9f),
            "negating the axis inverts the rotation; negating W as well would give the same rotation back");
        Run4(new NegateModifier { W = false }, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(-1, -2, -3, 4));
        Run4(new NegateModifier { X = false, Y = false, Z = false }, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(1, 2, 3, -4));
    }

    [Fact]
    public void Swizzle_Custom_PicksAnyComponent_AndAnIndexOutOfRangeReadsZero()
    {
        var reverse = new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(3, 2, 1, 0) };
        Run4(reverse, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(4, 3, 2, 1));
        var broken = new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(5, -1, 0, 0) };
        Run4(broken, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(0, 0, 1, 1));
        // The three-component form has no W: picking it reads zero.
        Run(new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(3, 0, 1, 2) }, new Vector3(1, 2, 3)).Should().Be(new Vector3(0, 1, 2));
    }

    [Fact]
    public void Swizzle_NamedOrders_KeepW()
        => Run4(new SwizzleModifier { Order = SwizzleOrder.ZXY }, new Vector4(1, 2, 3, 4), ActionValueKind.Axis4D).Should().Be(new Vector4(3, 1, 2, 4));

    // ------------------------------------------------------------------
    //  Normalize
    // ------------------------------------------------------------------

    [Fact]
    public void Normalize_ALengthOfExactlyMinLength_IsNormalized_JustBelowItIsZero()
    {
        var normalize = new NormalizeModifier { MinLength = 0.5f };
        Run(normalize, new Vector3(0f, 0.5f, 0f)).Should().Be(new Vector3(0f, 1f, 0f));
        Run(normalize, new Vector3(0f, 0.49f, 0f)).Should().Be(Vector3.Zero);
        Run(new NormalizeModifier(), Vector3.Zero).Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Normalize_OnlyIfLonger_ShortensLongVectors_AndLeavesUnitAndShorterOnes()
    {
        var normalize = new NormalizeModifier { OnlyIfLonger = true };
        Near(Run(normalize, new Vector3(3f, 4f, 0f)), new Vector3(0.6f, 0.8f, 0f));
        Run(normalize, new Vector3(0f, 1f, 0f)).Should().Be(new Vector3(0f, 1f, 0f));
        Run(normalize, new Vector3(0.3f, 0.4f, 0f)).Should().Be(new Vector3(0.3f, 0.4f, 0f));
        Near(Run4(normalize, new Vector4(0f, 0f, 0f, 2f), ActionValueKind.Axis4D), new Vector4(0f, 0f, 0f, 1f));
    }

    [Fact]
    public void Normalize_Gates_MapARoundGateToASquareAndBack_OnXAndYOnly()
    {
        float d = Mathf.Sqrt(0.5f);
        Near(Run(new NormalizeModifier { Mode = NormalizeMode.CircleToSquare }, new Vector3(d, d, 0.3f)), new Vector3(1f, 1f, 0.3f));
        Near(Run(new NormalizeModifier { Mode = NormalizeMode.CircleToSquare }, new Vector3(0.5f, 0f, 0f)), new Vector3(0.5f, 0f, 0f));
        Near(Run(new NormalizeModifier { Mode = NormalizeMode.SquareToCircle }, new Vector3(1f, 1f, 0.3f)), new Vector3(d, d, 0.3f));
        Near(Run(new NormalizeModifier { Mode = NormalizeMode.SquareToCircle }, new Vector3(0f, 0f, 0.3f)), new Vector3(0f, 0f, 0.3f));
        Near(Run4(new NormalizeModifier { Mode = NormalizeMode.SquareToCircle }, new Vector4(1f, 1f, 0f, 7f), ActionValueKind.Axis4D), new Vector4(d, d, 0f, 7f));
    }

    [Fact]
    public void Normalize_OnAQuaternion_MakesAUnitRotation_AndNoRotationStaysZero()
    {
        var normalize = new NormalizeModifier();
        float d = Mathf.Sqrt(0.5f);
        Near(Run4(normalize, new Vector4(0f, 0f, 2f, 2f), ActionValueKind.Quaternion), new Vector4(0f, 0f, d, d));
        Run4(normalize, new Vector4(0f, 0f, 0f, 3f), ActionValueKind.Quaternion).Should().Be(Vector4.Zero);
    }

    // ------------------------------------------------------------------
    //  Quantize, remap, clamp
    // ------------------------------------------------------------------

    [Fact]
    public void Quantize_Steps_RoundsToTheNearestStep_BothWays_AndAStepOfZeroChangesNothing()
    {
        Near(Run(new QuantizeModifier { Step = 0.25f }, new Vector3(-0.3f, 0.13f, 0.12f)), new Vector3(-0.25f, 0.25f, 0f));
        Run(new QuantizeModifier { Step = 0f }, new Vector3(0.33f, -0.1f, 0f)).Should().Be(new Vector3(0.33f, -0.1f, 0f));
        Run(new QuantizeModifier { Step = -1f }, new Vector3(0.33f, -0.1f, 0f)).Should().Be(new Vector3(0.33f, -0.1f, 0f));
    }

    [Fact]
    public void Quantize_DominantAxis_KeepsTheLargest_TiesGoToTheEarlierAxis()
    {
        var dominant = new QuantizeModifier { Mode = QuantizeMode.DominantAxis };
        Run(dominant, new Vector3(0.5f, -0.7f, 0.2f)).Should().Be(new Vector3(0f, -0.7f, 0f));
        Run(dominant, new Vector3(0.1f, 0.2f, -0.9f)).Should().Be(new Vector3(0f, 0f, -0.9f));
        Run(dominant, new Vector3(-0.5f, 0.5f, 0.5f)).Should().Be(new Vector3(-0.5f, 0f, 0f));
        Run(dominant, new Vector3(0f, 0.5f, -0.5f)).Should().Be(new Vector3(0f, 0.5f, 0f));
    }

    [Fact]
    public void Quantize_Directions_HonoursTheOffsetAndTheSnapAngle_AndNeedsTwoDirections()
    {
        var flat = new Vector3(1f, 0.1f, 0.4f);
        float length = new Vector2(1f, 0.1f).Length();
        Near(Run(new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 4 }, flat), new Vector3(length, 0f, 0.4f));
        float diagonal = length * Mathf.Sqrt(0.5f);
        Near(Run(new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 4, AngleOffset = 45f }, flat), new Vector3(diagonal, diagonal, 0.4f));

        var snap = new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 4, SnapAngle = 10f };
        Near(Run(snap, flat), new Vector3(length, 0f, 0.4f));   // 5.7° off: snapped
        Run(snap, new Vector3(1f, 0.5f, 0f)).Should().Be(new Vector3(1f, 0.5f, 0f), "26.6° off the nearest direction: left alone");

        Run(new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 1 }, flat).Should().Be(flat);
        Run(new QuantizeModifier { Mode = QuantizeMode.Directions }, new Vector3(0f, 0f, 0.4f)).Should().Be(new Vector3(0f, 0f, 0.4f));
    }

    [Fact]
    public void Remap_ClampOff_Extrapolates_AnEmptyInputRangeGivesOutputMin_AndOutputsCanBeReversed()
    {
        Near(Run(new RemapModifier(), new Vector3(2f, -3f, 0f)), new Vector3(1f, 0f, 0.5f));
        Near(Run(new RemapModifier { Clamp = false }, new Vector3(2f, -3f, 0f)), new Vector3(1.5f, -1f, 0.5f));
        Near(Run(new RemapModifier { InputMin = Vector3.One, InputMax = Vector3.One, OutputMin = new Vector3(0.3f, 0.3f, 0.3f) }, new Vector3(5f, -5f, 1f)),
            new Vector3(0.3f, 0.3f, 0.3f));
        Near(Run(new RemapModifier { InputMin = Vector3.Zero, InputMax = Vector3.One, OutputMin = Vector3.One, OutputMax = Vector3.Zero }, new Vector3(1f, 0f, 0.25f)),
            new Vector3(0f, 1f, 0.75f));
    }

    // ------------------------------------------------------------------
    //  Anti-deadzone, calibration, hysteresis, integrate
    // ------------------------------------------------------------------

    [Fact]
    public void AntiDeadzone_Axial_LiftsEachComponent_KeepingItsSign_AndCapsAtOne()
        => Near(Run(new AntiDeadzoneModifier { Shape = DeadzoneShape.Axial, Minimum = 0.2f }, new Vector3(0.1f, -0.5f, 2f)), new Vector3(0.28f, -0.6f, 1f));

    [Fact]
    public void AntiDeadzone_Radial_LiftsTheLength_KeepingTheDirection()
    {
        Near(Run(new AntiDeadzoneModifier { Minimum = 0.2f }, new Vector3(0.3f, 0.4f, 0f)), new Vector3(0.36f, 0.48f, 0f));
        Near(Run(new AntiDeadzoneModifier { Minimum = 0f }, new Vector3(0.3f, 0.4f, 0f)), new Vector3(0.3f, 0.4f, 0f));
    }

    // W is lifted as Deadzone handles it: axially on its own, radially as part of the four-component length.
    [Fact]
    public void AntiDeadzone_On4D_LiftsW_LikeTheOtherComponents()
    {
        var axial = new AntiDeadzoneModifier { Shape = DeadzoneShape.Axial, Minimum = 0.2f };
        Near(Run4(axial, new Vector4(0.1f, -0.5f, 0f, -0.1f), ActionValueKind.Axis4D), new Vector4(0.28f, -0.6f, 0f, -0.28f));
        Near(Run4(axial, new Vector4(0f, 0f, 0f, 2f), ActionValueKind.Axis4D), new Vector4(0f, 0f, 0f, 1f));   // W caps at one too

        var radial = new AntiDeadzoneModifier { Minimum = 0.2f };
        Near(Run4(radial, new Vector4(0f, 0f, 0f, 0.5f), ActionValueKind.Axis4D), new Vector4(0f, 0f, 0f, 0.6f));      // W alone is lifted
        Near(Run4(radial, new Vector4(0.3f, 0f, 0f, 0.4f), ActionValueKind.Axis4D), new Vector4(0.36f, 0f, 0f, 0.48f)); // on the 4D length
        Run4(radial, Vector4.Zero, ActionValueKind.Axis4D).Should().Be(Vector4.Zero);
        Near(Run4(radial, new Vector4(0.3f, 0.4f, 0f, 0f), ActionValueKind.Axis2D), new Vector4(0.36f, 0.48f, 0f, 0f));  // fewer: W stays zero

        // A rotation's W is not a component to lift: X, Y and Z are lifted as before, W passes through.
        Near(Run4(axial, new Vector4(0.1f, 0f, 0f, 0.9f), ActionValueKind.Quaternion), new Vector4(0.28f, 0f, 0f, 0.9f));
    }

    [Theory]
    [InlineData(0.9f, -0.8f, 0.1f, 0.9f, 1f)]      // at Max
    [InlineData(2f, -0.8f, 0.1f, 0.9f, 1f)]        // past Max: clamped
    [InlineData(-0.8f, -0.8f, 0.1f, 0.9f, -1f)]    // at Min
    [InlineData(-5f, -0.8f, 0.1f, 0.9f, -1f)]      // past Min: clamped
    [InlineData(0.1f, -0.8f, 0.1f, 0.9f, 0f)]      // at the centre
    [InlineData(0.5f, -1f, 0.5f, 0.5f, 0f)]        // Max at the centre: no positive travel
    [InlineData(-0.5f, 0f, 0f, 1f, 0f)]            // Min at the centre: no negative travel
    public void Calibration_Map_ClampsAndHandlesAMissingSide(float value, float min, float center, float max, float expected)
        => CalibrationModifier.Map(value, min, center, max).Should().BeApproximately(expected, 1e-6f);

    [Fact]
    public void Hysteresis_AMoveOfExactlyTheBand_IsHeld_AMoveBeyondItFollows_AndZeroAlwaysPasses()
    {
        var hysteresis = new HysteresisModifier { Band = 0.25f };
        var memory = new ModifierMemory();
        Run(hysteresis, new Vector3(0.5f, 0f, 0f), memory: memory).Should().Be(new Vector3(0.5f, 0f, 0f), "the first value passes");
        Run(hysteresis, new Vector3(0.75f, 0f, 0f), memory: memory).Should().Be(new Vector3(0.5f, 0f, 0f));
        Run(hysteresis, new Vector3(0.875f, 0f, 0f), memory: memory).Should().Be(new Vector3(0.875f, 0f, 0f));
        Run(new HysteresisModifier { Band = 1f }, Vector3.Zero, memory: memory).Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Integrate_DriftsBackOnlyWithoutInput_AndStaysWithinItsRange()
    {
        var integrate = new IntegrateModifier { ReturnRate = 1f, Min = new Vector3(-0.5f, -1f, -1f), Max = new Vector3(0.75f, 1f, 1f) };
        var memory = new ModifierMemory();
        Run(integrate, new Vector3(2f, -4f, 0f), memory: memory).Should().Be(new Vector3(0.5f, -1f, 0f));
        Run(integrate, new Vector3(2f, 0f, 0f), memory: memory).Should().Be(new Vector3(0.75f, -1f, 0f), "input: no drift, clamped at Max");
        Near(Run(integrate, Vector3.Zero, memory: memory), new Vector3(0.75f, -1f, 0f) * (1f - 0.25f / new Vector3(0.75f, -1f, 0f).Length()));

        var noReturn = new IntegrateModifier { PerSecond = false };
        var held = new ModifierMemory();
        Run(noReturn, new Vector3(0.25f, 0f, 0f), memory: held);
        Run(noReturn, Vector3.Zero, memory: held).Should().Be(new Vector3(0.25f, 0f, 0f), "no return rate: it stays");
        Run(noReturn, new Vector3(-1f, 0f, 0f), memory: held).Should().Be(new Vector3(-0.75f, 0f, 0f), "added as it is, not per second");
    }

    [Fact]
    public void GyroCalibration_FirstTickOnlyLearns_AndAMoveBeyondStillThresholdIsNotLearned()
    {
        var gyro = new GyroCalibrationModifier { StillThreshold = 0.05f, LearnRate = 1f, RestSeconds = 0f };
        var memory = new ModifierMemory();
        Run(gyro, new Vector3(0.02f, 0f, 0f), memory: memory).Should().Be(Vector3.Zero);
        Near(Run(gyro, new Vector3(0.5f, 0f, 0f), memory: memory), new Vector3(0.48f, 0f, 0f), 1e-6f);
        memory.Previous.Should().Be(new Vector3(0.02f, 0f, 0f), "a moving reading leaves the bias alone");
    }

    // ------------------------------------------------------------------
    //  Scale, world axes, pointer space, view relative, sensitivity
    // ------------------------------------------------------------------

    [Fact]
    public void Scale_ScalesW_OnA4DValue_AndTheAngle_OfARotation()
    {
        Run4(new ScaleModifier { Scale = new Vector3(2, 3, 4), ScaleW = 5f }, Vector4.One, ActionValueKind.Axis4D).Should().Be(new Vector4(2, 3, 4, 5));
        var halved = Run4(new ScaleModifier { Scale = new Vector3(0.5f, 9f, 9f) }, Rotation(Vector3.Up, Mathf.Pi / 2f), ActionValueKind.Quaternion);
        Near(halved, Rotation(Vector3.Up, Mathf.Pi / 4f));
        Run4(new ScaleModifier { Scale = new Vector3(0.5f, 1f, 1f) }, Vector4.Zero, ActionValueKind.Quaternion).Should().Be(Vector4.Zero);
    }

    [Fact]
    public void Scale_ByScreenDpi_IgnoresADensityOfZero_AndByFieldOfView_NeedsAView()
    {
        using var rig = new Rig();
        rig.Player.ScreenDpiOverride = 0f;
        Run(new ScaleModifier { ByScreenDpi = true }, new Vector3(3f, 0f, 0f), player: rig.Player).Should().Be(new Vector3(3f, 0f, 0f));
        Run(new ScaleModifier { ByFieldOfView = true }, new Vector3(3f, 0f, 0f)).Should().Be(new Vector3(3f, 0f, 0f), "no player: no view, factor 1");
    }

    [Fact]
    public void WorldAxes_DropsTheInputsZ()
        => Run(new WorldAxesModifier(), new Vector3(0.5f, -1f, 0.7f)).Should().Be(new Vector3(0.5f, 0f, -1f));

    [Fact]
    public void PointerSpace_RectNormalized_MapsTheRectToZeroOne_AndAnEmptyRectToZero()
    {
        var rect = new PointerSpaceModifier { Space = PointerSpace.RectNormalized, Rect = new Rect2(100, 50, 200, 100) };
        Run(rect, new Vector3(200f, 100f, 3f)).Should().Be(new Vector3(0.5f, 0.5f, 3f));
        Run(rect, new Vector3(0f, 250f, 0f)).Should().Be(new Vector3(-0.5f, 2f, 0f), "outside the rect: not clamped");
        Run(new PointerSpaceModifier { Space = PointerSpace.RectNormalized, Rect = new Rect2(0, 0, 0, 10) }, new Vector3(4f, 5f, 0f)).Should().Be(new Vector3(0f, 0.5f, 0f));
    }

    [Fact]
    public void PointerSpace_WithoutAPlayer_HasNoViewport_AndWorld2DIsTheIdentity()
    {
        Run(new PointerSpaceModifier(), new Vector3(10f, 20f, 1f)).Should().Be(new Vector3(0f, 0f, 1f));
        Run(new PointerSpaceModifier { Space = PointerSpace.World2D }, new Vector3(10f, 20f, 1f)).Should().Be(new Vector3(10f, 20f, 1f));
    }

    [Fact]
    public void ViewRelative_WithoutAView_OrWithoutItsNode_LeavesTheValueAlone()
    {
        Near(Run(new ViewRelativeModifier(), new Vector3(0.3f, 0f, -1f)), new Vector3(0.3f, 0f, -1f));
        using var rig = new Rig();
        Run(new ViewRelativeModifier { RelativeTo = RelativeTo.NodeInGroup, Group = "" }, new Vector3(0.3f, 0f, -1f), player: rig.Player).Should().Be(new Vector3(0.3f, 0f, -1f));
        Run(new ViewRelativeModifier { RelativeTo = RelativeTo.NodeInGroup, Group = "nobody" }, new Vector3(0.3f, 0f, -1f), player: rig.Player).Should().Be(new Vector3(0.3f, 0f, -1f));
    }

    [Fact]
    public void ViewRelative_LookingStraightDown_TakesTheHeadingFromTheViewsUp()
    {
        using var rig = new Rig();
        // Pitched down 90° after turning 90° left: forward is −Y, the view's up points to −X.
        rig.Player.ViewBasisOverride = new Basis(Vector3.Up, Mathf.Pi / 2f) * new Basis(Vector3.Right, -Mathf.Pi / 2f);
        Near(Run(new ViewRelativeModifier(), new Vector3(0f, 0f, -1f), player: rig.Player), new Vector3(-1f, 0f, 0f));
    }

    [Fact]
    public void Sensitivity_WithoutAPlayer_AppliesOnlyItsScale_AndInvertX_FlipsX()
    {
        var modifier = new SensitivityModifier { Scale = new Vector3(2f, 3f, 1f), InvertXSetting = "invert_x", InvertYSetting = "invert_y" };
        Run(modifier, new Vector3(1f, 1f, 1f)).Should().Be(new Vector3(2f, 3f, 1f));
        using var rig = new Rig();
        rig.Player.Profile.SetFlag("invert_x", true);
        Run(modifier, new Vector3(1f, 1f, 1f), player: rig.Player).Should().Be(new Vector3(-2f, 3f, 1f));
    }

    // ------------------------------------------------------------------
    //  Acceleration
    // ------------------------------------------------------------------

    [Fact]
    public void Acceleration_Speed_GrowsWithTheExponent_AndNoTimePassingChangesNothing()
    {
        var squared = new AccelerationModifier { Acceleration = 0.01f, Exponent = 2f, MaxGain = 10f };
        Run(squared, new Vector3(1f, 0f, 0f), nature: ValueNature.Delta).X.Should().BeApproximately(1.16f, 1e-5f, "4 per second, squared: 1 + 0.01 · 16");
        Run(squared, new Vector3(1f, 0f, 0f), delta: 0, nature: ValueNature.Delta).Should().Be(new Vector3(1f, 0f, 0f));
    }

    [Fact]
    public void Acceleration_OnMovement_WaitsForTheFramesFinalSample_AndMeasuresTheWholeFrame()
    {
        var accel = new AccelerationModifier { Acceleration = 0.1f, MaxGain = 10f };
        var memory = new ModifierMemory();
        accel.Run(new Vector3(2f, 0f, 0f), new ModifierContext(ActionValueKind.Axis2D, 0.0, null, memory, ValueNature.Delta, 0.5, false))
            .Should().Be(new Vector3(2f, 0f, 0f), "a step within the frame is not amplified");
        accel.Run(new Vector3(2f, 0f, 0f), new ModifierContext(ActionValueKind.Axis2D, 0.0, null, memory, ValueNature.Delta, 0.5, true))
            .X.Should().BeApproximately(2.8f, 1e-5f, "2 over the frame's 0.5 s: 4 per second, a gain of 1.4");
    }

    [Fact]
    public void Acceleration_EdgeRamp_WithoutARampTime_JumpsToMaxGainOnceTheDelayHasPassed()
    {
        var ramp = new AccelerationModifier { Mode = AccelerationMode.EdgeRamp, EdgeThreshold = 0.9f, RampDelay = 0.25f, RampTime = 0f, MaxGain = 3f };
        var memory = new ModifierMemory();
        Run(ramp, Vector3.Right, memory: memory).Should().Be(Vector3.Right, "exactly at the delay: not yet");
        Run(ramp, Vector3.Right, memory: memory).Should().Be(new Vector3(3f, 0f, 0f));
        Run(ramp, new Vector3(0.9f, 0f, 0f), memory: memory).X.Should().BeApproximately(2.7f, 1e-5f, "exactly at the edge threshold still counts");
    }

    // ------------------------------------------------------------------
    //  Curve
    // ------------------------------------------------------------------

    private static Curve Linear(float atOne)
    {
        var curve = new Curve();
        curve.AddPoint(new Vector2(0f, 0f), 0f, atOne, Curve.TangentMode.Linear, Curve.TangentMode.Linear);
        curve.AddPoint(new Vector2(1f, atOne), atOne, 0f, Curve.TangentMode.Linear, Curve.TangentMode.Linear);
        return curve;
    }

    [Fact]
    public void Curve_NotSymmetric_SamplesTheSignedValue_SoTheCurvesDomainDecidesNegatives()
    {
        var curve = Linear(0.5f);
        Near(Run(new CurveModifier { CurveX = curve }, new Vector3(-0.5f, 0f, 0f)), new Vector3(-0.25f, 0f, 0f));
        Near(Run(new CurveModifier { CurveX = curve, Symmetric = false }, new Vector3(-0.5f, 0f, 0f)), new Vector3(0f, 0f, 0f));
        Near(Run(new CurveModifier { CurveX = curve, Symmetric = false }, new Vector3(0.5f, 0f, 0f)), new Vector3(0.25f, 0f, 0f));
    }

    [Fact]
    public void Curve_Radial_ShapesTheLengthWithCurveX_AndWithoutACurveChangesNothing()
    {
        Near(Run(new CurveModifier { CurveX = Linear(0.5f), Radial = true }, new Vector3(0.3f, 0.4f, 0f)), new Vector3(0.15f, 0.2f, 0f));
        Run(new CurveModifier { Radial = true }, new Vector3(0.3f, 0.4f, 0f)).Should().Be(new Vector3(0.3f, 0.4f, 0f));
        Run(new CurveModifier { Radial = true, Shape = CurveShape.Exponent }, Vector3.Zero).Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Curve_Radial_OnA4DValue_ShapesTheWholeLength_WIncluded()
    {
        var curve = new CurveModifier { Shape = CurveShape.Exponent, Exponent = new Vector3(2f, 9f, 9f), Radial = true };
        Near(Run4(curve, new Vector4(0f, 0f, 0f, 0.5f), ActionValueKind.Axis4D), new Vector4(0f, 0f, 0f, 0.25f));
        // Not radial: per component, W untouched.
        Near(Run4(new CurveModifier { Shape = CurveShape.Exponent }, new Vector4(0.5f, 0f, 0f, 0.5f), ActionValueKind.Axis4D), new Vector4(0.25f, 0f, 0f, 0.5f));
    }

    // ------------------------------------------------------------------
    //  Smoothing
    // ------------------------------------------------------------------

    [Fact]
    public void Smoothing_Median_IgnoresASpike_AndAveragesTheMiddleTwoOfAnEvenCount()
    {
        var median = new SmoothingModifier { Mode = SmoothingMode.Median, Samples = 3 };
        var memory = new ModifierMemory();
        Run(median, new Vector3(1f, 0f, 0f), memory: memory).Should().Be(new Vector3(1f, 0f, 0f));
        Run(median, new Vector3(100f, 0f, 0f), memory: memory).Should().Be(new Vector3(50.5f, 0f, 0f));
        Run(median, new Vector3(2f, 0f, 0f), memory: memory).Should().Be(new Vector3(2f, 0f, 0f));
        Run(median, new Vector3(3f, 0f, 0f), memory: memory).Should().Be(new Vector3(3f, 0f, 0f), "the middle of 3, 100 and 2");
    }

    [Fact]
    public void Smoothing_ASampleCountBelowOne_CountsAsOne_AndChangingItStartsTheWindowAgain()
    {
        var average = new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 0 };
        var memory = new ModifierMemory();
        Run(average, new Vector3(4f, 0f, 0f), memory: memory).Should().Be(new Vector3(4f, 0f, 0f));
        Run(average, new Vector3(2f, 0f, 0f), memory: memory).Should().Be(new Vector3(2f, 0f, 0f));
        average.Samples = 2;
        Run(average, new Vector3(6f, 0f, 0f), memory: memory).Should().Be(new Vector3(6f, 0f, 0f), "a new window of two, not 2 and 6");
        Run(average, new Vector3(8f, 0f, 0f), memory: memory).Should().Be(new Vector3(7f, 0f, 0f));
    }

    [Fact]
    public void Smoothing_Average_BetweenFrameSamples_RepeatsItsLastOutput()
    {
        var average = new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 2 };
        var memory = new ModifierMemory();
        ModifierContext Step(bool frame) => new(ActionValueKind.Axis3D, 0.0, null, memory, ValueNature.State, Dt, frame);
        average.Run(new Vector3(9f, 0f, 0f), Step(false)).Should().Be(Vector3.Zero, "nothing sampled yet");
        average.Run(new Vector3(2f, 0f, 0f), Step(true)).Should().Be(new Vector3(2f, 0f, 0f));
        average.Run(new Vector3(9f, 0f, 0f), Step(false)).Should().Be(new Vector3(2f, 0f, 0f), "a step within the frame is not a sample");
        average.Run(new Vector3(4f, 0f, 0f), Step(true)).Should().Be(new Vector3(3f, 0f, 0f));
    }

    [Fact]
    public void Smoothing_HighPass_StartsAtZero_ThenGivesWhatTheLowPassMisses()
    {
        var highPass = new SmoothingModifier { Mode = SmoothingMode.HighPass, Rate = 4f };
        var memory = new ModifierMemory();
        Run(highPass, new Vector3(1f, 0f, 0f), memory: memory).Should().Be(Vector3.Zero);
        float follow = 1f - Mathf.Exp(-4f * 0.25f);
        Run(highPass, new Vector3(2f, 0f, 0f), memory: memory).X.Should().BeApproximately(2f - (1f + follow), 1e-5f);
    }

    [Fact]
    public void Smoothing_RateLimit_MovesAtMaxRate_AndAtReturnRateBackTowardsTheCentre()
    {
        var limit = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 1f, ReturnRate = 4f };
        var memory = new ModifierMemory();
        Run(limit, Vector3.Zero, memory: memory).Should().Be(Vector3.Zero, "the first value passes");
        Near(Run(limit, new Vector3(1f, 0f, 0f), memory: memory), new Vector3(0.25f, 0f, 0f));
        Near(Run(limit, new Vector3(1f, 0f, 0f), memory: memory), new Vector3(0.5f, 0f, 0f));
        Near(Run(limit, new Vector3(0.1f, 0f, 0f), memory: memory), new Vector3(0.1f, 0f, 0f), 1e-6f);

        var crossing = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 1f, ReturnRate = 4f };
        var across = new ModifierMemory();
        Run(crossing, new Vector3(0.5f, 0f, 0f), memory: across);
        // Back to the centre at 4/s (0.125 s), then out the other side at 1/s for the 0.125 s left.
        Near(Run(crossing, new Vector3(-1f, 0f, 0f), memory: across), new Vector3(-0.125f, 0f, 0f));
    }

    [Fact]
    public void Smoothing_Adaptive_HoldsItsOutputWhileNoTimePasses()
    {
        var adaptive = new SmoothingModifier { Mode = SmoothingMode.Adaptive };
        var memory = new ModifierMemory();
        Run(adaptive, new Vector3(1f, 0f, 0f), memory: memory).Should().Be(new Vector3(1f, 0f, 0f), "it starts where the input is");
        Run(adaptive, new Vector3(5f, 0f, 0f), delta: 0, memory: memory).Should().Be(new Vector3(1f, 0f, 0f));
        var moved = Run(adaptive, new Vector3(5f, 0f, 0f), memory: memory).X;
        moved.Should().BeGreaterThan(1f).And.BeLessThan(5f);
    }

    [Fact]
    public void Smoothing_Predict_LeadsTheOutputByItsSmoothedVelocity_ButNotForHighPass()
    {
        var predicting = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 1000f, Predict = 0.1f };
        var memory = new ModifierMemory();
        Run(predicting, Vector3.Zero, delta: 0.1, memory: memory).Should().Be(Vector3.Zero);
        float alpha = 1f / (1f + 1f / (Mathf.Tau * 2f * 0.1f));
        // The output followed to 1 in 0.1 s: a velocity of 10, smoothed by alpha, leads by 0.1 s.
        Run(predicting, new Vector3(1f, 0f, 0f), delta: 0.1, memory: memory).X.Should().BeApproximately(1f + 10f * alpha * 0.1f, 1e-4f);

        var highPass = new SmoothingModifier { Mode = SmoothingMode.HighPass, Rate = 1000f, Predict = 0.1f };
        var other = new ModifierMemory();
        Run(highPass, Vector3.Zero, delta: 0.1, memory: other);
        Run(highPass, new Vector3(1f, 0f, 0f), delta: 0.1, memory: other).X.Should().BeApproximately(0f, 1e-4f);
        other.Custom.Should().BeNull("high-pass never predicts");
    }

    [Fact]
    public void Smoothing_OnAQuaternion_FollowsAlongTheArc_AndNoRotationStartsAfresh()
    {
        var exponential = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 4f };
        var memory = new ModifierMemory();
        Near(Run4(exponential, Rotation(Vector3.Up, 0f + 1e-3f), ActionValueKind.Quaternion, memory: memory), Rotation(Vector3.Up, 1e-3f));
        var followed = Run4(exponential, Rotation(Vector3.Up, Mathf.Pi / 2f), ActionValueKind.Quaternion, memory: memory);
        float weight = 1f - Mathf.Exp(-1f);
        Near(followed, ActionValue.FromQuaternion(new Quaternion(Vector3.Up, 1e-3f).Slerp(new Quaternion(Vector3.Up, Mathf.Pi / 2f), weight)));
        Run4(exponential, Vector4.Zero, ActionValueKind.Quaternion, memory: memory).Should().Be(Vector4.Zero);
        memory.HasPrevious.Should().BeFalse();
        Near(Run4(exponential, Rotation(Vector3.Right, 1f), ActionValueKind.Quaternion, memory: memory), Rotation(Vector3.Right, 1f));

        var limited = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 1f };
        var slow = new ModifierMemory();
        Run4(limited, Rotation(Vector3.Up, 1e-3f), ActionValueKind.Quaternion, memory: slow);
        var stepped = ActionValue.ToQuaternion(Run4(limited, Rotation(Vector3.Up, 2f), ActionValueKind.Quaternion, memory: slow));
        stepped.GetAngle().Should().BeApproximately(1e-3f + 0.25f, 1e-4f, "MaxRate 1 rad/s for 0.25 s");
    }

    // ------------------------------------------------------------------
    //  Spring damper
    // ------------------------------------------------------------------

    [Fact]
    public void SpringDamper_StartsAtTheInput_AndStandsStillWhileNoTimePasses()
    {
        var spring = new SpringDamperModifier { Frequency = 1f };
        var memory = new ModifierMemory();
        Run(spring, new Vector3(0.5f, 0f, 0f), memory: memory).Should().Be(new Vector3(0.5f, 0f, 0f));
        Run(spring, new Vector3(1f, 0f, 0f), delta: 0, memory: memory).Should().Be(new Vector3(0.5f, 0f, 0f));
    }

    [Fact]
    public void SpringDamper_CriticallyDamped_FollowsTheExactStep()
    {
        var spring = new SpringDamperModifier { Frequency = 1f, DampingRatio = 1f };
        var memory = new ModifierMemory();
        Run(spring, Vector3.Zero, memory: memory);
        double wt = Mathf.Tau * 0.1;
        float expected = (float)(1 - Math.Exp(-wt) * (1 + wt));
        Run(spring, new Vector3(1f, 0f, 0f), delta: 0.1, memory: memory).X.Should().BeApproximately(expected, 1e-5f);
    }

    [Theory]
    [InlineData(0.2f, true)]
    [InlineData(1f, false)]
    [InlineData(2f, false)]
    public void SpringDamper_OvershootsOnlyWhenUnderdamped_AndSettlesOnTheInput(float ratio, bool overshoots)
    {
        var spring = new SpringDamperModifier { Frequency = 2f, DampingRatio = ratio };
        var memory = new ModifierMemory();
        Run(spring, Vector3.Zero, memory: memory);
        float highest = 0f, last = 0f;
        for (int i = 0; i < 600; i++)
        {
            last = Run(spring, new Vector3(1f, 0f, 0f), delta: 1.0 / 60.0, memory: memory).X;
            highest = Mathf.Max(highest, last);
        }
        (highest > 1f + 1e-4f).Should().Be(overshoots);
        last.Should().BeApproximately(1f, 1e-3f);
    }

    [Fact]
    public void SpringDamper_WithoutASpring_KeepsItsVelocity()
    {
        SpringDamperModifier.Step(0, 1, 0.5, out double a, out double b, out double c, out double d);
        (a, b, c, d).Should().Be((1d, 0.5d, 0d, 1d));
    }

    // ------------------------------------------------------------------
    //  Latch
    // ------------------------------------------------------------------

    [Fact]
    public void Latch_LastNonZero_KeepsTheValue_UntilForgetAfterHasPassedExactly()
    {
        var latch = new LatchModifier { ForgetAfter = 0.5f };
        var memory = new ModifierMemory();
        var facing = new Vector4(0.3f, -0.4f, 0f, 0f);
        Run4(latch, Vector4.Zero, ActionValueKind.Axis2D, memory: memory).Should().Be(Vector4.Zero, "nothing kept yet");
        Run4(latch, facing, ActionValueKind.Axis2D, memory: memory).Should().Be(facing);
        Run4(latch, Vector4.Zero, ActionValueKind.Axis2D, memory: memory).Should().Be(facing);
        Run4(latch, Vector4.Zero, ActionValueKind.Axis2D, memory: memory).Should().Be(Vector4.Zero, "0.5 s without input: forgotten");
        Run4(latch, Vector4.Zero, ActionValueKind.Axis2D, memory: memory).Should().Be(Vector4.Zero);

        var forever = new LatchModifier();
        var kept = new ModifierMemory();
        Run4(forever, facing, ActionValueKind.Axis2D, memory: kept);
        for (int i = 0; i < 100; i++) Run4(forever, Vector4.Zero, ActionValueKind.Axis2D, memory: kept).Should().Be(facing);
    }

    [Fact]
    public void Latch_Peak_HoldsForHoldSeconds_ThenFallsAtDecayRate_AndAStrongerValueTakesOver()
    {
        var peak = new LatchModifier { Mode = LatchMode.Peak, HoldSeconds = 0.25f, DecayRate = 1f };
        var memory = new ModifierMemory();
        var low = new Vector4(0.2f, 0f, 0f, 0f);
        float[] expected = { 1f, 1f, 0.75f, 0.5f, 0.25f, 0.2f, 0.2f };
        var outputs = new float[expected.Length];
        outputs[0] = Run4(peak, new Vector4(1f, 0f, 0f, 0f), ActionValueKind.Axis1D, memory: memory).X;
        for (int i = 1; i < expected.Length; i++) outputs[i] = Run4(peak, low, ActionValueKind.Axis1D, memory: memory).X;
        for (int i = 0; i < expected.Length; i++) outputs[i].Should().BeApproximately(expected[i], 1e-5f, $"tick {i}");
        Run4(peak, new Vector4(0.6f, 0f, 0f, 0f), ActionValueKind.Axis1D, memory: memory).X.Should().Be(0.6f);
    }

    [Fact]
    public void Latch_Sample_WithoutAnActionOrAUser_PassesTheValueThrough()
    {
        var sample = new LatchModifier { Mode = LatchMode.Sample, Action = Make.Action("aim") };
        var memory = new ModifierMemory();
        Run4(sample, new Vector4(0.7f, 0f, 0f, 0f), ActionValueKind.Axis1D, memory: memory).X.Should().Be(0.7f);
        memory.HasPrevious.Should().BeFalse();
        new LatchModifier { Mode = LatchMode.Sample }.ReadsOtherActions.Should().BeFalse("no action to read");
        sample.ReadsOtherActions.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  Rotations
    // ------------------------------------------------------------------

    [Fact]
    public void RotationConvert_EachConversion_AndZeroStaysZero()
    {
        float d = Mathf.Sqrt(0.5f);
        var toQuaternion = new RotationConvertModifier { Conversion = RotationConversion.RotationVectorToQuaternion };
        Near(Run4(toQuaternion, new Vector4(0f, Mathf.Pi / 2f, 0f, 0f), ActionValueKind.Axis3D), new Vector4(0f, d, 0f, d));
        Run4(toQuaternion, new Vector4(1e-7f, 0f, 0f, 0f), ActionValueKind.Axis3D).Should().Be(Vector4.Zero);

        var toVector = new RotationConvertModifier { Conversion = RotationConversion.QuaternionToRotationVector };
        Near(Run4(toVector, new Vector4(0f, -d, 0f, -d), ActionValueKind.Quaternion), new Vector4(0f, Mathf.Pi / 2f, 0f, 0f), 1e-3f);
        Run4(toVector, new Vector4(0f, 0f, 0f, 1f), ActionValueKind.Quaternion).Should().Be(Vector4.Zero);

        var degrees = new RotationConvertModifier { Conversion = RotationConversion.DegreesToRadians };
        Near(Run4(degrees, new Vector4(180f, -90f, 0f, 7f), ActionValueKind.Axis4D), new Vector4(Mathf.Pi, -Mathf.Pi / 2f, 0f, 7f));

        var fromEuler = new RotationConvertModifier { Conversion = RotationConversion.EulerToQuaternion };
        Run4(fromEuler, Vector4.Zero, ActionValueKind.Euler).Should().Be(Vector4.Zero);
        Near(Run4(fromEuler, new Vector4(0f, Mathf.Pi / 2f, 0f, 0f), ActionValueKind.Euler), new Vector4(0f, d, 0f, d));

        var toEuler = new RotationConvertModifier { Conversion = RotationConversion.QuaternionToEuler };
        Run4(toEuler, Vector4.Zero, ActionValueKind.Quaternion).Should().Be(Vector4.Zero);
        Near(Run4(toEuler, new Vector4(0f, d, 0f, d), ActionValueKind.Quaternion), new Vector4(0f, Mathf.Pi / 2f, 0f, 0f), 1e-3f);
    }

    [Fact]
    public void RotationOffset_LocalTurnsInTheRotationsOwnFrame_GlobalInTheWorlds()
    {
        var pitched = Rotation(Vector3.Right, Mathf.Pi / 2f);
        var local = ActionValue.ToQuaternion(Run4(new RotationOffsetModifier { OffsetDegrees = new Vector3(0f, 90f, 0f) }, pitched, ActionValueKind.Quaternion));
        var global = ActionValue.ToQuaternion(Run4(new RotationOffsetModifier { OffsetDegrees = new Vector3(0f, 90f, 0f), Local = false }, pitched, ActionValueKind.Quaternion));
        Near(local * Vector3.Forward, new Vector3(-1f, 0f, 0f));
        Near(global * Vector3.Forward, new Vector3(0f, 1f, 0f));
    }

    [Fact]
    public void RotationOffset_NoOffset_OrNoRotation_ChangesNothing_AndSettingsReplaceTheOffset()
    {
        var pitched = Rotation(Vector3.Right, 0.3f);
        Run4(new RotationOffsetModifier(), pitched, ActionValueKind.Quaternion).Should().Be(pitched);
        Run4(new RotationOffsetModifier { OffsetDegrees = new Vector3(10f, 0f, 0f) }, Vector4.Zero, ActionValueKind.Quaternion).Should().Be(Vector4.Zero);

        using var rig = new Rig();
        var bySetting = new RotationOffsetModifier { OffsetDegrees = new Vector3(0f, 45f, 0f), SettingPrefix = "grip" };
        rig.Player.Profile.SetSetting("grip_y", 0.0);
        Run4(bySetting, pitched, ActionValueKind.Quaternion, player: rig.Player).Should().Be(pitched, "the setting overrides the 45° with 0°");
        rig.Player.Profile.SetSetting("grip_y", 90.0);
        var turned = ActionValue.ToQuaternion(Run4(bySetting, Rotation(Vector3.Right, Mathf.Pi / 2f), ActionValueKind.Quaternion, player: rig.Player));
        Near(turned * Vector3.Forward, new Vector3(-1f, 0f, 0f));
    }

    // ------------------------------------------------------------------
    //  Memory and the base class
    // ------------------------------------------------------------------

    [Fact]
    public void Memory_Copy_CopiesItsArrays_AndClonesACloneableCustomState()
    {
        var memory = new ModifierMemory { Samples = new[] { Vector3.One }, Samples4 = new[] { Vector4.One }, Custom = new CloneableState { N = 1 } };
        var copy = memory.Copy();
        copy.Samples.Should().NotBeSameAs(memory.Samples).And.Equal(memory.Samples);
        copy.Samples4.Should().NotBeSameAs(memory.Samples4).And.Equal(memory.Samples4);
        copy.Custom.Should().NotBeSameAs(memory.Custom);
        ((CloneableState)copy.Custom).N.Should().Be(1);

        var shared = new object();
        new ModifierMemory { Custom = shared }.Copy().Custom.Should().BeSameAs(shared);
        new ModifierMemory().Copy().Samples.Should().BeNull();
    }

    [Fact]
    public void Memory_GetCustom_ReplacesAStateOfAnotherType_AndResetDropsIt()
    {
        var memory = new ModifierMemory { Custom = "another modifier's" };
        memory.TryGetCustom<CloneableState>(out _).Should().BeFalse();
        var state = memory.GetCustom<CloneableState>();
        memory.GetCustom<CloneableState>().Should().BeSameAs(state);
        memory.Previous = Vector3.One;
        memory.HasPrevious = true;
        memory.SampleCount = 3;
        memory.SampleIndex = 2;
        memory.Reset();
        memory.TryGetCustom<CloneableState>(out _).Should().BeFalse();
        (memory.Previous, memory.HasPrevious, memory.SampleCount, memory.SampleIndex).Should().Be((Vector3.Zero, false, 0, 0));
    }

    private sealed class CloneableState : ICloneable
    {
        public int N;
        public object Clone() => new CloneableState { N = N };
    }

    [Fact]
    public void Run_ThreeComponents_DropsWhatAModifierPutsInW()
    {
        var swizzle = new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(0, 1, 2, 0) };
        swizzle.Run(new Vector3(1f, 2f, 3f), new ModifierContext(ActionValueKind.Axis3D, Dt, null)).Should().Be(new Vector3(1f, 2f, 3f));
        var disabled = new ScaleModifier { Scale = new Vector3(5f, 5f, 5f), Enabled = false };
        disabled.Run(new Vector4(1f, 2f, 3f, 4f), new ModifierContext(ActionValueKind.Axis4D, Dt, null)).Should().Be(new Vector4(1f, 2f, 3f, 4f));
    }

    [Theory]
    [InlineData(ActionValueKind.Digital, true)]
    [InlineData(ActionValueKind.Axis2D, true)]
    [InlineData(ActionValueKind.Quaternion, true)]
    [InlineData(ActionValueKind.Integer, true)]
    [InlineData(ActionValueKind.Pose3D, false)]   // the base class supports no field of a structured kind
    [InlineData(ActionValueKind.TouchContact, false)]
    [InlineData(ActionValueKind.Custom, true)]    // a device's own four lanes
    public void BaseModifier_SupportsNumericKinds_AndCustomLanes_ButNoStructuredField(ActionValueKind kind, bool supported)
    {
        var clamp = new ClampModifier();
        clamp.SupportsValueKind(kind).Should().Be(supported);
        clamp.Supports(kind, ValueField.Primary).Should().Be(supported);
    }

    [Fact]
    public void Supports_OnANumericKind_AcceptsOnlyTheWholeValue()
    {
        var scale = new ScaleModifier();
        scale.Supports(ActionValueKind.Axis2D, ValueField.None).Should().BeTrue();
        scale.Supports(ActionValueKind.Axis2D, ValueField.Position).Should().BeFalse();
        scale.Supports(ActionValueKind.Pose3D, ValueField.Position).Should().BeTrue();
        scale.Supports(ActionValueKind.Pose3D, ValueField.Pressure).Should().BeFalse("a pose has no pressure");
        scale.Supports(ActionValueKind.PenSample, ValueField.Velocity).Should().BeFalse("a pen sample has no velocity");
    }

    [Fact]
    public void ContextKindFor_GivesAStructuredFieldsOwnSize_OrARotation()
    {
        new ScaleModifier().ContextKindFor(ActionValueKind.Axis2D, ValueField.Primary).Should().Be(ActionValueKind.Axis2D);
        new ScaleModifier().ContextKindFor(ActionValueKind.TouchContact, ValueField.Pressure).Should().Be(ActionValueKind.Axis1D);
        new ScaleModifier().ContextKindFor(ActionValueKind.Pose3D, ValueField.Position).Should().Be(ActionValueKind.Axis3D);
        new SmoothingModifier().ContextKindFor(ActionValueKind.Pose3D, ValueField.Rotation).Should().Be(ActionValueKind.Quaternion);
        new SmoothingModifier().ContextKindFor(ActionValueKind.Pose3D, ValueField.Velocity).Should().Be(ActionValueKind.Axis3D);
        new RotationOffsetModifier().ContextKindFor(ActionValueKind.Ray3D, ValueField.Direction).Should().Be(ActionValueKind.Quaternion);
    }
}
