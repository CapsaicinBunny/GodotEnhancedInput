using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Resources nested inside resources of their kind (docs/limits.md): evaluation stops at <c>ReentryGuard.MaxDepth</c>
/// (64, all kinds together) and the binding then gives nothing, rather than a value or phase only part of its graph
/// made; nesting far deeper than any thread's stack ends neither the process nor the validator, which reports it
/// apart from a cycle. Expectations here are stated independently: a binding nested within the limit acts as if it
/// were not nested at all.
/// </summary>
[Collection("Godot")]
public class NestingSafetyTests
{
    private static (EnhancedInputMappingContext Context, EnhancedInputAction Jump) NestedGroups(int depth)
    {
        var jump = Make.Action("jump");
        var outer = new TriggerGroup();
        var group = outer;
        for (int i = 1; i < depth; i++)
        {
            var inner = new TriggerGroup();
            group.Triggers.Add(inner);
            group = inner;
        }
        group.Triggers.Add(new PressedTrigger());
        return (Make.Context("C", Make.Bind(jump, Key.Space, outer)), jump);
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    [InlineData(100_000, false)]
    public void NestedTriggerGroups_RunToTheLimit_AndPastItTheBindingGivesNothing(int depth, bool fires)
    {
        var (context, jump) = NestedGroups(depth);
        var issues = BindingValidator.Validate(new[] { context });
        issues.Any(i => i.Rule == IssueRules.NestingTooDeep).Should().Be(!fires);
        issues.Any(i => i.Rule == IssueRules.TriggerGroupCycle).Should().BeFalse("deep is not a cycle");
        using var rig = new Rig().Add(context);
        int triggered = 0;
        rig.Player.ActionEventRaised += e => { if (e.Event == ActionEvents.Triggered) triggered++; };
        rig.Press(Key.Space).Tick(2);
        triggered.Should().Be(fires ? 1 : 0);
        if (!fires) rig.Player.GetState(jump).Phase.Should().Be(TriggerPhase.Idle);
    }

    [Theory]
    [InlineData(64, -1f)]
    [InlineData(65, 0f)]
    [InlineData(100_000, 0f)]
    public void NestedBranches_RunToTheLimit_AndPastItTheBindingGivesNothing(int depth, float expected)
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var outer = new BranchModifier();
        var branch = outer;
        for (int i = 1; i < depth; i++)
        {
            var inner = new BranchModifier();
            branch.Else.Add(inner);   // no condition holds, so each branch runs its Else
            branch = inner;
        }
        branch.Else.Add(new NegateModifier());
        var binding = Make.Bind(steer, Key.D);
        binding.Modifiers.Add(outer);
        var context = Make.Context("C", binding);
        var issues = BindingValidator.Validate(new[] { context });
        issues.Any(i => i.Rule == IssueRules.NestingTooDeep).Should().Be(expected == 0f);
        issues.Any(i => i.Rule == IssueRules.ModifierCycle).Should().BeFalse("deep is not a cycle");
        using var rig = new Rig().Add(context);
        rig.Press(Key.D).Tick(2);
        rig.Player.GetState(steer).Value.Raw.X.Should().Be(expected, "past the limit the value is not the un-negated one a partial walk made");
        if (expected == 0f) rig.Player.GetState(steer).Phase.Should().Be(TriggerPhase.Idle);
    }

