using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// DEV-1, DEV-3, DEV-17, XR-1, EYE-1: backend registration and its validation (adding twice, to two hosts, a failing
/// attach), ids and runtime indices when backends share a device type, roles guessed for backend devices, declared
/// features, input after removal; every MIDI message and control name; the eye tracker's controls at their edges; and
/// the XR backend's indices, profiles, tracker removal, untracked hands and device layouts.
/// </summary>
[Collection("Godot")]
public class BackendCoverageTests
{
    private sealed class Box : InputBackend
    {
        private readonly string _type;
        private readonly string _guid;
        public Box(string type = "box", string guid = null) { _type = type; _guid = guid; }
        public override string Name => "box";
        public bool FailAttach;
        public int Detaches;
        public InputDeviceInfo Device;
        public override void Attached()
        {
            Device = AddDevice(_type, 0, "Box " + _type, _guid);
            if (FailAttach) throw new System.InvalidOperationException("no driver");
        }
        public override void Detached() => Detaches++;
        public void Write(float value) => SetControl(_type, 0, "fire", value);
        public void Declare(ControllerFeatures features) => SetDeviceFeatures(_type, 0, features);
        public InputDeviceInfo Add(int index, string name, string guid = null) => AddDevice(_type, index, name, guid);
    }

    private sealed class OtherBox : InputBackend
    {
        public override string Name => "other box";
        public InputDeviceInfo Device;
        public override void Attached() => Device = AddDevice("box", 0, "Other box");
        public void Write(float value) => SetControl("box", 0, "fire", value);
    }

    private static EnhancedInput NewHost() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    // ------------------------------------------------------------------
    //  Registration
    // ------------------------------------------------------------------

    [Fact]
    public void AddBackend_IgnoresNullAndASecondAdd_AndRefusesABackendOfAnotherHost()
    {
        var host = NewHost();
        var other = NewHost();
        var box = new Box();
        try
        {
            host.AddBackend(null);
            host.AddBackend(box);
            host.AddBackend(box);
            host.Backends.Should().Equal(box);
            box.System.Should().BeSameAs(host);

            var act = () => other.AddBackend(box);
            act.Should().Throw<System.InvalidOperationException>().WithMessage("*already attached*");
            other.Backends.Should().BeEmpty();
            box.System.Should().BeSameAs(host, "the refused add changes nothing");

            other.RemoveBackend(box);
            box.System.Should().BeSameAs(host, "removing from a host it is not in does nothing");
            host.RemoveBackend(null);

            host.RemoveBackend(box);
            box.System.Should().BeNull();
            box.Detaches.Should().Be(1);
            box.Device.IsDeviceConnected.Should().BeFalse();
            host.RemoveBackend(box);
            box.Detaches.Should().Be(1, "removed once");

            other.AddBackend(box);
            box.System.Should().BeSameAs(other, "a removed backend can join another host");
            other.RemoveBackend(box);
        }
        finally
        {
            host.Free();
            other.Free();
        }
    }

