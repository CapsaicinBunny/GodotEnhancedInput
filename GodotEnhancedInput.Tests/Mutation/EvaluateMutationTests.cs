using FluentAssertions;
using Godot;
using static GodotEnhancedInput.ActionEvents;

namespace GodotEnhancedInput.Tests.Mutation;

/// <summary>
/// One action's evaluation (InputPlayer.Evaluate.cs; EVT-1, EVT-2, API-4): cases that no other test pinned, found by
/// mutation testing. Each test names the source change it kills.
/// </summary>
[Collection("Godot")]
public class EvaluateMutationTests
{
    // Kills: the strongest firing binding chosen with >= (a tie goes to the binding listed last), and LastChangeTime
    // stamped when the value did not change instead of when it did.
    [Fact]
    public void ASecondKeyOnAHeldAction_MovesNeitherItsSourceNorItsChangeTime()
    {
        var action = Make.Action("a");
        var first = Make.Bind(action, Key.A);
        var second = Make.Bind(action, Key.B);
        using var rig = new Rig().Add(Make.Context("C", first, second));
        rig.Tick(3);

        rig.Press(Key.B).Tick();
        rig.Player.GetState(action).SourceBinding.Should().BeSameAs(second);
        double pressedAt = rig.Player.GetSample(action).Timestamp;

        rig.Press(Key.A).Tick();
        rig.Player.GetState(action).SourceBinding.Should().BeSameAs(first, "of equal bindings, the one listed first is the source");
        rig.Player.GetSample(action).Timestamp.Should().Be(pressedAt, "the value is still 1: it has not changed since the first press");

        rig.Release(Key.A).Tick();
        rig.Player.GetState(action).SourceBinding.Should().BeSameAs(second, "the key still held");
        rig.Release(Key.B).Tick();
        rig.Player.GetSample(action).Timestamp.Should().BeGreaterThan(pressedAt, "the release changed the value");
    }

