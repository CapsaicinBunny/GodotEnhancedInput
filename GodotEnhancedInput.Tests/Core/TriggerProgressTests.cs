using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// #44: read-only trigger progress (<see cref="InputUser.GetTriggerProgress(EnhancedInputAction)"/>) for hold, tap,
/// multi-tap, pulse, cooldown, dwell and buffer, and <see cref="PulseTrigger.MissedPulses"/>, the pulse policy after a
/// long frame.
/// </summary>
[Collection("Godot")]
public sealed class TriggerProgressTests
{
    private const double Tolerance = Rig.Dt + 1e-6;   // where a press lands within its tick

    private sealed class Setup : IDisposable
    {
        public readonly UserRig Rig = new();
        public readonly EnhancedInputAction Action;
        public readonly ActionBinding Binding;
        public readonly EnhancedInputMappingContext Context;

        public Setup(string name, params Resource[] extras)
        {
            Action = Make.Action(name);
            Binding = Make.Bind(Action, Key.Space, extras);
            Context = Make.Context(name, Binding);
            Rig.Add(Context).Tick();
        }

        public InputUser User => Rig.User;

        public Setup Press() { User.Feed(Tests.Rig.KeyEvent(Key.Space, true)); return this; }
        public Setup Release() { User.Feed(Tests.Rig.KeyEvent(Key.Space, false)); return this; }
        public Setup Tick(int ticks = 1, double dt = Tests.Rig.Dt) { Rig.Tick(ticks, dt); return this; }

        public TriggerProgress Only()
        {
            var all = User.GetTriggerProgress(Action);
            all.Should().ContainSingle();
            return all[0];
        }

        public void Dispose() => Rig.Dispose();
    }

