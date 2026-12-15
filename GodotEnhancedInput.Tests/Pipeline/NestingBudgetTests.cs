using System.Diagnostics;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The work budget of one evaluation (<c>ReentryGuard.MaxEntries</c>, 16,384 trigger groups, macros and branch
/// modifiers entered by one binding's stages, or one action's), and the validator's checks that count as players do:
/// depth of all kinds together, and entries where a stage reached many ways counts once per way
/// (<c>nesting-too-many-paths</c>). Owner decision 7 of the Step 6 follow-ups: graphs that used to stall a tick for
/// seconds are cut like ones nested too deep (the binding gives nothing), and a graph the runtime cuts is never one the
/// validator calls fine. Expectations are worked out from the graphs' shapes, not from a run.
/// </summary>
[Collection("Godot")]
public class NestingBudgetTests
{
    private sealed record Outcome(bool Fired, bool CutForWork, bool CutForDepth, double MsPerTick, string[] Errors);

    private static Outcome Run(EnhancedInputMappingContext context, EnhancedInputAction action, Key key)
    {
        var errors = BindingValidator.Validate(new[] { context }).Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Rule).Distinct().ToArray();
        using var rig = new Rig().Add(context);
        int fired = 0;
        rig.Player.ActionEventRaised += e => { if (e.Event == ActionEvents.Triggered && e.Action == action) fired++; };
        int refusals = ReentryGuard.DepthRefusals;
        rig.Press(key).Tick(1);
        bool cut = ReentryGuard.DepthRefusals != refusals;
        bool forWork = cut && ReentryGuard.LastRefusalWasWork;
        var watch = Stopwatch.StartNew();
        rig.Tick(2);
        double ms = watch.Elapsed.TotalMilliseconds / 2;
        rig.Player.IsTriggered(action).Should().Be(fired > 0, "an action cut for its nesting is not triggered either");
        return new Outcome(fired > 0, forWork, cut && !forWork, ms, errors);
    }

    // A group holding the next group twice, depth levels: 2^depth - 1 groups entered at each evaluation.
    private static (EnhancedInputMappingContext, EnhancedInputAction) GroupDiamond(int depth)
    {
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < depth; i++)
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            outer.Triggers.Add(group);
            group = outer;
        }
        return (Make.Context("C", Make.Bind(jump, Key.Space, group)), jump);
    }

    // Macros in macros, each a single Trigger step on Space, the innermost a Down trigger. Today a macro steps the one
    // inside it about 2.6 times (issue #128): depth d enters F(2d) macros (1, 3, 8, 21, ... 6,765 at 10, 17,711 at 11).
    private static (EnhancedInputMappingContext, EnhancedInputAction) MacroChain(int depth)
    {
        var jump = Make.Action("jump");
        var first = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
        first.Triggers.Add(new DownTrigger());
        var inner = InputSequence.Chain(first);
        for (int i = 1; i < depth; i++)
        {
            var step = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
            step.Triggers.Add(new SequenceTrigger { Sequence = inner });
            inner = InputSequence.Chain(step);
        }
        return (Make.Context("C", Make.Bind(jump, Key.Space, new SequenceTrigger { Sequence = inner })), jump);
    }

    // group -> Sequence trigger -> macro -> Trigger step -> group -> ...: pairs of each, 2 x pairs + 1 levels.
    private static (EnhancedInputMappingContext, EnhancedInputAction) Mixed(int pairs)
    {
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 0; i < pairs; i++)
        {
            var step = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
            step.Triggers.Add(group);
            var outer = new TriggerGroup();
            outer.Triggers.Add(new SequenceTrigger { Sequence = InputSequence.Chain(step) });
            group = outer;
        }
        return (Make.Context("C", Make.Bind(jump, Key.Space, group)), jump);
    }

    // Distinct groups (nothing shared), depth levels below the root, fan-out each: (fan^(depth+1) - 1) / (fan - 1) groups.
    private static TriggerGroup Tree(int depth, int fan)
    {
        var group = new TriggerGroup { Mode = TriggerGroupMode.Any };
        if (depth == 0) group.Triggers.Add(new DownTrigger());
        else for (int i = 0; i < fan; i++) group.Triggers.Add(Tree(depth - 1, fan));
        return group;
    }

    private static BranchModifier BranchDiamond(int depth, BranchMix mix)
    {
        BranchModifier New() => mix == BranchMix.Blend ? new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Fixed, Weight = 0.5f } : new BranchModifier();
        var branch = New();
        branch.Then.Add(new NegateModifier());
        branch.Else.Add(new NegateModifier());
        for (int i = 1; i < depth; i++)
        {
            var outer = New();
            outer.Then.Add(branch);
            outer.Else.Add(branch);
            branch = outer;
        }
        return branch;
    }

    [Theory]
    [InlineData(14, true)]    // 16,383 entries: within the budget
    [InlineData(15, false)]   // 32,767
    [InlineData(40, false)]   // about 10^12: was a stall
    public void AGroupHeldTwiceAtEveryLevel_RunsWithinTheBudget_AndPastItIsCut_AsTheValidatorSays(int depth, bool fires)
    {
        var (context, jump) = GroupDiamond(depth);
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().Be(fires);
        outcome.CutForWork.Should().Be(!fires);
        outcome.Errors.Contains(IssueRules.NestingTooManyPaths).Should().Be(!fires);
        outcome.Errors.Should().NotContain(IssueRules.NestingTooDeep, "it is shallow");
        outcome.MsPerTick.Should().BeLessThan(1_000, "a cut evaluation stops at the budget");
    }

    [Theory]
    [InlineData(10, BranchMix.Blend, -1f)]   // 1,023 entries
    [InlineData(15, BranchMix.Blend, 0f)]    // 32,767: cut, the binding gives nothing
    [InlineData(40, BranchMix.Blend, 0f)]
    [InlineData(60, BranchMix.Switch, -1f)]  // a Switch runs one chain: 60 entries, however many ways there are
    public void ABranchHeldByBothChains_CountsBothOnlyWhenItBlendsThem(int depth, BranchMix mix, float expected)
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var binding = Make.Bind(steer, Key.D);
        binding.Modifiers.Add(BranchDiamond(depth, mix));
        var context = Make.Context("C", binding);
        var errors = BindingValidator.Validate(new[] { context }).Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Rule).ToArray();
        errors.Contains(IssueRules.NestingTooManyPaths).Should().Be(expected == 0f);
        using var rig = new Rig().Add(context);
        rig.Press(Key.D).Tick(2);
        rig.Player.GetState(steer).Value.Raw.X.Should().Be(expected, "two negations blended half and half, or one chain's");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(16)]
    [InlineData(40)]   // was a stall far past any wait
    public void MacrosInMacros_AreCutAtTheBudget_AndTheValidatorNeverMissesOneThatIs(int depth)
    {
        var (context, jump) = MacroChain(depth);
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().Be(depth <= 10, "10 deep enters 6,765 macros, 11 deep 17,711");
        outcome.CutForWork.Should().Be(depth > 10);
        outcome.MsPerTick.Should().BeLessThan(1_000);
        // The validator counts three steppings a level, an upper bound of today's 2.6 (issue #128): from 10 deep it
        // reports, one level early, never late.
        outcome.Errors.Contains(IssueRules.NestingTooManyPaths).Should().Be(depth >= 10);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(8, true)]
    [InlineData(10, false)]   // within depth 64, cut for work
    [InlineData(31, false)]   // 63 levels: did not finish a tick in 300 s before the budget
    public void GroupsAndMacrosInTurn_AreCutForWork_AndTheValidatorSaysSo(int pairs, bool fires)
    {
        var (context, jump) = Mixed(pairs);
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().Be(fires);
        outcome.CutForWork.Should().Be(!fires);
        outcome.Errors.Contains(IssueRules.NestingTooManyPaths).Should().Be(!fires);
        outcome.MsPerTick.Should().BeLessThan(1_000);
    }

    [Fact]
    public void GroupsAndMacrosInTurn_DeeperThanTheLimitTogether_AreTooDeep_ForTheValidatorToo()
    {
        // 40 of each: 81 levels together, each kind within 64 on its own (the validator's false success before).
        var (context, jump) = Mixed(40);
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().BeFalse();
        outcome.CutForDepth.Should().BeTrue();
        outcome.Errors.Should().Contain(IssueRules.NestingTooDeep).And.NotContain(IssueRules.NestingTooManyPaths, "one error says the binding gives nothing");
    }

    [Theory]
    [InlineData(6, 4)]    // 5,461 distinct groups
    [InlineData(4, 10)]   // 11,111
    public void ALargeTreeOfDistinctGroups_WithinTheBudget_Fires_AndIsNotReported(int depth, int fan)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space, Tree(depth, fan)));
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().BeTrue();
        outcome.CutForWork.Should().BeFalse();
        outcome.Errors.Should().BeEmpty();
    }

    [Fact]
    public void EachBindingHasABudgetOfItsOwn()
    {
        // Two bindings of 11,111 groups each: 22,222 together, over one budget, within each binding's own.
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space, Tree(4, 10)), Make.Bind(jump, Key.K, Tree(4, 10)));
        var outcome = Run(context, jump, Key.K);
        outcome.Fired.Should().BeTrue("the binding on K is evaluated after the one on Space, with a budget of its own");
        outcome.CutForWork.Should().BeFalse();
        outcome.Errors.Should().BeEmpty();
    }

    [Fact]
    public void AnActionsOwnStagesHaveABudgetApartFromItsBindings()
    {
        var jump = Make.Action("jump");
        jump.Triggers.Add(Tree(4, 10));
        var context = Make.Context("C", Make.Bind(jump, Key.Space, Tree(4, 10)));
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().BeTrue();
        outcome.CutForWork.Should().BeFalse();
        outcome.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ACycleAcrossKinds_IsStillACycle()
    {
        // group -> Sequence trigger -> macro -> step -> the same group.
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        var step = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
        step.Triggers.Add(group);
        group.Triggers.Add(new SequenceTrigger { Sequence = InputSequence.Chain(step) });
        var errors = BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(jump, Key.Space, group)) }).Select(i => i.Rule).ToArray();
        errors.Should().Contain(IssueRules.SequenceNestedCycle).And.NotContain(IssueRules.NestingTooManyPaths).And.NotContain(IssueRules.NestingTooDeep);
    }

    [Fact]
    public void AnExceptionOutOfAStage_RefusesItsBinding_AndLeavesNoBudgetOpen()
    {
        // A project's trigger failing inside a binding's graph refuses that binding's evaluation (Step 7): the tick goes
        // on, the binding gives nothing, its work budget is closed at the end of its evaluation as always, and the next
        // evaluations (another binding's large graph in the same tick, the same binding once mended) count afresh.
        bool fail = true;
        var jump = Make.Action("jump");
        var heavy = Make.Action("heavy");
        var throwing = new CodeTrigger { Rule = _ => fail ? throw new System.InvalidOperationException("a project's trigger failing") : TriggerPhase.Idle };
        var context = Make.Context("C", Make.Bind(jump, Key.Space, Tree(2, 4), throwing), Make.Bind(heavy, Key.K, Tree(4, 10)));
        using var rig = new Rig().Add(context);
        int jumpStarts = 0;
        rig.Player.ActionEventRaised += e => { if (e.Action == jump && e.Event == ActionEvents.Started) jumpStarts++; };
        rig.Press(Key.Space).Press(Key.K);
        var tick = () => rig.Tick(1);
        tick.Should().NotThrow("the failing trigger refuses its own binding's evaluation only");
        ReentryGuard.InWork.Should().BeFalse("the refused evaluation ended its budget like any other");
        ReentryGuard.LastRefusalWasStage.Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeFalse("a refused binding gives nothing");
        rig.Player.GetPhase(jump).Should().Be(TriggerPhase.Idle);
        rig.Player.IsTriggered(heavy).Should().BeTrue("11,111 entries of its own: no count was left over from the refused binding");
        rig.Tick(3);
        rig.Player.IsTriggered(jump).Should().BeFalse("still failing: still refused, every tick");
        rig.Player.IsTriggered(heavy).Should().BeTrue();
        fail = false;
        rig.Tick(1);
        ReentryGuard.InWork.Should().BeFalse();
        rig.Player.IsTriggered(jump).Should().BeTrue("mended, with Space held all along, its graph is evaluated whole again");
        rig.Player.IsTriggered(heavy).Should().BeTrue();
        rig.Player.WasPressed(jump).Should().BeFalse("Space was held all along: mending the trigger is no press");
        jumpStarts.Should().Be(1, "the action starts once, when it evaluates whole again");
    }

    // shift: a tree of 11,111 groups on K. The reader: the same tree on Space, then a trigger asking whether shift is
    // held, which evaluates shift right there (shift's binding comes after the reader's), then optionally another tree.
    private static (EnhancedInputMappingContext, EnhancedInputAction Reader, EnhancedInputAction Shift) ReadsShiftMidway(bool secondTree)
    {
        var shift = Make.Action("shift");
        var reader = Make.Action("reader");
        var ask = new ConditionTrigger { Condition = ActionHeldCondition.Of(shift) };
        var binding = secondTree ? Make.Bind(reader, Key.Space, Tree(4, 10), ask, Tree(4, 10)) : Make.Bind(reader, Key.Space, Tree(4, 10), ask);
        return (Make.Context("C", binding, Make.Bind(shift, Key.K, Tree(4, 10))), reader, shift);
    }

    [Fact]
    public void AnActionReadInTheMiddleOfAnothersEvaluation_HasABudgetOfItsOwn()
    {
        var (context, reader, shift) = ReadsShiftMidway(secondTree: false);
        using var rig = new Rig().Add(context);
        rig.Press(Key.K).Press(Key.Space).Tick(2);
        rig.Player.IsTriggered(shift).Should().BeTrue("shift's evaluation inside the reader's starts a count of its own: 11,111");
        rig.Player.IsTriggered(reader).Should().BeTrue("11,111 entries of its own");
    }

    [Fact]
    public void AnEvaluationAnotherInterrupted_GoesOnCountingWhereItWas()
    {
        var (context, reader, shift) = ReadsShiftMidway(secondTree: true);
        using var rig = new Rig().Add(context);
        rig.Press(Key.K).Press(Key.Space).Tick(2);
        rig.Player.IsTriggered(shift).Should().BeTrue();
        rig.Player.IsTriggered(reader).Should().BeFalse("22,222 entries of its own, shift's apart: over the budget");
    }

    [Fact]
    public void AnActionsOwnStages_AreCutAtTheBudgetToo()
    {
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < 15; i++)   // 32,767 entries
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            outer.Triggers.Add(group);
            group = outer;
        }
        jump.Triggers.Add(group);
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        var outcome = Run(context, jump, Key.Space);
        outcome.Fired.Should().BeFalse();
        outcome.CutForWork.Should().BeTrue();
        outcome.Errors.Should().Contain(IssueRules.NestingTooManyPaths);
    }

    [Fact]
    public void AStructuredActionsBinding_IsBoundedToo()
    {
        var head = Make.Action("head", ActionValueKind.Pose3D);
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < 40; i++)   // about 10^12 entries without the budget
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            outer.Triggers.Add(group);
            group = outer;
        }
        var context = Make.Context("C", Make.Bind(head, InputSource.Pose("tracker", "head"), group));
        BindingValidator.Validate(new[] { context }).Select(i => i.Rule).Should().Contain(IssueRules.NestingTooManyPaths);
        using var rig = new Rig().Add(context);
        var watch = Stopwatch.StartNew();
        rig.Tick(3);
        watch.Elapsed.TotalMilliseconds.Should().BeLessThan(3_000, "each evaluation stops at the budget");
        rig.Player.IsTriggered(head).Should().BeFalse();
    }

    [Fact]
    public void GroupsTooDeepOfOneKind_AreReportedOnce()
    {
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < 70; i++)
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            group = outer;
        }
        var issues = BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(jump, Key.Space, group)) });
        issues.Count(i => i.Rule == IssueRules.NestingTooDeep).Should().Be(1);
        issues.Should().NotContain(i => i.Rule == IssueRules.NestingTooManyPaths);
    }
}
