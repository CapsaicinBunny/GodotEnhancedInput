using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// TRG-15, TRG-16: the trigger audit — modes instead of near-duplicates (Threshold while above, Hold on release with a
/// window, Tap with several taps and any length, Pulse with a first delay), and the Condition trigger for chords,
/// blockers and rules in code.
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

    [Fact]
    public void Pulse_WithoutAFirstDelay_IsUnchanged()
        => Run(new PulseTrigger { IntervalSeconds = 0.2f }, 1, 1, 1, 1, 1, 0).Should().Equal(Triggered, Ongoing, Triggered, Ongoing, Triggered, Idle);

    [Fact]
    public void AddLists_OfferTheModesAndTheConditionTrigger()
    {
        BindingEditing.TriggerTypes.Should().Contain(new[]
        {
            typeof(ThresholdTrigger), typeof(HoldTrigger), typeof(TapTrigger), typeof(PulseTrigger), typeof(ConditionTrigger), typeof(SequenceTrigger),
        });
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
    public void ConditionTriggers_MakeAChordAndBlockThePlainAction()
    {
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

        var phases = Record(a => new ConditionTrigger { Condition = ActionTriggeredCondition.Of(a) },
            a => new ConditionTrigger { Mode = ConditionTriggerMode.Block, Condition = ActionTriggeredCondition.Of(a) });
        phases[3][1].Should().Be(Triggered, "Shift then Space dashes");
        phases[3][2].Should().Be(Idle, "and the plain jump is blocked");
    }

    [Fact]
    public void Condition_InCode_DecidesTheTrigger_AndNoConditionStaysIdle()
    {
        var ready = false;
        var byCode = new ConditionTrigger { Mode = ConditionTriggerMode.Fire, Condition = PredicateCondition.Of(_ => ready) };
        Run(byCode, 0).Should().Equal(Idle);
        ready = true;
        Run(byCode, 0).Should().Equal(Triggered);
        Run(new ConditionTrigger(), 1).Should().Equal(new[] { Idle }, "a condition trigger with no condition stays idle");
    }
}
