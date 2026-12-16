using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// ACT-1, ACT-2, MOD-15, TRG-16: <see cref="ActionValue"/>'s shaping, magnitudes (a rotation's included), rounding,
/// rotation helpers, fields, equality and strength at their edges, and what a modifier's or trigger's context reads of
/// other actions when there is no user.
/// </summary>
[Collection("Godot")]
public class ValueCoverageTests
{
    private static void Near(Vector4 actual, Vector4 expected, float tolerance = 1e-5f)
    {
        actual.X.Should().BeApproximately(expected.X, tolerance);
        actual.Y.Should().BeApproximately(expected.Y, tolerance);
        actual.Z.Should().BeApproximately(expected.Z, tolerance);
        actual.W.Should().BeApproximately(expected.W, tolerance);
    }

    [Theory]
    [InlineData(ActionValueKind.Axis4D, 1f, 2f, 3f, 4f)]
    [InlineData(ActionValueKind.Quaternion, 1f, 2f, 3f, 4f)]
    [InlineData(ActionValueKind.Custom, 1f, 2f, 3f, 4f)]
    [InlineData(ActionValueKind.Integer, 1f, 0f, 0f, 0f)]
    [InlineData(ActionValueKind.Enum, 1f, 0f, 0f, 0f)]
    [InlineData(ActionValueKind.Pose2D, 1f, 2f, 0f, 0f)]
    [InlineData(ActionValueKind.Euler, 1f, 2f, 3f, 0f)]
    [InlineData(ActionValueKind.Ray3D, 1f, 2f, 3f, 0f)]
    public void Shape_KeepsTheComponentsOfEveryKind(ActionValueKind kind, float x, float y, float z, float w)
        => ActionValue.Shape(kind, new Vector4(1f, 2f, 3f, 4f)).Should().Be(new Vector4(x, y, z, w));

    [Fact]
    public void Shape_Digital_IsTheLengthOfAllFourComponents()
        => ActionValue.Shape(ActionValueKind.Digital, new Vector4(1f, 2f, 2f, 4f)).Should().Be(new Vector4(5f, 0f, 0f, 0f));