    [Fact]
    public void MacrosNestedFarDeeperThanTheStack_EndNeitherTheProcessNorTheValidator()
    {
        var jump = Make.Action("jump");
        InputSequence inner = null;
        for (int i = 0; i < 100_000; i++)
        {
            var sequence = new InputSequence();
            var step = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
            if (inner != null) step.Triggers.Add(new SequenceTrigger { Sequence = inner });
            sequence.Nodes.Add(new StartNode());
            sequence.Nodes.Add(step);
            sequence.Nodes.Add(new EndNode());
            inner = sequence;
        }
        var context = Make.Context("C", Make.Bind(jump, Key.Space, new SequenceTrigger { Sequence = inner }));
        BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.NestingTooDeep).Should().BeTrue();
        using var rig = new Rig().Add(context);
        rig.Press(Key.Space).Tick(2).Release(Key.Space).Tick(2);
        rig.Player.IsTriggered(jump).Should().BeFalse();
    }

    [Fact]
    public void ACycleIsStillACycle_NotTooDeep()
    {
        var group = new TriggerGroup();
        group.Triggers.Add(new PressedTrigger());
        group.Triggers.Add(group);
        var context = Make.Context("C", Make.Bind(Make.Action("jump"), Key.Space, group));
        var issues = BindingValidator.Validate(new[] { context });
        issues.Any(i => i.Rule == IssueRules.TriggerGroupCycle).Should().BeTrue();
        issues.Any(i => i.Rule == IssueRules.NestingTooDeep).Should().BeFalse();
    }

    [Fact]
    public void ConditionsNestedFarDeeperThanTheStack_AreRefusedWithoutEndingTheProcess()
    {
        var jump = Make.Action("jump");
        InputCondition condition = new TimeCondition();
        for (int i = 0; i < 100_000; i++) condition = new NotCondition { Condition = condition };
        var context = Make.Context("C", Make.Bind(jump, Key.Space).When(condition));
        BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.NestingTooDeep).Should().BeTrue();
        using var rig = new Rig().Add(context);
        rig.Press(Key.Space).Tick(2);
        rig.Player.IsTriggered(jump).Should().BeFalse("a condition too deep to ask fails (ConditionGuard.MaxDepth)");
    }

    [Fact]
    public void CompositesNestedFarDeeperThanTheStack_AreRefusedWithoutEndingTheProcess()
    {
        var jump = Make.Action("jump");
        var source = InputSource.ForKey(Key.Space);
        for (int i = 0; i < 100_000; i++) source = InputSource.Composite(CompositeMode.AnyOf, source);
        var context = Make.Context("C", Make.Bind(jump, source));
        var issues = BindingValidator.Validate(new[] { context });
        issues.Any(i => i.Rule == IssueRules.SourceTooDeep).Should().BeTrue();
        using var rig = new Rig().Add(context);
        rig.Press(Key.Space).Tick(2);
        rig.Player.IsTriggered(jump).Should().BeFalse($"only {InputSource.MaxCompositeDepth} composite levels are read");
    }

    /// <summary>
    /// Branches that both chains of their parent share make a graph with 2^depth ways down. The validator checks each
    /// shared branch once (PR 103 1432620f), so 60 levels take milliseconds, and an issue deep inside is still reported.
    /// </summary>
    [Fact]
    public void ValidatingBranchesSharedByBothChains_TakesTimeLinearInTheirCount()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var outer = new BranchModifier();
        var branch = outer;
        for (int i = 1; i < 60; i++)
        {
            var inner = new BranchModifier();
            branch.Then.Add(inner);
            branch.Else.Add(inner);
            branch = inner;
        }
        branch.Else.Add(new CombineModifier());   // reads no action: an error the validator must still find
        var binding = Make.Bind(steer, Key.D);
        binding.Modifiers.Add(outer);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var issues = BindingValidator.Validate(new[] { Make.Context("C", binding) });
        watch.Elapsed.TotalSeconds.Should().BeLessThan(5);
        issues.Count(i => i.Rule == IssueRules.MissingModifierAction && i.Message.StartsWith("A Combine", System.StringComparison.Ordinal)).Should().Be(1, "the shared branch is checked once, where it is first met");
    }

    [Fact]
    public void FindCycle_AnswersOnAGraphDeeperThanTheStack()
    {
        var root = new TriggerGroup();
        var group = root;
        for (int i = 0; i < 200_000; i++)
        {
            var inner = new TriggerGroup();
            group.Triggers.Add(inner);
            group = inner;
        }
        ResourceGraph.FindCycle<InputTrigger>(root, t => t is TriggerGroup g ? g.Triggers : null).Should().BeNull();
        group.Triggers.Add(root);
        var cycle = ResourceGraph.FindCycle<InputTrigger>(root, t => t is TriggerGroup g ? g.Triggers : null);
        cycle.Should().NotBeNull();
        cycle[0].Should().BeSameAs(root);
        cycle[^1].Should().BeSameAs(root);
        cycle.Count.Should().Be(200_002);
    }
}
