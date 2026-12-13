using FluentAssertions;
using Godot;
using static GodotEnhancedInput.ActionEvents;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>Regressions found hunting the runtime evaluation core before the beta (one test per bug).</summary>
[Collection("Godot")]
public class RuntimeCoreRegressionTests
{
    [Fact]
    public void InjectedInput_OnABoundAction_NamesNoBinding_FromPressToRelease()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(jump, Key.J)));
        var seen = new List<(ActionEvents Event, ActionBinding Binding, SourceKey? Source)>();
        rig.Player.Bind(jump, Started | Triggered | Completed, e => seen.Add((e.Event, e.Binding, e.Source)));

        rig.Player.InjectInput(jump, true);
        rig.Tick();
        rig.Player.GetState(jump).SourceBinding.Should().BeNull("input injected from code has no binding");
        rig.Tick();

        seen.Select(s => s.Event).Should().Equal(Started, Triggered, Completed);
        seen.Should().OnlyContain(s => s.Binding == null && s.Source == null, "the idle Key J binding gave nothing");

        // The binding itself still names itself.
        seen.Clear();
        rig.Press(Key.J).Tick();
        rig.Release(Key.J).Tick();
        seen.Should().OnlyContain(s => s.Binding != null);
    }

    [Fact]
    public void RemovingAContext_KeepsTheBufferedPressOfAnActionStillBoundInAnotherActiveContext()
    {
        var jump = Make.Action("Jump");
        var swim = Make.Context("Swim", Make.Bind(jump, Key.J, new PressedTrigger()));
        var walk = Make.Context("Walk", Make.Bind(jump, Key.Space, new PressedTrigger()));
        using var rig = new Rig().Add(swim, 10).Add(walk, 0);

        // Removing Swim does not cut Jump off: it is still bound in Walk, so the press stays buffered.
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.ForceRemoveContext(swim);
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("Jump is still bound in Walk");

        // Removing the last context binding it cuts it off, as before.
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.ForceRemoveContext(walk);
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("nothing binds Jump any more");
    }

    [Fact]
    public void RemovingAnotherContext_WhileTheActionIsTriggeredFromALowerOne_KeepsItBuffered()
    {
        var jump = Make.Action("Jump");
        var swim = Make.Context("Swim", Make.Bind(jump, Key.J));
        var walk = Make.Context("Walk", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(swim, 10).Add(walk, 0);
        rig.Press(Key.Space).Tick();
        rig.Player.ForceRemoveContext(swim);
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Player.HasBufferedTrigger(jump, 0).Should().BeTrue("triggered now, from Walk, and never consumed");
    }

    [Fact]
    public void AOneShotStaysTriggeredToTheFrameEnd_WhenAnotherKeyOfTheFrameEvaluatesItAgain()
    {
        // A dash (Pressed + Cooldown: the cooldown has the action evaluated at every input event) pressed in the same frame
        // as a movement key: polling IsTriggered at the end of the frame must still see it.
        var dash = Make.Action("Dash");
        var move = Make.Action("Move");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(dash, Key.Space, new PressedTrigger(), new CooldownTrigger { CooldownSeconds = 1f }),
            Make.Bind(move, Key.W)));
        var seen = new List<(ActionEvents Event, ulong Tick)>();
        rig.Player.Bind(dash, All, e => seen.Add((e.Event, rig.Player.TickCount)));

        rig.Press(Key.Space).Press(Key.W).Tick();
        rig.Player.IsTriggered(dash).Should().BeTrue("a one-shot that fired at an event stays triggered until the frame ends");
        rig.Player.GetEvents(dash).Should().Be(Started | Triggered);
        rig.Tick();
        rig.Player.IsTriggered(dash).Should().BeFalse();
        seen.Should().Equal((Started, 1UL), (Triggered, 1UL), (Completed, 2UL));

        // Its own input let go within the frame still ends it there (a tap is seen whole in one frame).
        rig.Release(Key.Space).Release(Key.W).Tick(60);
        seen.Clear();
        rig.Press(Key.Space).Release(Key.Space).Press(Key.W).Tick();
        seen.Select(e => e.Event).Should().Equal(Started, Triggered, Completed);
    }

    [Fact]
    public void AOneShotChordStaysTriggeredToTheFrameEnd_WhenItsModifierActionIsEvaluatedAgainInTheFrame()
    {
        var shift = Make.Action("Shift");
        var jump = Make.Action("Jump");
        shift.ConsumeInput = false;
        var chord = new ConditionTrigger { Condition = new ActionHeldCondition { Action = shift } };
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(shift, Key.Shift), Make.Bind(shift, Key.Ctrl),
            Make.Bind(jump, Key.Space, new PressedTrigger(), chord)));
        rig.Press(Key.Shift).Tick();
        rig.Press(Key.Space).Press(Key.Ctrl).Tick();   // Ctrl is Shift's other binding: Jump is evaluated again
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Tick();
        rig.Player.WasCompleted(jump).Should().BeTrue();
    }

    [Fact]
    public void SwitchingToAContextThatBindsTheActionToo_KeepsItsBufferedPress()
    {
        var jump = Make.Action("Jump");
        var walk = Make.Context("Walk", Make.Bind(jump, Key.Space, new PressedTrigger()));
        var swim = Make.Context("Swim", Make.Bind(jump, Key.Space, new PressedTrigger()));
        using var rig = new Rig().Add(walk);

        // One change, Walk out and Swim in: Jump is bound at every step, so its press stays buffered.
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.ForceSwitchContext(walk, swim);
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("Jump is bound in Swim, which came in with the same change");

        // Restarting a context still cuts its actions off, as removing it does.
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.ForceSwitchContext(swim, swim);
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("a restart cuts the context's actions off");

        // A removal that takes effect before the other context comes in leaves the action unbound for a tick.
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.ForceRemoveContext(swim);
        rig.Tick();
        rig.Player.AddContext(walk);
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("nothing bound Jump for a tick");
    }

    [Fact]
    public void AUserSwitchingItsHold_ToAContextThatBindsTheActionToo_KeepsItsBufferedPress()
    {
        var jump = Make.Action("Jump");
        var walk = Make.Context("Walk", Make.Bind(jump, Key.Space, new PressedTrigger()));
        var swim = Make.Context("Swim", Make.Bind(jump, Key.Space, new PressedTrigger()));
        using var rig = new UserRig();
        var hold = rig.User.PushContext(walk);
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.Space, false));
        rig.Tick();
        rig.User.SwitchContext(hold, swim);
        rig.Tick();
        rig.User.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue();
    }
}
