using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>TRG-1 … TRG-8, TRG-11 (unit level), TRG-12 roles.</summary>
[Collection("Godot")]
public class TriggerTests
{
    private const double Step = 0.1;

    /// <summary>Feeds one value per tick (0.1 s each) and returns the phases.</summary>
    private static TriggerPhase[] Run(InputTrigger trigger, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Digital, Step, null, memory))).ToArray();
    }

    private static TriggerPhase Set(float value, params InputTrigger[] triggers)
        => TriggerSet.Evaluate(triggers, triggers.Select(_ => new TriggerMemory()).ToArray(), new Vector3(value, 0, 0), ActionValueKind.Digital, Step, null);

    [Fact]
    public void NoTriggers_TriggeredWhileNonZero()
    {
        Set(0.01f).Should().Be(Triggered);
        Set(0f).Should().Be(Idle);
    }

    [Fact]
    public void ActuationThreshold_ZeroIsNeverActuated()
    {
        new DownTrigger { ActuationThreshold = 0f }.IsActuated(Vector3.Zero).Should().BeFalse();
        new DownTrigger { ActuationThreshold = 0f }.IsActuated(new Vector3(0.01f, 0, 0)).Should().BeTrue();
        new DownTrigger { ActuationThreshold = 0.5f }.IsActuated(new Vector3(0.4f, 0, 0)).Should().BeFalse();
    }

    [Fact]
    public void Down_TriggeredWhileActuated()
        => Run(new DownTrigger(), 0, 1, 1, 0.3f, 0).Should().Equal(Idle, Triggered, Triggered, Idle, Idle);

    [Fact]
    public void Pressed_OnlyOnTheFirstTick()
        => Run(new PressedTrigger(), 0, 1, 1, 0, 1).Should().Equal(Idle, Triggered, Idle, Idle, Triggered);

    [Fact]
    public void Released_OngoingThenTriggeredOnRelease()
        => Run(new ReleasedTrigger(), 1, 1, 0, 0).Should().Equal(Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Hold_TriggersAfterHoldTime_EveryTick()
        => Run(new HoldTrigger { HoldSeconds = 0.3f }, 1, 1, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Triggered, Triggered, Idle);

    [Fact]
    public void Hold_OneShot_TriggersOnce()
        => Run(new HoldTrigger { HoldSeconds = 0.2f, OneShot = true }, 1, 1, 1, 1, 0, 1, 1)
            .Should().Equal(Ongoing, Triggered, Idle, Idle, Idle, Ongoing, Triggered);

    [Fact]
    public void Hold_ReleasedEarly_GoesIdle()
        => Run(new HoldTrigger { HoldSeconds = 0.5f }, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Idle);

    [Fact]
    public void Hold_FireOnRelease_TriggersOnReleaseAfterHoldTime()
        => Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.2f }, 1, 1, 1, 0, 0).Should().Equal(Ongoing, Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Hold_FireOnRelease_ReleasedTooEarly_IsIdle()
        => Run(new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.5f }, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Idle);

    [Fact]
    public void Tap_QuickRelease_Triggers()
        => Run(new TapTrigger { TapSeconds = 0.2f }, 1, 1, 0, 0).Should().Equal(Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Tap_HeldTooLong_GoesIdleUntilReleased()
        => Run(new TapTrigger { TapSeconds = 0.2f }, 1, 1, 1, 1, 0).Should().Equal(Ongoing, Ongoing, Idle, Idle, Idle);

    [Fact]
    public void Pulse_TriggersOnStartThenEveryInterval()
        => Run(new PulseTrigger { IntervalSeconds = 0.3f }, 1, 1, 1, 1, 1, 1, 1, 0)
            .Should().Equal(Triggered, Ongoing, Ongoing, Triggered, Ongoing, Ongoing, Triggered, Idle);

    [Fact]
    public void Pulse_WithoutStartPulse()
        => Run(new PulseTrigger { IntervalSeconds = 0.2f, TriggerOnStart = false }, 1, 1, 1)
            .Should().Equal(Ongoing, Ongoing, Triggered);

    [Fact]
    public void Pulse_MaxPulses_ThenIdleUntilRelease()
        => Run(new PulseTrigger { IntervalSeconds = 0.1f, MaxPulses = 2 }, 1, 1, 1, 1, 0, 1)
            .Should().Equal(Triggered, Triggered, Idle, Idle, Idle, Triggered);

    [Fact]
    public void Roles_AnyExplicitTriggers()
        => Set(1f, new PressedTrigger { ActuationThreshold = 2f }, new DownTrigger()).Should().Be(Triggered);

    [Fact]
    public void Roles_ExplicitProgress_IsOngoing()
        => Set(1f, new HoldTrigger { HoldSeconds = 1f }).Should().Be(Ongoing);

    [Fact]
    public void Roles_AllImplicitMustTrigger()
    {
        var always = new FixedTrigger(TriggerRole.Implicit, Triggered);
        var never = new FixedTrigger(TriggerRole.Implicit, Idle);
        Set(1f, always).Should().Be(Triggered, "no explicit triggers: a non-zero value satisfies the explicit side");
        Set(1f, always, never).Should().Be(Ongoing, "the value shows progress but one implicit trigger is missing");
        Set(0f, always).Should().Be(Idle, "an implicit trigger alone does not start anything");
    }

    [Fact]
    public void Roles_BlockerWins()
    {
        var blocker = new FixedTrigger(TriggerRole.Blocker, Triggered);
        Set(1f, new DownTrigger(), blocker).Should().Be(Idle);
        Set(1f, new DownTrigger(), new FixedTrigger(TriggerRole.Blocker, Idle)).Should().Be(Triggered);
    }

    [Fact]
    public void Roles_ImplicitOngoing_KeepsSetOngoing()
        => Set(0f, new DownTrigger(), new FixedTrigger(TriggerRole.Implicit, Ongoing)).Should().Be(Ongoing);

    // Two explicit triggers in a set fire on either; in an All group they need both.
    [Fact]
    public void Group_All_NeedsEveryExplicitTrigger_WhereTheSetNeedsOnlyOne()
    {
        var both = new InputTrigger[] { new FixedTrigger(TriggerRole.Explicit, Triggered), new FixedTrigger(TriggerRole.Explicit, Ongoing) };
        Set(1f, both).Should().Be(Triggered, "a set fires on any explicit trigger");
        Set(1f, TriggerGroup.Of(TriggerGroupMode.All, both)).Should().Be(Ongoing, "the group needs both; one shows progress");
        Set(1f, TriggerGroup.Of(TriggerGroupMode.Any, both)).Should().Be(Triggered);
        Set(1f, TriggerGroup.Of(TriggerGroupMode.All, new FixedTrigger(TriggerRole.Explicit, Idle))).Should().Be(Idle);
    }

    // Inside a group the triggers keep their roles: a cooldown (a blocker) still blocks, a chord still requires.
    [Fact]
    public void Group_KeepsTheRolesOfItsTriggers()
    {
        Set(1f, TriggerGroup.Of(TriggerGroupMode.All, new DownTrigger(), new FixedTrigger(TriggerRole.Blocker, Triggered)))
            .Should().Be(Idle, "a triggered blocker in the group blocks it");
        Set(1f, TriggerGroup.Of(TriggerGroupMode.All, new DownTrigger(), new FixedTrigger(TriggerRole.Blocker, Idle)))
            .Should().Be(Triggered, "a blocker that is not blocking is not needed");
        Set(1f, TriggerGroup.Of(TriggerGroupMode.Any, new FixedTrigger(TriggerRole.Explicit, Triggered), new FixedTrigger(TriggerRole.Implicit, Idle)))
            .Should().Be(Ongoing, "an implicit trigger in the group is required");
        Set(0f, TriggerGroup.Of(TriggerGroupMode.Any, new FixedTrigger(TriggerRole.Implicit, Triggered)))
            .Should().Be(Idle, "an implicit trigger alone does not fire without input, as in a set");
    }

    [Fact]
    public void Group_CountsAsItsGroupRole()
    {
        var blocking = TriggerGroup.Of(TriggerGroupMode.Any, new FixedTrigger(TriggerRole.Explicit, Triggered));
        blocking.GroupRole = TriggerRole.Blocker;
        Set(1f, new DownTrigger(), blocking).Should().Be(Idle);
        var required = TriggerGroup.Of(TriggerGroupMode.All, new FixedTrigger(TriggerRole.Explicit, Idle));
        required.GroupRole = TriggerRole.Implicit;
        Set(1f, new DownTrigger(), required).Should().Be(Ongoing, "an implicit group that does not fire holds the set back");
    }

    [Fact]
    public void Group_HoldAndDirection_FiresOnlyWhenHeldLongEnoughWhilePointingThatWay()
    {
        var group = TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger { HoldSeconds = 0.25f }, new DirectionTrigger());
        var triggers = new InputTrigger[] { group };
        var memories = new[] { new TriggerMemory() };
        TriggerPhase Tick(Vector2 v) => TriggerSet.Evaluate(triggers, memories, new Vector4(v.X, v.Y, 0, 0), ActionValueKind.Axis2D, Step);
        var up = ((DirectionTrigger)group.Triggers[1]).Direction.Normalized();
        Tick(up).Should().Be(Ongoing);
        Tick(up).Should().Be(Ongoing);
        Tick(up).Should().Be(Triggered, "0.3 s held, pointing the right way");
        Tick(-up).Should().Be(Ongoing, "still held, but pointing the wrong way");
    }

    [Fact]
    public void Group_EachTriggerKeepsItsOwnMemory_AndADisabledOneStartsAfresh()
    {
        var shortHold = new HoldTrigger { HoldSeconds = 0.15f };
        var longHold = new HoldTrigger { HoldSeconds = 0.35f };
        var group = TriggerGroup.Of(TriggerGroupMode.All, shortHold, longHold);
        var triggers = new InputTrigger[] { group };
        var memories = new[] { new TriggerMemory() };
        TriggerPhase Tick() => TriggerSet.Evaluate(triggers, memories, new Vector3(1, 0, 0), ActionValueKind.Digital, Step, null);
        Tick().Should().Be(Ongoing);
        Tick().Should().Be(Ongoing);   // 0.2 s: the short hold is done, the long one is not
        Tick().Should().Be(Ongoing);
        Tick().Should().Be(Triggered, "0.4 s: both holds done, each on its own timer");

        longHold.Enabled = false;
        Tick().Should().Be(Triggered, "the long hold is left out");
        longHold.Enabled = true;
        Tick().Should().Be(Ongoing, "switched back on, it starts again");
    }

    [Fact]
    public void Group_WithNothingEnabled_GoesByANonZeroValue_NotItsOwnThreshold()
    {
        var group = TriggerGroup.Of(TriggerGroupMode.All, new FixedTrigger(TriggerRole.Explicit, Idle) { Enabled = false });
        Set(0.3f, group).Should().Be(Triggered, "an empty set fires on any non-zero value");
        Set(0f, group).Should().Be(Idle);
    }

    [Fact]
    public void Group_Nested_AndAGroupInsideItselfStaysIdleQuickly()
    {
        var inner = TriggerGroup.Of(TriggerGroupMode.Any, new FixedTrigger(TriggerRole.Explicit, Triggered));
        Set(1f, TriggerGroup.Of(TriggerGroupMode.All, inner, new DownTrigger())).Should().Be(Triggered);

        var loop = TriggerGroup.Of(TriggerGroupMode.Any);
        for (int i = 0; i < 8; i++) loop.Triggers.Add(loop);   // fanned out: met again at once, not explored
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Set(1f, loop).Should().Be(Idle);
        loop.ReadsOtherActions.Should().BeFalse();
        watch.ElapsedMilliseconds.Should().BeLessThan(1000);
    }

    // A group's triggers can be edited after the plan is made: its action is evaluated at every step, whatever it reads.
    [Fact]
    public void Group_IsScheduledAsUnknown_SoEditsInsideItNeedNoNewPlan()
    {
        var aim = Make.Action("Aim");
        var group = TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger(), new ConditionTrigger { Condition = new ActionHeldCondition { Action = aim } });
        var collector = new ReadCollector(null);
        collector.Trigger(group);
        collector.Known.Should().BeFalse();
        var quiet = new ReadCollector(null);
        quiet.Trigger(TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger()));
        quiet.Known.Should().BeFalse("even a group that reads nothing now may read something after an edit");
    }

    // The same trigger resource in two slots: each slot keeps a memory of its own, also when the group is resized.
    [Fact]
    public void Group_SameTriggerTwice_NeverSharesMemory_WhenTheGroupChanges()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.45f };
        var group = TriggerGroup.Of(TriggerGroupMode.All, hold, hold);
        var triggers = new InputTrigger[] { group };
        var memories = new[] { new TriggerMemory() };
        TriggerPhase Tick() => TriggerSet.Evaluate(triggers, memories, new Vector3(1, 0, 0), ActionValueKind.Digital, Step, null);
        Tick().Should().Be(Ongoing);
        Tick().Should().Be(Ongoing);   // 0.2 s on each slot
        group.Triggers.Add(new DownTrigger());
        Tick().Should().Be(Ongoing);   // 0.3 s
        Tick().Should().Be(Ongoing, "0.4 s: a shared memory would have advanced twice per tick and fired by now");
        Tick().Should().Be(Triggered, "0.5 s on each slot");
    }

    [Fact]
    public void Group_ReorderedTriggers_KeepTheirOwnMemory()
    {
        var shortHold = new HoldTrigger { HoldSeconds = 0.15f };
        var longHold = new HoldTrigger { HoldSeconds = 0.35f };
        var group = TriggerGroup.Of(TriggerGroupMode.All, shortHold, longHold);
        var triggers = new InputTrigger[] { group };
        var memories = new[] { new TriggerMemory() };
        TriggerPhase Tick() => TriggerSet.Evaluate(triggers, memories, new Vector3(1, 0, 0), ActionValueKind.Digital, Step, null);
        Tick();
        Tick();
        Tick();   // 0.3 s
        group.Triggers.Clear();
        group.Triggers.Add(longHold);
        group.Triggers.Add(shortHold);
        Tick().Should().Be(Triggered, "both holds carried their time over the swap (0.4 s)");
    }

    [Fact]
    public void Group_BlockerWithNothingEnabled_NeverBlocks()
    {
        var blocker = TriggerGroup.Of(TriggerGroupMode.Any, new FixedTrigger(TriggerRole.Explicit, Triggered) { Enabled = false });
        blocker.GroupRole = TriggerRole.Blocker;
        Set(1f, new DownTrigger(), blocker).Should().Be(Triggered);
    }

    // A project's subclass of a built-in stage that reads another action itself is scheduled as unknown, even though the
    // built-in's own answer (no action set) would say it reads nothing.
    [Fact]
    public void ProjectSubclassesOfBuiltInStages_CountAsReadingOtherActions()
    {
        new CombineModifier().ReadsOtherActions.Should().BeFalse("no action: the built-in reads nothing");
        new CombineSubclass().ReadsOtherActions.Should().BeTrue();
        new ActionHeldCondition().ReadsOtherActions.Should().BeFalse();
        new HeldSubclass().ReadsOtherActions.Should().BeTrue();
        new ConditionTrigger { Condition = new HeldSubclass() }.ReadsOtherActions.Should().BeTrue();
        new NotCondition { Condition = new HeldSubclass() }.ReadsOtherActions.Should().BeTrue();
    }

    public partial class CombineSubclass : CombineModifier { }

    public partial class HeldSubclass : ActionHeldCondition { }
    [Fact]
    public void Group_Validator_ReportsACycle_AnEmptyGroup_AndChecksTheTriggersInside()
    {
        var action = Make.Action("Fire");
        var loop = TriggerGroup.Of(TriggerGroupMode.Any);
        loop.Triggers.Add(loop);
        var empty = TriggerGroup.Of(TriggerGroupMode.All, new DownTrigger { Enabled = false });
        var holding = TriggerGroup.Of(TriggerGroupMode.All, new ConditionTrigger());   // a Condition trigger without a condition
        var context = Make.Context("C", Make.Bind(action, Key.F, loop), Make.Bind(action, Key.G, empty), Make.Bind(action, Key.H, holding));
        var issues = BindingValidator.Validate(new[] { context }).ToList();
        issues.Should().Contain(i => i.Rule == IssueRules.TriggerGroupCycle);
        issues.Should().Contain(i => i.Rule == IssueRules.EmptyTriggerGroup);
        issues.Should().Contain(i => i.Rule == IssueRules.MissingCondition && i.Subject.Contains("trigger 1, trigger 1"));

        // A macro inside a group fires its binding: no "no input" for it.
        var special = Make.Action("Special");
        var macro = TriggerGroup.Of(TriggerGroupMode.Any, new SequenceTrigger { Sequence = InputSequence.Chain(TriggerNode.Of(InputSource.ForKey(Key.A), new PressedTrigger())) });
        BindingValidator.Validate(new[] { Make.Context("M", Make.Bind(special, InputSource.Nothing(), macro)) })
            .Should().NotContain(i => i.Rule == IssueRules.NoInput);
    }
    [Fact]
    public void Disabled_IsLeftOutOfTheSet()
    {
        var never = new FixedTrigger(TriggerRole.Implicit, Idle) { Enabled = false };
        Set(1f, new DownTrigger(), never).Should().Be(Triggered, "a disabled implicit trigger does not hold the set back");
        var blocker = new FixedTrigger(TriggerRole.Blocker, Triggered) { Enabled = false };
        Set(1f, new DownTrigger(), blocker).Should().Be(Triggered, "a disabled blocker blocks nothing");
        var explicitNever = new FixedTrigger(TriggerRole.Explicit, Idle) { Enabled = false };
        Set(1f, explicitNever).Should().Be(Triggered, "with every trigger disabled the set acts as an empty one");
        Set(0f, explicitNever).Should().Be(Idle);
    }

    [Fact]
    public void Disabled_ClearsItsMemory_SoItStartsAfreshWhenEnabled()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.25f };
        var triggers = new InputTrigger[] { hold };
        var memories = new[] { new TriggerMemory() };
        TriggerPhase Tick(float value) => TriggerSet.Evaluate(triggers, memories, new Vector3(value, 0, 0), ActionValueKind.Digital, Step, null);

        Tick(1f).Should().Be(Ongoing);
        Tick(1f).Should().Be(Ongoing);   // 0.2 s held
        hold.Enabled = false;
        Tick(1f).Should().Be(Triggered, "disabled: the set is empty and the value is non-zero");
        hold.Enabled = true;
        Tick(1f).Should().Be(Ongoing, "the hold starts again instead of carrying its 0.2 s over");
        Tick(1f).Should().Be(Ongoing);
        Tick(1f).Should().Be(Triggered);
    }

    [Fact]
    public void Disabled_InABinding_LetsTheActionFireOnItsValue()
    {
        var action = Make.Action("Fire");
        var hold = new HoldTrigger { HoldSeconds = 10f };
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(action, Key.F, hold)));
        rig.Press(Key.F).Tick();
        rig.Player.IsTriggered(action).Should().BeFalse();
        hold.Enabled = false;
        rig.Tick();
        rig.Player.IsTriggered(action).Should().BeTrue();
    }

    [Fact]
    public void Memory_IsPerInstance_SoSharedResourcesDoNotInterfere()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.2f };
        var a = new TriggerMemory();
        var b = new TriggerMemory();
        hold.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Digital, Step, null, a));
        hold.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Digital, Step, null, a)).Should().Be(Triggered);
        hold.Evaluate(new TriggerContext(Vector3.Right, ActionValueKind.Digital, Step, null, b)).Should().Be(Ongoing);
    }
}

/// <summary>A test trigger that always reports the same phase with a chosen role.</summary>
public partial class FixedTrigger : InputTrigger
{
    private readonly TriggerRole _role;
    private readonly TriggerPhase _phase;

    public FixedTrigger() { }

    public FixedTrigger(TriggerRole role, TriggerPhase phase)
    {
        _role = role;
        _phase = phase;
    }

    public override TriggerRole Role => _role;

    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => _phase;
}
