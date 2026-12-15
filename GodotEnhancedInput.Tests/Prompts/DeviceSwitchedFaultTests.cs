using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>
/// A DeviceSwitched handler that throws (Step 7, decision D7): logged, like a PromptsChanged handler, and the input that
/// switched the device is still taken. The event stays a plain C# multicast: the handlers after the one that threw are
/// not called for that switch (documented; #142 is for Beta 1).
/// </summary>
[Collection("Godot")]
public sealed class DeviceSwitchedFaultTests
{
    private sealed class Boom : System.Exception
    {
        public Boom() : base("a DeviceSwitched handler failed") { }
    }

    [Fact]
    public void AThrowingHandler_DoesNotKeepTheInputFromBeingTaken()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            host.NotifyJoypadConnection(0, true, "sw-guid", "", "DualSense Wireless Controller");
            var jump = Make.Action("sw_jump");
            var move = Make.Action("sw_move");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)), Make.Bind(move, Key.W)));
            var seen = new List<string>();
            user.Prompts.DeviceSwitched += (from, to) => { seen.Add("first " + (to?.Kind.ToString() ?? "none")); throw new Boom(); };
            user.Prompts.DeviceSwitched += (from, to) => seen.Add("second");

            user.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump), "the press that switched to the pad was taken");
            Assert.Equal(InputDeviceKind.Joypad, user.Prompts.CurrentDevice.Kind);

            user.Feed(Rig.KeyEvent(Key.W, true));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(move), "the key that switched to the keyboard was taken");
            Assert.Equal(InputDeviceKind.KeyboardMouse, user.Prompts.CurrentDevice.Kind);
            // A plain multicast: the handler added after the one that throws is not called (kept, D7).
            Assert.Equal(new[] { "first Joypad", "first KeyboardMouse" }, seen);
        }
        finally { host.Free(); }
    }
}
