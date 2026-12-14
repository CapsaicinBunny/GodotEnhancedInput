using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Actions on different devices run side by side: keys move, a pad's stick looks and a key jumps at the same time,
/// with no device lock and no limit, and unplugging the pad ends only what it was giving (as DeviceDisconnected).
/// </summary>
[Collection("Godot")]
public class MixedDeviceActionsTests(EngineFixture fixture)
{
    [Fact]
    public void KeysAndAPadStick_DriveTheirActionsAtOnce_AndUnpluggingThePadEndsOnlyItsAction()
    {
        var system = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var window = new Window { Visible = false };
        fixture.Tree.Root.AddChild(window);
        try
        {
            var move = Make.Action("move", ActionValueKind.Axis2D);
            var look = Make.Action("look", ActionValueKind.Axis2D);
            var jump = Make.Action("jump");
            var context = Make.Context("play",
                Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)),
                Make.Bind(look, InputSource.ForJoyStick(JoyStickSide.Right)),
                Make.Bind(jump, Key.Space));
            system.NotifyJoypadConnection(0, true, "pad");
            var user = system.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
            user.PushContext(context);
            void Press(Key key) => system.FeedEvent(new InputEventKey { PhysicalKeycode = key, Pressed = true }, IntakeStage.Direct, window, viaRelay: true);

            Press(Key.W);
            system.Tick(Rig.Dt);
            system.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 0.9f, Device = 0 });
            system.Tick(Rig.Dt);
            Press(Key.Space);
            system.Tick(Rig.Dt);

            user.Read<Vector2>(move).Should().Be(new Vector2(0, -1));
            user.Read<Vector2>(look).X.Should().BeApproximately(0.9f, 1e-4f);
            user.IsTriggered(jump).Should().BeTrue();

            system.NotifyJoypadConnection(0, false);
            system.Tick(Rig.Dt);
            user.Read<Vector2>(look).Should().Be(Vector2.Zero);
            user.GetState(look).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
            user.Read<Vector2>(move).Should().Be(new Vector2(0, -1), "the keys are still held");
            user.IsTriggered(jump).Should().BeTrue();
        }
        finally
        {
            system.Free();
            fixture.Tree.Root.RemoveChild(window);
            window.Free();
        }
    }
}
