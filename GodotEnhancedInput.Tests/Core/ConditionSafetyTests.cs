using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// CND-7 … CND-9: conditions are safe to share and to nest. A condition inside itself is found by reference and never
/// recurses (asking, describing, listing, validating); a rule asked again inside itself keeps each ask's player; a rule
/// reads only the actions it spells out. CND-10: one condition asks about structured readings (tracked, hovering, a
/// joint), and rules can too.
/// </summary>
[Collection("Godot")]
public class ConditionSafetyTests
{
    // A holds Not(A): a cycle through two resources.
    private static (AllOfCondition All, NotCondition Not) Cycle(EnhancedInputAction action)
    {
        var all = new AllOfCondition();
        var not = NotCondition.Of(all);
        all.Conditions.Add(ActionHeldCondition.Of(action));
        all.Conditions.Add(not);
        return (all, not);
    }

    [Fact]
    public void CyclicCondition_IsFound_AndNeverRecurses()
    {
        var x = Make.Action("x");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(x, Key.X)));
        var (all, not) = Cycle(x);

        rig.Press(Key.X).Tick();
        all.Evaluate(rig.Player).Should().BeFalse("a condition inside itself never holds");
        not.Evaluate(rig.Player).Should().BeFalse();
        all.Describe().Should().Contain("…");
        all.ReadsOtherActions.Should().BeTrue();
        var actions = new List<EnhancedInputAction>();
        all.CollectActions(actions);
        actions.Should().Equal(x);

        var cycle = ConditionGraph.FindCycle(all);
        cycle.Should().NotBeNull();
        cycle.First().Should().BeSameAs(cycle.Last());
        ConditionGraph.Describe(cycle).Should().Be("AllOf → Not → AllOf");
        ConditionGraph.FindCycle(not).Should().NotBeNull();
    }

    [Fact]
    public void SharedCondition_IsNotACycle()
    {
        var x = Make.Action("x");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(x, Key.X)));
        var shared = ActionHeldCondition.Of(x);
        var all = AllOfCondition.Of(shared, AnyOfCondition.Of(shared, NotCondition.Of(shared)));

        ConditionGraph.FindCycle(all).Should().BeNull("the same condition twice, side by side, is not inside itself");
        rig.Press(Key.X).Tick();
        all.Evaluate(rig.Player).Should().BeTrue();
        all.Describe().Should().NotContain("…");
    }

    [Fact]
    public void WouldCycle_RefusesAConditionThatHoldsTheSlotsOwner()
    {
        var x = Make.Action("x");
        var inner = new NotCondition();
        var outer = AllOfCondition.Of(inner);

        ConditionGraph.WouldCycle(inner, outer).Should().BeTrue("outer already holds inner");
        ConditionGraph.WouldCycle(outer, outer).Should().BeTrue("nothing holds itself");
        ConditionGraph.WouldCycle(inner, ActionHeldCondition.Of(x)).Should().BeFalse();
        ConditionGraph.WouldCycle(outer, AllOfCondition.Of(inner)).Should().BeFalse("sharing inner is fine");
        ConditionGraph.Contains(outer, inner).Should().BeTrue();
    }

    [Fact]
    public void SharedRule_AskedInsideItself_KeepsEachAsksPlayer()
    {
        // a's rule reads b first, which makes b evaluate now, and b's trigger asks the same rule resource. The inner ask
        // must not clear the outer ask's player before the outer ask reads x.
        var x = Make.Action("x");
        var a = Make.Action("a");
        var b = Make.Action("b");
        var rule = RuleCondition.Of("value(\"b\") >= 0 and held(\"x\")");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(a, Key.A, new ConditionTrigger { Mode = ConditionTriggerMode.Fire, Condition = rule }),
            Make.Bind(b, Key.B, new ConditionTrigger { Mode = ConditionTriggerMode.Fire, Condition = rule }),
            Make.Bind(x, Key.X)));

        rig.Press(Key.X).Tick();
        rig.Player.GetPhase(a).Should().Be(TriggerPhase.Triggered);
        rig.Player.GetPhase(b).Should().Be(TriggerPhase.Triggered);
        rule.Evaluate(rig.Player).Should().BeTrue();
    }

    [Fact]
    public void Rule_ReadsOnlyTheActionsItSpellsOut()
    {
        var aim = Make.Action("aim");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, Key.Shift)));
        rig.Press(Key.Shift).Tick();

        var literal = RuleCondition.Of("held(\"aim\")");
        literal.HasDynamicActionNames.Should().BeFalse();
        literal.Evaluate(rig.Player).Should().BeTrue();

        var built = RuleCondition.Of("held(\"ai\" + \"m\")");
        built.HasDynamicActionNames.Should().BeTrue();
        built.ActionNames.Should().BeEmpty();
        built.Evaluate(rig.Player).Should().BeFalse("a name built at run time is not one the player can order: it reads nothing");

        RuleCondition.Of("axis(\"aim\", 0) >= 0 and has(\"aim\", \"present\")").HasDynamicActionNames.Should().BeFalse();
        RuleCondition.Of("held( 'aim' )").HasDynamicActionNames.Should().BeFalse();
    }

    private static InputSkeleton Hand()
    {
        var builder = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        builder.SetJoint("wrist", Vector3.Zero, Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation, 0.02f);
        return builder.Build();
    }

    [Fact]
    public void Status_AsksAboutStructuredReadings()
    {
        var pen = Make.Action("pen", ActionValueKind.PenSample);
        var head = Make.Action("head", ActionValueKind.Pose3D);
        var hand = Make.Action("hand", ActionValueKind.Skeleton);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(pen, InputSource.ForVirtual("pen")),
            Make.Bind(head, InputSource.ForVirtual("head")),
            Make.Bind(hand, InputSource.ForVirtual("hand"))));
        rig.Player.InjectInput(pen, ActionValue.FromPen(new PenSample { InContact = true, Eraser = true, Pressure = 0.8f }));
        rig.Player.InjectInput(head, ActionValue.FromPose(new InputPose { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position }));
        rig.Player.InjectInput(hand, ActionValue.FromSkeleton(Hand()));
        rig.Tick();

        ActionStatusCondition.Of(pen, ActionStatus.Eraser).Evaluate(rig.Player).Should().BeTrue();
        ActionStatusCondition.Of(pen, ActionStatus.Hovering).Evaluate(rig.Player).Should().BeFalse("it touches");
        ActionStatusCondition.Holds(ActionValue.FromPen(new PenSample { Hovering = true }), ActionStatus.Hovering).Should().BeTrue(
            "a hovering reading (a backend that reports proximity; the player keeps a pen only while it is present)");
        ActionStatusCondition.Of(head, ActionStatus.PositionTracked).Evaluate(rig.Player).Should().BeTrue();
        ActionStatusCondition.Of(head, ActionStatus.RotationTracked).Evaluate(rig.Player).Should().BeFalse();
        ActionStatusCondition.Of(head, ActionStatus.Tracked).Evaluate(rig.Player).Should().BeFalse("only the position is");
        ActionStatusCondition.Of(hand, ActionStatus.JointTracked, "wrist").Evaluate(rig.Player).Should().BeTrue();
        ActionStatusCondition.Of(hand, ActionStatus.JointTracked, "index_finger_tip").Evaluate(rig.Player).Should().BeFalse();
        ActionStatusCondition.Of(hand, ActionStatus.JointTracked, "index_finger_tip").Describe().Should().Be("hand joint index_finger_tip tracked");
        new ActionValueCondition { Action = pen, Field = ValueField.Pressure, Level = 0.75f }.Evaluate(rig.Player).Should().BeTrue("a field of a structured value");

        RuleCondition.Of("has(\"pen\", \"eraser\") and field(\"pen\", \"pressure\") > 0.75").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("abs(field_axis(\"head\", \"position\", 1) - 1.7) < 0.01").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("has(\"head\", \"rotation_tracked\")").Evaluate(rig.Player).Should().BeFalse();
        RuleCondition.Of("joint_tracked(\"hand\", \"wrist\")").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("has(\"pen\", \"no such status\")").Evaluate(rig.Player).Should().BeFalse();
        RuleCondition.Of("joint_tracked(\"hand\", \"wrist\")").ActionNames.Should().Equal("hand");
    }

    [Fact]
    public void Validator_ReportsCyclesDynamicNamesAndStatusesThatNeverHold()
    {
        var jump = Make.Action("jump");
        var aim = Make.Action("aim");
        var (all, _) = Cycle(aim);
        var context = Make.Context("C",
            Make.Bind(aim, Key.Shift),
            Make.Bind(jump, Key.A, new ConditionTrigger { Condition = all }),
            Make.Bind(jump, Key.B).When(RuleCondition.Of("held(\"ai\" + \"m\")")),
            Make.Bind(jump, Key.C).When(ActionStatusCondition.Of(aim, ActionStatus.Hovering)),
            Make.Bind(jump, Key.D).When(new ActionStatusCondition { Action = aim, Status = ActionStatus.Present }));

        var issues = BindingValidator.Validate(new[] { context }).ToList();
        IEnumerable<BindingIssue> For(Key key) => issues.Where(i => i.Binding?.Source?.Key == key);

        For(Key.A).Should().ContainSingle(i => i.Rule == IssueRules.ConditionCycle && i.Severity == IssueSeverity.Error)
            .Which.Message.Should().Contain("AllOf → Not → AllOf");
        For(Key.B).Should().ContainSingle(i => i.Rule == IssueRules.DynamicRuleAction && i.Severity == IssueSeverity.Warning);
        For(Key.C).Should().ContainSingle(i => i.Rule == IssueRules.StatusKindMismatch);
        For(Key.D).Should().BeEmpty();
        foreach (var rule in new[] { IssueRules.ConditionCycle, IssueRules.DynamicRuleAction, IssueRules.StatusKindMismatch })
            IssueRules.All.Should().Contain(rule);
    }

    [Fact]
    public void Status_KnowsWhichKindsHaveWhat()
    {
        ActionStatusCondition.AppliesTo(ActionStatus.Hovering, ActionValueKind.PenSample).Should().BeTrue();
        ActionStatusCondition.AppliesTo(ActionStatus.Hovering, ActionValueKind.Pose3D).Should().BeFalse();
        ActionStatusCondition.AppliesTo(ActionStatus.JointTracked, ActionValueKind.Skeleton).Should().BeTrue();
        ActionStatusCondition.AppliesTo(ActionStatus.Present, ActionValueKind.Digital).Should().BeTrue();
        ActionStatusCondition.TryParse("rotation_tracked", out var status).Should().BeTrue();
        status.Should().Be(ActionStatus.RotationTracked);
        ActionStatusCondition.TryParse("7000", out _).Should().BeFalse();
    }
}
