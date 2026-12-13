using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>ACT-1, ACT-2.</summary>
[Collection("Godot")]
public class ValueTests
{
    [Fact]
    public void GameAction_Defaults_AreSensible()
    {
        var action = new EnhancedInputAction();
        action.ValueKind.Should().Be(ActionValueKind.Digital);
        action.Accumulation.Should().Be(ValueAccumulation.Strongest);
        action.ConsumeInput.Should().BeTrue();
        action.TriggerWhenPaused.Should().BeFalse();
        action.Modifiers.Should().BeEmpty();
        action.Triggers.Should().BeEmpty();
    }

    [Fact]
    public void GameAction_DisplayName_FallsBackToName()
    {
        var action = EnhancedInputAction.Create("Jump");
        action.GetDisplayName().Should().Be("Jump");
        action.DisplayName = "Leap";
        action.GetDisplayName().Should().Be("Leap");
    }

    [Theory]
    [InlineData(ActionValueKind.Digital, 13f, 0f, 0f)]
    [InlineData(ActionValueKind.Axis1D, 3f, 0f, 0f)]
    [InlineData(ActionValueKind.Axis2D, 3f, 4f, 0f)]
    [InlineData(ActionValueKind.Axis3D, 3f, 4f, 12f)]
    public void Shape_KeepsOnlyTheKindsComponents(ActionValueKind kind, float x, float y, float z)
    {
        // A non-zero Z: with Z = 0 an Axis2D that kept Z, or an Axis3D that dropped it, would pass unnoticed.
        ActionValue.Shape(kind, new Vector3(3f, 4f, 12f)).Should().Be(new Vector3(x, y, z));
    }

    [Fact]
    public void Digital_HoldsStrength_AndReadsTrueWhenNonZero()
    {
        var value = ActionValue.From(ActionValueKind.Digital, new Vector3(0.3f, 0f, 0f));
        value.AsBool().Should().BeTrue();
        value.AsFloat().Should().BeApproximately(0.3f, 1e-6f);
        ActionValue.Zero(ActionValueKind.Digital).AsBool().Should().BeFalse();
    }

    [Fact]
    public void TheAsReaders_FollowTheKind_AndRawIsUnchecked()
    {
        // Every kind (a new one must be classified here): which of AsFloat, AsVector2, AsVector3 and AsVector4 it fits,
        // what a fitting reader gives, and that the others throw. Raw is the shaped lanes for every kind.
        var lanes = new Vector4(0.5f, 0.25f, 0.125f, 1f);
        foreach (ActionValueKind kind in Enum.GetValues<ActionValueKind>())
        {
            (bool number, bool v2, bool v3, bool v4) fits = kind switch
            {
                ActionValueKind.Digital or ActionValueKind.Integer => (true, false, false, false),
                ActionValueKind.Axis1D => (true, true, true, true),
                ActionValueKind.Axis2D => (false, true, true, true),
                ActionValueKind.Axis3D => (false, false, true, true),
                ActionValueKind.Axis4D => (false, false, false, true),
                ActionValueKind.Euler => (false, false, true, false),
                ActionValueKind.Quaternion or ActionValueKind.Enum or ActionValueKind.Pose2D or ActionValueKind.Pose3D
                    or ActionValueKind.Ray3D or ActionValueKind.TouchContact or ActionValueKind.PenSample
                    or ActionValueKind.Skeleton or ActionValueKind.Custom => (false, false, false, false),
                _ => throw new InvalidOperationException($"classify {kind} here"),
            };
            var value = ActionValue.From(kind, lanes);
            var raw = ActionValue.Shape(kind, lanes);
            value.Raw.Should().Be(raw, $"{kind}'s Raw");
            // An integer is a whole number: its float is AsInt's rounding (0.5 rounds away from zero).
            float number = kind == ActionValueKind.Integer ? MathF.Round(raw.X, MidpointRounding.AwayFromZero) : raw.X;
            Check(kind, "AsFloat", fits.number, () => value.AsFloat(), number);
            Check(kind, "AsVector2", fits.v2, () => value.AsVector2(), new Vector2(raw.X, raw.Y));
            Check(kind, "AsVector3", fits.v3, () => value.AsVector3(), new Vector3(raw.X, raw.Y, raw.Z));
            Check(kind, "AsVector4", fits.v4, () => value.AsVector4(), raw);
        }

        new ActionValue(ActionValueKind.Axis3D, new Vector3(1f, 2f, 3f)).Magnitude.Should().BeApproximately(Mathf.Sqrt(14f), 1e-5f);

        static void Check<T>(ActionValueKind kind, string reader, bool fits, Func<T> read, T expected)
        {
            if (fits) read().Should().Be(expected, $"{reader} of a {kind} value");
            else FluentActions.Invoking(read).Should().Throw<InvalidOperationException>($"{reader} of a {kind} value")
                .WithMessage($"A {kind} value is not *{reader}*");
        }
    }

    [Fact]
    public void Equality_ComparesKindAndComponents()
    {
        var a = new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f));
        (a == new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f))).Should().BeTrue();
        (a == new ActionValue(ActionValueKind.Axis3D, new Vector3(1f, 2f, 0f))).Should().BeFalse();
    }
}
