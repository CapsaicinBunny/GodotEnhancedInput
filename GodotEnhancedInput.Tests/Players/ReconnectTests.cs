using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// DEV-7, DEV-8: pads keep their identity across connection types, and a user whose route claims a pad gets it back
/// wherever it reconnects; doubtful returns are explicit (api-proposal.md §2.1, §2.2 rule 5).
/// </summary>
[Collection("Godot")]
public class ReconnectTests
{
    // SDL-style GUIDs: bus (03 USB, 05 Bluetooth), name checksum, vendor, 0, product, 0, version, driver.
    private const string DualSenseUsb = "030000004c050000e60c000000000000";
    private const string DualSenseBluetooth = "050000004c050000e60c000000000000";
    private const string XboxSeriesUsb = "030000005e040000120b000000000000";
    private const string XboxSeriesBluetooth = "050000005e040000130b000000000000";
    private const string SwitchProUsb = "030000007e0500000920000000000000";

    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput System = new() { TickMode = TickMode.Manual };
        public readonly EnhancedInputAction Jump = Make.Action("jump");

        /// <summary>A user claiming the pad now at an index.</summary>
        public InputUser Claim(int index, string name)
        {
            var user = System.CreateUser(InputRoute.ForDevices(System.GetJoypadDevice(index)), new InputUserOptions { Name = name });
            user.PushContext(Make.Context("C", Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A))));
            return user;
        }

        public void Press(int device)
        {
            System.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = device });
            System.Tick(Rig.Dt);
        }

        public void Release(int device)
        {
            System.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = device });
            System.Tick(Rig.Dt);
        }

        public InputUser OwnerAt(int index) => System.GetJoypadDevice(index) is { } pad ? System.GetDeviceUsers(pad).SingleOrDefault() : null;

        public void Dispose() => System.Free();
    }

    [Fact]
    public void Guids_YieldModels_ThatIgnoreTheConnection()
    {
        ControllerDetection.TryParseGuid(DualSenseBluetooth, out int bus, out int vendor, out int product).Should().BeTrue();
        (bus, vendor, product).Should().Be((5, 0x054C, 0x0CE6));
        ControllerDetection.ModelKey(DualSenseUsb, 0, 0).Should().Be(ControllerDetection.ModelKey(DualSenseBluetooth, 0, 0));
        ControllerDetection.ModelKey(XboxSeriesUsb, 0, 0).Should().Be(ControllerDetection.ModelKey(XboxSeriesBluetooth, 0, 0),
            "the Bluetooth Series pad has another product id, but it is the same family");
        ControllerDetection.ModelKey(DualSenseUsb, 0, 0).Should().NotBe(ControllerDetection.ModelKey(SwitchProUsb, 0, 0));
        ControllerDetection.ModelKey("030000001234000078560000000000", 0, 0).Should().Be("030000001234000078560000000000", "not a full GUID");
        ControllerDetection.ModelKey("03000000341200007856000000000000", 0, 0).Should().Be("1234:5678", "unknown pads go by their ids");
        ControllerDetection.ModelKey("__XINPUT_DEVICE__", 0, 0).Should().Be("__XINPUT_DEVICE__");
    }

    [Theory]
    [InlineData(DualSenseUsb, DualSenseBluetooth)]
    [InlineData(XboxSeriesBluetooth, XboxSeriesUsb)]
    public void SwitchingBetweenCableAndBluetooth_KeepsIdentityAndUser(string before, string after)
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, before, "", "Pad");
        var device = s.System.GetJoypadDevice(0);
        var u1 = s.Claim(0, "one");

        s.System.NotifyJoypadConnection(0, false);
        s.System.NotifyJoypadConnection(3, true, after, "", "Pad");

        s.System.GetJoypadDevice(3).Should().BeSameAs(device);
        device.Guid.Should().Be(after);
        s.OwnerAt(3).Should().Be(u1);
        s.Press(3);
        u1.IsTriggered(s.Jump).Should().BeTrue();
    }

    [Fact]
    public void TwoIdenticalPadsLost_FirstLostGetsTheFirstReturn_AndTheGameCanCorrectIt()
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, XboxSeriesUsb, "", "Xbox");
        s.System.NotifyJoypadConnection(1, true, XboxSeriesUsb, "", "Xbox");
        var padOf1 = s.System.GetJoypadDevice(0);
        var padOf2 = s.System.GetJoypadDevice(1);
        var u1 = s.Claim(0, "one");
        var u2 = s.Claim(1, "two");
        var u0 = s.System.CreateUser(InputRoute.Manual());

        var doubts = new List<(InputDeviceInfo Device, InputUser[] Candidates, InputUser Chosen)>();
        s.System.JoypadReconnectAmbiguous += (d, c, chosen) => doubts.Add((d, c.ToArray(), chosen));
        var lost = new List<InputUser>();
        u1.DeviceLost += _ => lost.Add(u1);
        u2.DeviceLost += _ => lost.Add(u2);

        s.System.NotifyJoypadConnection(0, false);   // user one's pad dies first
        s.System.NotifyJoypadConnection(1, false);
        lost.Should().Equal(u1, u2);

        s.System.NotifyJoypadConnection(5, true, XboxSeriesUsb, "", "Xbox");
        var back = s.System.GetJoypadDevice(5);
        s.OwnerAt(5).Should().Be(u1, "the pad lost first comes back first");
        doubts.Should().ContainSingle();
        doubts[0].Device.Should().BeSameAs(back);
        doubts[0].Candidates.Should().Equal(u1, u2);
        doubts[0].Chosen.Should().Be(u1);
        s.System.GetReconnectCandidates(back).Should().Equal(u1, u2);

        // It was user two's pad after all.
        lost.Clear();
        s.System.ResolveJoypadReconnect(back, u2).Should().BeTrue();
        s.OwnerAt(5).Should().Be(u2);
        s.System.GetJoypadDevice(5).Should().BeSameAs(padOf2);
        padOf1.IsDeviceConnected.Should().BeFalse();
        padOf1.Index.Should().Be(0, "back to its old index while it is missing");
        lost.Should().Equal(u1);
        s.System.ResolveJoypadReconnect(padOf2, u0).Should().BeFalse("that user lost nothing");

        // The other pad returns: only user one still misses one.
        doubts.Clear();
        s.System.NotifyJoypadConnection(6, true, XboxSeriesUsb, "", "Xbox");
        s.OwnerAt(6).Should().Be(u1);
        s.System.GetJoypadDevice(6).Should().BeSameAs(padOf1);
        doubts.Should().BeEmpty();
    }

    [Fact]
    public void Ask_APadWithoutSerial_WaitsAndReachesNobody_UntilResolved()
    {
        using var s = new Setup();
        s.System.ReconnectWithoutSerial = ReconnectPolicy.Ask;
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        var pad = s.System.GetJoypadDevice(0);
        var u1 = s.Claim(0, "one");
        var any = s.System.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
        any.PushContext(Make.Context("C", Make.Bind(s.Jump, InputSource.ForJoyButton(JoyButton.A))));
        s.System.NotifyJoypadConnection(0, false);

        InputUser chosen = any;
        s.System.JoypadReconnectAmbiguous += (_, c, ch) => chosen = ch;
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        var arriving = s.System.GetJoypadDevice(0);
        chosen.Should().BeNull("nothing was guessed");
        s.System.IsJoypadReconnectPending(arriving).Should().BeTrue();

        s.Press(0);
        any.IsTriggered(s.Jump).Should().BeFalse("a user taking any pad does not take one that may be someone's");
        u1.IsTriggered(s.Jump).Should().BeFalse();
        s.Release(0);

        s.System.ResolveJoypadReconnect(arriving, u1).Should().BeTrue();
        s.System.IsJoypadReconnectPending(arriving).Should().BeFalse();
        s.System.GetJoypadDevice(0).Should().BeSameAs(pad, "the pad takes back its identity");
        s.System.Devices.Count(d => d.Kind == InputDeviceKind.Joypad).Should().Be(1, "the stand-in record is gone");
        s.Press(0);
        u1.IsTriggered(s.Jump).Should().BeTrue();
        any.IsTriggered(s.Jump).Should().BeFalse("u1 claims it: a filter never takes a claimed pad");
    }

    [Fact]
    public void Ask_PadsWithSerials_StillReturnOnTheirOwn()
    {
        using var s = new Setup();
        s.System.ReconnectWithoutSerial = ReconnectPolicy.Ask;
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "SN-7", "DualSense");
        var u2 = s.Claim(0, "two");
        s.System.NotifyJoypadConnection(0, false);
        s.System.NotifyJoypadConnection(2, true, DualSenseBluetooth, "SN-7", "DualSense");
        s.System.IsJoypadReconnectPending(s.System.GetJoypadDevice(2)).Should().BeFalse();
        s.OwnerAt(2).Should().Be(u2);
    }

    [Fact]
    public void APadOfAnotherModel_TakesTheFreedIndex_ButTheMissingPadStillComesHome()
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        var u1 = s.Claim(0, "one");

        s.System.NotifyJoypadConnection(0, false);
        s.System.NotifyJoypadConnection(0, true, SwitchProUsb, "", "Pro Controller");
        s.OwnerAt(0).Should().BeNull("a different pad never takes the claim");

        s.System.NotifyJoypadConnection(1, true, DualSenseBluetooth, "", "DualSense");
        s.OwnerAt(1).Should().Be(u1, "the user still misses its pad, wherever it reconnects");
    }

    [Fact]
    public void GivingUpAMissingPad_StopsItComingBack()
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        var pad = s.System.GetJoypadDevice(0);
        var u1 = s.Claim(0, "one");
        s.System.NotifyJoypadConnection(0, false);
        u1.SetRoute(u1.Route.WithoutDevices(pad));
        s.System.NotifyJoypadConnection(4, true, DualSenseUsb, "", "DualSense");
        s.OwnerAt(4).Should().BeNull();
    }

    [Fact]
    public void Ownership_IsKeptByIdentity_IndicesOnlyRoute()
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "SN-9", "DualSense");
        var pad = s.System.GetJoypadDevice(0);
        var u1 = s.Claim(0, "one");
        u1.ControlSchemes.OwnedDeviceIds.Should().Equal(pad.Id);

        s.System.NotifyJoypadConnection(0, false);
        u1.ControlSchemes.OwnedDeviceIds.Should().Equal(new[] { pad.Id }, "a missing pad stays its user's");

        s.System.NotifyJoypadConnection(7, true, DualSenseBluetooth, "SN-9", "DualSense");
        u1.ControlSchemes.OwnedDeviceIds.Should().Equal(pad.Id);
        u1.Sensors.MayUseJoypad(7).Should().BeTrue("the index is only how its input is routed now");

        u1.SetRoute(u1.Route.WithoutDevices(pad));
        u1.ControlSchemes.OwnedDeviceIds.Should().BeEmpty();
    }

    [Fact]
    public void BeingToldTwice_IsNotAReconnection()
    {
        using var s = new Setup();
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        var u1 = s.Claim(0, "one");
        int regained = 0;
        u1.DeviceRegained += _ => regained++;
        s.System.NotifyJoypadConnection(0, true, DualSenseUsb, "", "DualSense");
        s.System.GetJoypadDevice(0).ConnectionCount.Should().Be(1);
        s.OwnerAt(0).Should().Be(u1);
        regained.Should().Be(0);
    }
}