    [Fact]
    public void MagnitudeOf_ARotation_IsItsAngleOverAHalfTurn_WhateverItsLengthOrSign()
    {
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, new Vector4(0f, 0f, 0f, 1f)).Should().Be(0f);
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, Vector4.Zero).Should().Be(0f);
        var quarter = ActionValue.FromQuaternion(new Quaternion(Vector3.Up, Mathf.Pi / 2f));
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, quarter).Should().BeApproximately(0.5f, 1e-5f);
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, quarter * 3f).Should().BeApproximately(0.5f, 1e-5f);
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, -quarter).Should().BeApproximately(0.5f, 1e-5f, "q and -q are one rotation");
        ActionValue.MagnitudeOf(ActionValueKind.Quaternion, new Vector4(0f, 1f, 0f, 0f)).Should().BeApproximately(1f, 1e-5f);
        ActionValue.MagnitudeOf(ActionValueKind.Axis4D, new Vector4(0f, 0f, 0f, 2f)).Should().Be(2f);
    }

    [Fact]
    public void IsZeroOf_ARotation_IsAnyValueWithoutAnAxis()
    {
        ActionValue.IsZeroOf(ActionValueKind.Quaternion, new Vector4(0f, 0f, 0f, 5f)).Should().BeTrue();
        ActionValue.IsZeroOf(ActionValueKind.Axis4D, new Vector4(0f, 0f, 0f, 5f)).Should().BeFalse();
        new ActionValue(new Quaternion(0f, 0f, 0f, 1f)).IsNonZero.Should().BeFalse();
    }

    [Theory]
    [InlineData(2.5f, 3)]
    [InlineData(-2.5f, -3)]
    [InlineData(2.49f, 2)]
    [InlineData(float.NaN, 0)]
    [InlineData(1e20f, int.MaxValue)]
    [InlineData(-1e20f, int.MinValue)]
    [InlineData(float.PositiveInfinity, int.MaxValue)]
    public void AsInt_RoundsHalfAwayFromZero_AndSaturates(float raw, int expected)
        => new ActionValue(ActionValueKind.Integer, new Vector4(raw, 0f, 0f, 0f)).AsInt().Should().Be(expected);

    // AsInt follows the value's kind like Read<int>: integers and enum option indices, nothing else.
    [Fact]
    public void AsInt_ReadsIntegersAndOptionIndices_AndThrowsForOtherKinds()
    {
        ActionValue.FromInt(7).AsInt().Should().Be(7);
        ActionValue.FromInt(-EnhancedInputAction.IntegerLimit).AsInt().Should().Be(-EnhancedInputAction.IntegerLimit, "exact at the limit");
        ActionValue.FromInt(int.MaxValue).AsInt().Should().Be(EnhancedInputAction.IntegerLimit, "FromInt clamps to ±2^24");
        ActionValue.FromOption(2, actuated: true).AsInt().Should().Be(2);
        ActionValue.FromOption(0, actuated: false).AsInt().Should().Be(0, "0 is a real option");
        foreach (var kind in new[] { ActionValueKind.Digital, ActionValueKind.Axis1D, ActionValueKind.Axis2D, ActionValueKind.Axis3D,
                     ActionValueKind.Axis4D, ActionValueKind.Quaternion, ActionValueKind.Euler })
            new ActionValue(kind, new Vector4(2f, 0f, 0f, 0f)).Invoking(v => v.AsInt())
                .Should().Throw<System.InvalidOperationException>($"a {kind} value is not a whole number");
        ActionValue.FromInt(5).AsFloat().Should().Be(5f, "AsFloat still reads an integer");
    }

    [Fact]
    public void AsQuaternion_OnAKindWithoutARotation_ThrowsWithTheKind_AndTryAsSaysNo()
    {
        var flat = new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 0f, 0f));
        FluentActions.Invoking(() => flat.AsQuaternion()).Should().Throw<InvalidOperationException>().WithMessage("A Axis2D value is not a rotation*");
        FluentActions.Invoking(() => flat.AsEuler()).Should().Throw<InvalidOperationException>().WithMessage("*AsEuler*");
        flat.TryAsQuaternion(out var rotation).Should().BeFalse();
        rotation.Should().Be(Quaternion.Identity);
        flat.TryAsEuler(out var angles).Should().BeFalse();
        angles.Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Euler_ReadsAsAQuaternion_AndItsOwnAnglesBack()
    {
        var angles = new Vector3(0.1f, 0.2f, 0.3f);
        var euler = new ActionValue(ActionValueKind.Euler, angles);
        euler.AsEuler().Should().Be(angles);
        euler.AsQuaternion().IsEqualApprox(Quaternion.FromEuler(angles)).Should().BeTrue();
        euler.AsBasis().IsEqualApprox(new Basis(Quaternion.FromEuler(angles))).Should().BeTrue();
    }

    [Fact]
    public void Pose3D_WithoutRotationTracking_ReadsTheIdentity_AndSaysSo()
    {
        var pose = new ActionValue(ActionValueKind.Pose3D, Vector4.Zero, new Vector4(0f, 1f, 0f, 0f), Vector4.Zero, Vector4.Zero,
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.PositionTracked);
        pose.TryAsQuaternion(out var rotation).Should().BeFalse();
        rotation.Should().Be(Quaternion.Identity);
        pose.AsQuaternion().Should().Be(Quaternion.Identity, "a pose holds a rotation, even an untracked one");
        pose.WithFlags(pose.Flags | ActionValueFlags.RotationTracked).TryAsQuaternion(out var tracked).Should().BeTrue();
        tracked.Should().Be(new Quaternion(0f, 1f, 0f, 0f));
    }

    [Fact]
    public void ToQuaternion_NormalizesAndTreatsNothingAsTheIdentity()
    {
        ActionValue.ToQuaternion(Vector4.Zero).Should().Be(Quaternion.Identity);
        ActionValue.ToQuaternion(new Vector4(1e-8f, 0f, 0f, 0f)).Should().Be(Quaternion.Identity);
        ActionValue.ToQuaternion(new Vector4(0f, 0f, 0f, 3f)).Should().Be(Quaternion.Identity);
        ActionValue.ToQuaternion(new Vector4(0f, 2f, 0f, 0f)).Should().Be(new Quaternion(0f, 1f, 0f, 0f));
    }

    [Fact]
    public void ScaleRotation_TakesTheShortWayRound_AndLeavesNoRotationAlone()
    {
        var threeQuarters = ActionValue.FromQuaternion(new Quaternion(Vector3.Up, 1.5f * Mathf.Pi));
        Near(ActionValue.ScaleRotation(threeQuarters, 0.5f), ActionValue.FromQuaternion(new Quaternion(Vector3.Down, Mathf.Pi / 4f)));
        ActionValue.ScaleRotation(Vector4.Zero, 2f).Should().Be(Vector4.Zero);
        ActionValue.ScaleRotation(new Vector4(0f, 0f, 0f, 1f), 2f).Should().Be(new Vector4(0f, 0f, 0f, 1f));
        Near(ActionValue.ScaleRotation(ActionValue.FromQuaternion(new Quaternion(Vector3.Right, 0.5f)), 0f), new Vector4(0f, 0f, 0f, 1f));
    }

    [Fact]
    public void Fields_AFieldTheKindLacks_ReadsZero_AndWritingItChangesNothing()
    {
        var contact = ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Moved, Position = new Vector2(3, 4), Pressure = 0.5f });
        contact.GetField(ValueField.Rotation).Should().Be(Vector4.Zero);
        contact.WithField(ValueField.Rotation, Vector4.One).Should().Be(contact);
        contact.GetField(ValueField.Pressure).Should().Be(new Vector4(0.5f, 0f, 0f, 0f));
        var pressed = contact.WithField(ValueField.Pressure, new Vector4(0.9f, 7f, 7f, 7f));
        pressed.GetField(ValueField.Pressure).Should().Be(new Vector4(0.9f, 0f, 0f, 0f), "only the field's own components are written");
        pressed.GetField(ValueField.Position).Should().Be(new Vector4(3f, 4f, 0f, 0f));
        pressed.Flags.Should().Be(contact.Flags);
    }

    [Fact]
    public void ContentEqualsWithin_ComparesEveryLaneWithinTheTolerance_ButFlagsAndPayloadExactly()
    {
        var a = new ActionValue(ActionValueKind.Custom, new Vector4(1f, 0f, 0f, 0f), new Vector4(0f, 1f, 0f, 0f), Vector4.Zero, Vector4.Zero, ActionValueFlags.Present);
        var near = new ActionValue(ActionValueKind.Custom, new Vector4(1.1f, 0f, 0f, 0f), new Vector4(0f, 0.95f, 0f, 0f), Vector4.Zero, Vector4.Zero, ActionValueFlags.Present);
        a.ContentEqualsWithin(near, 0.25f).Should().BeTrue();
        a.ContentEqualsWithin(near, 0f).Should().BeFalse("no tolerance: exact");
        a.ContentEqualsWithin(near, 0.05f).Should().BeFalse();
        a.ContentEqualsWithin(near.WithFlags(ActionValueFlags.Present | ActionValueFlags.Actuated), 1f).Should().BeFalse();
        var withPayload = new ActionValue(ActionValueKind.Custom, a.Raw, a.Lane1, a.Lane2, a.Lane3, a.Flags, payload: new object());
        a.ContentEqualsWithin(withPayload, 1f).Should().BeFalse("a payload is compared by reference");
    }

    [Fact]
    public void Equality_ComparesKindComponentsAndSample_AndEqualValuesHashAlike()
    {
        var a = ActionValue.FromInt(3);
        var later = a.WithSample(new InputSampleInfo(100, 1, 0));
        a.ContentEquals(later).Should().BeTrue();
        (a == later).Should().BeFalse();
        (a != later).Should().BeTrue();
        a.Equals((object)ActionValue.FromInt(3)).Should().BeTrue();
        a.Equals((object)3).Should().BeFalse();
        a.GetHashCode().Should().Be(ActionValue.FromInt(3).GetHashCode());
        var flat = new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f));
        (flat == new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f))).Should().BeTrue();
        (flat == new ActionValue(ActionValueKind.Axis3D, new Vector3(1f, 2f, 0f))).Should().BeFalse("the kind is compared too");
        (flat == new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2.5f, 0f))).Should().BeFalse();
        new ActionValue(ActionValueKind.Axis1D, new Vector4(-0f, 0f, 0f, 0f)).Should().Be(ActionValue.Zero(ActionValueKind.Axis1D), "minus zero is zero");
        new ActionValue(ActionValueKind.Axis1D, new Vector4(-0f, 0f, 0f, 0f)).GetHashCode().Should().Be(ActionValue.Zero(ActionValueKind.Axis1D).GetHashCode());
    }

    [Fact]
    public void Strength_IsThePressureOfAContact_TheTrackedPartsOfAPose_OneForARayOrOption_AndZeroWhenNotActuated()
    {
        ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Moved, Position = new Vector2(100, 100), Pressure = 0.25f }).Strength.Should().Be(0.25f);
        ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Ended, Pressure = 0.25f }).Strength.Should().Be(0f, "lifted");
        var pose = new ActionValue(ActionValueKind.Pose3D, Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.Zero,
            ActionValueFlags.Present | ActionValueFlags.Actuated | ActionValueFlags.PositionTracked | ActionValueFlags.RotationTracked | ActionValueFlags.AngularVelocityTracked);
        pose.Strength.Should().Be(3f);
        ActionValue.FromOption(0, actuated: true).Strength.Should().Be(1f, "option 0 is a real option");
        ActionValue.FromOption(2, actuated: false).Strength.Should().Be(0f);
        new ActionValue(ActionValueKind.Axis2D, new Vector3(3f, 4f, 0f)).Strength.Should().Be(5f);
    }

    [Fact]
    public void PresenceValidityAndActuation_OfANumber_AreAllWhetherItIsNonZero()
    {
        var some = new ActionValue(ActionValueKind.Axis1D, new Vector3(-0.1f, 0f, 0f));
        (some.IsPresent, some.IsValid, some.IsActuated, some.AsBool()).Should().Be((true, true, true, true));
        var none = ActionValue.Zero(ActionValueKind.Axis1D);
        (none.IsPresent, none.IsValid, none.IsActuated, none.AsBool()).Should().Be((false, false, false, false));
        var option = ActionValue.FromOption(1, actuated: false, latched: true);
        (option.IsPresent, option.IsValid, option.IsActuated, option.Has(ActionValueFlags.Latched)).Should().Be((true, true, false, true));
    }

    [Fact]
    public void ToString_DescribesEachKindReadably()
    {
        ActionValue.From(ActionValueKind.Digital, new Vector3(0.5f, 0f, 0f)).ToString().Should().Be("True (0.5)");
        ActionValue.From(ActionValueKind.Axis2D, new Vector3(0.5f, -1f, 0f)).ToString().Should().Be("(0.5, -1)");
        ActionValue.FromInt(-7).ToString().Should().Be("-7");
        ActionValue.FromOption(2, actuated: true, latched: true).ToString().Should().Be("option 2 (latched)");
        ActionValue.Zero(ActionValueKind.Enum).ToString().Should().Be("no option");
        ActionValue.Zero(ActionValueKind.TouchContact).ToString().Should().Be("no contact");
        ActionValue.Zero(ActionValueKind.Skeleton).ToString().Should().Be("no skeleton");
    }

    // ------------------------------------------------------------------
    //  Reads of other actions without a user
    // ------------------------------------------------------------------

    [Fact]
    public void ModifierContext_WithoutAUser_ReadsEveryOtherActionAsNeutral()
    {
        var context = new ModifierContext(ActionValueKind.Axis1D, 0.1, new ModifierMemory());
        var look = Make.Action("look", ActionValueKind.Axis2D);
        context.User.Should().BeNull();
        context.Read(look).Should().Be(ActionValue.Zero(ActionValueKind.Axis2D));
        context.Read<Vector2>(look).Should().Be(Vector2.Zero);
        context.GetPhase(look).Should().Be(TriggerPhase.Idle);
        context.GetEvents(look).Should().Be(ActionEvents.None);
        context.IsInputDown(look).Should().BeFalse();
        context.GetSetting("sensitivity", 2.5).Should().Be(2.5);
        context.GetSetting("", 1.5).Should().Be(1.5);
    }

    [Fact]
    public void ContextReads_RefuseNoAction_AndAConversionTheKindDoesNotHave()
    {
        var context = new TriggerContext(Vector3.Zero, ActionValueKind.Digital, 0.1, new TriggerMemory());
        var jump = Make.Action("jump");
        FluentActions.Invoking(() => context.Read(null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => context.GetPhase(null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => context.GetEvents(null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => context.IsInputDown(null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => context.TryRead<bool>(null, out _)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => context.Read<Quaternion>(jump)).Should().Throw<InvalidCastException>().WithMessage("*Digital action*Quaternion*");
        FluentActions.Invoking(() => context.Read<DateTime>(jump)).Should().Throw<NotSupportedException>();
        context.TryRead<Quaternion>(jump, out var rotation).Should().BeFalse();
        rotation.Should().Be(default(Quaternion));
        context.Read<bool>(jump).Should().BeFalse();
    }

    [Fact]
    public void ContextReads_WithAUser_SeeTheOtherActionAsOfThisStep()
    {
        var aim = Make.Action("aim");
        var fire = Make.Action("fire");
        TriggerPhase seen = TriggerPhase.Idle;
        bool down = false;
        var reader = new CodeTrigger
        {
            Rule = ctx =>
            {
                seen = ctx.GetPhase(aim);
                down = ctx.IsInputDown(aim);
                return ctx.Read<bool>(aim) ? TriggerPhase.Triggered : TriggerPhase.Idle;
            },
        };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fire, Key.F, reader), Make.Bind(aim, Key.A)));
        rig.Press(Key.F).Tick();
        rig.Player.IsTriggered(fire).Should().BeFalse();
        (seen, down).Should().Be((TriggerPhase.Idle, false));
        rig.Press(Key.A).Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue("aim is evaluated first, though it is bound after fire");
        (seen, down).Should().Be((TriggerPhase.Triggered, true));
    }
}
