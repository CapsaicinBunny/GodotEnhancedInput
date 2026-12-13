using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// DEV-1, DEV-2, DEV-5, DEV-7: the device registry (built-in devices, joypads told by GUID and name, their family,
/// style, display name and role, the device a raw channel belongs to) and device profiles (matching by GUID, name and
/// serial, calibration and inversion, friendly names).
/// </summary>
[Collection("Godot")]
public class DeviceRegistryCoverageTests
{
    private static EnhancedInput NewHost() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    // ------------------------------------------------------------------
    //  Profiles
    // ------------------------------------------------------------------

    [Fact]
    public void Profile_MatchesAGuidWithoutCase_OrAPartOfTheName()
    {
        var profile = new DeviceProfile { Guids = new[] { "ABCDEF" }, NameContains = new[] { "", "Wheel" } };
        profile.Matches("anything", "abcdef").Should().BeTrue("GUIDs compare without case");
        profile.Matches("Logitech G29 Racing WHEEL", null).Should().BeTrue("names compare without case");
        profile.Matches("Gamepad", "123").Should().BeFalse("an empty name part matches nothing");
        profile.Matches(null, null).Should().BeFalse();
        profile.Matches(null, "").Should().BeFalse("an empty GUID never matches");
        new DeviceProfile().Matches("Wheel", "ABCDEF").Should().BeFalse("a profile with nothing to match matches nothing");
    }

    [Fact]
    public void Profile_ForUnits_MatchesItsSerialsOnly()
    {
        var unit = new DeviceProfile { Guids = new[] { "g" }, NameContains = new[] { "Pad" }, Serials = new[] { "SN-1", "SN-2" } };
        unit.IsForUnits.Should().BeTrue();
        unit.Matches("Pad", "g", "sn-2").Should().BeTrue();
        unit.Matches("Pad", "g", "SN-3").Should().BeFalse("its name and GUID are not enough");
        unit.Matches("Pad", "g", "").Should().BeFalse();
        unit.Matches("Pad", "g", null).Should().BeFalse();
        new DeviceProfile { Serials = System.Array.Empty<string>() }.IsForUnits.Should().BeFalse();
        new DeviceProfile { Serials = null, Guids = new[] { "g" } }.Matches("x", "g", "any").Should().BeTrue("no serials: a model profile");
    }

    [Fact]
    public void Profile_Find_SkipsNulls_TakesTheFirstModel_AndPrefersAUnitListedLater()
    {
        var first = new DeviceProfile { NameContains = new[] { "pad" } };
        var second = new DeviceProfile { NameContains = new[] { "pad" } };
        var unit = new DeviceProfile { Serials = new[] { "S" } };
        DeviceProfile.Find(new[] { null, first, second, unit }, "Pad", "", "S").Should().BeSameAs(unit);
        DeviceProfile.Find(new[] { null, first, second, unit }, "Pad", "", "T").Should().BeSameAs(first);
        DeviceProfile.Find(new[] { second, first }, "Pad", "", null).Should().BeSameAs(second);
        DeviceProfile.Find(new[] { first }, "Stick", "", null).Should().BeNull();
        DeviceProfile.Find(System.Array.Empty<DeviceProfile>(), "Pad", "", null).Should().BeNull();
    }

    [Fact]
    public void Profile_AdjustAxis_CalibratesThenInverts_OnlyItsOwnAxes()
    {
        var profile = new DeviceProfile { InvertedAxes = new[] { 2, 3 } };
        profile.AxisCalibration[2] = new Vector3(-1f, -1f, 1f);   // a pedal resting at −1
        profile.AdjustAxis(2, -1f).Should().Be(0f, "at rest: 0, then inverted");
        profile.AdjustAxis(2, 1f).Should().Be(-1f, "fully pressed: 1, then inverted");
        profile.AdjustAxis(3, 0.25f).Should().Be(-0.25f, "only inverted");
        profile.AdjustAxis(0, 0.25f).Should().Be(0.25f, "not its axis");
    }

    [Fact]
    public void Profile_FriendlyNames_EmptyIsNone()
    {
        var profile = new DeviceProfile();
        profile.ButtonNames[4] = "Horn";
        profile.ButtonNames[5] = "";
        profile.AxisNames[0] = "Steering";
        profile.ButtonName(4).Should().Be("Horn");
        profile.ButtonName(5).Should().BeNull();
        profile.ButtonName(6).Should().BeNull();
        profile.AxisName(0).Should().Be("Steering");
        profile.AxisName(1).Should().BeNull();
    }

