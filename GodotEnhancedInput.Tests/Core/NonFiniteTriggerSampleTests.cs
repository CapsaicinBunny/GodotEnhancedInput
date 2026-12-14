using FluentAssertions;
using Godot;
using static GodotEnhancedInput.ActionEvents;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// A device sample that is not a finite number (NaN, an infinity) is broken: it is dropped where it comes in, so a control
/// keeps its last valid value and a movement adds nothing. A broken sample during a hold is therefore no release: the
/// phases and events are exactly those of the same input with the broken sample left out, through Godot events and
/// through a backend alike.
/// </summary>
[Collection("Godot")]
public sealed class NonFiniteTriggerSampleTests
{
    private static readonly float[] Broken = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };

    private static InputTrigger Create(string name) => name switch
    {
        "none" => null,
        "pressed" => new PressedTrigger(),
        "released" => new ReleasedTrigger(),
        "tap" => new TapTrigger(),
        "hold" => new HoldTrigger { HoldSeconds = 0.05f },
        "release_velocity" => new ReleaseVelocityTrigger { MinSpeed = 2f },
        "release_velocity_motion" => new ReleaseVelocityTrigger { MinSpeed = 2f, Measure = VelocityMeasure.Motion },
        "changed" => new ChangedTrigger(),
        "changed_tolerance" => new ChangedTrigger { Tolerance = 0.05f },
        "flick" => new FlickTrigger(),
        _ => throw new System.ArgumentException(name),
    };

    private const string All = "Started,Ongoing,Triggered,Completed,Canceled";

    // A backend device's control (InputTester): NaN in samples marks where the device gives a broken reading, written as
    // `broken`, or nothing at all when `broken` is null. Each tick: the phase letter and the events, so a release that
    // ends and restarts an action within the tick shows too.
    private static string Backend(string trigger, float? broken, float[] samples, bool onAction)
    {
        var axis = Make.Action("tester_axis", ActionValueKind.Axis1D);
        var binding = Make.Bind(axis, InputSource.ForDeviceControl("pedals", "gas"));
        var t = Create(trigger);
        if (t != null)
        {
            if (onAction) axis.Triggers.Add(t);
            else binding.Triggers.Add(t);
        }
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_pedals", binding));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        var log = new System.Text.StringBuilder();
        tester.User.On(axis, Started | Ongoing | Triggered | Completed | Canceled, e => log.Append(e.Event.ToString()[0]));
        foreach (float sample in samples)
        {
            if (!float.IsNaN(sample)) tester.SetControl(pedals, "gas", sample);
            else if (broken is float b) tester.SetControl(pedals, "gas", b);
            tester.Tick();
            log.Append(tester.User.GetPhase(axis).ToString()[0]).Append(' ');
        }
        return log.ToString();
    }

    // The same through Godot joypad axis events.
    private static string Pad(string trigger, float? broken, float[] samples)
    {
        var axis = Make.Action("pad_axis", ActionValueKind.Axis1D);
        var binding = Make.Bind(axis, InputSource.ForJoyAxis(JoyAxis.TriggerRight, SourceKey.AnyDevice, JoyAxisRange.Positive));
        var t = Create(trigger);
        if (t != null) binding.Triggers.Add(t);
        using var rig = new Rig().Add(Make.Context("C", binding));
        var log = new System.Text.StringBuilder();
        rig.Player.Bind(axis, Started | Ongoing | Triggered | Completed | Canceled, e => log.Append(e.Event.ToString()[0]));
        foreach (float sample in samples)
        {
            float? v = !float.IsNaN(sample) ? sample : broken;
            if (v is float value) rig.Player.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = value });
            rig.Tick();
            log.Append(rig.Player.GetPhase(axis).ToString()[0]).Append(' ');
        }
        return log.ToString();
    }

    // Held, one broken sample in the middle, held again, then let go.
    private static readonly float[] Held = { 0f, 0.9f, 0.9f, 0.9f, float.NaN, 0.9f, 0.9f, 0.9f, 0f, 0f };

    [Theory]
    [InlineData("none")]
    [InlineData("pressed")]
    [InlineData("released")]
    [InlineData("tap")]
    [InlineData("hold")]
    [InlineData("release_velocity")]
    public void ABrokenSampleDuringAHold_IsNoRelease(string trigger)
    {
        string backendHeld = Backend(trigger, null, Held, onAction: false);
        string padHeld = Pad(trigger, null, Held);
        foreach (float bad in Broken)
        {
            Backend(trigger, bad, Held, onAction: false).Should().Be(backendHeld, $"a backend sample of {bad} is dropped: the hold goes on");
            Pad(trigger, bad, Held).Should().Be(padHeld, $"a joypad axis event of {bad} is dropped: the hold goes on");
        }
        // And the hold is a hold: one press, one release at the end.
        string expectedPhases = trigger switch
        {
            "none" => "ITTTTTTTII",
            "pressed" => "ITIIIIIIII",
            "released" or "tap" => "IOOOOOOOTI",
            "hold" => "IOOTTTTTII",
            _ => "IOOOOOOOII",
        };
        string Phases(string log) => string.Concat(log.Split(' ', System.StringSplitOptions.RemoveEmptyEntries).Select(s => s[^1]));
        Phases(backendHeld).Should().Be(expectedPhases);
        Phases(padHeld).Should().Be(expectedPhases);
    }

    [Theory]
    [InlineData("release_velocity", false)]
    [InlineData("release_velocity", true)]
    [InlineData("release_velocity_motion", false)]
    [InlineData("changed", false)]
    [InlineData("changed", true)]
    [InlineData("changed_tolerance", false)]
    [InlineData("flick", false)]
    [InlineData("flick", true)]
    public void ABrokenSample_IsDropped_ForTriggersThatKeepHistory(string trigger, bool onAction)
    {
        // NaN marks where the device gives a broken reading.
        var samples = new[] { 0f, 0.3f, 0.95f, float.NaN, float.NaN, 0.95f, 0.5f, 0f, float.NaN, 0.95f, 0.95f, float.NaN, 0f, 0f };
        string dropped = Backend(trigger, null, samples, onAction);
        foreach (float bad in Broken)
            Backend(trigger, bad, samples, onAction).Should().Be(dropped, $"{bad} is dropped, as if the device sent nothing");
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ABrokenJoypadAxisEvent_KeepsTheLastValidValue_AndDoesNotThrow(float bad)
    {
        var axis = Make.Action("axis", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(axis, InputSource.ForJoyAxis(JoyAxis.LeftX))));
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.8f });
        rig.Tick();
        rig.Player.IsTriggered(axis).Should().BeTrue();
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = bad });
        rig.Tick();
        rig.Player.IsTriggered(axis).Should().BeTrue("a broken reading is dropped: the axis keeps its last valid value");
        rig.Player.GetState(axis).Value.AsFloat().Should().Be(0.8f);
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = -0.8f });
        rig.Tick();
        rig.Player.GetState(axis).Value.AsFloat().Should().Be(-0.8f, "the next finite reading is taken as usual");
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0f });
        rig.Tick();
        rig.Player.IsTriggered(axis).Should().BeFalse("a real release still releases");
        rig.Player.WasCompleted(axis).Should().BeTrue();
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ABrokenFirstSample_EstablishesNoInput(float bad)
    {
        var axis = Make.Action("tester_axis", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_pedals", Make.Bind(axis, InputSource.ForDeviceControl("pedals", "gas"))));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        tester.SetControl(pedals, "gas", bad).Tick();
        tester.User.GetPhase(axis).Should().Be(TriggerPhase.Idle);
        tester.User.IsTriggered(axis).Should().BeFalse();

        using var rig = new Rig().Add(Make.Context("C", Make.Bind(axis, InputSource.ForJoyAxis(JoyAxis.LeftX))));
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = bad });
        rig.Tick();
        rig.Player.GetPhase(axis).Should().Be(TriggerPhase.Idle);
        rig.Player.GetState(axis).Value.AsFloat().Should().Be(0f);

        tester.SetControl(pedals, "gas", 0.6f).Tick();
        tester.User.GetPhase(axis).Should().Be(TriggerPhase.Triggered, "a later finite sample is taken as usual");
    }

    [Fact]
    public void ADisconnect_StillEndsTheInput_AfterABrokenSample()
    {
        var axis = Make.Action("tester_axis", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_pedals", Make.Bind(axis, InputSource.ForDeviceControl("pedals", "gas"))));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        tester.SetControl(pedals, "gas", 0.7f).Tick();
        tester.SetControl(pedals, "gas", float.NaN).Tick();
        tester.User.GetPhase(axis).Should().Be(TriggerPhase.Triggered);
        tester.RemoveDevice(pedals).Tick();
        tester.User.GetPhase(axis).Should().Be(TriggerPhase.Idle, "unplugging ends the input as before");
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ABrokenMovement_AddsNothing(float bad)
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(look, InputSource.ForMouseMotion())));
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(3f, 1f) });
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(bad, 2f) });
        rig.Tick();
        rig.Player.ReadVector2(look).Should().Be(new Vector2(3f, 1f), "the broken movement is dropped whole; the valid one counts");
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1f, 1f) });
        rig.Tick();
        rig.Player.ReadVector2(look).Should().Be(new Vector2(1f, 1f));

        var drag = Make.Action("drag", ActionValueKind.Axis2D);
        using var touch = new Rig().Add(Make.Context("T", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Drag))));
        touch.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10f, 10f) });
        touch.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Position = new Vector2(bad, 12f), Relative = new Vector2(bad, 2f) });
        touch.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Position = new Vector2(14f, 12f), Relative = new Vector2(4f, 2f) });
        touch.Tick();
        touch.Player.ReadVector2(drag).Should().Be(new Vector2(4f, 2f));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void APoseWithABrokenPart_IsDroppedWhole_AndKeepsItsLastValidSample(float bad)
    {
        var head = Make.Action("head", ActionValueKind.Pose3D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tracker", Make.Bind(head, InputSource.Pose("tracker", "head"))));
        var tracker = tester.AddDevice("tracker", "Test Tracker", "test-tracker");
        var tracked = TrackingFlags.Position | TrackingFlags.Rotation;
        tester.Host.SetDevicePose("tracker", tracker.Index, "head", new InputPose { Position = new Vector3(0f, 1.7f, 0f), Rotation = Quaternion.Identity, Tracking = tracked });
        tester.Tick();
        tester.Host.SetDevicePose("tracker", tracker.Index, "head", new InputPose { Position = new Vector3(bad, 1.6f, 0f), Rotation = Quaternion.Identity, Tracking = tracked });
        tester.Tick();
        tester.User.IsTriggered(head).Should().BeTrue("a broken sample is no loss of tracking");
        tester.User.Read(head).TryAsPose(out var read).Should().BeTrue();
        read.Position.Should().Be(new Vector3(0f, 1.7f, 0f), "the pose keeps its last valid sample");
        tester.Host.SetDevicePose("tracker", tracker.Index, "head", new InputPose { Position = new Vector3(0f, 1.5f, 0f), Rotation = Quaternion.Identity, Tracking = tracked });
        tester.Tick();
        tester.User.Read(head).TryAsPose(out read).Should().BeTrue();
        read.Position.Should().Be(new Vector3(0f, 1.5f, 0f));
        tester.Host.SetDevicePose("tracker", tracker.Index, "head", new InputPose { Position = new Vector3(bad, bad, bad), Tracking = TrackingFlags.None });
        tester.Tick();
        tester.User.IsTriggered(head).Should().BeFalse("lost tracking still ends it");
    }
}