    [Fact]
    public void Hold_FillsWhileHeld_ThenEmptiesOnRelease()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.5f };
        using var s = new Setup("progress_hold", hold);

        var idle = s.Only();
        idle.Trigger.Should().BeSameAs(hold);
        idle.Binding.Should().BeSameAs(s.Binding);
        idle.Context.Should().BeSameAs(s.Context);
        idle.Phase.Should().Be(Idle);
        idle.Elapsed.Should().Be(0);
        idle.Duration.Should().BeApproximately(0.5, 1e-6);
        idle.Fraction.Should().Be(0);

        s.Press().Tick(15);
        var half = s.Only();
        half.Phase.Should().Be(Ongoing);
        half.Elapsed.Should().BeApproximately(0.25, Tolerance);
        half.Remaining.Should().BeApproximately(0.25, Tolerance);
        half.Fraction.Should().BeApproximately(0.5, 2 * Tolerance);

        s.Tick(20);
        var full = s.Only();
        full.Phase.Should().Be(Triggered);
        full.Fraction.Should().Be(1);
        full.Remaining.Should().Be(0);

        s.Release().Tick();
        s.Only().Elapsed.Should().Be(0);
        s.Only().Phase.Should().Be(Idle);
    }

    [Fact]
    public void Hold_DurationFollowsTheUsersHoldTimeScale()
    {
        using var s = new Setup("progress_hold_scaled", new HoldTrigger { HoldSeconds = 0.5f });
        s.User.Settings.SetValue(InputTrigger.HoldTimeScaleSetting, 2.0);
        s.Only().Duration.Should().BeApproximately(1.0, 1e-6);
    }

    [Fact]
    public void BetweenTicks_ProgressDoesNotMove()
    {
        using var s = new Setup("progress_still", new HoldTrigger { HoldSeconds = 1f });
        s.Press().Tick(10);
        double elapsed = s.Only().Elapsed;
        s.Only().Elapsed.Should().Be(elapsed);
        s.User.GetTriggerProgress(s.Action)[0].Elapsed.Should().Be(elapsed);
    }

    [Fact]
    public void Tap_ShowsThePress_AndMultiTap_TheTapsAndTheGap()
    {
        using (var single = new Setup("progress_tap", new TapTrigger { TapSeconds = 0.2f }))
        {
            single.Press().Tick(6);
            var p = single.Only();
            p.Elapsed.Should().BeApproximately(0.1, Tolerance);
            p.Duration.Should().BeApproximately(0.2, 1e-6);
            p.Target.Should().Be(1);
        }

        using var s = new Setup("progress_double_tap", new TapTrigger { Taps = 2, TapSeconds = 0.2f, GapSeconds = 0.3f });
        s.Press().Tick(3);
        var pressing = s.Only();
        pressing.Count.Should().Be(0);
        pressing.Target.Should().Be(2);
        pressing.Duration.Should().BeApproximately(0.2, 1e-6);   // the longest tap

        s.Release().Tick(6);
        var between = s.Only();
        between.Phase.Should().Be(Ongoing);
        between.Count.Should().Be(1);
        between.Duration.Should().BeApproximately(0.3, 1e-6);    // the longest gap
        between.Elapsed.Should().BeApproximately(0.1, Tolerance);
        between.Fraction.Should().BeApproximately(1.0 / 3.0, 2 * Tolerance);

        s.Tick(30);   // the gap passes: the sequence starts over
        s.Only().Count.Should().Be(0);
        s.Only().Elapsed.Should().Be(0);
    }

    [Fact]
    public void Pulse_CountsPulses_AndTheWaitForTheNext()
    {
        using var s = new Setup("progress_pulse", new PulseTrigger { IntervalSeconds = 0.25f, InitialDelaySeconds = 0.5f, MaxPulses = 3 });
        s.Press().Tick();
        var first = s.Only();
        first.Count.Should().Be(1);
        first.Target.Should().Be(3);
        first.Duration.Should().BeApproximately(0.5, 1e-6);   // the initial delay before the second pulse

        s.Tick(32);   // past the delay: the interval now
        var second = s.Only();
        second.Count.Should().Be(2);
        second.Duration.Should().BeApproximately(0.25, 1e-6);

        s.Release().Tick();
        s.Only().Count.Should().Be(0);
    }

    [Fact]
    public void Pulse_CatchUp_FiresTheMissedPulses_OnePerEvaluation()
    {
        var pulse = new PulseTrigger { IntervalSeconds = 0.1f };   // CatchUp by default
        pulse.MissedPulses.Should().Be(MissedPulses.CatchUp);
        var memory = new TriggerMemory();
        Run(pulse, memory, 0.01).Should().Be(Triggered);   // the press
        Run(pulse, memory, 0.35).Should().Be(Triggered);   // a long frame: one pulse, 0.25 s owed
        memory.Timer.Should().BeApproximately(0.25, 1e-6);
        Run(pulse, memory, 0.01).Should().Be(Triggered);
        Run(pulse, memory, 0.01).Should().Be(Triggered);
        Run(pulse, memory, 0.01).Should().Be(Ongoing);     // on time again
        memory.Count.Should().Be(4);
    }

    [Fact]
    public void Pulse_Skip_FiresOne_AndDropsTheMissedPulses()
    {
        var pulse = new PulseTrigger { IntervalSeconds = 0.1f, MissedPulses = MissedPulses.Skip };
        var memory = new TriggerMemory();
        Run(pulse, memory, 0.01).Should().Be(Triggered);
        Run(pulse, memory, 0.35).Should().Be(Triggered);   // one pulse; the beat stays: 0.05 s into the next interval
        memory.Timer.Should().BeApproximately(0.05, 1e-6);
        Run(pulse, memory, 0.01).Should().Be(Ongoing);
        Run(pulse, memory, 0.04).Should().Be(Triggered);   // on the beat
        memory.Count.Should().Be(3);
    }

    [Fact]
    public void Pulse_Skip_OnTime_IsTheSameAsCatchUp()
    {
        var catchUp = new PulseTrigger { IntervalSeconds = 0.1f, InitialDelaySeconds = 0.3f };
        var skip = new PulseTrigger { IntervalSeconds = 0.1f, InitialDelaySeconds = 0.3f, MissedPulses = MissedPulses.Skip };
        TriggerMemory a = new(), b = new();
        for (int i = 0; i < 40; i++) Run(skip, b, 1.0 / 60.0).Should().Be(Run(catchUp, a, 1.0 / 60.0));
    }

    [Fact]
    public void Cooldown_MatchesRemaining()
    {
        var cooldown = new CooldownTrigger { CooldownSeconds = 1f };
        using var s = new Setup("progress_cooldown", new PressedTrigger(), cooldown);
        var ready = s.Only();   // the pressed trigger has nothing to show
        ready.Trigger.Should().BeSameAs(cooldown);
        ready.Remaining.Should().Be(0);
        ready.Fraction.Should().Be(1);

        s.Press().Tick().Release().Tick(15);
        var cooling = s.Only();
        cooling.Remaining.Should().BeApproximately(cooldown.Remaining(s.User, s.Action), 1e-9);
        cooling.Remaining.Should().BeApproximately(0.75, Tolerance);
        cooling.Phase.Should().Be(Triggered);   // a blocker blocking
    }

    [Fact]
    public void Buffer_ShowsTheWindow()
    {
        using var s = new Setup("progress_buffer", new BufferTrigger { BufferSeconds = 0.2f });
        s.Only().Elapsed.Should().Be(0);
        s.Press().Tick().Release().Tick(5);
        var open = s.Only();
        open.Phase.Should().Be(Triggered);
        open.Elapsed.Should().BeApproximately(5 * Rig.Dt, Tolerance);
        open.Duration.Should().BeApproximately(0.2, 1e-6);
        s.Tick(20);
        s.Only().Elapsed.Should().Be(0);
        s.Only().Phase.Should().Be(Idle);
    }

    [Fact]
    public void Dwell_ShowsTheTimeSettled()
    {
        var dwell = new DwellTrigger { DwellSeconds = 0.5f, Radius = 0.1f };
        var memory = new TriggerMemory();
        dwell.Evaluate(new TriggerContext(new Vector3(0.5f, 0.5f, 0f), ActionValueKind.Axis2D, 0.1, memory));
        dwell.Evaluate(new TriggerContext(new Vector3(0.5f, 0.5f, 0f), ActionValueKind.Axis2D, 0.1, memory));
        dwell.TryGetProgress(new TriggerContext(Vector3.Zero, ActionValueKind.Axis2D, 0, memory), out var progress).Should().BeTrue();
        progress.Elapsed.Should().BeApproximately(0.1, 1e-6);
        progress.Duration.Should().BeApproximately(0.5, 1e-6);
    }

    [Fact]
    public void TriggersInsideGroups_AreListed_AndDisabledOnesAreNot()
    {
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var off = new TapTrigger { Enabled = false };
        var offGroup = TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger());
        offGroup.Enabled = false;
        using var s = new Setup("progress_group", TriggerGroup.Of(TriggerGroupMode.All, hold, new PressedTrigger()), off, offGroup);
        s.Only().Trigger.Should().BeSameAs(hold);   // before the group's first evaluation too
        s.Press().Tick(30);
        var p = s.Only();
        p.Trigger.Should().BeSameAs(hold);
        p.Elapsed.Should().BeApproximately(0.5, Tolerance);
    }

    [Fact]
    public void TheActionsOwnTriggers_ComeAfterTheBindings_WithNoBinding()
    {
        var own = new HoldTrigger { HoldSeconds = 1f };
        var action = Make.Action("progress_action_triggers");
        action.Triggers.Add(own);
        var bound = new TapTrigger();
        var binding = Make.Bind(action, Key.Space, bound);
        using var rig = new UserRig().Add(Make.Context("progress_action_triggers", binding));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(6);
        var all = rig.User.GetTriggerProgress(action);
        all.Should().HaveCount(2);
        all[0].Trigger.Should().BeSameAs(bound);
        all[0].Binding.Should().BeSameAs(binding);
        all[1].Trigger.Should().BeSameAs(own);
        all[1].Binding.Should().BeNull();
        all[1].Context.Should().BeNull();
    }

    [Fact]
    public void ACustomTrigger_CanShowProgress()
    {
        using var s = new Setup("progress_custom", new CountingTrigger());
        s.Press().Tick(3);
        var p = s.Only();
        p.Count.Should().Be(4);   // evaluations held: the press's step and three frame steps
        p.Target.Should().Be(10);
        p.Fraction.Should().BeApproximately(0.4, 1e-9);
    }

    [Fact]
    public void TheFillingOverload_AppendsAndCounts_AndAClosedUserHasNone()
    {
        using var s = new Setup("progress_fill", new HoldTrigger(), new TapTrigger());
        var into = new List<TriggerProgress> { default };
        s.User.GetTriggerProgress(s.Action, into).Should().Be(2);
        into.Should().HaveCount(3);
        Assert.Throws<ArgumentNullException>(() => s.User.GetTriggerProgress(s.Action, null));
        Assert.Throws<ArgumentNullException>(() => s.User.GetTriggerProgress(null));

        s.User.Close();
        s.User.GetTriggerProgress(s.Action).Should().BeEmpty();
    }

    [Fact]
    public void GDScript_ReadsTheProgressAsDictionaries()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.5f };
        using var s = new Setup("progress_gdscript", hold);
        s.Press().Tick(15);
        var all = s.User.Call("get_trigger_progress", s.Action).AsGodotArray();
        all.Count.Should().Be(1);
        var d = all[0].AsGodotDictionary();
        d["trigger"].AsGodotObject().Should().BeSameAs(hold);
        d["binding"].AsGodotObject().Should().BeSameAs(s.Binding);
        d["phase"].AsInt32().Should().Be((int)TriggerPhase.Ongoing);
        d["duration"].AsDouble().Should().BeApproximately(0.5, 1e-6);
        d["fraction"].AsDouble().Should().BeApproximately(0.5, 2 * Tolerance);
        foreach (var key in new[] { "context", "elapsed", "remaining", "count", "target" }) d.ContainsKey(key).Should().BeTrue();
        s.User.Call("get_trigger_progress", "progress_gdscript").AsGodotArray().Count.Should().Be(1);
    }

    [Fact]
    public void AGroupHoldingItself_IsWalkedOnce()
    {
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var inner = TriggerGroup.Of(TriggerGroupMode.All, hold);
        var outer = TriggerGroup.Of(TriggerGroupMode.All, inner);
        inner.Triggers.Add(outer);   // outer → inner → outer: a cycle through two groups
        outer.Triggers.Add(outer);   // and one straight back to itself
        using var s = new Setup("progress_cycle", outer);
        s.Only().Trigger.Should().BeSameAs(hold);   // before any evaluation, where no group memory exists yet
        s.Press().Tick(30);
        s.Only().Trigger.Should().BeSameAs(hold);
    }

    [Fact]
    public void AnEditedGroup_ShowsItsTriggersAsTheyAreNow()
    {
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var tap = new TapTrigger();
        var group = TriggerGroup.Of(TriggerGroupMode.All, hold, tap);
        using var s = new Setup("progress_edited_group", group);
        s.Press().Tick(10);
        s.User.GetTriggerProgress(s.Action).Select(p => p.Trigger).Should().Equal(hold, tap);
        group.Triggers.Remove(hold);   // edited between ticks
        s.Only().Trigger.Should().BeSameAs(tap);
    }

    [Fact]
    public void ANonFiniteTime_ShowsNothing()
    {
        new TriggerProgress(double.NaN, 1.0).Fraction.Should().Be(0.0);
        new TriggerProgress(double.PositiveInfinity, 1.0).Elapsed.Should().Be(0.0);
    }

    [Fact]
    public void ACustomTrigger_WritingToItsMemory_ChangesNothingTheEvaluatorKeeps()
    {
        using var s = new Setup("progress_vandal", new VandalTrigger());
        s.Press().Tick(3);
        s.Only().Count.Should().Be(4);
        s.Only().Count.Should().Be(4);   // the write during the first read was to a copy
        s.Tick();
        s.Only().Count.Should().Be(5);
    }

    [Fact]
    public void ACustomTriggerThatThrows_OrReadsProgressAgain_LeavesTheReaderSound()
    {
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var other = Make.Action("progress_reentrant_other");
        var reader = new ReadingTrigger();
        var action = Make.Action("progress_reentrant");
        using var rig = new UserRig().Add(Make.Context("progress_reentrant",
            Make.Bind(action, Key.Space, TriggerGroup.Of(TriggerGroupMode.All, reader, hold)),
            Make.Bind(other, Key.Space, TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger { HoldSeconds = 2f }))));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(30);
        reader.Read = () => rig.User.GetTriggerProgress(other);
        var all = rig.User.GetTriggerProgress(action);
        all.Select(p => p.Trigger).Should().Equal(reader, hold);   // the inner read did not cut the outer walk
        reader.Inner.Should().ContainSingle().Which.Duration.Should().BeApproximately(2.0, 1e-6);

        reader.Read = () => throw new InvalidOperationException("a custom trigger failed");
        Assert.Throws<InvalidOperationException>(() => rig.User.GetTriggerProgress(action));
        reader.Read = null;
        rig.User.GetTriggerProgress(action).Should().HaveCount(2, "the next read starts clean");
    }

    [Fact]
    public void TheFillingOverload_AllocatesNothing_OnceWarm()
    {
        var action = Make.Action("progress_alloc");
        action.Triggers.Add(new HoldTrigger { HoldSeconds = 1f });
        var binding = Make.Bind(action, Key.Space,
            TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger(), TriggerGroup.Of(TriggerGroupMode.Any, new TapTrigger())), new PulseTrigger());
        using var rig = new UserRig().Add(Make.Context("progress_alloc", binding));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(5);
        var into = new List<TriggerProgress>(16);
        rig.User.GetTriggerProgress(action, into);
        into.Clear();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            into.Clear();
            rig.User.GetTriggerProgress(action, into);
        }
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        into.Should().HaveCount(4);
    }

    private static TriggerPhase Run(InputTrigger trigger, TriggerMemory memory, double delta)
        => trigger.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Digital, delta, memory));

    /// <summary>Counts the evaluations it is held, of ten.</summary>
    public partial class CountingTrigger : InputTrigger
    {
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            context.Memory.Count = actuated ? context.Memory.Count + 1 : 0;
            return actuated ? Ongoing : Idle;
        }

        public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
        {
            progress = new TriggerProgress(0, 0, context.Memory.Count, 10);
            return true;
        }
    }

    /// <summary>Counts like <see cref="CountingTrigger"/>, and scribbles on its memory when read.</summary>
    public partial class VandalTrigger : CountingTrigger
    {
        public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
        {
            bool shown = base.TryGetProgress(context, out progress);
            context.Memory.Count = 1000;
            context.Memory.Timer = 99;
            return shown;
        }
    }

    /// <summary>Shows progress after running <see cref="Read"/>: a read of other progress, or a failure.</summary>
    public partial class ReadingTrigger : CountingTrigger
    {
        public Func<IReadOnlyList<TriggerProgress>> Read;
        public IReadOnlyList<TriggerProgress> Inner;

        public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
        {
            if (Read != null) Inner = Read();
            return base.TryGetProgress(context, out progress);
        }
    }
}