    [Fact]
    public void Profile_OnAJoypad_RenamesIt_AndAdjustsItsAxisEvents()
    {
        var host = NewHost();
        try
        {
            var profile = new DeviceProfile { NameContains = new[] { "throttle" }, DisplayName = "My Throttle", Role = DeviceRole.Throttle, InvertedAxes = new[] { 1 } };
            host.DeviceProfiles.Add(profile);
            host.NotifyJoypadConnection(6, true, "tq", "", "Saitek Throttle Quadrant");
            var device = host.GetJoypadDevice(6);
            (device.Profile, device.Role, device.DisplayName).Should().Be((profile, DeviceRole.Throttle, "My Throttle"));

            var axis = Make.Action("axis", ActionValueKind.Axis1D);
            var player = Hosted.Runtime(host, InputRoute.ForDevices(device));
            player.AddContext(Make.Context("C", Make.Bind(axis, InputSource.ForJoyAxisIndex(1))));
            var motion = new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = 0.4f, Device = 6 };
            host.FeedEvent(motion);
            host.Tick(Rig.Dt);
            player.GetValue(axis).AsFloat().Should().BeApproximately(-0.4f, 1e-6f);
            motion.AxisValue.Should().Be(0.4f, "the game's event is not changed: a copy is adjusted");
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Joypads in the registry
    // ------------------------------------------------------------------

    [Fact]
    public void AJoypadToldByItsGuid_IsRecognised_AndNamedByItsFamily()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(2, true, "050000004c050000e60c000000810000", "", "Wireless Controller");
            var pad = host.GetJoypadDevice(2);
            (pad.VendorId, pad.ProductId).Should().Be((0x054C, 0x0CE6), "read from the GUID");
            pad.Family.Should().Be(ControllerFamily.PlayStation5);
            pad.Style.Should().Be(JoypadStyle.PlayStation);
            pad.DisplayName.Should().Be("DualSense");
            pad.HardwareFeatures.Should().HaveFlag(ControllerFeatures.AdaptiveTriggers);
            pad.ModelKey.Should().Be("054c/PlayStation5");
            pad.Role.Should().Be(DeviceRole.Gamepad);
            pad.Kind.Should().Be(InputDeviceKind.Joypad);
            pad.IsJoypad.Should().BeTrue();
            pad.Layout.FindControl("pad:touchpad").Should().NotBeNull("a DualSense's layout has its touchpad");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnUnknownJoypad_KeepsItsOwnName_AndANamelessOneIsNumbered()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(3, true, "", "", "Acme Pad");
            var acme = host.GetJoypadDevice(3);
            acme.Family.Should().Be(ControllerFamily.Generic);
            acme.DisplayName.Should().Be("Acme Pad");
            acme.Style.Should().Be(JoypadStyle.Generic);

            host.NotifyJoypadConnection(7, true, "");
            host.GetJoypadDevice(7).Name.Should().Be("Joypad 7", "a pad Godot does not list and nobody named");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ARacingWheel_IsAWheel_ByItsName()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(1, true, "w", "", "Logitech G923 Racing Wheel");
            host.GetJoypadDevice(1).Role.Should().Be(DeviceRole.Wheel);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void BeingToldOfAPadTwice_RaisesOneConnection_AndUnknownDisconnectsAreIgnored()
    {
        var host = NewHost();
        try
        {
            var events = new List<(string, bool)>();
            host.DeviceConnectionChanged += (d, connected) => events.Add((d.Id, connected));
            host.NotifyJoypadConnection(9, false);
            events.Should().BeEmpty("no pad at index 9");

            host.NotifyJoypadConnection(4, true, "030000005e040000120b000000000000", "", "Xbox Series X Controller");
            host.NotifyJoypadConnection(4, true, "030000005e040000120b000000000000", "", "Xbox Series X Controller");
            events.Should().ContainSingle().Which.Item2.Should().BeTrue();
            var pad = host.GetJoypadDevice(4);
            pad.ConnectionCount.Should().Be(1);

            host.NotifyJoypadConnection(4, false);
            host.NotifyJoypadConnection(4, false);
            events.Should().HaveCount(2);
            events[1].Should().Be((pad.Id, false));
            pad.IsDeviceConnected.Should().BeFalse();
            host.GetJoypadDevice(4).Should().BeSameAs(pad, "a disconnected pad is still found by its index until another takes it");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheBuiltInDevices_AreListedOnce()
    {
        var host = NewHost();
        try
        {
            host.Devices.Count(d => d.Id == "keyboard_mouse").Should().Be(1);
            host.Devices.Count(d => d.Id == "keyboard_mouse").Should().Be(1, "asking again adds nothing");
            var keyboard = host.GetDevice("keyboard_mouse");
            (keyboard.Kind, keyboard.Role, keyboard.Index).Should().Be((InputDeviceKind.KeyboardMouse, DeviceRole.KeyboardMouse, -1));
            (host.GetDevice("pen").Kind, host.GetDevice("pen").Role).Should().Be((InputDeviceKind.Pen, DeviceRole.Pen));
            host.GetDevice("touch").Role.Should().Be(DeviceRole.Touchscreen);
            host.GetDevice("no_such_device").Should().BeNull();
            host.GetDevice(null).Should().BeNull();
            host.GetJoypadDevice(42).Should().BeNull();
            host.GetCustomDevice("wheel", 0).Should().BeNull();
            keyboard.Layout.Should().BeSameAs(InputDeviceLayout.KeyboardMouse);
            keyboard.ToString().Should().Be("keyboard_mouse (KeyboardMouse, KeyboardMouse)");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheDeviceOfAChannel_ForEveryKindOfChannel()
    {
        var host = NewHost();
        var box = new WheelBackend();
        try
        {
            host.NotifyJoypadConnection(2, true, "pad", "", "Pad");
            host.AddBackend(box);
            var pad = host.GetJoypadDevice(2);

            host.GetDeviceForChannel(SourceKey.ForKey(Key.A)).Id.Should().Be("keyboard_mouse");
            host.GetDeviceForChannel(SourceKey.ForMouseButton(MouseButton.Left)).Id.Should().Be("keyboard_mouse");
            host.GetDeviceForChannel(SourceKey.ForJoyButton(JoyButton.A, 2)).Should().BeSameAs(pad);
            host.GetDeviceForChannel(SourceKey.ForJoyAxis(JoyAxis.LeftX, 2)).Should().BeSameAs(pad);
            host.GetDeviceForChannel(SourceKey.ForTouchpad(TouchpadChannel.Position, 2)).Should().BeSameAs(pad);
            host.GetDeviceForChannel(SourceKey.ForJoyButton(JoyButton.A)).Should().BeNull("any pad is no one device");
            host.GetDeviceForChannel(SourceKey.ForMotion(MotionSensor.Gyroscope, 2)).Should().BeSameAs(pad);
            host.GetDeviceForChannel(SourceKey.ForMotion(MotionSensor.Gravity)).Id.Should().Be("touch", "the handheld's sensors are the touchscreen device's");
            host.GetDeviceForChannel(SourceKey.ForMotion(MotionSensor.Gyroscope, SourceKey.AnyDevice)).Should().BeNull();
            host.GetDeviceForChannel(SourceKey.ForTouch(TouchChannel.Pressed)).Id.Should().Be("touch");
            host.GetDeviceForChannel(SourceKey.ForGesture(GestureChannel.Pinch)).Id.Should().Be("touch");
            host.GetDeviceForChannel(SourceKey.ForPen(PenChannel.Pressure)).Id.Should().Be("pen");
            host.GetDeviceForChannel(SourceKey.ForPen(PenChannel.Eraser)).Id.Should().Be("pen");
            host.GetDeviceForChannel(SourceKey.ForDeviceControl("wheel", "steering", 0)).Should().BeSameAs(box.Device);
            host.GetDeviceForChannel(SourceKey.ForDeviceControl("wheel", "steering")).Should().BeNull("any wheel is no one device");
            host.GetDeviceForChannel(SourceKey.ForVirtual("jump")).Should().BeNull();
            host.GetDeviceForChannel(SourceKey.ForInputMapAction("ui_accept")).Should().BeNull();
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }

    private sealed class WheelBackend : InputBackend
    {
        public override string Name => "wheel";
        public InputDeviceInfo Device;
        public override void Attached() => Device = AddDevice("wheel", 0, "Wheel");
    }
}
