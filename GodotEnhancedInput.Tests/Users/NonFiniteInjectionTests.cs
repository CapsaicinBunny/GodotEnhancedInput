using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A value that is not a finite number (NaN, an infinity) given from code is an error at every injection entry point:
/// C# throws <see cref="System.ArgumentException"/>, GDScript reports an error and returns false (null for a handle).
/// Nothing is injected, so no action is triggered with a NaN value and no recording holds one.
/// </summary>
[Collection("Godot")]
public sealed class NonFiniteInjectionTests
{
    private static (EnhancedInput Host, InputUser User, EnhancedInputAction Axis, EnhancedInputAction Stick) Setup()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var axis = Make.Action("axis", ActionValueKind.Axis1D);
        var stick = Make.Action("stick", ActionValueKind.Axis2D);
        user.PushContext(Make.Context("C", Make.Bind(axis, InputSource.Nothing()), Make.Bind(stick, InputSource.ForVirtual("stick"))));
        return (host, user, axis, stick);
    }

    private static void Untouched(EnhancedInput host, InputUser user, EnhancedInputAction action)
    {
        host.Tick(Rig.Dt);
        user.IsTriggered(action).Should().BeFalse("nothing was injected");
        user.Read(action).Raw.Should().Be(Vector4.Zero);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void CSharp_RejectsANonFiniteValue_AtEveryEntryPoint(float bad)
    {
        var (host, user, axis, stick) = Setup();
        try
        {
            FluentActions.Invoking(() => user.Inject(axis, bad)).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.Inject(axis, new ActionValue(ActionValueKind.Axis1D, new Vector4(bad, 0, 0, 0)))).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.Inject(stick, new Vector2(0.5f, bad))).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.BeginInjection(axis, bad)).Should().Throw<System.ArgumentException>();
            using (var scope = user.CreateScope())
                FluentActions.Invoking(() => scope.BeginInjection(axis, bad)).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.SetVirtualControl("stick", new Vector2(bad, 0))).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.AddToVirtualControl("stick", new Vector2(bad, 0))).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.HoldVirtualControl("stick", new Vector2(bad, 0))).Should().Throw<System.ArgumentException>();
            Untouched(host, user, axis);
            Untouched(host, user, stick);

            var handle = user.BeginInjection(axis, 0.5f);
            FluentActions.Invoking(() => handle.Update(bad)).Should().Throw<System.ArgumentException>();
            host.Tick(Rig.Dt);
            user.Read(axis).AsFloat().Should().Be(0.5f, "the handle keeps the value it had");
            var hold = user.HoldVirtualControl("stick", new Vector2(0.25f, 0));
            FluentActions.Invoking(() => hold.SetValue(new Vector2(bad, 0))).Should().Throw<System.ArgumentException>();
            host.Tick(Rig.Dt);
            user.Read(stick).AsVector2().Should().Be(new Vector2(0.25f, 0));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void CSharp_RejectsANonFiniteStructuredSample()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
            user.PushContext(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
            var broken = ActionValue.FromPose(new InputPose { Position = new Vector3(float.NaN, 0, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation });
            FluentActions.Invoking(() => user.Inject(hand, broken)).Should().Throw<System.ArgumentException>();
            FluentActions.Invoking(() => user.BeginInjection(hand, broken)).Should().Throw<System.ArgumentException>();
            host.Tick(Rig.Dt);
            user.Read(hand).IsPresent.Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GDScript_RejectsANonFiniteValue_WithAnError()
    {
        var (host, user, axis, stick) = Setup();
        try
        {
            user.Call("inject", axis, double.NaN).AsBool().Should().BeFalse();
            user.Call("inject", stick, new Vector2(float.PositiveInfinity, 0)).AsBool().Should().BeFalse();
            user.Call("begin_injection", axis, double.NaN).AsGodotObject().Should().BeNull();
            user.Call("set_virtual_control", "stick", new Vector2(float.NaN, 0)).AsBool().Should().BeFalse();
            user.Call("add_to_virtual_control", "stick", new Vector2(float.NaN, 0)).AsBool().Should().BeFalse();
            user.Call("hold_virtual_control", "stick", new Vector2(float.NaN, 0)).AsGodotObject().Should().BeNull();
            Untouched(host, user, axis);
            Untouched(host, user, stick);

            var handle = user.Call("begin_injection", axis, 0.5).As<InjectionHandle>();
            handle.Call("update", double.NaN).AsBool().Should().BeFalse();
            var hold = user.Call("hold_virtual_control", "stick", new Vector2(0.25f, 0)).As<VirtualControlHandle>();
            hold.Call("set_value", new Vector2(float.NaN, 0)).AsBool().Should().BeFalse();
            host.Tick(Rig.Dt);
            user.Read(axis).AsFloat().Should().Be(0.5f);
            user.Read(stick).AsVector2().Should().Be(new Vector2(0.25f, 0));
        }
        finally { host.Free(); }
    }
}
