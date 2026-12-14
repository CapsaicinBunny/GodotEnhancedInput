using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// What a consuming binding on any device or finger claims is the device or finger its reading takes, decided once by
/// the source's own reading code (InputSource.ReadingDevice), never by a second selection of the claim's own (owner
/// decision 3, Step 6 follow-ups). Each source keeps its established selection: buttons, axes and sticks the strongest
/// (of equals, the lowest-numbered pad); a touch position the lowest-numbered finger down; a touch contact its finger
/// until lifted (or, with Latest, the newest); a pose or ray the device it follows while that has its first part. When a
/// claim moves away, input still held below resumes as held all along: no press is made of it. Expectations are written
/// from those rules.
/// </summary>
[Collection("Godot")]
public class ConsumptionSelectionTests(EngineFixture fixture)
{
    private static InputEventJoypadButton Pad(int device, JoyButton button, bool pressed) => new() { Device = device, ButtonIndex = button, Pressed = pressed };

    private static InputEventJoypadMotion Axis(int device, JoyAxis axis, float value) => new() { Device = device, Axis = axis, AxisValue = value };

    private static InputEventScreenTouch Finger(int index, bool pressed, float x = 10f) => new() { Index = index, Pressed = pressed, Position = new Vector2(x, 10f) };

    private static List<ActionEvents> Record(Rig rig, EnhancedInputAction action)
    {
        var log = new List<ActionEvents>();
        rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled, e => log.Add(e.Event));
        return log;
    }

    [Fact]
    public void AnyPadButtons_OnATie_TheLowestNumberedPadIsReadAndClaimed_AndThePadLeftBelowResumesAsHeldAllAlong()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        var lowerPress = Make.Action("lower press");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A)),
                Make.Bind(lowerPress, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger())), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A))), 10);
        var pressLog = Record(rig, lowerPress);

        rig.Player.FeedEvent(Pad(1, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeFalse("pad 1, the only one pressed, is what the reading above takes");

        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeTrue("equal buttons: the reading above takes pad 0, the lowest-numbered, so pad 1 is free below");
        rig.Player.IsTriggered(lowerPress).Should().BeFalse("pad 1 was held all along, not pressed now");

        rig.Player.FeedEvent(Pad(0, JoyButton.A, false));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeFalse("the reading above takes pad 1 again");
        rig.Player.GetState(lower).EndReason.Should().Be(InputEndReason.Blocked, "pad 1 was taken away, not let go");

        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeTrue("the claim moved back to pad 0: pad 1, still held, resumes without a fresh press");
        rig.Player.IsTriggered(lowerPress).Should().BeFalse();
        pressLog.Should().NotContain(ActionEvents.Triggered, "no handover ever made a press of pad 1");
    }

    [Fact]
    public void AnyPadHalfAxis_ClaimsOnlyThePadItsReadingTakes_EvenWhenThatPadIsOnTheOtherSide()
    {
        var upper = Make.Action("upper", ActionValueKind.Axis1D);
        var lower = Make.Action("lower", ActionValueKind.Axis1D);
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyAxis(JoyAxis.TriggerRight, 1))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyAxis(JoyAxis.LeftX, range: JoyAxisRange.Positive))), 10);
        var lowerOnX = Make.Action("lower x", ActionValueKind.Axis1D);
        rig.Player.AddContext(Make.Context("Lower x", Make.Bind(lowerOnX, InputSource.ForJoyAxis(JoyAxis.LeftX, 1, JoyAxisRange.Positive))), 1);

        rig.Player.FeedEvent(Axis(0, JoyAxis.LeftX, -0.9f));
        rig.Player.FeedEvent(Axis(1, JoyAxis.LeftX, 0.5f));
        rig.Tick();
        rig.Player.GetValue(upper).AsFloat().Should().Be(0f, "the reading takes pad 0, pushed furthest, which points the other way");
        rig.Player.GetValue(lowerOnX).AsFloat().Should().BeApproximately(0.5f, 1e-4f,
            "pad 1 is not what the reading above takes, so it is not claimed, though it points the claimed way");

        rig.Player.FeedEvent(Axis(0, JoyAxis.LeftX, 0f));
        rig.Tick();
        rig.Player.GetValue(upper).AsFloat().Should().BeApproximately(0.5f, 1e-4f, "now pad 1 is the strongest");
        rig.Player.GetValue(lowerOnX).AsFloat().Should().Be(0f, "and the reading above takes it");
    }

    [Fact]
    public void AnyPadSticks_OnATie_TheLowestNumberedPadIsReadAndClaimed()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis2D);
        var look0 = Make.Action("look 0", ActionValueKind.Axis2D);
        var look1 = Make.Action("look 1", ActionValueKind.Axis2D);
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(look0, InputSource.ForJoyStick(JoyStickSide.Left, 0)), Make.Bind(look1, InputSource.ForJoyStick(JoyStickSide.Left, 1))), 0)
            .Add(Make.Context("Vehicle", Make.Bind(steer, InputSource.ForJoyStick(JoyStickSide.Left))), 10);

        rig.Player.FeedEvent(Axis(1, JoyAxis.LeftX, 0.6f));
        rig.Player.FeedEvent(Axis(0, JoyAxis.LeftY, 0.6f));
        rig.Tick();
        rig.Player.GetValue(steer).AsVector2().Y.Should().BeApproximately(0.6f, 1e-4f, "equal sticks: the reading takes pad 0");
        rig.Player.GetValue(look0).AsVector2().Should().Be(Vector2.Zero, "pad 0's stick is what the reading above takes");
        rig.Player.GetValue(look1).AsVector2().X.Should().BeApproximately(0.6f, 1e-4f, "pad 1's stick is not, though it moved first");
    }

    [Fact]
    public void AnyFingerPosition_ClaimsTheLowestNumberedFingerDown_AsItsReadingTakes()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        var at0 = Make.Action("at 0", ActionValueKind.Axis2D);
        var at1 = Make.Action("at 1", ActionValueKind.Axis2D);
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(at0, InputSource.ForTouch(TouchChannel.Position, finger: 0)), Make.Bind(at1, InputSource.ForTouch(TouchChannel.Position, finger: 1))), 0)
            .Add(Make.Context("Hud", Make.Bind(aim, InputSource.ForTouch(TouchChannel.Position))), 10);

        rig.Player.FeedEvent(Finger(1, true, 50f));
        rig.Tick();
        rig.Player.GetValue(at1).AsVector2().Should().Be(Vector2.Zero, "finger 1, the only one down, is what the position above reads");
        rig.Player.FeedEvent(Finger(0, true, 20f));
        rig.Tick();
        rig.Player.GetValue(aim).AsVector2().X.Should().Be(20f, "the reading takes the lowest-numbered finger down");
        rig.Player.GetValue(at0).AsVector2().Should().Be(Vector2.Zero, "so finger 0 is claimed");
        rig.Player.GetValue(at1).AsVector2().X.Should().Be(50f, "and finger 1, still down, resumes below");
    }

    [Theory]
    [InlineData(ContactSelection.LockedUntilRelease)]
    [InlineData(ContactSelection.Latest)]
    public void AnyFingerContact_ClaimsTheFingerItsReadingFollows_InEitherArrivalOrder(ContactSelection selection)
    {
        var drag = EnhancedInputAction.Contact("drag");
        var tap0 = Make.Action("tap 0");
        var tap1 = Make.Action("tap 1");
        var contact = InputSource.ForTouch(TouchChannel.Contact);
        contact.ContactSelection = selection;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(tap0, InputSource.ForTouch(TouchChannel.Pressed, finger: 0)), Make.Bind(tap1, InputSource.ForTouch(TouchChannel.Pressed, finger: 1))), 0)
            .Add(Make.Context("Hud", Make.Bind(drag, contact)), 10);

        // Finger 1 first, then finger 0: the contact follows finger 1 (locked), or moves to finger 0, the newest (Latest).
        rig.Player.FeedEvent(Finger(1, true, 50f));
        rig.Tick();
        rig.Player.IsTriggered(tap1).Should().BeFalse("the contact above follows finger 1");
        rig.Player.FeedEvent(Finger(0, true, 20f));
        rig.Tick(2);   // Latest hands over at the frame after the newer finger comes down
        int followed = rig.Player.GetValue(drag).Sample.SourceId;
        followed.Should().Be(selection == ContactSelection.Latest ? 0 : 1);
        rig.Player.IsTriggered(followed == 0 ? tap0 : tap1).Should().BeFalse("the finger the contact follows is claimed");
        rig.Player.IsTriggered(followed == 0 ? tap1 : tap0).Should().BeTrue("the other finger, though down, is not what the contact reads");

        // The followed finger is lifted: the contact takes the other one, which is cut below (taken, not let go).
        rig.Player.FeedEvent(Finger(followed, false, 20f));
        rig.Tick(2);
        int next = 1 - followed;
        rig.Player.GetValue(drag).Sample.SourceId.Should().Be(next);
        rig.Player.IsTriggered(next == 0 ? tap0 : tap1).Should().BeFalse("the contact above now follows it");
        rig.Player.GetState(next == 0 ? tap0 : tap1).EndReason.Should().Be(InputEndReason.Blocked);
    }

    // Two controllers giving the "aim" pose.
    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, InputPose value) => SetPose("ctl", device, "aim", value);
    }

    private static InputPose Tracked(float x) => new()
    {
        Position = new Vector3(x, 0f, 0f),
        Rotation = Quaternion.Identity,
        Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
    };

    private static InputPose Lost => new() { Tracking = TrackingFlags.None };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnyDevicePoseOrRay_ClaimsTheDeviceItFollows_AndAnotherDeviceTrackedLaterDoesNotTakeIt(bool ray)
    {
        var upper = ray ? EnhancedInputAction.Ray("point") : EnhancedInputAction.Pose("hand");
        var left = EnhancedInputAction.Pose("left");
        var right = EnhancedInputAction.Pose("right");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("Below", Make.Bind(left, InputSource.Pose("ctl", "aim", 0)), Make.Bind(right, InputSource.Pose("ctl", "aim", 1))), 0);
            player.AddContext(Make.Context("Above", Make.Bind(upper, ray ? InputSource.Ray("ctl", "aim") : InputSource.Pose("ctl", "aim"))), 10);
            system.AddBackend(backend);

            // The right controller is tracked first: the reading above follows it.
            backend.Pose(1, Tracked(1f));
            system.Tick(Rig.Dt);
            player.GetValue(upper).Sample.SourceId.Should().Be(1);
            player.IsTriggered(right).Should().BeFalse("the controller the reading above follows is claimed");

            // The left one comes in: the reading keeps the right one, so the left one is free below.
            backend.Pose(0, Tracked(-1f));
            backend.Pose(1, Tracked(1f));
            system.Tick(Rig.Dt);
            player.GetValue(upper).Sample.SourceId.Should().Be(1, "a device tracked later never takes over a followed one");
            player.IsTriggered(left).Should().BeTrue("the left controller is not what the reading above reads");
            player.IsTriggered(right).Should().BeFalse();

            // The right one is lost: the reading moves to the left one, which is taken from below.
            backend.Pose(1, Lost);
            backend.Pose(0, Tracked(-1f));
            system.Tick(Rig.Dt);
            player.GetValue(upper).Sample.SourceId.Should().Be(0);
            player.IsTriggered(left).Should().BeFalse("the reading above follows the left controller now");
            player.GetState(left).EndReason.Should().Be(InputEndReason.Blocked);
        }
        finally { system.Free(); }
    }
}
