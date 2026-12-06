using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// TRG-15, TRG-16: the trigger audit — modes instead of near-duplicates (Threshold while above, Hold on release with a
/// window, Tap with several taps and any length, Pulse with a first delay), Condition trigger instead of Chord, Chord
/// blocker and Predicate; the superseded types as thin forms of them that still load.
/// </summary>
[Collection("Godot")]
public class TriggerModeTests
{
    private const double Step = 0.1;

    private static TriggerPhase[] Run(InputTrigger trigger, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, Step, null, memory))).ToArray();
    }

    // Presses of every length, quick taps, long gaps and an analog sweep with noise near the thresholds.
    private static readonly float[][] Scripts =
    {
        new float[] { 1, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 0, 0, 1, 0, 1, 0, 1, 1, 1, 1, 1, 1, 1, 0 },
        new float[] { 0, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 1, 0, 0, 1, 1, 0, 1, 0, 0, 0, 1, 0 },
        new float[] { 0.3f, 0.45f, 0.55f, 0.62f, 0.5f, 0.41f, 0.39f, 0.7f, 0f, 0.65f, 0.43f, 0.35f, 0.8f, 0.61f, 0.59f, 0.1f },
    };

    private static void SameOnEveryScript(Func<InputTrigger> superseded, Func<InputTrigger> mode)
    {
        foreach (var script in Scripts)
            Run(superseded(), script).Should().Equal(Run(mode(), script), $"{superseded().GetType().Name} behaves as its mode");
    }

    [Fact]
    public void Hysteresis_IsThresholdWhileAbove()
        => SameOnEveryScript(
            () => new HysteresisTrigger { PressThreshold = 0.6f, ReleaseThreshold = 0.4f },
            () => new ThresholdTrigger { Threshold = 0.5f, Band = 0.2f, Direction = CrossingDirection.WhileAbove });

    [Fact]
    public void HoldRelease_IsHoldOnRelease()
    {
        SameOnEveryScript(() => new HoldReleaseTrigger { HoldSeconds = 0.3f }, () => new HoldTrigger { HoldSeconds = 0.3f, FireOnRelease = true });
        SameOnEveryScript(() => new HoldReleaseTrigger(), () => new HoldTrigger { FireOnRelease = true });
    }

    [Fact]
    public void MultiTap_IsTapWithSeveralTaps()
    {
        SameOnEveryScript(() => new MultiTapTrigger(), () => new TapTrigger { Taps = 2 });
        SameOnEveryScript(() => new MultiTapTrigger { Taps = 3, TapSeconds = 0.15f, GapSeconds = 0.25f }, () => new TapTrigger { Taps = 3, TapSeconds = 0.15f, GapSeconds = 0.25f });
    }

    [Fact]
    public void Repeat_IsPulseWithAFirstDelay()
    {
        SameOnEveryScript(() => new RepeatTrigger { InitialDelaySeconds = 0.3f, IntervalSeconds = 0.1f },
            () => new PulseTrigger { InitialDelaySeconds = 0.3f, IntervalSeconds = 0.1f });
        SameOnEveryScript(() => new RepeatTrigger { InitialDelaySeconds = 0.2f, IntervalSeconds = 0.1f, MaxRepeats = 2 },
            () => new PulseTrigger { InitialDelaySeconds = 0.2f, IntervalSeconds = 0.1f, MaxPulses = 3 });
        SameOnEveryScript(() => new RepeatTrigger { TriggerOnPress = false, InitialDelaySeconds = 0.2f, IntervalSeconds = 0.1f, MaxRepeats = 2 },
            () => new PulseTrigger { TriggerOnStart = false, InitialDelaySeconds = 0.2f, IntervalSeconds = 0.1f, MaxPulses = 2 });
        SameOnEveryScript(() => new RepeatTrigger(), () => new PulseTrigger { InitialDelaySeconds = 0.4f, IntervalSeconds = 0.08f });
    }

    [Fact]
    public void Pulse_WithoutAFirstDelay_IsUnchanged()
        => Run(new PulseTrigger { IntervalSeconds = 0.2f }, 1, 1, 1, 1, 1, 0).Should().Equal(Triggered, Ongoing, Triggered, Ongoing, Triggered, Idle);

    [Fact]
    public void SupersededTypes_KeepTheirSavedPropertyNames()
    {
        // Set by name, the way a saved .tres is loaded.
        var shift = Make.Action("shift");
        var chord = new ChordTrigger();
        chord.Set("ChordAction", shift);
        chord.ChordAction.Should().BeSameAs(shift);
        chord.ActiveCondition.Should().BeOfType<ActionTriggeredCondition>().Which.Action.Should().BeSameAs(shift);
        chord.Role.Should().Be(TriggerRole.Implicit);
        chord.RequiredAction.Should().BeSameAs(shift, "prompts still show the chord");

        var blocker = new ChordBlockerTrigger();
        blocker.Set("BlockingAction", shift);
        blocker.BlockingAction.Should().BeSameAs(shift);
        blocker.Role.Should().Be(TriggerRole.Blocker);
        blocker.ReadsOtherActions.Should().BeTrue();

        var predicate = new PredicateTrigger();
        predicate.Set("TriggerRole", (int)TriggerRole.Implicit);
        predicate.Role.Should().Be(TriggerRole.Implicit);

        var hysteresis = new HysteresisTrigger();
        hysteresis.Set("PressThreshold", 0.8f);
        hysteresis.Set("ReleaseThreshold", 0.2f);
        hysteresis.Direction.Should().Be(CrossingDirection.WhileAbove);
        hysteresis.Threshold.Should().BeApproximately(0.5f, 1e-5f);
        hysteresis.Band.Should().BeApproximately(0.6f, 1e-5f);
        Run(hysteresis, 0.7f, 0.85f, 0.3f, 0.19f).Should().Equal(Idle, Triggered, Triggered, Idle);

        var repeat = new RepeatTrigger();
        repeat.Set("TriggerOnPress", false);
        repeat.Set("MaxRepeats", 1);
        repeat.TriggerOnStart.Should().BeFalse();
        repeat.InitialDelaySeconds.Should().Be(0.4f);
        repeat.IntervalSeconds.Should().Be(0.08f);

        new MultiTapTrigger().Taps.Should().Be(2);
        new HoldReleaseTrigger().FireOnRelease.Should().BeTrue();
    }

    [Fact]
    public void AddLists_OfferTheModes_NotTheSupersededTypes()
    {
        var superseded = new[]
        {
            typeof(HysteresisTrigger), typeof(HoldReleaseTrigger), typeof(MultiTapTrigger), typeof(RepeatTrigger),
            typeof(ChordTrigger), typeof(ChordBlockerTrigger), typeof(PredicateTrigger), typeof(ComboTrigger),
        };
        BindingEditing.TriggerTypes.Should().NotContain(superseded);
        BindingEditing.TriggerTypes.Should().Contain(typeof(ConditionTrigger));
        BindingEditing.SupersededBy(typeof(MultiTapTrigger)).Should().Be(typeof(TapTrigger));
        BindingEditing.SupersededBy(typeof(RepeatTrigger)).Should().Be(typeof(PulseTrigger));
        BindingEditing.SupersededBy(typeof(HysteresisTrigger)).Should().Be(typeof(ThresholdTrigger));
        BindingEditing.SupersededBy(typeof(HoldReleaseTrigger)).Should().Be(typeof(HoldTrigger));
        BindingEditing.SupersededBy(typeof(ChordTrigger)).Should().Be(typeof(ConditionTrigger));
        BindingEditing.SupersededBy(typeof(ComboTrigger)).Should().Be(typeof(SequenceTrigger), "combos are macros now");
        BindingEditing.CreateTrigger("MultiTap").Should().BeOfType<MultiTapTrigger>("code that names them still works");
        BindingEditing.CreateTrigger("Chord").Should().BeOfType<ChordTrigger>();
    }

    [Fact]
    public void Threshold_WhileAbove_OnHighOffLow_AndOffAtZero()
    {
        Run(new ThresholdTrigger { Threshold = 0.5f, Band = 0.2f, Direction = CrossingDirection.WhileAbove }, 0.55f, 0.65f, 0.5f, 0.45f, 0.39f, 0f)
            .Should().Equal(Idle, Triggered, Triggered, Triggered, Idle, Idle);
        Run(new ThresholdTrigger { Threshold = 0.05f, Band = 0.2f, Direction = CrossingDirection.WhileAbove }, 0.2f, 0.01f, 0f, 0f)
            .Should().Equal(new[] { Triggered, Triggered, Idle, Idle }, "a band reaching below zero still lets go at zero");
    }

    [Fact]
    public void Hold_OnRelease_WithAWindow_Fizzles()
    {
        var charge = new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.2f, MaxSeconds = 0.4f };
        Run(charge, 1, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Ongoing, Triggered);
        Run(charge, 1, 0).Should().Equal(new[] { Ongoing, Idle }, "released too early");
        Run(charge, 1, 1, 1, 1, 1, 0).Should().Equal(new[] { Ongoing, Ongoing, Ongoing, Ongoing, Idle, Idle }, "held past the window: the charge fizzles");
    }

    [Fact]
    public void Tap_OfAnyLength_CountsMashing()
    {
        Run(new TapTrigger { TapSeconds = 0f }, 1, 1, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Triggered);
        Run(new TapTrigger { Taps = 3, TapSeconds = 0f, GapSeconds = 0.25f }, 1, 1, 1, 0, 1, 1, 0, 1, 0)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Triggered);
        Run(new TapTrigger { Taps = 2, TapSeconds = 0f, GapSeconds = 0.15f }, 1, 0, 0, 0, 1, 0)
            .Should().Equal(new[] { Ongoing, Ongoing, Ongoing, Idle, Ongoing, Ongoing }, "a gap too long still starts over");
    }

    [Fact]
    public void ChordAndBlocker_BehaveAsTheirConditionTriggers()
    {
        // Both rigs get the same keys at the same steps; every action's phase matches at every step.
        TriggerPhase[][] Record(Func<EnhancedInputAction, InputTrigger> chord, Func<EnhancedInputAction, InputTrigger> blocker)
        {
            var shift = Make.Action("shift");
            var dash = Make.Action("dash");
            var jump = Make.Action("jump");
            using var rig = new Rig().Add(Make.Context("C",
                Make.Bind(jump, Key.Space, blocker(dash)),
                Make.Bind(dash, Key.Space, chord(shift)),
                Make.Bind(shift, Key.Shift)));
            var phases = new List<TriggerPhase[]>();
            void Step(Action<Rig> act)
            {
                act(rig);
                rig.Tick();
                phases.Add(new[] { rig.Player.GetPhase(shift), rig.Player.GetPhase(dash), rig.Player.GetPhase(jump) });
            }
            Step(r => r.Press(Key.Space));
            Step(r => r.Release(Key.Space));
            Step(r => r.Press(Key.Shift));
            Step(r => r.Press(Key.Space));
            Step(r => r.Release(Key.Shift));
            Step(r => r.Release(Key.Space));
            Step(r => r.Press(Key.Shift).Press(Key.Space));
            Step(_ => { });
            return phases.ToArray();
        }

        var old = Record(a => new ChordTrigger { ChordAction = a }, a => new ChordBlockerTrigger { BlockingAction = a });
        var now = Record(a => new ConditionTrigger { Condition = ActionTriggeredCondition.Of(a) },
            a => new ConditionTrigger { Mode = ConditionTriggerMode.Block, Condition = ActionTriggeredCondition.Of(a) });
        now.Should().BeEquivalentTo(old, o => o.WithStrictOrdering());
        old[3][1].Should().Be(Triggered, "Shift then Space dashes");
        old[3][2].Should().Be(Idle, "and the plain jump is blocked");
    }

    [Fact]
    public void Predicate_KeepsItsFunction_OrUsesACondition()
    {
        var ready = false;
        var predicate = new PredicateTrigger { Evaluator = _ => ready ? Triggered : Idle };
        Run(predicate, 0).Should().Equal(Idle);
        ready = true;
        Run(predicate, 0).Should().Equal(Triggered);

        var byCondition = new PredicateTrigger { Condition = PredicateCondition.Of(_ => ready) };
        Run(byCondition, 0).Should().Equal(new[] { Triggered }, "without a function the condition decides");
        Run(new PredicateTrigger(), 1).Should().Equal(new[] { Idle }, "a saved predicate with neither stays idle");
    }
}