    [Fact]
    public void AFailingAttach_RemovesTheBackendAndItsDevices_AndRethrows()
    {
        var host = NewHost();
        var box = new Box { FailAttach = true };
        try
        {
            var act = () => host.AddBackend(box);
            act.Should().Throw<System.InvalidOperationException>().WithMessage("no driver");
            host.Backends.Should().BeEmpty();
            box.System.Should().BeNull();
            box.Detaches.Should().Be(1, "cleaned up like a removal");
            box.Device.IsDeviceConnected.Should().BeFalse();
            box.Device.Backend.Should().BeNull();

            box.FailAttach = false;
            host.AddBackend(box);
            box.Device.IsDeviceConnected.Should().BeTrue("it can be added again");
            host.RemoveBackend(box);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TwoBackendsOfOneType_GetSeparateIdsAndRuntimeIndices_AndRouteApart()
    {
        var host = NewHost();
        var first = new Box();
        var second = new OtherBox();
        try
        {
            var fire = Make.Action("fire", ActionValueKind.Axis1D);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            user.PushContext(Make.Context("C", Make.Bind(fire, InputSource.ForDeviceControl("box", "fire", 1))));
            host.AddBackend(first);
            host.AddBackend(second);

            first.Device.Id.Should().Be("box:0");
            second.Device.Id.Should().Be("box:OtherBox:0", "the id is taken: the backend's namespace keeps them apart");
            first.Device.Index.Should().Be(0);
            second.Device.Index.Should().Be(1, "the backend's own index 0 is taken: the next free one");
            host.GetCustomDevice("box", 1).Should().BeSameAs(second.Device);

            second.Write(0.7f);
            first.Write(0.2f);
            host.Tick(Rig.Dt);
            user.Read(fire).AsFloat().Should().BeApproximately(0.7f, 1e-6f, "runtime index 1 is the second backend's device");

            host.RemoveBackend(second);
            second.Write(0.9f);
            host.Tick(Rig.Dt);
            user.Read(fire).AsFloat().Should().Be(0f, "a removed backend's writes are ignored");
        }
        finally
        {
            host.RemoveBackend(first);
            host.Free();
        }
    }

    [Fact]
    public void AGuid_MakesTheIdPersistent_AcrossIndices()
    {
        var host = NewHost();
        var box = new Box(guid: "serial-42");
        try
        {
            host.AddBackend(box);
            box.Device.Id.Should().Be("box:serial-42");
            box.Device.Guid.Should().Be("serial-42");
            box.Device.ConnectionCount.Should().Be(1);
            host.RemoveBackend(box);
            host.AddBackend(box);
            box.Device.Id.Should().Be("box:serial-42");
            host.Devices.Count(d => d.Id == "box:serial-42").Should().Be(1, "the same record comes back");
            box.Device.ConnectionCount.Should().Be(2);
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }

    [Theory]
    [InlineData("xr", "/user/hand_tracker/left", DeviceRole.XRHand)]
    [InlineData("xr", "/user/hand/left", DeviceRole.XRHand)]
    [InlineData("xr", "head", DeviceRole.HeadTracker)]
    [InlineData("xr", "/user/eyes_ext", DeviceRole.EyeTracker)]
    [InlineData("xr", "/user/face_tracker", DeviceRole.EyeTracker)]
    [InlineData("xr", "left_hand", DeviceRole.XRController)]
    [InlineData("eye", "Tobii", DeviceRole.EyeTracker)]
    [InlineData("box", "Racing Wheel", DeviceRole.Wheel)]
    [InlineData("box", "Rudder Pedals", DeviceRole.Pedals)]
    [InlineData("box", "HOTAS Warthog", DeviceRole.FlightStick)]
    [InlineData("box", "Throttle Quadrant", DeviceRole.Throttle)]
    [InlineData("box", "Gamepad", DeviceRole.Other)]
    [InlineData("box", null, DeviceRole.Other)]
    public void BackendDeviceRoles_AreGuessedFromTypeAndName(string type, string name, DeviceRole role)
    {
        var host = NewHost();
        var box = new Box(type);
        try
        {
            host.AddBackend(box);
            var device = box.Add(3, name);
            device.Role.Should().Be(role);
            device.Kind.Should().Be(InputDeviceKind.Custom);
            device.DeviceType.Should().Be(type);
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }

    [Fact]
    public void AProfile_WinsOverTheGuessedRole()
    {
        var host = NewHost();
        var box = new Box();
        try
        {
            var profile = new DeviceProfile { NameContains = new[] { "box" }, Role = DeviceRole.Wheel };
            host.DeviceProfiles.Add(profile);
            host.AddBackend(box);
            box.Device.Profile.Should().BeSameAs(profile);
            box.Device.Role.Should().Be(DeviceRole.Wheel);
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }

    [Theory]
    [InlineData(ControllerFeatures.None, false, false, false)]
    [InlineData(ControllerFeatures.Rumble, true, false, false)]
    [InlineData(ControllerFeatures.TriggerRumble, true, false, false)]
    [InlineData(ControllerFeatures.HDHaptics, true, false, false)]
    [InlineData(ControllerFeatures.AdaptiveTriggers, false, false, false)]
    [InlineData(ControllerFeatures.Light, false, true, false)]
    [InlineData(ControllerFeatures.MotionSensors, false, false, true)]
    [InlineData(ControllerFeatures.Rumble | ControllerFeatures.Light | ControllerFeatures.MotionSensors, true, true, true)]
    public void DeclaredFeatures_SayWhatTheDeviceCanDo(ControllerFeatures features, bool vibrates, bool light, bool motion)
    {
        var host = NewHost();
        var box = new Box();
        try
        {
            host.AddBackend(box);
            box.Declare(ControllerFeatures.Rumble | ControllerFeatures.Light | ControllerFeatures.MotionSensors);
            box.Declare(features);
            (box.Device.HardwareFeatures, box.Device.CanVibrate, box.Device.HasLight, box.Device.HasMotionSensors)
                .Should().Be((features, vibrates, light, motion), "a new declaration replaces the old one");
        }
        finally
        {
            host.RemoveBackend(box);
            host.Free();
        }
    }

    // ------------------------------------------------------------------
    //  MIDI
    // ------------------------------------------------------------------

    private static (EnhancedInput Host, InputPlayer Player) Midi()
    {
        var host = NewHost();
        host.AddBackend(new MidiInputBackend { OpenInputs = false });
        return (host, Hosted.Backends(host));
    }

    [Fact]
    public void Midi_AftertouchChannelPressureAndProgram_BecomeControls()
    {
        var (host, player) = Midi();
        try
        {
            var notePressure = Make.Action("note_pressure", ActionValueKind.Axis1D);
            var pressure = Make.Action("pressure", ActionValueKind.Axis1D);
            var channelPressure = Make.Action("channel_pressure", ActionValueKind.Axis1D);
            var program = Make.Action("program", ActionValueKind.Axis1D);
            var mod = Make.Action("mod", ActionValueKind.Axis1D);
            player.AddContext(Make.Context("C",
                Make.Bind(notePressure, InputSourcePath.Parse("@midi:note/64/pressure")),
                Make.Bind(pressure, InputSourcePath.Parse("@midi:pressure")),
                Make.Bind(channelPressure, InputSourcePath.Parse("@midi:ch3/pressure")),
                Make.Bind(program, InputSourcePath.Parse("@midi:program")),
                Make.Bind(mod, InputSourcePath.Parse("@midi:ch3/cc/1"))));

            host.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOn, Pitch = 64, Velocity = 90, Channel = 2 });
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.Aftertouch, Pitch = 64, Pressure = 127, Channel = 2 });
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.ChannelPressure, Pressure = 64, Channel = 2 });
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.ProgramChange, Instrument = 42, Channel = 2 });
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.ControlChange, ControllerNumber = 1, ControllerValue = 0, Channel = 2 });
            host.Tick(Rig.Dt);
            player.ReadFloat(notePressure).Should().Be(1f);
            player.ReadFloat(pressure).Should().BeApproximately(64f / 127f, 1e-5f);
            player.ReadFloat(channelPressure).Should().BeApproximately(64f / 127f, 1e-5f, "channel 3 is ch3/");
            player.ReadFloat(program).Should().Be(42f, "the program number itself, not 0…1");
            player.ReadFloat(mod).Should().Be(0f);

            host.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOff, Pitch = 64, Channel = 2 });
            host.Tick(Rig.Dt);
            player.ReadFloat(notePressure).Should().Be(0f, "releasing a key ends its pressure too");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Midi_EachInput_IsADevice_AndOtherMessagesAreTakenButSetNothing()
    {
        var (host, player) = Midi();
        try
        {
            var note = Make.Action("note", ActionValueKind.Axis1D);
            player.AddContext(Make.Context("C", Make.Bind(note, InputSource.ForDeviceControl(MidiInputBackend.DeviceType, "note/60", 2))));
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOn, Pitch = 60, Velocity = 127, Device = 2 });
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOn, Pitch = 60, Velocity = 127, Device = -5 });
            host.Tick(Rig.Dt);
            player.ReadFloat(note).Should().Be(1f, "MIDI input 2 only");
            host.GetCustomDevice(MidiInputBackend.DeviceType, 2).Name.Should().Be("MIDI input 2");
            host.GetCustomDevice(MidiInputBackend.DeviceType, 0).Should().NotBeNull("a negative input number is input 0");

            host.FeedEvent(new InputEventMidi { Message = MidiMessage.TimingClock, Device = 2 }).Should().BeFalse("the backend takes it");
            host.FeedEvent(new InputEventMidi { Message = MidiMessage.Start, Device = 2 });
            host.Tick(Rig.Dt);
            player.ReadFloat(note).Should().Be(1f, "clock and transport messages change nothing");
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(8192, 0, 0f)]
    [InlineData(0, 64, 0f)]
    [InlineData(127, 127, 1f)]
    [InlineData(16383, 0, 1f)]
    [InlineData(65535, 0, 1f)]
    [InlineData(0, 0, -1f)]
    [InlineData(0, 32, -0.5f)]
    public void Midi_PitchBend_IsLimitedToMinusOneToOne(int pitch, int velocity, float expected)
        => MidiInputBackend.PitchBend(pitch, velocity).Should().BeApproximately(expected, 2e-4f);

    [Theory]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("note/60/pressure", "C4 Pressure")]
    [InlineData("ch3/cc/1", "Mod Wheel (ch 3)")]
    [InlineData("ch10/note/48", "Hi-Mid Tom (ch 10)")]
    [InlineData("ch10/note/100", "E7 (ch 10)")]
    [InlineData("ch9/note/38", "D2 (ch 9)")]
    [InlineData("cc/127", "CC 127")]
    [InlineData("cc/x", "cc/x")]
    [InlineData("note/x", "note/x")]
    [InlineData("pressure", "Pressure")]
    [InlineData("ch1/program", "Program (ch 1)")]
    [InlineData("some_control", "some control")]
    [InlineData("chorus", "chorus")]
    [InlineData("chx/cc/1", "chx/cc/1")]
    public void Midi_ControlNames(string control, string expected) => MidiInputBackend.NameOf(control).Should().Be(expected);

    [Fact]
    public void Midi_NoteControllerAndDrumNames()
    {
        MidiInputBackend.NoteName(127).Should().Be("G9");
        MidiInputBackend.NoteName(12).Should().Be("C0");
        MidiInputBackend.NoteName(11).Should().Be("B-1");
        MidiInputBackend.ControllerName(3).Should().BeNull();
        MidiInputBackend.ControllerName(123).Should().Be("All Notes Off");
        MidiInputBackend.DrumName(58).Should().BeNull("no name in the table");
        MidiInputBackend.DrumName(34).Should().BeNull();
        MidiInputBackend.DrumName(59).Should().Be("Ride Cymbal 2");
    }

    // ------------------------------------------------------------------
    //  Eye trackers
    // ------------------------------------------------------------------

    private sealed class Eyes : IEyeTracker
    {
        public string Name => "Eyes";
        public bool IsAvailable { get; set; } = true;
        public bool IsUserPresent { get; set; } = true;
        public Vector2? Gaze;
        public (Vector3, Quaternion)? Head;
        public bool TryGetGaze(out Vector2 screen) { screen = Gaze ?? new Vector2(9, 9); return Gaze.HasValue; }
        public bool TryGetHead(out Vector3 position, out Quaternion rotation)
        {
            (position, rotation) = Head ?? (Vector3.One, Quaternion.Identity);
            return Head.HasValue;
        }
    }

    [Fact]
    public void EyeTracker_ClampsTheGaze_ClearsItWhenUnknown_AndReportsPresence()
    {
        var host = NewHost();
        var eyes = new Eyes { Gaze = new Vector2(1.5f, -0.2f) };
        var viewport = new SubViewport { Size = new Vector2I(200, 100) };
        var backend = new EyeTrackerBackend(eyes, index: 3) { Viewport = viewport };
        try
        {
            var gaze = Make.Action("gaze", ActionValueKind.Axis2D);
            var centered = Make.Action("centered", ActionValueKind.Axis2D);
            var pixels = Make.Action("pixels", ActionValueKind.Axis2D);
            var valid = Make.Action("valid");
            var present = Make.Action("present");
            var player = Hosted.Backends(host);
            player.AddContext(Make.Context("C",
                Make.Bind(gaze, InputSource.ForDeviceControl("eye", "gaze", 3)),
                Make.Bind(centered, InputSource.ForDeviceControl("eye", "gaze_centered", 3)),
                Make.Bind(pixels, InputSource.ForDeviceControl("eye", "gaze_pixels", 3)),
                Make.Bind(valid, InputSource.ForDeviceControl("eye", "gaze_valid", 3)),
                Make.Bind(present, InputSource.ForDeviceControl("eye", "present", 3))));
            host.AddBackend(backend);
            host.Tick(Rig.Dt);

            host.GetCustomDevice("eye", 3).Should().NotBeNull("the index given");
            player.GetValue(gaze).AsVector2().Should().Be(new Vector2(1f, 0f), "clamped to the screen");
            player.GetValue(centered).AsVector2().Should().Be(new Vector2(1f, -1f));
            player.GetValue(pixels).AsVector2().Should().Be(new Vector2(200f, 0f), "the viewport given");
            player.IsTriggered(valid).Should().BeTrue();
            player.IsTriggered(present).Should().BeTrue();

            eyes.Gaze = null;
            eyes.IsUserPresent = false;
            host.Tick(Rig.Dt);
            player.GetState(gaze).IsTracked.Should().BeFalse("no gaze: no value, not the corner");
            player.GetValue(gaze).AsVector2().Should().Be(Vector2.Zero);
            player.GetState(gaze).EndReason.Should().Be(InputEndReason.TrackingLost);
            player.IsTriggered(valid).Should().BeFalse();
            player.IsTriggered(present).Should().BeFalse();
        }
        finally
        {
            host.Free();
            viewport.Free();
        }
    }

    [Fact]
    public void EyeTracker_HeadPose_IsCommittedOrCleared()
    {
        var host = NewHost();
        var eyes = new Eyes { Gaze = Vector2.Zero, Head = (new Vector3(0f, 0.1f, 0.5f), Quaternion.Identity) };
        var backend = new EyeTrackerBackend(eyes);
        try
        {
            var head = Make.Action("head", ActionValueKind.Axis3D);
            var player = Hosted.Backends(host);
            player.AddContext(Make.Context("C", Make.Bind(head, InputSourcePath.Parse("@eye:head/position"))));
            host.AddBackend(backend);
            host.Tick(Rig.Dt);
            player.GetValue(head).AsVector3().Should().Be(new Vector3(0f, 0.1f, 0.5f));
            player.GetState(head).IsTracked.Should().BeTrue();

            eyes.Head = null;
            host.Tick(Rig.Dt);
            player.GetState(head).IsTracked.Should().BeFalse();
            player.GetValue(head).AsVector3().Should().Be(Vector3.Zero);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void EyeTracker_WithoutATracker_AddsNoDevice_AndRemovalDisconnectsIt()
    {
        var host = NewHost();
        var none = new EyeTrackerBackend(null);
        var eyes = new Eyes { Gaze = Vector2.Zero };
        var backend = new EyeTrackerBackend(eyes, index: 1);
        try
        {
            host.AddBackend(none);
            host.Tick(Rig.Dt);
            host.Devices.Should().NotContain(d => d.DeviceType == "eye");

            host.AddBackend(backend);
            host.Tick(Rig.Dt);
            var device = host.GetCustomDevice("eye", 1);
            device.IsDeviceConnected.Should().BeTrue();
            device.Name.Should().Be("Eyes");
            backend.DescribeDevice(device).Controls.Select(c => c.Path).Should().Equal(
                "@eye:gaze", "@eye:gaze_centered", "@eye:gaze_pixels", "@eye:gaze_valid", "@eye:present", "@eye:head/position", "@eye:head/orientation", "@eye:head/rotation");

            host.RemoveBackend(backend);
            device.IsDeviceConnected.Should().BeFalse();
            host.RemoveBackend(none);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  XR
    // ------------------------------------------------------------------

    [Fact]
    public void XR_IndicesAreStablePerTrackerName()
    {
        var backend = new XRInputBackend();
        backend.IndexOf("left_hand").Should().Be(0);
        backend.IndexOf("right_hand").Should().Be(1);
        backend.IndexOf("left_hand").Should().Be(0);
        backend.IndexOf("head").Should().Be(2);
        new XRInputBackend().IndexOf("head").Should().Be(0, "each backend numbers its own trackers");
    }

    [Fact]
    public void XR_AControllersProfile_SetsItsFamily_AndFollowsChanges_AndRemovalDisconnects()
    {
        var host = NewHost();
        var tracker = new XRControllerTracker { Name = "gei_cov_controller", Type = XRServer.TrackerType.Controller, Profile = "/interaction_profiles/valve/index_controller" };
        var backend = new XRInputBackend();
        bool removed = false;
        try
        {
            host.AddBackend(backend);
            XRServer.AddTracker(tracker);
            var device = host.GetCustomDevice("xr", backend.IndexOf("gei_cov_controller"));
            device.Family.Should().Be(ControllerFamily.ValveIndex);
            device.Role.Should().Be(DeviceRole.XRController);

            tracker.Profile = "/interaction_profiles/oculus/touch_controller";
            device.Family.Should().Be(ControllerFamily.MetaTouch, "a runtime can switch controllers");

            var layout = backend.DescribeDevice(device);
            layout.Controls.Select(c => c.Path).Should().Contain(new[] { "@xr:trigger", "@xr:primary", "@xr:aim/orientation", "@xr:grip/rotation" });

            XRServer.RemoveTracker(tracker);
            removed = true;
            device.IsDeviceConnected.Should().BeFalse();
            backend.DescribeDevice(device).Should().BeNull("a removed tracker is not described");

            tracker.Profile = "/interaction_profiles/htc/vive_controller";
            device.Family.Should().Be(ControllerFamily.MetaTouch, "a removed tracker is no longer listened to");
        }
        finally
        {
            if (!removed) XRServer.RemoveTracker(tracker);
            host.RemoveBackend(backend);
            host.Free();
        }
    }

    [Fact]
    public void XR_TrackerTypes_FilterWhatBecomesADevice()
    {
        var host = NewHost();
        var head = new XRPositionalTracker { Name = "gei_cov_head", Type = XRServer.TrackerType.Camera };
        var backend = new XRInputBackend { TrackerTypes = XRServer.TrackerType.Controller };
        try
        {
            host.AddBackend(backend);
            XRServer.AddTracker(head);
            host.Devices.Should().NotContain(d => d.Name == "gei_cov_head", "a head (camera) tracker is not asked for");
        }
        finally
        {
            XRServer.RemoveTracker(head);
            host.RemoveBackend(backend);
            host.Free();
        }
    }

    [Fact]
    public void XR_AHandLosingTracking_ClearsItsControls_AndSaysSo()
    {
        var host = NewHost();
        var hand = new XRHandTracker { Name = "/user/hand_tracker/gei_cov", Type = XRServer.TrackerType.Hand, HasTrackingData = true };
        var backend = new XRInputBackend { PinchRange = new Vector2(0.02f, 0.02f) };
        try
        {
            var pinch = Make.Action("pinch", ActionValueKind.Axis1D);
            var tracked = Make.Action("tracked");
            var tip = Make.Action("tip", ActionValueKind.Axis3D);
            var player = Hosted.Backends(host);
            player.AddContext(Make.Context("C",
                Make.Bind(pinch, InputSourcePath.Parse("@xr:hand/pinch")),
                Make.Bind(tracked, InputSourcePath.Parse("@xr:hand/tracked")),
                Make.Bind(tip, InputSourcePath.Parse("@xr:hand/index_tip/position"))));
            host.AddBackend(backend);
            XRServer.AddTracker(hand);
            hand.SetHandJointTransform(XRHandTracker.HandJoint.ThumbTip, new Transform3D(Basis.Identity, new Vector3(0f, 0f, 0f)));
            hand.SetHandJointTransform(XRHandTracker.HandJoint.IndexFingerTip, new Transform3D(Basis.Identity, new Vector3(0.019f, 0f, 0f)));
            hand.SetHandJointFlags(XRHandTracker.HandJoint.IndexFingerTip, XRHandTracker.HandJointFlags.PositionValid);
            host.Tick(Rig.Dt);
            player.GetValue(pinch).AsFloat().Should().Be(1f, "an empty range is a threshold: within it, a full pinch");
            player.IsTriggered(tracked).Should().BeTrue();
            player.GetValue(tip).AsVector3().Should().Be(new Vector3(0.019f, 0f, 0f));

            hand.SetHandJointTransform(XRHandTracker.HandJoint.IndexFingerTip, new Transform3D(Basis.Identity, new Vector3(0.021f, 0f, 0f)));
            host.Tick(Rig.Dt);
            player.GetValue(pinch).AsFloat().Should().Be(0f, "past the threshold: none");

            hand.HasTrackingData = false;
            host.Tick(Rig.Dt);
            player.IsTriggered(tracked).Should().BeFalse();
            player.GetState(tip).IsTracked.Should().BeFalse();
            player.GetState(tip).EndReason.Should().Be(InputEndReason.TrackingLost);

            var layout = backend.DescribeDevice(host.GetCustomDevice("xr", backend.IndexOf("/user/hand_tracker/gei_cov")));
            layout.Controls.Select(c => c.Path).Should().Contain(new[] { "@xr:hand", "@xr:hand/pinch", "@xr:hand/grab", "@xr:hand/tracked", "@xr:hand/wrist/position", "@xr:hand/pinky_tip/orientation" });
            layout.Controls.Should().HaveCount(4 + 7 * 2, "the skeleton, pinch, grab, tracked and two per joint");
        }
        finally
        {
            XRServer.RemoveTracker(hand);
            host.RemoveBackend(backend);
            host.Free();
        }
    }

    [Fact]
    public void XR_Grab_FollowsHowFarTheFingersCurl()
    {
        var host = NewHost();
        var hand = new XRHandTracker { Name = "/user/hand_tracker/gei_cov_grab", Type = XRServer.TrackerType.Hand, HasTrackingData = true };
        var backend = new XRInputBackend();
        try
        {
            var grab = Make.Action("grab", ActionValueKind.Axis1D);
            var player = Hosted.Backends(host);
            player.AddContext(Make.Context("C", Make.Bind(grab, InputSourcePath.Parse("@xr:hand/grab"))));
            host.AddBackend(backend);
            XRServer.AddTracker(hand);
            void Tips(float distance)
            {
                foreach (var tip in new[] { XRHandTracker.HandJoint.IndexFingerTip, XRHandTracker.HandJoint.MiddleFingerTip, XRHandTracker.HandJoint.RingFingerTip, XRHandTracker.HandJoint.PinkyFingerTip })
                    hand.SetHandJointTransform(tip, new Transform3D(Basis.Identity, new Vector3(0f, distance, 0f)));
            }
            hand.SetHandJointTransform(XRHandTracker.HandJoint.Palm, Transform3D.Identity);

            Tips(0.065f);   // halfway through the default 0.04…0.09 m
            host.Tick(Rig.Dt);
            player.GetValue(grab).AsFloat().Should().BeApproximately(0.5f, 1e-4f);
            Tips(0.03f);
            host.Tick(Rig.Dt);
            player.GetValue(grab).AsFloat().Should().Be(1f, "a fist");
            backend.GrabRange = new Vector2(0.01f, 0.05f);
            Tips(0.03f);
            host.Tick(Rig.Dt);
            player.GetValue(grab).AsFloat().Should().BeApproximately(0.5f, 1e-4f, "the range can be set");
        }
        finally
        {
            XRServer.RemoveTracker(hand);
            host.RemoveBackend(backend);
            host.Free();
        }
    }

    [Fact]
    public void XR_TheFace_LooksDownAndBlinksPerEye()
    {
        var host = NewHost();
        var face = new XRFaceTracker { Name = "/user/face_tracker/gei_cov", Type = XRServer.TrackerType.Face };
        var backend = new XRInputBackend();
        try
        {
            var gaze = Make.Action("gaze", ActionValueKind.Axis2D);
            var right = Make.Action("right", ActionValueKind.Axis1D);
            var wide = Make.Action("wide", ActionValueKind.Axis1D);
            var jaw = Make.Action("jaw", ActionValueKind.Axis1D);
            var player = Hosted.Backends(host);
            player.AddContext(Make.Context("C",
                Make.Bind(gaze, InputSourcePath.Parse("@xr:eyes/gaze")),
                Make.Bind(right, InputSourcePath.Parse("@xr:eyes/closed_right")),
                Make.Bind(wide, InputSourcePath.Parse("@xr:eyes/wide")),
                Make.Bind(jaw, InputSourcePath.Parse("@xr:jaw_open"))));
            host.AddBackend(backend);
            XRServer.AddTracker(face);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeLookDownLeft, 0.4f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeLookDownRight, 0.4f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeLookOutLeft, 0.2f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeLookInRight, 0.2f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeClosedRight, 0.75f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeWideLeft, 0.3f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.EyeWideRight, 0.6f);
            face.SetBlendShape(XRFaceTracker.BlendShapeEntry.JawOpen, 0.5f);
            host.Tick(Rig.Dt);

            var g = player.GetValue(gaze).AsVector2();
            g.X.Should().BeApproximately(-0.2f, 1e-5f, "both eyes look left");
            g.Y.Should().BeApproximately(0.4f, 1e-5f, "down is positive");
            player.GetValue(right).AsFloat().Should().BeApproximately(0.75f, 1e-5f);
            player.GetValue(wide).AsFloat().Should().BeApproximately(0.6f, 1e-5f, "the wider eye");
            player.GetValue(jaw).AsFloat().Should().BeApproximately(0.5f, 1e-5f);
            backend.DescribeDevice(host.GetCustomDevice("xr", backend.IndexOf("/user/face_tracker/gei_cov"))).Controls.Select(c => c.Path)
                .Should().Equal("@xr:eyes/gaze", "@xr:eyes/closed_left", "@xr:eyes/closed_right", "@xr:eyes/wide", "@xr:jaw_open");
        }
        finally
        {
            XRServer.RemoveTracker(face);
            host.RemoveBackend(backend);
            host.Free();
        }
    }

    [Fact]
    public void XR_DescribeDevice_OfNothingOrAnUnknownDevice_IsNull()
    {
        var backend = new XRInputBackend();
        backend.DescribeDevice(null).Should().BeNull();
        new EyeTrackerBackend(null).DescribeDevice(null).Name.Should().Be("Eye tracker");
    }
}
