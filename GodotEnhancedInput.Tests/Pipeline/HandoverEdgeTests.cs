using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Input handed back to an action below, still held (a chord above let go, a context above removed), comes back held
/// all along: no press edge, no one-shot (docs/concepts.md, Handing input over). A key that goes down only after the
/// binding is shown again is an ordinary press, also when it is in the same frame. Step 6 follow-ups, owner
/// decisions 1 and 3; both defects were also on bb8cf022.
/// </summary>
[Collection("Godot")]
public class HandoverEdgeTests
{
    [Fact]
    public void ChordAboveLetGo_GivesCtrlBackHeldAllAlong_WithoutAPressEdge()
    {
        var ctrl = Make.Action("ctrl");
        var save = Make.Action("save");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        rig.Press(Key.Ctrl).Tick();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.Pressed);
        rig.Tick();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.None);
        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(ctrl).Should().BeFalse();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.None, "taken away is not let go");
        rig.Release(Key.S).Tick();
        rig.Player.IsTriggered(ctrl).Should().BeTrue();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.None, "given back is not pressed: Ctrl was held all along");
    }

    [Fact]
    public void ContextAboveRemoved_GivesSpaceBackHeldAllAlong_WithoutAPressEdge()
    {
        var jump = Make.Action("jump");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("Menu", Make.Bind(confirm, InputSource.ForKey(Key.Space)));
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(jump, InputSource.ForKey(Key.Space))), 0)
            .Add(menu, 10);
        rig.Press(Key.Space).Tick(2);
        rig.Player.IsTriggered(jump).Should().BeFalse();
        rig.Player.ForceRemoveContext(menu);
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Player.GetState(jump).InputEdges.Should().Be(InputEdges.None, "Space was held all along");
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void ContextAboveRemoved_ThenAFreshPress_IsAPress(bool blocksLower, int ticksBetween)
    {
        var jump = Make.Action("jump");
        var tap = Make.Action("tap");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("Menu", Make.Bind(confirm, InputSource.ForKey(Key.Space)));
        menu.BlockLowerPriority = blocksLower;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(jump, InputSource.ForKey(Key.Space)), Make.Bind(tap, InputSource.ForKey(Key.Space), new PressedTrigger())), 0)
            .Add(menu, 10);
        int taps = 0;
        rig.Player.ActionEventRaised += e => { if (e.Action == tap && e.Event == ActionEvents.Triggered) taps++; };
        rig.Tick(2);
        rig.Player.ForceRemoveContext(menu);
        rig.Tick(ticksBetween);
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Player.GetState(jump).InputEdges.Should().Be(InputEdges.Pressed, "Space went down after the menu was gone");
        taps.Should().Be(1, "a fresh press fires a one-shot");
    }

    [Fact]
    public void ReleasedWhileTaken_ThenPressedAfterTheChordIsLetGo_IsAPress()
    {
        var ctrl = Make.Action("ctrl");
        var save = Make.Action("save");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        rig.Press(Key.Ctrl).Tick().Press(Key.S).Tick();
        rig.Release(Key.Ctrl).Tick().Release(Key.S).Tick();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.None);
        rig.Press(Key.Ctrl).Tick();
        rig.Player.GetState(ctrl).InputEdges.Should().Be(InputEdges.Pressed);
    }

    [Fact]
    public void AKeyGivenBackHeld_AndAnotherBindingPressedInTheSameStep_IsAPress()
    {
        // A blocking menu hides both of the action's bindings; it closes, and the event that next evaluates the action
        // presses K while Ctrl is still held: Ctrl was held all along, K is a real press, so the action's input is pressed.
        var use = Make.Action("use");
        var menu = Make.Context("Menu");
        menu.BlockLowerPriority = true;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(use, InputSource.ForKey(Key.Ctrl)), Make.Bind(use, InputSource.ForKey(Key.K))), 0)
            .Add(menu, 10);
        rig.Press(Key.Ctrl).Tick(2);
        rig.Player.IsTriggered(use).Should().BeFalse();
        rig.Player.ForceRemoveContext(menu);
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(use).Should().BeTrue();
        rig.Player.GetState(use).InputEdges.Should().Be(InputEdges.Pressed, "K went down in that very step");
    }

    [Fact]
    public void ABlockingMenuClosed_WithItsKeyHeld_GivesItBackHeldAllAlong()
    {
        var use = Make.Action("use");
        var menu = Make.Context("Menu");
        menu.BlockLowerPriority = true;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(use, InputSource.ForKey(Key.Ctrl)), Make.Bind(use, InputSource.ForKey(Key.K))), 0)
            .Add(menu, 10);
        rig.Press(Key.Ctrl).Tick(2);
        rig.Player.ForceRemoveContext(menu);
        rig.Tick();
        rig.Player.IsTriggered(use).Should().BeTrue();
        rig.Player.GetState(use).InputEdges.Should().Be(InputEdges.None, "Ctrl was held all along");
    }

    // Structured actions (#133): the same rule. On bb8cf022 a touch right after a blocking menu closed was a press; the
    // structured path then counted any input actuated when the binding was shown again as held all along.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ABlockingMenuClosed_ThenATouch_IsAPress(bool blocksLower, int ticksBetween)
    {
        var drag = EnhancedInputAction.Contact("drag");
        var point = EnhancedInputAction.Contact("point");
        var menu = Make.Context("Menu", Make.Bind(point, InputSource.ForTouch(TouchChannel.Contact)));
        menu.BlockLowerPriority = blocksLower;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Contact))), 0)
            .Add(menu, 10);
        rig.Tick(2);
        rig.Player.ForceRemoveContext(menu);
        rig.Tick(ticksBetween);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(5f, 5f) });
        rig.Tick();
        rig.Player.IsTriggered(drag).Should().BeTrue();
        rig.Player.GetState(drag).InputEdges.Should().Be(InputEdges.Pressed, "the finger went down after the menu was gone");
    }

    [Fact]
    public void ABlockingMenuClosed_WithAFingerHeld_GivesItBackHeldAllAlong()
    {
        var drag = EnhancedInputAction.Contact("drag");
        var menu = Make.Context("Menu");
        menu.BlockLowerPriority = true;
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Contact))), 0)
            .Add(menu, 10);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(5f, 5f) });
        rig.Tick(2);
        rig.Player.ForceRemoveContext(menu);
        rig.Tick();
        rig.Player.IsTriggered(drag).Should().BeTrue();
        rig.Player.GetState(drag).InputEdges.Should().Be(InputEdges.None, "the finger was down all along");
    }

    private sealed class Steps(EnhancedInputAction action, List<string> into) : IStepObserver
    {
        public void StepEvaluated(InputPlayer player, ulong tick, ProfiledStepKind kind, double secondsIntoTick)
            => into.Add($"{kind} {player.SnapshotOf(action).Phase} {player.SnapshotOf(action).Events}");
    }

    [Fact]
    public void GivenBackAtTheStepBeforeAnEvent_TheEventStillHappensInItsOwnStep()
    {
        // The action reads another action, so it is evaluated in the step before each event, under the input as it was
        // before the event; there it gets Space back held all along. Asking whether Space was held before must not
        // change the view of the input that step and the event after it read: the release is the next step's event.
        ulong now = 1_000_000;
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("Menu", Make.Bind(confirm, InputSource.ForKey(Key.Space)));
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(shift, InputSource.ForKey(Key.Shift)), Make.Bind(dash, InputSource.ForKey(Key.Space)).When(ActionHeldCondition.Of(shift))), 0)
            .Add(menu, 10);
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        rig.Tick();
        now += 2_000;
        rig.Press(Key.Space);
        now += 14_667;
        rig.Tick(2);
        rig.Player.IsTriggered(confirm).Should().BeTrue();
        rig.Player.ForceRemoveContext(menu);
        var steps = new List<string>();
        rig.Player.StepObserver = new Steps(dash, steps);
        now += 4_000;
        rig.Release(Key.Space);
        now += 12_667;
        rig.Tick();
        rig.Player.StepObserver = null;
        steps.Count.Should().Be(3, string.Join(" | ", steps));
        steps[0].Should().StartWith("BeforeEvent", string.Join(" | ", steps));
        steps[1].Should().StartWith("Event Idle", "Space is let go at the event: " + string.Join(" | ", steps));
        steps[2].Should().StartWith("Frame");
    }
}
