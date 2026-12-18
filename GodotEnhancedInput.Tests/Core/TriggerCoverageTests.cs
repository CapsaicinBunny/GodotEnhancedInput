using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// TRG-1 … TRG-8, TRG-12, TRG-15, TRX-1 … TRX-8: the built-in triggers' phases across ticks with every timing exactly at
/// its threshold (durations of whole ticks in binary-exact steps), the modes and options not covered elsewhere (exclusive
/// taps, missed pulses, a hold that fizzles, dwell, buffer, flick directions, crossings), the user's timing settings,
/// actuation with a release threshold, structured values, the set's role rules, and the progress each trigger reports.
/// </summary>
[Collection("Godot")]
public class TriggerCoverageTests
{
    private const double Dt = 0.25;   // exact in binary: a duration of whole ticks lands exactly on its threshold

    /// <summary>Feeds one X value per tick (<see cref="Dt"/> each) to one memory and returns the phases.</summary>
    private static TriggerPhase[] Run(InputTrigger trigger, params float[] values) => Run(trigger, new TriggerMemory(), values);

    private static TriggerPhase[] Run(InputTrigger trigger, TriggerMemory memory, params float[] values)
        => values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, Dt, memory))).ToArray();

    /// <summary>Feeds values with their own deltas.</summary>
    private static TriggerPhase[] RunTimed(InputTrigger trigger, params (float Value, double Delta)[] steps)
    {
        var memory = new TriggerMemory();
        return steps.Select(s => trigger.Evaluate(new TriggerContext(new Vector3(s.Value, 0, 0), ActionValueKind.Axis1D, s.Delta, memory))).ToArray();
    }

    private static TriggerPhase[] Run2D(InputTrigger trigger, params Vector2[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v.X, v.Y, 0), ActionValueKind.Axis2D, Dt, memory))).ToArray();
    }

    private static TriggerPhase[] RunFor(InputPlayer player, InputTrigger trigger, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, Dt, player, memory))).ToArray();
    }

    private static TriggerPhase Set(Vector4 value, ActionValueKind kind, params InputTrigger[] triggers)
        => TriggerSet.Evaluate(triggers, triggers.Select(_ => new TriggerMemory()).ToArray(), value, kind, Dt);

    private static TriggerProgress Progress(InputTrigger trigger, TriggerMemory memory, InputPlayer player = null)
    {
        trigger.TryGetProgress(new TriggerContext(Vector3.Zero, ActionValueKind.Axis1D, 0, player, memory), out var progress).Should().BeTrue();
        return progress;
    }

    // ------------------------------------------------------------------
    //  Actuation
    // ------------------------------------------------------------------

    [Fact]
    public void IsActuated_AtExactlyTheThreshold_Counts_AndAReleaseThresholdAtOrAboveItIsIgnored()
    {
        var trigger = new DownTrigger { ActuationThreshold = 0.5f };
        trigger.IsActuated(0.5f).Should().BeTrue();
        trigger.IsActuated(0.49f).Should().BeFalse();
        trigger.IsActuated(new Vector3(0.3f, 0.4f, 0f)).Should().BeTrue("the length counts, not one component");

        var band = new DownTrigger { ActuationThreshold = 0.5f, ReleaseThreshold = 0.25f };
        band.IsActuated(0.25f, wasActuated: true).Should().BeTrue("a pressed value stays pressed down to the release threshold");
        band.IsActuated(0.24f, wasActuated: true).Should().BeFalse();
        band.IsActuated(0.3f, wasActuated: false).Should().BeFalse("a value not pressed needs the actuation threshold");

        var above = new DownTrigger { ActuationThreshold = 0.5f, ReleaseThreshold = 0.75f };
        above.IsActuated(0.6f, wasActuated: true).Should().BeTrue();
        above.IsActuated(0.4f, wasActuated: true).Should().BeFalse("a release threshold above the actuation threshold is not used");
        new DownTrigger { ActuationThreshold = 0f, ReleaseThreshold = 0.5f }.IsActuated(0f, wasActuated: true).Should().BeFalse("zero never counts");
    }

    [Fact]
    public void ActuationThresholdAboveOne_NeedsAStrongerValue_ThanAButtonGives()
        => Run(new DownTrigger { ActuationThreshold = 1.5f }, 1f, 2f, 1.5f, 1f).Should().Equal(Idle, Triggered, Triggered, Idle);

    [Fact]
    public void Evaluate_KeepsWasActuatedAndLastPhase_InTheMemory()
    {
        var memory = new TriggerMemory();
        var released = new ReleasedTrigger();
        Run(released, memory, 1f);
        (memory.WasActuated, memory.LastPhase).Should().Be((true, Ongoing));
        Run(released, memory, 0f);
        (memory.WasActuated, memory.LastPhase).Should().Be((false, Triggered));
    }

    // ------------------------------------------------------------------
    //  Hold
    // ------------------------------------------------------------------

    [Fact]
    public void Hold_FiresOnTheTickTheHoldTimeIsReached_EvenWithTicksThatDoNotAddUpExactly()
    {
        var phases = new TriggerPhase[31];
        var memory = new TriggerMemory();
        var hold = new HoldTrigger { HoldSeconds = 0.5f };
        for (int i = 0; i < phases.Length; i++)
            phases[i] = hold.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Axis1D, 1.0 / 60.0, memory));
        phases.Take(29).Should().OnlyContain(p => p == Ongoing);
        phases[29].Should().Be(Triggered, "30 ticks of 1/60 s are 0.5 s");
        phases[30].Should().Be(Triggered);
    }

    [Fact]
    public void Hold_OfZeroSeconds_FiresOnThePress()
        => Run(new HoldTrigger { HoldSeconds = 0f }, 0f, 1f, 1f, 0f).Should().Equal(Idle, Triggered, Triggered, Idle);

    [Fact]
    public void Hold_FireOnRelease_AtExactlyHoldSeconds_AndAtExactlyMaxSeconds_StillFires()
    {
        Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.5f }, 1f, 1f, 0f).Should().Equal(Ongoing, Ongoing, Triggered);
        Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.25f, MaxSeconds = 0.5f }, 1f, 1f, 0f).Should().Equal(Ongoing, Ongoing, Triggered);
    }

    [Fact]
    public void Hold_FireOnRelease_HeldPastMaxSeconds_Fizzles_AndTheNextPressStartsAfresh()
        => Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.25f, MaxSeconds = 0.5f }, 1f, 1f, 1f, 0f, 1f, 0f)
            .Should().Equal(Ongoing, Ongoing, Idle, Idle, Ongoing, Triggered);

    [Fact]
    public void Hold_FireOnRelease_AReleaseWithoutAPress_IsIdle()
        => Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0f }, 0f, 0f).Should().Equal(Idle, Idle);

    [Fact]
    public void Hold_ScalesWithTheUsersHoldTimeSetting()
    {
        using var rig = new Rig();
        var hold = new HoldTrigger { HoldSeconds = 0.25f };
        RunFor(rig.Player, hold, 1f, 1f).Should().Equal(Triggered, Triggered);
        rig.Player.Profile.SetSetting(InputTrigger.HoldTimeScaleSetting, 2.0);
        RunFor(rig.Player, hold, 1f, 1f, 1f).Should().Equal(Ongoing, Triggered, Triggered);
    }

    [Fact]
    public void Hold_Progress_IsTheTimeHeld_OfTheScaledHoldTime()
    {
        using var rig = new Rig();
        rig.Player.Profile.SetSetting(InputTrigger.HoldTimeScaleSetting, 2.0);
        var hold = new HoldTrigger { HoldSeconds = 0.5f };
        var memory = new TriggerMemory();
        hold.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Axis1D, Dt, rig.Player, memory));
        var progress = Progress(hold, memory, rig.Player);
        (progress.Elapsed, progress.Duration, progress.Remaining, progress.Fraction).Should().Be((0.25, 1.0, 0.75, 0.25));
    }

    // ------------------------------------------------------------------
    //  Tap
    // ------------------------------------------------------------------

    [Fact]
    public void Tap_ReleasedAtExactlyTapSeconds_Fires_OneTickLaterDoesNot()
    {
        Run(new TapTrigger { TapSeconds = 0.5f }, 1f, 1f, 0f).Should().Equal(Ongoing, Ongoing, Triggered);
        Run(new TapTrigger { TapSeconds = 0.5f }, 1f, 1f, 1f, 0f).Should().Equal(Ongoing, Ongoing, Idle, Idle);
    }

    [Fact]
    public void Tap_OfAnyLength_FiresOnEveryRelease_AndAReleaseWithoutAPressDoesNot()
        => Run(new TapTrigger { TapSeconds = 0f }, 0f, 1f, 1f, 1f, 1f, 1f, 0f, 0f).Should().Equal(Idle, Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Tap_Exclusive_SingleTap_WaitsTheGap_ThenFires()
        => Run(new TapTrigger { Exclusive = true, TapSeconds = 0.5f, GapSeconds = 0.25f }, 1f, 0f, 0f, 0f, 0f)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Tap_Exclusive_SingleTap_NeverFiresForADoubleTap()
        => Run(new TapTrigger { Exclusive = true, TapSeconds = 0.5f, GapSeconds = 0.25f }, 1f, 0f, 1f, 0f, 0f, 0f, 0f)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Idle, Idle, Idle, Idle);

    [Fact]
    public void Tap_Exclusive_DoubleTap_IsCompletedByAThirdPressHeldTooLong()
        => Run(new TapTrigger { Taps = 2, Exclusive = true, TapSeconds = 0.25f, GapSeconds = 0.5f }, 1f, 0f, 1f, 0f, 1f, 1f, 1f, 0f)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Triggered, Idle, Idle);

    [Fact]
    public void Tap_Multi_AGapOfExactlyGapSeconds_StillCounts()
        => Run(new TapTrigger { Taps = 2, TapSeconds = 0.25f, GapSeconds = 0.25f }, 1f, 0f, 0f, 1f, 0f)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Triggered);

    [Fact]
    public void Tap_Multi_TripleTap_FiresOnTheThirdRelease_AndStartsAgain()
        => Run(new TapTrigger { Taps = 3, TapSeconds = 0.25f, GapSeconds = 0.5f }, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Ongoing, Triggered, Ongoing, Ongoing);

    [Fact]
    public void Tap_ScalesWithTheUsersTapTimeSetting()
    {
        using var rig = new Rig();
        var tap = new TapTrigger { TapSeconds = 0.25f };
        RunFor(rig.Player, tap, 1f, 1f, 0f).Should().Equal(Ongoing, Idle, Idle);
        rig.Player.Profile.SetSetting(InputTrigger.TapTimeScaleSetting, 2.0);
        RunFor(rig.Player, tap, 1f, 1f, 0f).Should().Equal(Ongoing, Ongoing, Triggered);
    }

    [Fact]
    public void Tap_Progress_ShowsThePress_ThenTheGapAndTheTapsMade()
    {
        var single = new TapTrigger { TapSeconds = 0.5f };
        var memory = new TriggerMemory();
        Run(single, memory, 1f);
        var pressing = Progress(single, memory);
        (pressing.Elapsed, pressing.Duration, pressing.Count, pressing.Target).Should().Be((0.25, 0.5, 0, 1));
        Run(single, memory, 0f);
        Progress(single, memory).Elapsed.Should().Be(0, "not pressed");

        var twice = new TapTrigger { Taps = 2, TapSeconds = 0.5f, GapSeconds = 1f };
        var taps = new TriggerMemory();
        Run(twice, taps, 1f, 0f, 0f);
        var between = Progress(twice, taps);
        (between.Elapsed, between.Duration, between.Count, between.Target).Should().Be((0.25, 1.0, 1, 2));
        Run(twice, taps, 1f);
        var second = Progress(twice, taps);
        (second.Elapsed, second.Duration, second.Count, second.Target).Should().Be((0.25, 0.5, 1, 2));
    }

    // ------------------------------------------------------------------
    //  Pulse
    // ------------------------------------------------------------------

    [Fact]
    public void Pulse_AfterALongFrame_CatchUpFiresTheMissedPulsesOnePerStep()
        => RunTimed(new PulseTrigger { IntervalSeconds = 0.25f },
                (1f, Dt), (1f, 1.0), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625))
            .Should().Equal(Triggered, Triggered, Triggered, Triggered, Triggered, Triggered, Ongoing);

    [Fact]
    public void Pulse_AfterALongFrame_SkipFiresOnce_AndKeepsTheBeat()
        => RunTimed(new PulseTrigger { IntervalSeconds = 0.25f, MissedPulses = MissedPulses.Skip },
                (1f, Dt), (1f, 1.0), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625), (1f, 0.0625))
            .Should().Equal(Triggered, Triggered, Ongoing, Ongoing, Ongoing, Triggered, Ongoing);

    [Fact]
    public void Pulse_MaxPulsesOfOne_IsTheFirstPulseOnly_ThenIdleWhileHeld()
        => Run(new PulseTrigger { IntervalSeconds = 0.25f, MaxPulses = 1 }, 1f, 1f, 1f, 0f, 1f)
            .Should().Equal(Triggered, Idle, Idle, Idle, Triggered);

    [Fact]
    public void Pulse_AnInitialDelayOfZero_FiresTheSecondPulseOnTheNextStep()
        => Run(new PulseTrigger { IntervalSeconds = 0.5f, InitialDelaySeconds = 0f }, 1f, 1f, 1f, 1f, 1f)
            .Should().Equal(Triggered, Triggered, Triggered, Ongoing, Triggered);

    [Fact]
    public void Pulse_ScalesTheIntervalByTheRepeatSetting_AndTheFirstDelayByTheHoldSetting()
    {
        using var rig = new Rig();
        rig.Player.Profile.SetSetting(InputTrigger.RepeatTimeScaleSetting, 2.0);
        RunFor(rig.Player, new PulseTrigger { IntervalSeconds = 0.25f }, 1f, 1f, 1f).Should().Equal(Triggered, Ongoing, Triggered);
        rig.Player.Profile.SetSetting(InputTrigger.HoldTimeScaleSetting, 3.0);
        RunFor(rig.Player, new PulseTrigger { IntervalSeconds = 0.25f, InitialDelaySeconds = 0.25f }, 1f, 1f, 1f, 1f, 1f, 1f)
            .Should().Equal(Triggered, Ongoing, Ongoing, Triggered, Ongoing, Triggered);
    }

    [Fact]
    public void Pulse_Progress_CountsThePulses_OfTheMost()
    {
        var pulse = new PulseTrigger { IntervalSeconds = 1f, MaxPulses = 3 };
        var memory = new TriggerMemory();
        Run(pulse, memory, 1f, 1f);
        var progress = Progress(pulse, memory);
        (progress.Elapsed, progress.Duration, progress.Count, progress.Target).Should().Be((0.25, 1.0, 1, 3));
        Run(pulse, memory, 0f);
        (Progress(pulse, memory).Elapsed, Progress(pulse, memory).Count).Should().Be((0.0, 0));
    }

    // ------------------------------------------------------------------
    //  Threshold, changed, toggle
    // ------------------------------------------------------------------

    [Fact]
    public void Threshold_TurnsOnAtTheBandsTopEdge_AndOffOnlyStrictlyBelowItsBottomEdge()
    {
        var both = new ThresholdTrigger { Threshold = 0.5f, Band = 0.5f, Direction = CrossingDirection.Both };
        Run(both, 0.74f, 0.75f, 0.25f, 0.24f, 0.25f).Should().Equal(Idle, Triggered, Idle, Triggered, Idle);
        var above = new ThresholdTrigger { Threshold = 0.5f, Band = 0.5f, Direction = CrossingDirection.WhileAbove };
        Run(above, 0.75f, 0.5f, 0.25f, 0.2f, 0.5f).Should().Equal(Triggered, Triggered, Triggered, Idle, Idle);
    }

    [Fact]
    public void Threshold_Falling_ReportsOnlyTheWayDown_AndZeroAlwaysTurnsItOff()
    {
        Run(new ThresholdTrigger { Threshold = 0.5f, Band = 0f, Direction = CrossingDirection.Falling }, 0.6f, 0.4f, 0.6f, 0.5f, 0.49f)
            .Should().Equal(Idle, Triggered, Idle, Idle, Triggered);
        // The band reaches below zero: only a value back at rest turns it off.
        Run(new ThresholdTrigger { Threshold = 0.1f, Band = 0.5f, Direction = CrossingDirection.Falling }, 0.35f, 0.01f, 0f)
            .Should().Equal(Idle, Idle, Triggered);
    }

    [Fact]
    public void Threshold_OfZero_NeverTurnsOnAtRest()
        => Run(new ThresholdTrigger { Threshold = 0f, Band = 0f }, 0f, 0.01f, 0f, 0.01f).Should().Equal(Idle, Triggered, Idle, Triggered);

    [Fact]
    public void Changed_FiresOnEveryDifference_IncludingTheReturnToZero_AndTheToleranceIsExclusive()
    {
        Run(new ChangedTrigger(), 0f, 1f, 1f, 0f, 0f).Should().Equal(Idle, Triggered, Idle, Triggered, Idle);
        Run(new ChangedTrigger { Tolerance = 0.25f }, 0f, 0.25f, 0.75f, 0.5f).Should().Equal(Idle, Idle, Triggered, Idle);
    }

    [Fact]
    public void Changed_ComparesAllFourComponents()
    {
        var memory = new TriggerMemory();
        var changed = new ChangedTrigger();
        changed.Evaluate(new TriggerContext(new Vector4(1, 0, 0, 0), ActionValueKind.Axis4D, Dt, memory)).Should().Be(Triggered);
        changed.Evaluate(new TriggerContext(new Vector4(1, 0, 0, 0.5f), ActionValueKind.Axis4D, Dt, memory)).Should().Be(Triggered, "only W changed");
        changed.Evaluate(new TriggerContext(new Vector4(1, 0, 0, 0.5f), ActionValueKind.Axis4D, Dt, memory)).Should().Be(Idle);
    }

    [Fact]
    public void Toggle_FlipsOnlyOnAPress_AndAReleaseThresholdKeepsANoisyValueFromFlippingTwice()
        => Run(new ToggleTrigger { ActuationThreshold = 0.5f, ReleaseThreshold = 0.25f }, 0.6f, 0.4f, 0.6f, 0.2f, 0.6f)
            .Should().Equal(Triggered, Triggered, Triggered, Triggered, Idle);

    // ------------------------------------------------------------------
    //  Direction, distance, dwell, flick, buffer, cooldown
    // ------------------------------------------------------------------

    [Fact]
    public void Direction_TheSectorsEdgeIsInside_AndAWeakValueIsNot()
    {
        var up = new DirectionTrigger { Direction = Vector2.Up, SectorDegrees = 90f };
        Run2D(up, new Vector2(1f, -1f), new Vector2(1f, -0.99f), new Vector2(0f, -0.4f), new Vector2(0f, -0.5f))
            .Should().Equal(Triggered, Idle, Idle, Triggered);
        up.InSector(new Vector2(-1f, -1f)).Should().BeTrue();
        up.InSector(Vector2.Zero).Should().BeFalse();
        new DirectionTrigger { Direction = Vector2.Zero }.InSector(Vector2.Up).Should().BeFalse("no direction: no sector");
        new DirectionTrigger { Direction = Vector2.Up, SectorDegrees = 360f }.InSector(Vector2.Down).Should().BeTrue();
    }

    [Fact]
    public void Direction_Once_IsOngoingWhileInside_AndFiresAgainAfterLeaving()
        => Run2D(new DirectionTrigger { Direction = Vector2.Right, OneShot = true }, Vector2.Right, Vector2.Right, Vector2.Up, Vector2.Right, Vector2.Zero, Vector2.Right)
            .Should().Equal(Triggered, Ongoing, Idle, Triggered, Idle, Triggered);

    [Fact]
    public void Distance_APauseOfExactlyResetSeconds_KeepsTheCount_ALongerOneStartsOver()
    {
        Run(new DistanceTrigger { Distance = 10f, ResetSeconds = 0.5f }, 6f, 0f, 0f, 4f).Should().Equal(Ongoing, Ongoing, Ongoing, Triggered);
        Run(new DistanceTrigger { Distance = 10f, ResetSeconds = 0.5f }, 6f, 0f, 0f, 0f, 4f).Should().Equal(Ongoing, Ongoing, Ongoing, Idle, Ongoing);
    }

    [Fact]
    public void Distance_WithoutOneShot_FiresOnEveryStepPastTheDistance_AndMeasuresTheVectorsLength()
    {
        Run(new DistanceTrigger { Distance = 10f }, 10f, 1f, 1f).Should().Equal(Triggered, Triggered, Triggered);
        Run2D(new DistanceTrigger { Distance = 5f }, new Vector2(3f, 4f)).Should().Equal(Triggered);
    }

    [Fact]
    public void Dwell_FiresOnceAfterDwellSeconds_WithinTheRadius_AndAMoveBeyondItSettlesAfresh()
    {
        var dwell = new DwellTrigger { Radius = 0.25f, DwellSeconds = 0.5f };
        Run(dwell, 0f, 1f, 1f, 1f, 1f, 1.25f, 1.6f, 1.6f, 1.6f)
            .Should().Equal(Idle, Ongoing, Ongoing, Triggered, Idle, Idle, Ongoing, Ongoing, Triggered);
    }

    [Fact]
    public void Dwell_Repeat_FiresEveryDwellSeconds_AndLettingGoForgetsThePlace()
        => Run(new DwellTrigger { Radius = 0.25f, DwellSeconds = 0.5f, Repeat = true }, 1f, 1f, 1f, 1f, 1f, 0f, 1f)
            .Should().Equal(Ongoing, Ongoing, Triggered, Ongoing, Triggered, Idle, Ongoing);

    [Fact]
    public void Dwell_Progress_IsZeroUntilSettled()
    {
        var dwell = new DwellTrigger { DwellSeconds = 1f };
        var memory = new TriggerMemory();
        Progress(dwell, memory).Elapsed.Should().Be(0);
        Run(dwell, memory, 0.5f, 0.5f);
        var progress = Progress(dwell, memory);
        (progress.Elapsed, progress.Duration).Should().Be((0.25, 1.0));
    }

    [Fact]
    public void Flick_TowardsADirection_OnlyThatWayFires_AndANewFlickNeedsTheStickBackAtRest()
    {
        var right = new FlickTrigger { Direction = Vector2.Right, SectorDegrees = 90f, MaxSeconds = 0.25f };
        Run2D(right, Vector2.Zero, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(1f, 0f), Vector2.Zero, new Vector2(0.5f, 0f), new Vector2(1f, 0f))
            .Should().Equal(Idle, Idle, Idle, Idle, Idle, Ongoing, Triggered);
    }

    [Fact]
    public void Flick_StartingAlreadyPushed_NeverFires_UntilItRests()
        => Run(new FlickTrigger(), 1f, 1f, 0f, 1f).Should().Equal(Idle, Idle, Idle, Triggered);

    [Fact]
    public void Flick_ReachingTheEdgeAtExactlyMaxSeconds_StillFires()
    {
        Run(new FlickTrigger { MaxSeconds = 0.25f }, 0f, 0.5f, 1f).Should().Equal(Idle, Ongoing, Triggered);
        Run(new FlickTrigger { MaxSeconds = 0.25f }, 0f, 0.5f, 0.5f, 1f).Should().Equal(Idle, Ongoing, Ongoing, Idle);
    }

    [Fact]
    public void Buffer_KeepsAPressTriggered_ForExactlyBufferSeconds_AndANewPressRestartsIt()
    {
        Run(new BufferTrigger { BufferSeconds = 0.5f }, 1f, 0f, 0f, 0f).Should().Equal(Triggered, Triggered, Triggered, Idle);
        Run(new BufferTrigger { BufferSeconds = 0.5f }, 1f, 0f, 1f, 0f, 0f, 0f).Should().Equal(Triggered, Triggered, Triggered, Triggered, Triggered, Idle);
        Run(new BufferTrigger { BufferSeconds = 0.5f }, 0f, 0f).Should().Equal(Idle, Idle);
    }

    [Fact]
    public void Buffer_Progress_IsTheTimeSinceThePress_OnlyWhileTheWindowIsOpen()
    {
        var buffer = new BufferTrigger { BufferSeconds = 0.5f };
        var memory = new TriggerMemory();
        Run(buffer, memory, 1f, 0f);
        (Progress(buffer, memory).Elapsed, Progress(buffer, memory).Duration).Should().Be((0.25, 0.5));
        Run(buffer, memory, 0f, 0f);
        Progress(buffer, memory).Elapsed.Should().Be(0);
    }

    [Fact]
    public void Cooldown_WithoutAUserOrAnAction_NeverBlocks_AndHasNothingLeft()
    {
        var cooldown = new CooldownTrigger { CooldownSeconds = 1f };
        cooldown.Role.Should().Be(TriggerRole.Blocker);
        Run(cooldown, 1f, 0f).Should().Equal(Idle, Idle);
        cooldown.Remaining((InputPlayer)null, Make.Action("a")).Should().Be(0);
        var progress = Progress(cooldown, new TriggerMemory());
        (progress.Elapsed, progress.Duration, progress.Fraction).Should().Be((1.0, 1.0, 1.0));
    }

    // ------------------------------------------------------------------
    //  Sets and roles
    // ------------------------------------------------------------------

    [Fact]
    public void Set_NullOrEmpty_OrOnlyNullAndDisabledTriggers_GoesByTheValue()
    {
        TriggerSet.Evaluate(null, null, new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, Dt).Should().Be(Triggered);
        TriggerSet.Evaluate(Array.Empty<InputTrigger>(), Array.Empty<TriggerMemory>(), Vector4.Zero, ActionValueKind.Axis1D, Dt).Should().Be(Idle);
        var triggers = new InputTrigger[] { null, new HoldTrigger { HoldSeconds = 5f, Enabled = false } };
        TriggerSet.Evaluate(triggers, new TriggerMemory[] { null, new() }, new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, Dt).Should().Be(Triggered);
    }

    [Fact]
    public void Set_AnIdentityRotation_IsAtRest()
    {
        Set(new Vector4(0, 0, 0, 1), ActionValueKind.Quaternion).Should().Be(Idle);
        Set(new Vector4(0, 0.1f, 0, 1), ActionValueKind.Quaternion).Should().Be(Triggered);
    }

    [Fact]
    public void Set_OnlyBlockers_GoesByTheValueUnlessOneBlocks()
    {
        Set(new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Blocker, Ongoing)).Should().Be(Triggered);
        Set(Vector4.Zero, ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Blocker, Idle)).Should().Be(Idle);
        Set(new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Blocker, Triggered)).Should().Be(Idle);
    }

    [Fact]
    public void Set_AnImplicitTriggerAlone_NeedsTheValue_AndAnOngoingExplicitWithAMissingImplicitIsOngoing()
    {
        Set(new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Implicit, Idle)).Should().Be(Ongoing);
        Set(Vector4.Zero, ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Implicit, Idle)).Should().Be(Idle);
        Set(Vector4.Zero, ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Explicit, Triggered), new FixedTrigger(TriggerRole.Implicit, Idle)).Should().Be(Ongoing);
        Set(Vector4.Zero, ActionValueKind.Axis1D, new FixedTrigger(TriggerRole.Explicit, Idle), new FixedTrigger(TriggerRole.Implicit, Triggered)).Should().Be(Idle);
    }

    [Fact]
    public void Set_DisabledTrigger_HasItsMemoryCleared_EachEvaluation()
    {
        var hold = new HoldTrigger { HoldSeconds = 1f, Enabled = false };
        var memory = new TriggerMemory { Timer = 0.75, Flag = true, WasActuated = true, LastPhase = Ongoing };
        TriggerSet.Evaluate(new InputTrigger[] { hold }, new[] { memory }, new Vector4(1, 0, 0, 0), ActionValueKind.Axis1D, Dt);
        (memory.Timer, memory.Flag, memory.WasActuated, memory.LastPhase).Should().Be((0.0, false, false, Idle));
    }

    [Fact]
    public void Set_StructuredValue_IsActuatedByItsFlags_NotItsNumbers_AndFieldTriggersSeeTheirField()
    {
        var down = ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Began, Position = Vector2.Zero, Pressure = 0.8f });
        var ended = ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Ended, Position = new Vector2(50, 50), Pressure = 0f });
        TriggerSet.Evaluate(Array.Empty<InputTrigger>(), Array.Empty<TriggerMemory>(), down, Dt).Should().Be(Triggered, "at the origin, but down");
        TriggerSet.Evaluate(Array.Empty<InputTrigger>(), Array.Empty<TriggerMemory>(), ended, Dt).Should().Be(Idle, "far from the origin, but lifted");

        var strict = new InputTrigger[] { new DownTrigger { ActuationThreshold = 5f } };
        TriggerSet.Evaluate(strict, new[] { new TriggerMemory() }, down, Dt).Should().Be(Triggered, "a structured value ignores the actuation threshold");

        var pressure = new InputTrigger[] { new ThresholdTrigger { Field = ValueField.Pressure, Threshold = 0.5f, Band = 0f } };
        TriggerSet.Evaluate(pressure, new[] { new TriggerMemory() }, down, Dt).Should().Be(Triggered);
        var light = ActionValue.FromTouch(new TouchContact { Phase = ContactPhase.Began, Position = new Vector2(900, 900), Pressure = 0.2f });
        TriggerSet.Evaluate(pressure, new[] { new TriggerMemory() }, light, Dt).Should().Be(Idle, "the pressure, not the position, is measured");
    }

    // ------------------------------------------------------------------
    //  Memory and progress
    // ------------------------------------------------------------------

    [Fact]
    public void TriggerMemory_Reset_ForgetsEverything_AndCopyFrom_SharesTheCustomState()
    {
        var custom = new object();
        var memory = new TriggerMemory
        {
            Timer = 1, Timer2 = 2, Count = 3, Flag = true, WasActuated = true, LastPhase = Triggered,
            PreviousValue = Vector3.One, PreviousValue4 = Vector4.One, Custom = custom,
            PreviousSample = ActionValue.FromInt(4), HasPreviousSample = true,
        };
        var copy = new TriggerMemory();
        copy.CopyFrom(memory);
        (copy.Timer, copy.Timer2, copy.Count, copy.Flag, copy.WasActuated, copy.LastPhase).Should().Be((1.0, 2.0, 3, true, true, Triggered));
        (copy.PreviousValue, copy.PreviousValue4, copy.HasPreviousSample).Should().Be((Vector3.One, Vector4.One, true));
        copy.PreviousSample.Should().Be(ActionValue.FromInt(4));
        copy.Custom.Should().BeSameAs(custom);

        memory.Reset();
        (memory.Timer, memory.Timer2, memory.Count, memory.Flag, memory.WasActuated, memory.LastPhase).Should().Be((0.0, 0.0, 0, false, false, Idle));
        (memory.PreviousValue, memory.PreviousValue4, memory.HasPreviousSample, memory.Custom).Should().Be((Vector3.Zero, Vector4.Zero, false, (object)null));
        memory.PreviousSample.Should().Be(default(ActionValue));
    }

    [Fact]
    public void TriggerMemory_GetCustom_ReplacesAnotherTypesState()
    {
        var memory = new TriggerMemory { Custom = 5 };
        memory.TryGetCustom<List<int>>(out _).Should().BeFalse();
        var list = memory.GetCustom<List<int>>();
        memory.GetCustom<List<int>>().Should().BeSameAs(list);
        memory.TryGetCustom<List<int>>(out var found).Should().BeTrue();
        found.Should().BeSameAs(list);
    }

    [Fact]
    public void TriggerProgress_ClampsBrokenNumbers_AndFractionFallsBackFromTimeToCountToPhase()
    {
        var broken = new TriggerProgress(double.NaN, double.PositiveInfinity, -2, -1);
        (broken.Elapsed, broken.Duration, broken.Count, broken.Target, broken.Remaining, broken.Fraction).Should().Be((0.0, 0.0, 0, 0, 0.0, 0.0));
        new TriggerProgress(-1, 2).Elapsed.Should().Be(0);
        var past = new TriggerProgress(3, 2);
        (past.Remaining, past.Fraction).Should().Be((0.0, 1.0));
        new TriggerProgress(0, 0, 3, 4).Fraction.Should().Be(0.75);
        new TriggerProgress(0, 0, 9, 4).Fraction.Should().Be(1.0);
        new TriggerProgress(1, 4, 9, 4).Fraction.Should().Be(0.25, "a timer is shown before a count");
        new TriggerProgress(0, 0).For(null, null, null, Triggered).Fraction.Should().Be(1.0, "nothing to measure: whether it is triggered");
        new TriggerProgress(0, 0).For(null, null, null, Ongoing).Fraction.Should().Be(0.0);
        new TriggerProgress(0.25, 1, 1, 2).For(new HoldTrigger(), null, null, Ongoing).ToString().Should().Be("HoldTrigger: Ongoing 0.25/1s 1/2");
    }

    [Fact]
    public void TriggersWithNothingToShow_ReportNoProgress()
    {
        foreach (var trigger in new InputTrigger[] { new DownTrigger(), new PressedTrigger(), new ReleasedTrigger(), new ToggleTrigger(), new ChangedTrigger(), new ThresholdTrigger() })
            trigger.TryGetProgress(new TriggerContext(Vector3.Zero, ActionValueKind.Axis1D, 0, new TriggerMemory()), out _).Should().BeFalse(trigger.GetType().Name);
    }

    [Fact]
    public void FieldTargeting_IsOfferedOnlyByTriggersThatMeasureAQuantity()
    {
        foreach (var trigger in new InputTrigger[] { new ThresholdTrigger(), new DistanceTrigger(), new FlickTrigger(), new ReleaseVelocityTrigger() })
            trigger.SupportsFieldTargeting.Should().BeTrue(trigger.GetType().Name);
        foreach (var trigger in new InputTrigger[] { new DownTrigger(), new HoldTrigger(), new TapTrigger(), new PulseTrigger(), new DwellTrigger(), new DirectionTrigger() })
            trigger.SupportsFieldTargeting.Should().BeFalse(trigger.GetType().Name);
    }
}
