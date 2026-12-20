using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// One action held through two inputs on two devices: when one device goes away, the other input carries the action on.
/// </summary>
[Collection("Godot")]
public class TwoInputsOneActionTests(EngineFixture fixture)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HeldOnAKeyAndAPad_UnpluggingThePad_KeepsTheActionOnTheKey(bool analog, bool padFirst)
    {
        var system = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var window = new Window { Visible = false };
        fixture.Tree.Root.AddChild(window);
        try
        {
            var action = Make.Action("act", analog ? ActionValueKind.Axis1D : ActionValueKind.Digital);
            var context = Make.Context("play",
                Make.Bind(action, Key.Space),
                Make.Bind(action, analog ? InputSource.ForJoyAxis(JoyAxis.TriggerRight) : InputSource.ForJoyButton(JoyButton.A)));
            system.NotifyJoypadConnection(0, true, "pad");
            var user = system.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
            user.PushContext(context);
            var events = new List<ActionEvents>();
            user.On(action, ActionEvents.All, e => events.Add(e.Event));
            void PressKey() => system.FeedEvent(new InputEventKey { PhysicalKeycode = Godot.Key.Space, Pressed = true }, IntakeStage.Direct, window, viaRelay: true);
            void Pad()
            {
                if (analog) system.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = 1f, Device = 0 });
                else system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            }
            if (padFirst) { Pad(); system.Tick(Rig.Dt); PressKey(); } else { PressKey(); system.Tick(Rig.Dt); Pad(); }
            system.Tick(Rig.Dt);
            user.IsTriggered(action).Should().BeTrue();
            events.Clear();

            system.NotifyJoypadConnection(0, false);
            system.Tick(Rig.Dt);
            system.Tick(Rig.Dt);
            user.IsTriggered(action).Should().BeTrue("Space is still held");
            events.Should().NotContain(ActionEvents.Canceled).And.NotContain(ActionEvents.Completed).And.NotContain(ActionEvents.Started);
            user.Read<float>(action).Should().Be(1f);
        }
        finally
        {
            system.Free();
            fixture.Tree.Root.RemoveChild(window);
            window.Free();
        }
    }
    [Fact]
    public void HeldOnTwoPads_UnpluggingOne_KeepsTheActionOnTheOther()
    {
        var system = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var action = Make.Action("act");
            var context = Make.Context("play", Make.Bind(action, InputSource.ForJoyButton(JoyButton.A)));
            system.NotifyJoypadConnection(0, true, "pad0");
            system.NotifyJoypadConnection(1, true, "pad1");
            var user = system.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            user.PushContext(context);
            var events = new List<ActionEvents>();
            user.On(action, ActionEvents.All, e => events.Add(e.Event));
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            system.Tick(Rig.Dt);
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            system.Tick(Rig.Dt);
            events.Clear();

            system.NotifyJoypadConnection(0, false);
            system.Tick(Rig.Dt);
            system.Tick(Rig.Dt);
            user.IsTriggered(action).Should().BeTrue("pad 1 still holds A");
            events.Should().NotContain(ActionEvents.Canceled).And.NotContain(ActionEvents.Completed).And.NotContain(ActionEvents.Started);

            system.NotifyJoypadConnection(1, false);
            system.Tick(Rig.Dt);
            user.IsTriggered(action).Should().BeFalse();
            user.GetState(action).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        }
        finally { system.Free(); }
    }
}
