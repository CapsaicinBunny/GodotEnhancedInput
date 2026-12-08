using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SEQ: how strictly a macro's steps on actions must come in order:
/// <see cref="InputSequence.StrictOrder"/>, <see cref="InputSequence.ToleranceSeconds"/>,
/// <see cref="InputSequence.RestartWithLatePress"/>, a Press step's <see cref="ActionStepMoment.AnyOf"/> moment and
/// <see cref="ActionEventCondition"/>; and that a macro saved before them loads and behaves as it did.
/// </summary>
[Collection("Godot")]
public class SequenceOrderTests
{
    private sealed class Kit
    {
        public readonly EnhancedInputAction A = Make.Action("a"), B = Make.Action("b"), C = Make.Action("c");
        public readonly EnhancedInputAction Special = Make.Action("special");

        /// <summary>a, b and c on J, K and L, fired once per press; c is a hold of 0.2 s when asked.</summary>
        public ActionBinding[] Bindings(bool holdC = false) => new[]
        {
            Make.Bind(A, Key.J, new PressedTrigger()), Make.Bind(B, Key.K, new PressedTrigger()),
            holdC ? Make.Bind(C, Key.L, new HoldTrigger { HoldSeconds = 0.2f }) : Make.Bind(C, Key.L, new PressedTrigger()),
        };

