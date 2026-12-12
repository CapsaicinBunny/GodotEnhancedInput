using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>
/// PRM-2, PRM-3, DEV-6: what counts as deliberate input for the last used device (thresholds at their boundary,
/// released buttons, key echoes, emulated mouse input), the joypad style that follows the pad in use, and backend
/// devices taken as the device in use only for their buttons and axes.
/// </summary>
[Collection("Godot")]
public class LastDeviceCoverageTests
{
    private static List<(InputDeviceKind Kind, int Pad)> Watch(Rig rig)
    {
        var changes = new List<(InputDeviceKind, int)>();
        rig.Player.InputDeviceChanged += (kind, pad) => changes.Add((kind, pad));
        return changes;
    }

    [Fact]
    public void Thresholds_CountAtTheirValue_ForBothDirections()
    {
        using var rig = new Rig();
        var changes = Watch(rig);
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(2.9f, 0f) });
        changes.Should().BeEmpty("under 3 pixels");
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(0f, -3f) });
        changes.Should().Equal((InputDeviceKind.KeyboardMouse, -1));

        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -0.49f, Device = 1 });
        changes.Should().HaveCount(1, "under half way");
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -0.5f, Device = 1 });
        changes.Should().Equal((InputDeviceKind.KeyboardMouse, -1), (InputDeviceKind.Joypad, 1));
    }

    [Fact]
    public void Thresholds_CanBeSet()
    {
        using var rig = new Rig();
        var changes = Watch(rig);
        rig.Player.MouseMotionThreshold = 10f;
        rig.Player.JoyAxisThreshold = 0.1f;
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = 0.15f, Device = 0 });
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(6f, 6f) });
        changes.Should().Equal((InputDeviceKind.Joypad, 0));
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(6f, 8f) });
        changes.Should().Equal((InputDeviceKind.Joypad, 0), (InputDeviceKind.KeyboardMouse, 0));
    }

    [Fact]
    public void ReleasesEchoesAndEmulatedMouse_AreNotDeliberate()
    {
        using var rig = new Rig();
        var changes = Watch(rig);
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 2 });
        rig.Player.FeedEvent(Rig.KeyEvent(Key.Q, pressed: false));
        rig.Player.FeedEvent(Rig.KeyEvent(Key.Q, pressed: true, echo: true));
        rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false });
        rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Device = (int)InputEvent.DeviceIdEmulation });
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(50f, 0f), Device = (int)InputEvent.DeviceIdEmulation });
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false });
        rig.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Relative = new Vector2(50f, 0f) });
        changes.Should().BeEmpty();
        rig.Player.LastDeviceKind.Should().Be(InputDeviceKind.Other);
        rig.Player.LastJoypad.Should().Be(-1);

        rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
        changes.Should().Equal((InputDeviceKind.KeyboardMouse, -1));
    }

    [Fact]
    public void TheSameDeviceAgain_RaisesNothing_AndAnotherPadDoes()
    {
        using var rig = new Rig();
        var changes = Watch(rig);
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 0 });
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 1f, Device = 0 });
        changes.Should().Equal((InputDeviceKind.Joypad, 0));
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
        changes.Should().Equal((InputDeviceKind.Joypad, 0), (InputDeviceKind.Joypad, 1));
        rig.Player.LastJoypad.Should().Be(1);
    }

    [Fact]
    public void TheJoypadStyle_FollowsThePadInUse_UnlessOverridden()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "", "", "DualSense Wireless Controller");
            host.NotifyJoypadConnection(1, true, "", "", "Nintendo Switch Pro Controller");
            host.NotifyJoypadConnection(2, true, "", "", "Acme Pad");
            var player = Hosted.Joypads(host);
            player.JoypadStyle.Should().Be(JoypadStyle.PlayStation, "no pad used yet: the first of its pads, pad 0");

            player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            player.JoypadStyle.Should().Be(JoypadStyle.Nintendo);
            player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            player.JoypadStyle.Should().Be(JoypadStyle.PlayStation);
            player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 2 });
            player.JoypadStyle.Should().Be(JoypadStyle.Generic, "a pad the plugin does not recognise");

            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            player.JoypadStyle.Should().Be(JoypadStyle.PlayStation, "the last pad, also after the keyboard");

            player.JoypadStyleOverride = JoypadStyle.Xbox;
            player.JoypadStyle.Should().Be(JoypadStyle.Xbox);
            player.JoypadStyleOverride = null;
            player.JoypadStyle.Should().Be(JoypadStyle.PlayStation);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheFirstOwnedPad_GivesTheStyle_BeforeAnyIsUsed()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(3, true, "", "", "Steam Deck Controller");
            var player = Hosted.Runtime(host, InputRoute.ForDevices(host.GetJoypadDevice(3)));
            player.JoypadStyle.Should().Be(JoypadStyle.SteamDeck);
        }
        finally { host.Free(); }
    }

    private sealed class Box : InputBackend
    {
        public override string Name => "box";
        public override void Attached() => AddDevice("box", 0, "Box");
        public void Set(string control, Vector4 value) => SetControl("box", 0, control, value);
        public void Track(string control, Vector3 value) => SetTrackedControl("box", 0, control, value);
    }

    [Fact]
    public void ABackendDevice_IsInUse_OnlyForAButtonOrAxisPushedFarEnough()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var box = new Box();
        try
        {
            var player = Hosted.Backends(host);
            var switches = new List<string>();
            player.DeviceSwitched += (_, to) => switches.Add(to?.Id);
            host.AddBackend(box);

            box.Set("knob", new Vector4(0.3f, 0f, 0f, 0f));
            box.Set("stick", new Vector4(0.9f, 0.9f, 0f, 0f));
            box.Set("aim/position", new Vector4(1f, 0f, 0f, 0f));
            box.Track("gaze", new Vector3(1f, 0f, 0f));
            box.Set("quat", new Vector4(0f, 0f, 0f, 1f));
            host.Tick(Rig.Dt);
            switches.Should().BeEmpty("a small turn, a vector, a pose part or a rotation is not a deliberate press");
            player.LastDeviceKind.Should().Be(InputDeviceKind.Other);

            box.Set("knob", new Vector4(-0.6f, 0f, 0f, 0f));
            host.Tick(Rig.Dt);
            switches.Should().Equal("box:0");
            player.LastDeviceKind.Should().Be(InputDeviceKind.Custom);
            player.LastJoypad.Should().Be(-1);

            box.Set("button", new Vector4(1f, 0f, 0f, 0f));
            host.Tick(Rig.Dt);
            switches.Should().Equal(new[] { "box:0" }, "the same device again");
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }
}
