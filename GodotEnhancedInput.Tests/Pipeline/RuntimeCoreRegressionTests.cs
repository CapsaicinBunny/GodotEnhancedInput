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

    [Fact]
    public void AnActionsOwnPressedTrigger_DoesNotFire_WhenItsKeyHeldAllAlongIsShownAgain()
    {
        // Closing a menu with Esc must not also press Pause, whose Pressed trigger is the action's own.
        var pause = Make.Action("Pause");
        pause.Triggers.Add(new PressedTrigger());
        var close = Make.Action("Close");
        var game = Make.Context("Game", Make.Bind(pause, Key.Escape));
        var menu = Make.Context("Menu", Make.Bind(close, Key.Escape, new PressedTrigger()));
        using var rig = new Rig().Add(game, 0).Add(menu, 10);
        rig.Press(Key.Escape).Tick();
        rig.Player.WasTriggered(close).Should().BeTrue();
        rig.Player.ForceRemoveContext(menu);
        bool fired = false;
        for (int i = 0; i < 5; i++) fired |= rig.Tick().Player.WasTriggered(pause);
        fired.Should().BeFalse("Esc was held all along");

        // Let go and pressed again, it fires.
        rig.Release(Key.Escape).Tick().Press(Key.Escape).Tick();
        rig.Player.WasTriggered(pause).Should().BeTrue();
    }

    [Fact]
    public void AnActionsOwnPressedTrigger_DoesNotFire_WhenTheActionIsEnabledAgainWhileHeld()
    {
        var jump = Make.Action("Jump");
        jump.Triggers.Add(new PressedTrigger());
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick();
        rig.Player.WasTriggered(jump).Should().BeTrue();
        rig.Player.SetActionEnabled(jump, false);
        rig.Tick(3);
        rig.Player.SetActionEnabled(jump, true);
        bool fired = false;
        for (int i = 0; i < 5; i++) fired |= rig.Tick().Player.WasTriggered(jump);
        fired.Should().BeFalse("Space was held all along, as for a Pressed trigger on the binding");

        // Input that was never hidden is no input held all along: a press injected as the action comes back is a press.
        rig.Release(Key.Space).Tick();
        rig.Player.SetActionEnabled(jump, false);
        rig.Tick();
        rig.Player.SetActionEnabled(jump, true);
        rig.Player.InjectInput(jump, true);
        rig.Tick().Player.WasTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void AReleasedTrigger_ShownAgainWithItsInputBelowTheThreshold_SeesNoRelease()
    {
        var brake = Make.Action("Brake");
        var menuAxis = Make.Action("MenuAxis", ActionValueKind.Axis1D);
        var trigger = InputSource.ForJoyAxis(JoyAxis.TriggerLeft);
        var game = Make.Context("Game", Make.Bind(brake, trigger, new ReleasedTrigger()));
        var menu = Make.Context("Menu", Make.Bind(menuAxis, trigger));
        using var rig = new Rig().Add(game, 0).Add(menu, 10);
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = 0.2f, Device = 0 });
        rig.Tick();
        rig.Player.ForceRemoveContext(menu);
        var seen = ActionEvents.None;
        for (int i = 0; i < 5; i++) seen |= rig.Tick().Player.GetState(brake).Events;
        seen.Should().Be(ActionEvents.None, "the trigger rests at 0.2, below the 0.5 threshold: nothing was pressed or let go");
    }

    [Fact]
    public void APressedTriggerInAGroup_DoesNotFire_WhenItsKeyHeldAllAlongIsShownAgain()
    {
        var pause = Make.Action("Pause");
        var close = Make.Action("Close");
        var game = Make.Context("Game", Make.Bind(pause, Key.Escape, TriggerGroup.Of(TriggerGroupMode.Any, new PressedTrigger())));
        var menu = Make.Context("Menu", Make.Bind(close, Key.Escape, new PressedTrigger()));
        using var rig = new Rig().Add(game, 0).Add(menu, 10);
        rig.Press(Key.Escape).Tick();
        rig.Player.ForceRemoveContext(menu);
        bool fired = false;
        for (int i = 0; i < 5; i++) fired |= rig.Tick().Player.WasTriggered(pause);
        fired.Should().BeFalse("Esc was held all along, as for a Pressed trigger outside a group");
        rig.Release(Key.Escape).Tick().Press(Key.Escape).Tick();
        rig.Player.WasTriggered(pause).Should().BeTrue();
    }

    // A binding hidden by a menu that reads the same input, its input held through it, then shown again.
    private static bool FiresWhenShownAgain(InputTrigger trigger, ActionValueKind kind, InputSource source, params InputEventJoypadMotion[] held)
    {
        var act = Make.Action("Act", kind);
        var menuAction = Make.Action("MenuAction", kind);
        var game = Make.Context("Game", Make.Bind(act, source, trigger));
        var menu = Make.Context("Menu", Make.Bind(menuAction, source));
        using var rig = new Rig().Add(game, 0).Add(menu, 10);
        foreach (var motion in held) rig.Player.FeedEvent(motion);
        rig.Tick();
        rig.Player.ForceRemoveContext(menu);
        bool fired = false;
        for (int i = 0; i < 3; i++) fired |= rig.Tick().Player.WasTriggered(act);
        return fired;
    }

    [Fact]
    public void ARisingThreshold_AndADirectionOnce_DoNotFire_ForInputHeldAllAlong()
    {
        var pulled = new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = 0.9f, Device = 0 };
        FiresWhenShownAgain(new ThresholdTrigger { Threshold = 0.5f }, ActionValueKind.Axis1D, InputSource.ForJoyAxis(JoyAxis.TriggerLeft), pulled)
            .Should().BeFalse("the trigger was above the threshold all along: it never crossed it");
        var up = new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -1f, Device = 0 };
        FiresWhenShownAgain(new DirectionTrigger { Direction = Vector2.Up, OneShot = true }, ActionValueKind.Axis2D, InputSource.ForJoyStick(JoyStickSide.Left), up)
            .Should().BeFalse("the stick pointed up all along: it never entered the sector");
        // Not held through it, they fire as before.
        FiresWhenShownAgain(new ThresholdTrigger { Threshold = 0.5f, Direction = CrossingDirection.WhileAbove }, ActionValueKind.Axis1D,
            InputSource.ForJoyAxis(JoyAxis.TriggerLeft), pulled).Should().BeTrue("While Above fires for as long as it is above");
    }

    // A key held while a menu that reads it hides the binding, the menu closed, then the key held a little and let go:
    // whether the action ever triggered after the menu closed.
    private static bool FiresAfterKeyHeldAllAlong(InputTrigger trigger, int heldTicks = 3)
    {
        var act = Make.Action("Act");
        var menuAction = Make.Action("MenuAction");
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(act, Key.Space, trigger)), 0).Add(Make.Context("Menu", Make.Bind(menuAction, Key.Space)), 10);
        rig.Press(Key.Space).TickFor(1.0);
        rig.Player.ForceRemoveContext(rig.Player.GetContexts().Single(c => c.Name == "Menu"));
        bool fired = false;
        for (int i = 0; i < heldTicks; i++) fired |= rig.Tick().Player.WasTriggered(act);
        rig.Release(Key.Space);
        for (int i = 0; i < 3; i++) fired |= rig.Tick().Player.WasTriggered(act);
        return fired;
    }

    [Fact]
    public void TriggersWithAnEdgeOfTheirOwn_DoNotTakeAKeyHeldAllAlong_ForAFreshPress()
    {
        FiresAfterKeyHeldAllAlong(new TapTrigger { TapSeconds = 0.2f }).Should().BeFalse("the key was held a second before: letting it go is no tap");
        FiresAfterKeyHeldAllAlong(new TapTrigger { TapSeconds = 0.2f, Taps = 2 }).Should().BeFalse();
        FiresAfterKeyHeldAllAlong(new ToggleTrigger()).Should().BeFalse("no press: the toggle stays off");
        FiresAfterKeyHeldAllAlong(new BufferTrigger { BufferSeconds = 0.2f }).Should().BeFalse("no press to buffer");
        FiresAfterKeyHeldAllAlong(new ConditionTrigger { CheckAt = ConditionCheck.AtPress, Condition = new PredicateCondition { Evaluator = _ => true } }).Should().BeFalse("no press to check the condition at");
        // Pressed afresh after the menu, they fire as before.
        var act = Make.Action("Act");
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(act, Key.Space, new TapTrigger { TapSeconds = 0.2f })));
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.WasTriggered(act).Should().BeTrue();
    }

    // A macro: Q, then E within 0.3 s. Its binding reads no input of its own (InputSource.Nothing()).
    private static (Rig Rig, EnhancedInputAction Special, List<(ActionEvents Event, ulong Tick)> Seen) Macro()
    {
        var special = Make.Action("Special");
        var sequence = InputSequence.Chain(PressNode.Of(InputSource.ForKey(Key.Q)), new PressNode { Input = InputSource.ForKey(Key.E), MaxSeconds = 0.3f });
        var rig = new Rig().Add(Make.Context("C",
            Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(Make.Action("Move"), Key.W)));
        var seen = new List<(ActionEvents, ulong)>();
        rig.Player.Bind(special, Started | Ongoing | Triggered | Completed | Canceled, e => seen.Add((e.Event, rig.Player.TickCount)));
        rig.Tick();
        seen.Clear();
        return (rig, special, seen);
    }

    private static Rig PerformMacro(Rig rig) => rig.Press(Key.Q).Press(Key.E).Release(Key.Q).Release(Key.E);

    [Fact]
    public void AMacroPerformedTwiceInOneFrame_IsTwoActivations_AndStaysTriggeredToTheFrameEnd()
    {
        var (rig, special, seen) = Macro();
        using var _ = rig;
        PerformMacro(PerformMacro(rig)).Tick();
        seen.Select(e => e.Event).Should().Equal(new[] { Started, Ongoing, Triggered, Triggered },
            "the second performance is a new activation, raised as it completes; the action stays triggered in between");
        rig.Player.GetState(special).TriggerCount.Should().Be(2UL);
        rig.Player.IsTriggered(special).Should().BeTrue("a one-shot stays triggered to the frame end");
        rig.Player.HasBufferedTrigger(special, 1.0).Should().BeTrue();
        rig.Player.TryConsumeBufferedTrigger(special, 1.0).Should().BeTrue();
        rig.Player.TryConsumeBufferedTrigger(special, 1.0).Should().BeFalse("the buffer holds the latest activation, not a queue");
        seen.Clear();
        rig.Tick();
        seen.Select(e => e.Event).Should().Equal(Completed);
        rig.Player.GetState(special).TriggerCount.Should().Be(2UL);
    }

    [Fact]
    public void AMacroPerformedOnce_IsOneActivation_WhateverElseTheFrameEvaluates()
    {
        // Re-evaluation without a new activation (unrelated keys, the macro's own keys let go, a first step begun again
        // and not finished) raises nothing more and counts nothing more, and does not complete it before the frame ends.
        var (rig, special, seen) = Macro();
        using var _ = rig;
        PerformMacro(rig).Press(Key.W).Release(Key.W).Press(Key.Q).Tick();
        seen.Should().Equal((Started, 2UL), (Ongoing, 2UL), (Triggered, 2UL));
        rig.Player.GetState(special).TriggerCount.Should().Be(1UL);
        rig.Player.IsTriggered(special).Should().BeTrue();
        seen.Clear();
        rig.Release(Key.Q).TickFor(0.5);
        seen.Select(e => e.Event).Should().NotContain(Triggered, "the first step begun again was never finished");
        rig.Player.GetState(special).TriggerCount.Should().Be(1UL);
    }

    [Fact]
    public void AMacroPerformedInTwoFrames_CountsTheSameAsInOne()
    {
        var (oneFrame, special1, _) = Macro();
        var (twoFrames, special2, _) = Macro();
        using (oneFrame)
        using (twoFrames)
        {
            PerformMacro(PerformMacro(oneFrame)).Tick();
            PerformMacro(twoFrames).Tick();
            PerformMacro(twoFrames).Tick();
            oneFrame.Player.GetState(special1).TriggerCount.Should().Be(twoFrames.Player.GetState(special2).TriggerCount);
        }
    }

    [Fact]
    public void APressReleasePressInOneFrame_IsTwoActivations_AndTheSecondStaysTriggeredToTheFrameEnd()
    {
        var dash = Make.Action("Dash");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(dash, Key.Space, new PressedTrigger())));
        var seen = new List<ActionEvents>();
        rig.Player.Bind(dash, All, e => seen.Add(e.Event));
        rig.Press(Key.Space).Release(Key.Space).Press(Key.Space).Tick();
        seen.Should().Equal(Started, Triggered, Completed, Started, Triggered);
        rig.Player.GetState(dash).TriggerCount.Should().Be(2UL);
        rig.Player.IsTriggered(dash).Should().BeTrue();
        rig.Tick();
        seen.Should().EndWith(Completed);
        rig.Player.GetState(dash).TriggerCount.Should().Be(2UL);
    }
}
