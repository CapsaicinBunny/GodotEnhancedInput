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
    public void Conversions_FollowTheKind_AndRawIsUnchecked()
    {
        var value = new ActionValue(ActionValueKind.Axis3D, new Vector3(1f, 2f, 3f));
        value.AsVector3().Should().Be(new Vector3(1f, 2f, 3f));
        value.AsVector4().Should().Be(new Vector4(1f, 2f, 3f, 0f));
        // A 3D axis is not a number or a 2D vector: those readers throw, as Read<T> does for the action.
        Assert.Throws<InvalidOperationException>(() => value.AsFloat());
        Assert.Throws<InvalidOperationException>(() => value.AsVector2());
        value.Raw.X.Should().Be(1f);
        var axis = new ActionValue(ActionValueKind.Axis1D, new Vector3(0.25f, 0f, 0f));
        axis.AsFloat().Should().Be(0.25f);
        axis.AsVector2().Should().Be(new Vector2(0.25f, 0f));
        ActionValue.From(ActionValueKind.Digital, new Vector4(0.5f, 0, 0, 0)).AsFloat().Should().Be(0.5f);   // its strength
        ActionValue.FromInt(7).AsFloat().Should().Be(7f);
        Assert.Throws<InvalidOperationException>(() => ActionValue.FromPose(new InputPose { Position = Vector3.One, Rotation = Quaternion.Identity }).AsVector3());
        Assert.Throws<InvalidOperationException>(() => new ActionValue(Quaternion.Identity).AsVector4());
        new ActionValue(ActionValueKind.Euler, new Vector3(0.1f, 0.2f, 0.3f)).AsVector3().Should().Be(new Vector3(0.1f, 0.2f, 0.3f));
        value.Magnitude.Should().BeApproximately(Mathf.Sqrt(14f), 1e-5f);
    }

    [Fact]
    public void Equality_ComparesKindAndComponents()
    {
        var a = new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f));
        (a == new ActionValue(ActionValueKind.Axis2D, new Vector3(1f, 2f, 0f))).Should().BeTrue();
        (a == new ActionValue(ActionValueKind.Axis3D, new Vector3(1f, 2f, 0f))).Should().BeFalse();
    }
}
