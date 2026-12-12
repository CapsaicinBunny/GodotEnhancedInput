using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Regression tests for bugs found by the codebase audit: one test per fix.</summary>
[Collection("Godot")]
public class AuditRegressionTests
{
    private static InputEventKey Side(Key key, KeyLocation side, bool pressed)
        => new() { PhysicalKeycode = key, Keycode = key, Location = side, Pressed = pressed };

    [Fact]
    public void EitherSideKey_StaysHeld_WhileTheOtherSideIsDown()
    {
        var either = Make.Action("either");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(either, InputSource.ForKey(Key.Shift))));

        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Left, true));
        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Right, true));
        rig.Tick();
        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Left, false));
        rig.Tick();
        rig.Player.IsTriggered(either).Should().BeTrue("Right Shift is still held");
        rig.Player.WasCompleted(either).Should().BeFalse();

        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Right, false));
        rig.Tick();
        rig.Player.IsTriggered(either).Should().BeFalse("both sides are up");
    }

    [Fact]
    public void Validator_DoesNotCompareABindingWithItself()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        // Both keys unset: two keys of one source on the same channel.
        var context = Make.Context("C", Make.Bind(move, InputSource.ForKeyAxis1D(Key.None, Key.None)));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Rule == IssueRules.DuplicateInput);
    }

    [Fact]
    public void Validator_UnsetKeysOfTwoKeyAxes_DoNotOverlap()
    {
        var x = Make.Action("x", ActionValueKind.Axis1D);
        var y = Make.Action("y", ActionValueKind.Axis1D);
        var context = Make.Context("C",
            Make.Bind(x, InputSource.ForKeyAxis1D(Key.E, Key.None)),
            Make.Bind(y, InputSource.ForKeyAxis1D(Key.Q, Key.None)));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Rule == IssueRules.InputDrivesTwoActions);
    }

    [Fact]
    public void IconKey_UsesTheRawIndex()
    {
        InputPrompts.GetIconKey(InputSource.ForJoyButtonIndex((int)JoyButton.Y)).Should().Be("joy_y");
        InputPrompts.GetIconKey(InputSource.ForJoyAxisIndex((int)JoyAxis.TriggerRight)).Should().Be("joy_trigger_right");
        InputPrompts.GetIconKey(InputSource.ForJoyButtonIndex(40)).Should().BeEmpty("no standard glyph for button 40");
    }

    [Fact]
    public void StartInjecting_DuringATick_IsSeenByTheNextTick_EvenWhenStoppedBeforeIt()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(a, Key.A)));
        rig.Player.Bind(a, ActionEvents.Started, _ => rig.Player.StartInjecting(b, Vector3.Right));
        int triggered = 0;
        rig.Player.Bind(b, ActionEvents.Triggered, _ => triggered++);

        rig.Press(Key.A).Tick();
        rig.Player.StopInjecting(b);
        rig.Tick();
        triggered.Should().Be(1, "a press is seen once even when let go before the tick");
    }

    [Fact]
    public void CaptureTimeout_IsKnown_WhenTheCancelSignalFires()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        using var rig = new Rig().Add(context);
        bool? timedOutInHandler = null;
        rig.Player.RebindCaptureCanceled += _ => timedOutInHandler = rig.Player.LastCaptureTimedOut;
        rig.Player.StartCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.05 });
        rig.Tick(6);
        timedOutInHandler.Should().BeTrue();
    }

    [Fact]
    public void TriggeredTime_DoesNotHold_WhileTheActionIsOnlyOngoing()
    {
        var charge = Make.Action("charge");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f })));
        var quick = new TimeCondition { Action = charge, Measure = TimeMeasure.Triggered, MinSeconds = 0f, MaxSeconds = 0.2f };
        rig.Press(Key.C).Tick(3);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        quick.Evaluate(rig.Player).Should().BeFalse("it has not triggered yet");
    }

    [Fact]
    public void AllOfAndAnyOf_WithNullConditions_DoNotThrow()
    {
        using var rig = new Rig();
        new AllOfCondition { Conditions = null }.Evaluate(rig.Player).Should().BeFalse();
        new AnyOfCondition { Conditions = null }.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void IconSet_FallbackCycle_ReturnsNull()
    {
        var a = new PromptIconSet();
        var b = new PromptIconSet { Fallback = a };
        a.Fallback = b;
        a.GetIcon("joy_a").Should().BeNull();
        a.Fallback = a;
        a.GetIcon("joy_a").Should().BeNull();
    }

    [Fact]
    public void SourcePath_DeviceIndexTooBig_IsAFormatError()
    {
        InputSourcePath.TryParse("pad99999999999:a").Should().BeNull();
        FluentActions.Invoking(() => InputSourcePath.Parse("pad99999999999:a")).Should().Throw<System.FormatException>();
        InputSourcePath.Parse("pad1:a").Device.Should().Be(1);
    }

    [Fact]
    public void TouchLayout_BadValues_AreSkippedOrClamped()
    {
        var layout = TouchLayout.FromJson("""{"scale":-4,"opacity":"x","rects":{"jump":[0.1,"a",0.2,0.2],"fire":[0.5,0.5,null,0.1],"ok":[0.1,0.2,0.3,0.4]}}""");
        layout.Should().NotBeNull();
        layout.Scale.Should().Be(0.5f);
        layout.Opacity.Should().Be(1f);
        layout.Rects.Keys.Should().Equal("ok");
        TouchLayout.FromJson("not json").Should().BeNull();
        TouchLayout.FromJson(null).Should().BeNull();
    }

    [Fact]
    public void EyeTracker_DescribesTheHeadRotation()
    {
        var backend = new EyeTrackerBackend(null);
        backend.DescribeDevice(null).Controls.Select(c => c.Name).Should().Contain("head/rotation");
    }

    [Fact]
    public void CanceledTouch_CancelsItsPressure()
    {
        var press = Make.Action("press", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(press, InputSource.ForTouch(TouchChannel.Pressure, 0))));
        InputEndReason? reason = null;
        rig.Player.Bind(press, ActionEvents.Completed | ActionEvents.Canceled, e => reason = e.EndReason);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(5, 5) });
        rig.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Position = new Vector2(6, 6), Pressure = 0.7f });
        rig.Tick();
        rig.Player.IsTriggered(press).Should().BeTrue();
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Canceled = true, Position = new Vector2(6, 6) });
        rig.Tick();
        reason.Should().Be(InputEndReason.SystemCanceled);
    }
}
