using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A consuming binding whose claim reads input that changes without an event of its own (mouse motion, a touch drag)
/// starts and stops claiming at the frame, not at an event: the context below loses the input at the frame the mouse
/// moves and gets it back, as held all along, at the frame it stops (InputPlayer.Consumption.cs, Claimant.Frame: with such
/// a claim, an action hidden from below is evaluated at every frame). A touch drag is in use while its finger is down, so its claim follows the finger's
/// events. Step 6 follow-ups, owner decision 9.
/// </summary>
[Collection("Godot")]
public class FrameClaimTests
{
    private static List<string> Record(Rig rig, EnhancedInputAction action)
    {
        var log = new List<string>();
        rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => log.Add(e.EndReason is { } reason ? $"{e.Event} {reason}" : e.Event.ToString()));
        return log;
    }

    [Fact]
    public void ShiftDragToPanAbove_TakesShiftFromBelowWhileTheMouseMoves_AndGivesItBackHeldAllAlong()
    {
        var pan = Make.Action("pan", ActionValueKind.Axis2D);
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var shift = Make.Action("shift");
        var shiftPress = Make.Action("shift press");
        using var rig = new Rig()
            .Add(Make.Context("Below", Make.Bind(look, InputSource.ForMouseMotion()), Make.Bind(shift, InputSource.ForKey(Key.Shift)),
                Make.Bind(shiftPress, InputSource.ForKey(Key.Shift), new PressedTrigger())), 0)
            .Add(Make.Context("Above", Make.Bind(pan, InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Shift), InputSource.ForMouseMotion()))), 10);
        var shiftLog = Record(rig, shift);
        var pressLog = Record(rig, shiftPress);

        rig.Press(Key.Shift).Tick();
        rig.Player.IsTriggered(shift).Should().BeTrue("the mouse is still: the pan above uses nothing");
        rig.Tick(3);   // settled: nothing changes from frame to frame

        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(6, 0) });
        rig.Tick();
        rig.Player.IsTriggered(pan).Should().BeTrue();
        rig.Player.IsTriggered(shift).Should().BeFalse("the pan above takes Shift at the frame the mouse moves");
        rig.Player.GetState(shift).EndReason.Should().Be(InputEndReason.Blocked);
        rig.Player.GetValue(look).IsNonZero.Should().BeFalse("and the motion");

        rig.Tick();
        rig.Player.IsTriggered(pan).Should().BeFalse("the mouse stopped");
        rig.Player.IsTriggered(shift).Should().BeTrue("Shift, held all along, is back below without a fresh press");
        rig.Tick(3);
        rig.Player.IsTriggered(shift).Should().BeTrue();
        rig.Release(Key.Shift).Tick();

        shiftLog.Where(e => e != "Triggered").Should().Equal(new[] { "Started", "Canceled Blocked", "Started", "Completed Released" }, string.Join(", ", shiftLog));
        pressLog.Count(e => e == "Triggered").Should().Be(1, "only the real press fired the one-shot: " + string.Join(", ", pressLog));
    }

    [Fact]
    public void CtrlDragAbove_TakesCtrlFromBelowWhileItsFingerIsDown_AndGivesItBackHeldAllAlong()
    {
        var scroll = Make.Action("scroll", ActionValueKind.Axis2D);
        var ctrl = Make.Action("ctrl");
        using var rig = new Rig()
            .Add(Make.Context("Below", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl))), 0)
            .Add(Make.Context("Above", Make.Bind(scroll, InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl), InputSource.ForTouch(TouchChannel.Drag)))), 10);
        var ctrlLog = Record(rig, ctrl);

        rig.Press(Key.Ctrl).Tick(3);
        rig.Player.IsTriggered(ctrl).Should().BeTrue("no finger is down: the drag above uses nothing");

        // A touch drag is in use while its finger is down (a contact's channels belong to it until it lifts), so the
        // finger touching down takes Ctrl, at that event; dragging keeps it.
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        rig.Player.IsTriggered(ctrl).Should().BeFalse("the finger is down: the drag above has Ctrl");
        rig.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Position = new Vector2(18, 10), Relative = new Vector2(8, 0) });
        rig.Tick();
        rig.Player.IsTriggered(scroll).Should().BeTrue();
        rig.Player.IsTriggered(ctrl).Should().BeFalse();
        rig.Tick(3);
        rig.Player.IsTriggered(ctrl).Should().BeFalse("still down, resting");

        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = new Vector2(18, 10) });
        rig.Tick();
        rig.Player.IsTriggered(ctrl).Should().BeTrue("the finger lifted: Ctrl, held all along, is back below");
        rig.Release(Key.Ctrl).Tick();

        ctrlLog.Where(e => e != "Triggered").Should().Equal(new[] { "Started", "Canceled Blocked", "Started", "Completed Released" }, string.Join(", ", ctrlLog));
    }
}