    // Kills: no ResetMemories for the action's own triggers when a cut-off leaves it without input (only the bindings'
    // memories were reset, so an action-level release or tap trigger fired on the cut).
    [Theory]
    [InlineData("released")]
    [InlineData("tap")]
    public void ACutOff_NeverFiresTheActionsOwnReleaseTriggers(string trigger)
    {
        var action = Make.Action("a");
        action.Triggers.Add(trigger == "tap" ? new TapTrigger() : new ReleasedTrigger());
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(action, Key.Space)));
        rig.Press(Key.Space).Tick(2);
        rig.Player.GetPhase(action).Should().Be(TriggerPhase.Ongoing);

        rig.Player.ClearRawInput(InputEndReason.FocusLost);
        rig.Tick();
        rig.Player.GetEvents(action).Should().Be(Canceled, "the key was taken away, not let go");
        rig.Player.GetState(action).EndReason.Should().Be(InputEndReason.FocusLost);
        rig.Player.GetState(action).TriggerCount.Should().Be(0UL);
    }

    // Kills: the action not kept Ongoing while a binding's own trigger is (its hold under way) and the action's triggers
    // see nothing yet.
    [Fact]
    public void ABindingsHoldUnderWay_KeepsTheActionOngoing_ThroughItsOwnTriggers()
    {
        var action = Make.Action("a");
        action.Triggers.Add(new PressedTrigger());
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(action, Key.Space, new HoldTrigger { HoldSeconds = 0.1f })));

        rig.Press(Key.Space).Tick();
        rig.Player.GetEvents(action).Should().Be(Started | Ongoing);
        rig.Release(Key.Space).Tick();
        rig.Player.GetEvents(action).Should().Be(Canceled, "let go before the hold completed");

        rig.Press(Key.Space).TickFor(0.2);
        rig.Player.GetState(action).TriggerCount.Should().Be(1UL, "the completed hold presses the action once");
    }

    // Kills: a tracked action that loses its tracked binding (while another binding still evaluates) ends as released
    // instead of with TrackingLost.
    [Fact]
    public void ATrackedActionLosingItsTrackedBinding_EndsCutWithTrackingLost()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis3D);
        aim.Evaluation = ActionEvaluation.Tracked;
        var pose = Make.Context("pose", Make.Bind(aim, InputSource.ForVirtual("p")));
        using var rig = new Rig().Add(pose).Add(Make.Context("keys", Make.Bind(aim, Key.T)));
        rig.Player.Raw.MarkTracked(SourceKey.ForVirtual("p"));
        rig.Player.SetVirtualControl("p", Vector3.Zero);   // tracked at the origin
        rig.Tick(2);
        rig.Player.IsTriggered(aim).Should().BeTrue();

        rig.Player.ForceRemoveContext(pose);
        rig.Tick();
        rig.Player.GetEvents(aim).Should().Be(Canceled);
        rig.Player.GetState(aim).EndReason.Should().Be(InputEndReason.TrackingLost);
        rig.Player.GetState(aim).IsTracked.Should().BeFalse();
    }

    // Kills: InjectionJustEnded without its "never bound" condition: an injection that ends in the tick the action's
    // bindings go away would count as a release.
    [Fact]
    public void AnInjectionEndingAsTheBindingsGoAway_IsACut()
    {
        var action = Make.Action("a");
        var context = Make.Context("C", Make.Bind(action, Key.Space));
        using var rig = new Rig().Add(context);
        rig.Tick();
        rig.Player.InjectInput(action, true);
        rig.Tick();
        rig.Player.IsTriggered(action).Should().BeTrue();

        rig.Player.ForceRemoveContext(context);
        rig.Tick();
        rig.Player.GetEvents(action).Should().Be(Canceled);
        rig.Player.GetState(action).EndReason.Should().Be(InputEndReason.ContextRemoved);
    }

    // Kills: FinishWithoutInput forgetting a buffered press even with KeepBufferedWhenCanceled (the action disabled or
    // blocked while held goes idle without any input left).
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHeldPressTakenAway_IsKeptForBuffering_OnlyWhenTheActionSaysSo(bool block, bool keep)
    {
        var jump = Make.Action("jump");
        jump.KeepBufferedWhenCanceled = keep;
        var menu = Make.Context("menu");
        menu.BlockLowerPriority = true;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick();
        rig.Player.GetState(jump).TriggerCount.Should().Be(1UL);

        if (block) rig.Add(menu, 10);
        else rig.Player.SetActionEnabled(jump, false);
        rig.Tick();
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.Blocked);
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().Be(keep);
    }

    // Kills: Accumulate for rotations keeping the smaller rotation (Strongest), and composing them in reverse order (Sum).
    [Theory]
    [InlineData(ValueAccumulation.Strongest, false)]
    [InlineData(ValueAccumulation.Strongest, true)]
    [InlineData(ValueAccumulation.Sum, false)]
    [InlineData(ValueAccumulation.Sum, true)]
    public void TwoRotationBindings_GiveTheLargerRotation_OrComposeInTheirOrder(ValueAccumulation mode, bool largerFirst)
    {
        var aim = EnhancedInputAction.Rotation("aim");
        aim.Accumulation = mode;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("first")), Make.Bind(aim, InputSource.ForVirtual("second"))));
        var smaller = new Quaternion(Vector3.Up, Mathf.DegToRad(30f));
        var larger = new Quaternion(Vector3.Right, Mathf.DegToRad(90f));
        var (first, second) = largerFirst ? (larger, smaller) : (smaller, larger);
        rig.Player.SetVirtualControl("first", first);
        rig.Player.SetVirtualControl("second", second);
        rig.Tick();

        var expected = mode == ValueAccumulation.Sum ? first * second : larger;
        var value = rig.Player.GetValue(aim).AsQuaternion();
        Mathf.Abs(value.Dot(expected)).Should().BeGreaterThan(0.9999f, $"{value} should be {expected}");
        if (mode == ValueAccumulation.Sum)
            Mathf.Abs(value.Dot(second * first)).Should().BeLessThan(0.99f, "the other order is another rotation");
    }
}