        public Rig Rig(InputSequence sequence, bool holdC = false)
            => new Rig().Add(Make.Context("C", new[] { Make.Bind(Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }) }
                .Concat(Bindings(holdC)).ToArray()));
    }

    private static void Tap(Rig rig, Key key, int after = 3) => rig.Press(key).Tick().Release(key).Tick(after);

    private static InputSequence Chain(params EnhancedInputAction[] actions)
        => InputSequence.Chain(actions.Select(a => (SequenceNode)PressNode.Of(a)).ToArray());

    // ------------------------------------------------------------------
    //  Strict Order
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictOrder_AStepsActionOutOfTurn_StartsTheRunOver(bool strict)
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B, kit.C);
        sequence.StrictOrder = strict;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J);
        Tap(rig, Key.L);   // c, out of turn
        Tap(rig, Key.K);
        rig.Press(Key.L).Tick();
        rig.Player.IsTriggered(kit.Special).Should().Be(!strict, strict ? "the stray c broke the run" : "a stray press is ignored");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictOrder_AFirstStepOutOfTurn_BeginsTheNewRun(bool strict)
    {
        // a, a again 0.4 s later, b 0.4 s after that, with b due within 0.5 s of the step before it.
        var kit = new Kit();
        var sequence = InputSequence.Chain(PressNode.Of(kit.A), new PressNode { Source = StepSource.Action, Action = kit.B, MaxSeconds = 0.5f });
        sequence.StrictOrder = strict;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J, 23);
        Tap(rig, Key.J, 23);
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(kit.Special).Should().Be(strict, strict ? "the second a restarted the run, so b is in time" : "the first a's run timed out");
    }

    [Fact]
    public void StrictOrder_TheStepWaitedFor_AndItsActionAreNotStrays()
    {
        // a, a, b: the second step is on a too, so pressing a while it is waited for is that step, not a stray.
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.A, kit.B);
        sequence.StrictOrder = true;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J);
        Tap(rig, Key.J);
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeTrue();
    }

    [Fact]
    public void StrictOrder_BreaksOutOfTurn_ForTheTestView()
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B, kit.C);
        sequence.StrictOrder = true;
        var breaks = new List<SequenceBreak>();
        sequence.Stepped += (_, run) => breaks.Add(run.LastBreak);
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J);
        Tap(rig, Key.L);
        breaks.Should().Contain(SequenceBreak.OutOfTurn);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.1f)]
    public void StrictOrder_StepActionsWithoutTriggers_CountOncePerPress(float tolerance)
    {
        // An action with no triggers is triggered at every step it is held, the frame's own step included: a step on
        // Triggered counts the press once, and its later steps are not strays.
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B, kit.C);
        sequence.StrictOrder = true;
        sequence.ToleranceSeconds = tolerance;
        var breaks = new List<SequenceBreak>();
        sequence.Stepped += (_, run) =>
        {
            if (run.LastBreak != SequenceBreak.None) breaks.Add(run.LastBreak);
            run.LastBreak = SequenceBreak.None;
        };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(kit.Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(kit.A, Key.J), Make.Bind(kit.B, Key.K), Make.Bind(kit.C, Key.L)));
        rig.Tick();
        for (int round = 0; round < 3; round++)
        {
            Tap(rig, Key.J);
            rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Ongoing, $"round {round}: a began the run");
            Tap(rig, Key.K);
            rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Ongoing, $"round {round}: b is the second step");
            rig.Press(Key.L).Tick();
            rig.Player.IsTriggered(kit.Special).Should().BeTrue($"round {round}: a, b, c in order");
            rig.Release(Key.L).Tick(3);
        }
        breaks.Should().BeEmpty("no press was out of turn");

        // Held through several frames, a is still one press: the run waits for b.
        rig.Press(Key.J).Tick(5);
        rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Ongoing);
        rig.Release(Key.J).Tick();
        breaks.Should().BeEmpty();
        // c before b is a stray all the same; with a tolerance it is a step further on, remembered instead.
        Tap(rig, Key.L);
        if (tolerance > 0f) breaks.Should().BeEmpty();
        else breaks.Should().Equal(SequenceBreak.OutOfTurn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictOrder_ATriggerStepOnTheSameAction_IsNotAStray(bool strict)
    {
        // Press a, then hold a for 0.5 s (a Trigger step on a's value, so a has no triggers of its own here): pressing a
        // for the second step is that step, not a stray.
        var kit = new Kit();
        var hold = new TriggerNode { Source = StepSource.Action, Action = kit.A };
        hold.Triggers.Add(new HoldTrigger { HoldSeconds = 0.5f });
        var sequence = InputSequence.Chain(PressNode.Of(kit.A), hold);
        sequence.StrictOrder = strict;
        var breaks = new List<SequenceBreak>();
        sequence.Stepped += (_, run) => { if (run.LastBreak != SequenceBreak.None) breaks.Add(run.LastBreak); };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(kit.Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(kit.A, Key.J)));
        rig.Tick();
        Tap(rig, Key.J);
        rig.Press(Key.J);
        bool fired = false;
        for (int i = 0; i < 40; i++)
        {
            rig.Tick();
            fired |= rig.Player.WasTriggered(kit.Special);
        }
        fired.Should().BeTrue("a held for the Trigger step completes the macro");
        breaks.Should().NotContain(SequenceBreak.OutOfTurn);
    }

    [Fact]
    public void StrictOrder_AChordStepWithTheSameAction_IsNotAStray()
    {
        // Press a, then a and b together.
        var kit = new Kit();
        var chord = new ChordNode { WindowSeconds = 0.1f };
        chord.Actions.Add(kit.A);
        chord.Actions.Add(kit.B);
        var sequence = InputSequence.Chain(PressNode.Of(kit.A), chord);
        sequence.StrictOrder = true;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J);
        rig.Press(Key.J).Press(Key.K).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeTrue("a, then a + b");
    }

    // ------------------------------------------------------------------
    //  Tolerance
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(0.1f, 2, true)]    // b two ticks before a: within 0.1 s
    [InlineData(0.1f, 12, false)]  // 0.2 s before: too early
    [InlineData(0f, 2, false)]     // no tolerance: in order only
    public void Tolerance_LetsAStepComeJustBeforeItsTurn(float tolerance, int ticksBetween, bool fires)
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B);
        sequence.ToleranceSeconds = tolerance;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        rig.Press(Key.K).Tick().Release(Key.K).Tick(ticksBetween - 1);
        rig.Press(Key.J).Tick();
        rig.Player.IsTriggered(kit.Special).Should().Be(fires);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tolerance_DoesNotBufferInputWhileCancelWhenHolds(bool started)
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B);
        sequence.ToleranceSeconds = 0.25f;
        sequence.CancelWhen = new SettingCondition { Setting = "blocked" };
        using var rig = kit.Rig(sequence);
        rig.Tick();
        if (started) Tap(rig, Key.J, after: 1);

        rig.Player.Profile.SetFlag("blocked", true);
        Tap(rig, Key.K, after: 1);
        rig.Player.WasTriggered(kit.Special).Should().BeFalse();

        rig.Player.Profile.SetFlag("blocked", false);
        rig.Press(Key.J).Tick();
        rig.Player.WasTriggered(kit.Special).Should().BeFalse();
        rig.Press(Key.K).Tick();
        rig.Player.WasTriggered(kit.Special).Should().BeTrue("a new B can complete the sequence");
    }

    [Fact]
    public void Tolerance_CancellationDiscardsAnInputBufferedBeforeIt()
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B);
        sequence.ToleranceSeconds = 0.25f;
        sequence.CancelWhen = new SettingCondition { Setting = "blocked" };
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.K, after: 1);

        rig.Player.Profile.SetFlag("blocked", true);
        rig.Tick();
        rig.Player.Profile.SetFlag("blocked", false);

        rig.Press(Key.J).Tick();
        rig.Player.WasTriggered(kit.Special).Should().BeFalse("cancellation invalidated the early B");
        rig.Press(Key.K).Tick();
        rig.Player.WasTriggered(kit.Special).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tolerance_OnlyMustHoldWhenTheEarlyInputArrives(bool allowedAtArrival)
    {
        var kit = new Kit();
        var second = PressNode.Of(kit.B);
        second.Only = new SettingCondition { Setting = "allowed" };
        var sequence = InputSequence.Chain(PressNode.Of(kit.A), second);
        sequence.ToleranceSeconds = 0.25f;
        using var rig = kit.Rig(sequence);
        rig.Player.Profile.SetFlag("allowed", allowedAtArrival);
        rig.Tick();
        Tap(rig, Key.K, after: 1);

        rig.Player.Profile.SetFlag("allowed", true);
        rig.Press(Key.J).Tick();
        rig.Player.WasTriggered(kit.Special).Should().Be(allowedAtArrival);
        if (allowedAtArrival) return;

        rig.Press(Key.K).Tick();
        rig.Player.WasTriggered(kit.Special).Should().BeTrue("a new B arrives while Only holds");
    }

    [Fact]
    public void Tolerance_OnePressCountsForOneStep()
    {
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.A);
        sequence.ToleranceSeconds = 0.2f;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        rig.Press(Key.J).Tick();
        rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Ongoing, "the a done for the first step is not also the second's");
        rig.Release(Key.J).Tick(2);
        rig.Press(Key.J).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeTrue();
    }

    [Fact]
    public void Tolerance_AStepWithAMinimumTime_CannotComeEarly()
    {
        var kit = new Kit();
        var sequence = InputSequence.Chain(PressNode.Of(kit.A), new PressNode { Source = StepSource.Action, Action = kit.B, MinSeconds = 0.05f });
        sequence.ToleranceSeconds = 0.2f;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        rig.Press(Key.K).Tick().Release(Key.K).Tick();
        rig.Press(Key.J).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeFalse();
    }

    [Fact]
    public void Tolerance_TurnedOnLater_ForgetsWhatCameWhileItWasOff()
    {
        // b, then the tolerance is off for half a second, then on again and a: the b from before is not taken as early.
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B);
        sequence.ToleranceSeconds = 0.2f;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        rig.Press(Key.K).Tick().Release(Key.K).Tick();
        sequence.ToleranceSeconds = 0f;
        rig.Tick(30);
        sequence.ToleranceSeconds = 0.2f;
        rig.Press(Key.J).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeFalse("b came half a second ago");
        rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Ongoing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tolerance_WithStrictOrder_RemembersAStepFurtherOn(bool tolerant)
    {
        // a, c, b: c is further on. Strict alone, it breaks the run; with a tolerance it is remembered, and counts when b
        // comes within the tolerance after it.
        var kit = new Kit();
        var sequence = Chain(kit.A, kit.B, kit.C);
        sequence.StrictOrder = true;
        sequence.ToleranceSeconds = tolerant ? 0.15f : 0f;
        using var rig = kit.Rig(sequence);
        rig.Tick();
        Tap(rig, Key.J);
        rig.Press(Key.L).Tick().Release(Key.L).Tick();
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(kit.Special).Should().Be(tolerant);
    }

    // ------------------------------------------------------------------
    //  Restart With Late Press
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartWithLatePress_AFirstStepAsTheRunTimesOut_StartsANewRun(bool restart)
    {
        // c is a hold: while it is held it raises Ongoing at every step, the first step's event. b never comes, so the
        // run times out while c is still held.
        var kit = new Kit();
        var sequence = InputSequence.Chain(
            new PressNode { Source = StepSource.Action, Action = kit.C, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = ActionEvents.Ongoing },
            new PressNode { Source = StepSource.Action, Action = kit.B, MaxSeconds = 0.1f });
        sequence.RestartWithLatePress = restart;
        var timedOutAt = new List<int>();
        int tick = 0;
        sequence.Stepped += (_, run) => { if (run.LastBreak == SequenceBreak.TimedOut && !timedOutAt.Contains(tick)) timedOutAt.Add(tick); };
        using var rig = kit.Rig(sequence, holdC: true);
        rig.Tick();
        rig.Press(Key.L);
        var phases = new List<TriggerPhase>();
        for (tick = 1; tick <= 10; tick++)
        {
            rig.Tick();
            phases.Add(rig.Player.GetPhase(kit.Special));
        }
        timedOutAt.Should().NotBeEmpty();
        phases[timedOutAt[0] - 1].Should().Be(restart ? TriggerPhase.Ongoing : TriggerPhase.Idle,
            restart ? "c, still ongoing as the run timed out, began a new one at once" : "that moment's c was lost");
    }

    // ------------------------------------------------------------------
    //  Any Of
    // ------------------------------------------------------------------

    [Fact]
    public void AnyOf_WaitsForAnyOfSeveralEvents()
    {
        var kit = new Kit();
        // c started or canceled: a hold let go early is canceled, which counts.
        var sequence = InputSequence.Chain(PressNode.Of(kit.A),
            new PressNode { Source = StepSource.Action, Action = kit.C, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = ActionEvents.Completed | ActionEvents.Canceled });
        using var rig = kit.Rig(sequence, holdC: true);
        rig.Tick();
        Tap(rig, Key.J);
        rig.Press(Key.L).Tick(2);
        rig.Player.WasTriggered(kit.Special).Should().BeFalse("c only started");
        rig.Release(Key.L).Tick();
        rig.Player.IsTriggered(kit.Special).Should().BeTrue("c canceled");
    }

    [Fact]
    public void AnyOf_WithNoEvents_NeverCounts()
    {
        var kit = new Kit();
        var sequence = InputSequence.Chain(new PressNode { Source = StepSource.Action, Action = kit.A, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = ActionEvents.None });
        using var rig = kit.Rig(sequence);
        for (int i = 0; i < 5; i++) Tap(rig, Key.J);
        rig.Player.GetPhase(kit.Special).Should().Be(TriggerPhase.Idle);

        var binding = Make.Bind(kit.Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence });
        BindingValidator.Validate(new[] { Make.Context("V", new[] { binding }.Concat(kit.Bindings()).ToArray()) })
            .Should().Contain(i => i.Rule == IssueRules.SequenceNoEvents && i.Severity == IssueSeverity.Warning);
        sequence.Nodes.OfType<PressNode>().Single().AnyOfEvents = ActionEvents.Started;
        BindingValidator.Validate(new[] { Make.Context("V", new[] { binding }.Concat(kit.Bindings()).ToArray()) })
            .Should().NotContain(i => i.Rule == IssueRules.SequenceNoEvents);
    }

    [Fact]
    public void AnyOf_SaysItsEvents_AndShowsThemOnlyForAnyOf()
    {
        var a = Make.Action("a");
        new PressNode { Source = StepSource.Action, Action = a, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = ActionEvents.Started | ActionEvents.Ongoing }
            .Describe().Should().Be("a started or ongoing");
        new PressNode { Source = StepSource.Action, Action = a, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = ActionEvents.None }
            .Describe().Should().Be("a: no event (never)");
        var node = new PressNode { Source = StepSource.Action, Action = a };
        bool Shown() => (node.GetPropertyList().Single(p => p["name"].AsString() == nameof(PressNode.AnyOfEvents))["usage"].AsInt64() & (long)PropertyUsageFlags.Editor) != 0;
        Shown().Should().BeFalse("Triggered: no events to pick");
        node.ActionMoment = ActionStepMoment.AnyOf;
        Shown().Should().BeTrue();
        node.WaitsForEvents.Should().Be(ActionEvents.Triggered, "the default pick");
        PressNode.Of(Make.Action("x"), ActionStepMoment.InputPressed).WaitsForEvents.Should().Be(ActionEvents.None);
    }

    [Fact]
    public void ActionStepMoments_KeepTheirSavedNumbers()
    {
        // Saved macros store the moment as a number: the old ones keep theirs, Any Of comes after them.
        ((int)ActionStepMoment.InputPressed).Should().Be(0);
        ((int)ActionStepMoment.InputReleased).Should().Be(1);
        ((int)ActionStepMoment.InputHeld).Should().Be(2);
        ((int)ActionStepMoment.Started).Should().Be(3);
        ((int)ActionStepMoment.Triggered).Should().Be(4);
        ((int)ActionStepMoment.Completed).Should().Be(5);
        ((int)ActionStepMoment.Canceled).Should().Be(6);
        ((int)ActionStepMoment.AnyOf).Should().Be(7);
        ((int)SequenceBreak.OutOfTurn).Should().Be(3, "after None, TimedOut and Canceled");
    }

    // ------------------------------------------------------------------
    //  Action Event condition
    // ------------------------------------------------------------------

    [Fact]
    public void ActionEventCondition_HoldsAtTheStepTheEventHappens()
    {
        var kit = new Kit();
        using var rig = new Rig().Add(Make.Context("C", kit.Bindings()));
        var triggers = ActionEventCondition.Of(kit.A);
        var completes = ActionEventCondition.Of(kit.A, ActionEvents.Completed);
        var stillTriggered = ActionTriggeredCondition.Of(kit.A);
        rig.Tick();
        rig.Press(Key.J).Tick();
        triggers.Evaluate(rig.Player).Should().BeTrue("a triggered in the last step");
        completes.Evaluate(rig.Player).Should().BeFalse();
        rig.Tick();
        triggers.Evaluate(rig.Player).Should().BeFalse("no new event");
        completes.Evaluate(rig.Player).Should().BeTrue();
        stillTriggered.Evaluate(rig.Player).Should().BeFalse();
        triggers.Evaluate((InputUser)null).Should().BeFalse("no user");
        ActionEventCondition.Of(null).Evaluate(rig.Player).Should().BeFalse("no action");
    }

    [Fact]
    public void ActionEventCondition_InATick_HoldsAtTheEventStep_NotAtTheFrameStepAfterIt()
    {
        // Another action's condition trigger reads both conditions at every step of the tick a is pressed in: at the
        // press's own step a triggers; at the frame's step after it, a is still triggered but raises no new event.
        var kit = new Kit();
        var triggers = ActionEventCondition.Of(kit.A);
        var stillTriggered = ActionTriggeredCondition.Of(kit.A);
        var seen = new List<(bool Event, bool Triggered)>();
        var watcher = Make.Action("watcher");
        var probe = new ConditionTrigger
        {
            CheckAt = ConditionCheck.Always,
            Condition = PredicateCondition.Of(context =>
            {
                seen.Add((triggers.Evaluate(context), stillTriggered.Evaluate(context)));
                return false;
            }),
        };
        using var rig = new Rig().Add(Make.Context("C", new[] { Make.Bind(watcher, InputSource.Nothing(), probe) }.Concat(kit.Bindings()).ToArray()));
        rig.Tick();
        seen.Clear();
        rig.Press(Key.J).Tick();
        seen.Should().HaveCountGreaterThanOrEqualTo(2, "the press's step and the frame's step");
        int at = seen.FindIndex(s => s.Event);
        at.Should().BeGreaterThanOrEqualTo(0, "a triggers at the press's step");
        seen[at].Triggered.Should().BeTrue();
        seen[^1].Should().Be((false, true), "the frame's step: a still triggered, no new event");
    }

    [Fact]
    public void ActionEventCondition_IsDescribedReadAndChecked()
    {
        var block = Make.Action("block");
        ActionEventCondition.Of(block).Describe().Should().Be("block triggers");
        ActionEventCondition.Of(block, ActionEvents.Started | ActionEvents.Canceled).Describe().Should().Be("block starts or is canceled");
        ActionEventCondition.Of(block, ActionEvents.None).Describe().Should().Be("block: no event (never)");
        var condition = ActionEventCondition.Of(block);
        condition.ReadsOtherActions.Should().BeTrue();
        var collector = new ReadCollector(null);
        collector.Condition(condition);
        collector.Known.Should().BeTrue("the scheduler knows what it reads");
        collector.Actions.Should().Equal(block);
        StackEntryInfo.SummaryOf(typeof(ActionEventCondition)).Should().NotBeEmpty();
        StackEntryInfo.CategoryOf(typeof(ActionEventCondition)).Should().Be("Other actions");

        var fire = Make.Action("fire");
        var issues = BindingValidator.Validate(new[] { Make.Context("V",
            Make.Bind(fire, Key.Space, new ConditionTrigger { Condition = new ActionEventCondition() })) });
        issues.Should().Contain(i => i.Rule == IssueRules.IncompleteCondition && i.Message.Contains("ActionEventCondition"));
        var unbound = BindingValidator.Validate(new[] { Make.Context("V",
            Make.Bind(fire, Key.Space, new ConditionTrigger { Condition = ActionEventCondition.Of(block) })) });
        unbound.Should().Contain(i => i.Rule == IssueRules.UnboundConditionAction);
        unbound.Should().NotContain(i => i.Rule == IssueRules.ConditionNoEvents);
        BindingValidator.Validate(new[] { Make.Context("V",
                Make.Bind(fire, Key.Space, new ConditionTrigger { Condition = ActionEventCondition.Of(block, ActionEvents.None) })) })
            .Should().Contain(i => i.Rule == IssueRules.ConditionNoEvents && i.Severity == IssueSeverity.Warning);
        IssueRules.All.Should().Contain(new[] { IssueRules.SequenceNoEvents, IssueRules.ConditionNoEvents });
    }

    [Fact]
    public void AMacroWithNoSteps_IsAnError()
    {
        var special = Make.Action("special");
        var binding = Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain() });
        BindingValidator.Validate(new[] { Make.Context("V", binding) })
            .Should().Contain(i => i.Rule == IssueRules.SequenceNoSteps && i.Severity == IssueSeverity.Error);
    }

    // ------------------------------------------------------------------
    //  Saved before
    // ------------------------------------------------------------------

    private const string Scripts = "res://addons/godot_enhanced_input";

    // A macro saved before Strict Order, the tolerance, the late press and Any Of: a on Triggered (the default, so not
    // stored), then b on Completed within 0.5 s.
    private const string OldChain = $$"""
        [gd_resource type="Resource" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Sequences/InputSequence.cs" id="1"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/SequenceNode.cs" id="2"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/StartNode.cs" id="3"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/PressNode.cs" id="4"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/EndNode.cs" id="5"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/SequenceLink.cs" id="6"]
        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputAction.cs" id="7"]

        [sub_resource type="Resource" id="a"]
        script = ExtResource("7")
        Name = "a"

        [sub_resource type="Resource" id="b"]
        script = ExtResource("7")
        Name = "b"

        [sub_resource type="Resource" id="start"]
        script = ExtResource("3")
        Id = 1

        [sub_resource type="Resource" id="press_a"]
        script = ExtResource("4")
        Source = 1
        Action = SubResource("a")
        Id = 2

        [sub_resource type="Resource" id="press_b"]
        script = ExtResource("4")
        Source = 1
        Action = SubResource("b")
        ActionMoment = 5
        Id = 3
        MaxSeconds = 0.5

        [sub_resource type="Resource" id="end"]
        script = ExtResource("5")
        Id = 4

        [sub_resource type="Resource" id="l1"]
        script = ExtResource("6")
        From = 1
        To = 2

        [sub_resource type="Resource" id="l2"]
        script = ExtResource("6")
        From = 2
        To = 3

        [sub_resource type="Resource" id="l3"]
        script = ExtResource("6")
        From = 3
        To = 4

        [resource]
        script = ExtResource("1")
        Nodes = Array[ExtResource("2")]([SubResource("start"), SubResource("press_a"), SubResource("press_b"), SubResource("end")])
        Links = Array[ExtResource("6")]([SubResource("l1"), SubResource("l2"), SubResource("l3")])
        """;

    // A seeded stream of presses of a (no triggers: triggered while held) and b (Pressed), with uneven frames, fed to a
    // player whose action runs the macro. After each tick: the action's phase (first letter) and events, then the run:
    // "s" while started, the nodes waited for, the last break and the completions; one entry each time that changes.
    private static string Trace(InputSequence sequence, int ticks)
    {
        var presses = sequence.Nodes.OfType<PressNode>().ToList();
        var (a, b) = (presses[0].Action, presses[1].Action);
        var special = Make.Action("special");
        SequenceRun run = null;
        sequence.Stepped += (_, stepped) => run = stepped;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(a, Key.J), Make.Bind(b, Key.K, new PressedTrigger())));
        var r = new Random(7);
        var down = new HashSet<Key>();
        var trace = new System.Text.StringBuilder();
        string last = "";
        for (int i = 0; i < ticks; i++)
        {
            foreach (var key in new[] { Key.J, Key.K })
                if (r.NextDouble() < 0.1)
                {
                    if (down.Add(key)) rig.Press(key);
                    else
                    {
                        down.Remove(key);
                        rig.Release(key);
                    }
                }
            rig.Tick(1, r.Next(4) == 0 ? 0.004 + r.NextDouble() * 0.05 : Rig.Dt);
            string now = $"{rig.Player.GetPhase(special).ToString()[0]}{(int)rig.Player.GetEvents(special)}"
                + (run == null ? "" : $"{(run.Started ? "s" : "")}{string.Join(",", run.Frontier)}b{(int)run.LastBreak}x{run.Completions}");
            if (now != last) trace.Append(i).Append(':').Append(now).Append(' ');
            last = now;
        }
        return trace.ToString().TrimEnd();
    }

    // Trace(OldChain, 1200), recorded with the code from before Strict Order, the tolerance, the late press and Any Of
    // (commit 033fa2c, built and run in a separate checkout).
    private const string OldChainTrace =
        "0:I01b0x0 1:O3s2b0x0 2:O2s2b0x0 7:T41b0x1 8:I81b0x1 9:O3s2b0x1 10:O2s2b0x1 12:T41b0x2 13:I81b0x2 14:I01b0x2 " +
        "45:O3s2b0x2 46:O2s2b0x2 48:T41b0x3 49:I81b0x3 50:I01b0x3 51:O3s2b0x3 52:O2s2b0x3 72:T41b0x4 73:I81b0x4 " +
        "74:I01b0x4 80:O3s2b0x4 81:O2s2b0x4 83:T41b0x5 84:I81b0x5 85:I01b0x5 98:O3s2b0x5 99:O2s2b0x5 115:T41b0x6 " +
        "116:I81b0x6 117:I01b0x6 123:O3s2b0x6 124:O2s2b0x6 130:T41b0x7 131:I81b0x7 132:I01b0x7 134:O3s2b0x7 " +
        "135:O2s2b0x7 158:I161b1x7 159:I01b1x7 187:O3s2b1x7 188:O2s2b1x7 213:I161b1x7 214:I01b1x7 251:O3s2b1x7 " +
        "252:O2s2b1x7 253:T41b0x8 254:I81b0x8 255:I01b0x8 258:O3s2b0x8 259:O2s2b0x8 260:T41b0x9 261:O2s2b0x9 " +
        "290:I181b1x9 291:I01b1x9 304:O3s2b1x9 305:O2s2b1x9 314:T41b0x10 315:I81b0x10 316:I01b0x10 336:O3s2b0x10 " +
        "337:O2s2b0x10 347:T41b0x11 348:I81b0x11 349:I01b0x11 351:O3s2b0x11 352:O2s2b0x11 355:T41b0x12 356:I81b0x12 " +
        "357:I01b0x12 372:O3s2b0x12 373:O2s2b0x12 383:T41b0x13 384:I81b0x13 385:I01b0x13 410:O3s2b0x13 411:O2s2b0x13 " +
        "417:T41b0x14 418:I81b0x14 419:I01b0x14 482:O3s2b0x14 483:O2s2b0x14 505:T41b0x15 506:I81b0x15 507:I01b0x15 " +
        "525:O3s2b0x15 526:O2s2b0x15 549:I161b1x15 550:I01b1x15 561:O3s2b1x15 562:O2s2b1x15 565:T41b0x16 566:I81b0x16 " +
        "567:I01b0x16 576:O3s2b0x16 577:O2s2b0x16 582:T41b0x17 583:I81b0x17 584:I01b0x17 595:O3s2b0x17 596:O2s2b0x17 " +
        "618:I181b1x17 619:I01b1x17 620:O3s2b1x17 621:O2s2b1x17 637:T41b0x18 638:I81b0x18 639:I01b0x18 641:O3s2b0x18 " +
        "642:O2s2b0x18 665:I161b1x18 666:O3s2b1x18 667:O2s2b1x18 671:T41b0x19 672:I81b0x19 673:I01b0x19 696:O3s2b0x19 " +
        "697:O2s2b0x19 717:I161b1x19 718:I01b1x19 728:O3s2b1x19 729:O2s2b1x19 745:T41b0x20 746:I81b0x20 747:I01b0x20 " +
        "765:O3s2b0x20 766:O2s2b0x20 788:I181b1x20 789:O3s2b1x20 790:O2s2b1x20 795:T41b0x21 796:I81b0x21 797:I01b0x21 " +
        "815:O3s2b0x21 816:O2s2b0x21 824:T41b0x22 825:I81b0x22 826:I01b0x22 839:O3s2b0x22 840:O2s2b0x22 862:I161b1x22 " +
        "863:I01b1x22 898:O3s2b1x22 899:O2s2b1x22 922:T41b0x23 923:I81b0x23 924:I01b0x23 979:O3s2b0x23 980:T41b0x24 " +
        "981:I81b0x24 982:I01b0x24 1007:O3s2b0x24 1008:O2s2b0x24 1034:I181b1x24 1035:I01b1x24 1055:O3s2b1x24 " +
        "1056:O2s2b1x24 1061:T41b0x25 1062:I81b0x25 1063:I01b0x25 1079:O3s2b0x25 1080:O2s2b0x25 1105:T41b0x26 " +
        "1106:I81b0x26 1107:I01b0x26 1121:O3s2b0x26 1122:O2s2b0x26 1123:T41b0x27 1124:I81b0x27 1125:I01b0x27 " +
        "1132:O3s2b0x27 1133:O2s2b0x27 1137:T41b0x28 1138:I81b0x28 1139:I01b0x28 1149:O3s2b0x28 1150:O2s2b0x28 " +
        "1162:T41b0x29 1163:I81b0x29 1164:I01b0x29 1171:O3s2b0x29 1172:O2s2b0x29 1183:T41b0x30 1184:I81b0x30 " +
        "1185:I01b0x30 1191:O3s2b0x30 1192:O2s2b0x30 1199:T41b0x31";

    [Fact]
    public void AMacroSavedBefore_LoadsWithTheNewSettingsOff_AndRunsAsItDidBeforeThem()
    {
        var loaded = SavedFormatTests.LoadText<InputSequence>(OldChain, "old_chain.tres");
        loaded.StrictOrder.Should().BeFalse();
        loaded.ToleranceSeconds.Should().Be(0f);
        loaded.RestartWithLatePress.Should().BeFalse();
        var presses = loaded.Nodes.OfType<PressNode>().ToList();
        presses.Select(p => p.ActionMoment).Should().Equal(ActionStepMoment.Triggered, ActionStepMoment.Completed);
        presses.Should().OnlyContain(p => p.AnyOfEvents == ActionEvents.Triggered, "the new setting at its default, unused");

        string trace = Trace(loaded, 1200);
        trace.Should().Be(OldChainTrace, "the same phases, events and run, tick by tick, as before the new settings");
        trace.Should().Contain("T4").And.Contain("b1", "the stream completes the macro and lets it time out");
    }
}
