using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// CND-1 … CND-5: conditions as their own resources — each condition, the combinations, the Condition trigger's modes
/// (require, block, fire) and modifier-first chords, the Branch modifier's condition case, ordering within a step,
/// self-reference, allocations, the validator's rules and the catalog.
/// </summary>
[Collection("Godot")]
public class ConditionTests
{
    [Fact]
    public void ActionHeld_IsTheInput_ActionTriggered_IsThePhase()
    {
        var aim = Make.Action("aim");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, Key.Shift, new HoldTrigger { HoldSeconds = 0.5f })));
        var held = ActionHeldCondition.Of(aim);
        var triggered = ActionTriggeredCondition.Of(aim);

        rig.Tick();
        held.Evaluate(rig.Player).Should().BeFalse();
        rig.Press(Key.Shift).Tick();
        held.Evaluate(rig.Player).Should().BeTrue("the key is down");
        triggered.Evaluate(rig.Player).Should().BeFalse("the hold is not done yet");
        rig.TickFor(0.6);
        triggered.Evaluate(rig.Player).Should().BeTrue();
        held.ReadsOtherActions.Should().BeTrue();
        held.Describe().Should().Contain("aim").And.Contain("held");
    }

    [Fact]
    public void ActionValue_ComparesAgainstLevels()
    {
        var brake = Make.Action("brake", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(brake, Key.B, new ScaleModifier { Scale = new Vector3(0.6f, 0.6f, 0.6f) })));
        rig.Press(Key.B).Tick();
        new ActionValueCondition { Action = brake, Level = 0.5f }.Evaluate(rig.Player).Should().BeTrue("60 % is above half");
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Below, Level = 0.5f }.Evaluate(rig.Player).Should().BeFalse();
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Between, Level = 0.5f, UpperLevel = 0.7f }.Evaluate(rig.Player).Should().BeTrue();
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Outside, Level = 0.5f, UpperLevel = 0.7f }.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void Device_Scheme_Context_AndSetting_ReadThePlayer()
    {
        var vehicle = Make.Context("Vehicle");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(Make.Action("jump"), Key.Space)));
        rig.Press(Key.Space).Tick();

        new DeviceCondition { Kind = InputDeviceKind.KeyboardMouse }.Evaluate(rig.Player).Should().BeTrue();
        new DeviceCondition().Evaluate(rig.Player).Should().BeFalse("no controller in use");

        var scheme = new ControlSchemeCondition { Scheme = "keyboard" };
        scheme.Evaluate(rig.Player).Should().BeFalse("no mode is active");
        rig.Player.ActiveMode = InputControlScheme.Create("keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" });
        scheme.Evaluate(rig.Player).Should().BeTrue();

        var inVehicle = new ContextCondition { Context = vehicle };
        var byName = new ContextCondition { ContextId = "Vehicle" };
        inVehicle.Evaluate(rig.Player).Should().BeFalse();
        rig.Player.AddContext(vehicle);
        inVehicle.Evaluate(rig.Player).Should().BeTrue();
        byName.Evaluate(rig.Player).Should().BeTrue("found by name among the active contexts");

        var precision = new SettingCondition { Setting = "precision" };
        precision.Evaluate(rig.Player).Should().BeFalse();
        rig.Player.Profile.SetFlag("precision", true);
        precision.Evaluate(rig.Player).Should().BeTrue();
        rig.Player.Profile.SetSetting("sensitivity", 1.5);
        new SettingCondition { Setting = "sensitivity", Comparison = ValueComparison.Between, Level = 1f, UpperLevel = 2f }.Evaluate(rig.Player).Should().BeTrue();
    }

    [Fact]
    public void Time_MeasuresHeldAndSinceTriggered()
    {
        var aim = Make.Action("aim");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, Key.Shift)));
        var heldLong = new TimeCondition { Action = aim, MinSeconds = 0.5f };
        var recently = new TimeCondition { Action = aim, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0f, MaxSeconds = 0.5f };

        recently.Evaluate(rig.Player).Should().BeFalse("it never fired");
        rig.Press(Key.Shift).TickFor(0.3);
        heldLong.Evaluate(rig.Player).Should().BeFalse();
        rig.TickFor(0.3);
        heldLong.Evaluate(rig.Player).Should().BeTrue("held longer than 500 ms");
        rig.Release(Key.Shift).Tick();
        heldLong.Evaluate(rig.Player).Should().BeFalse("let go");
        recently.Evaluate(rig.Player).Should().BeFalse("it started firing 0.6 s ago");
        rig.Press(Key.Shift).Tick().Release(Key.Shift).Tick();
        recently.Evaluate(rig.Player).Should().BeTrue("a tap just now");
        rig.TickFor(0.6);
        recently.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void Option_ReadsAnEnumAction()
    {
        var mode = EnhancedInputAction.Enum("fire_mode", "single", "burst");
        mode.Selection = EnumSelection.Latch;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(mode, Key.Key1).Selects("single"), Make.Bind(mode, Key.Key2).Selects("burst")));
        var burst = new OptionCondition { Action = mode, Option = "burst" };
        rig.Tick();
        burst.Evaluate(rig.Player).Should().BeFalse();
        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        burst.Evaluate(rig.Player).Should().BeTrue();
    }

    [Fact]
    public void Predicate_ByFunctionOrCallable()
    {
        bool ready = false;
        using var rig = new Rig();
        var byFunction = PredicateCondition.Of(_ => ready, "ready");
        byFunction.Evaluate(rig.Player).Should().BeFalse();
        ready = true;
        byFunction.Evaluate(rig.Player).Should().BeTrue();
        byFunction.Describe().Should().Be("ready");

        // A callable gets the user (an InputUser), never the internal runtime.
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            InputUser seen = null;
            var byCallable = new PredicateCondition { Callable = Callable.From((RuleScope scope) => { seen = scope.user(); return seen != null; }) };
            byCallable.Evaluate(user).Should().BeTrue();
            seen.Should().BeSameAs(user);
            byCallable.Evaluate((InputUser)null).Should().BeFalse("no user");
            new PredicateCondition().Evaluate(user).Should().BeFalse("nothing decides");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AllOf_AnyOf_Not_Nest()
    {
        bool a = true, b = false;
        var yes = PredicateCondition.Of(_ => a);
        var no = PredicateCondition.Of(_ => b);
        using var rig = new Rig();
        AllOfCondition.Of(yes, no).Evaluate(rig.Player).Should().BeFalse();
        AnyOfCondition.Of(yes, no).Evaluate(rig.Player).Should().BeTrue();
        AllOfCondition.Of(yes, NotCondition.Of(no)).Evaluate(rig.Player).Should().BeTrue();
        NotCondition.Of(AnyOfCondition.Of(no, AllOfCondition.Of(yes, no))).Evaluate(rig.Player).Should().BeTrue();
        new AllOfCondition().Evaluate(rig.Player).Should().BeFalse("an empty list never holds");
        new AnyOfCondition().Evaluate(rig.Player).Should().BeFalse();
        new NotCondition().Evaluate(rig.Player).Should().BeFalse("nothing to invert");

        var aim = Make.Action("aim");
        var combined = AllOfCondition.Of(ActionHeldCondition.Of(aim), NotCondition.Of(new DeviceCondition()));
        combined.ReadsOtherActions.Should().BeTrue("a child reads an action");
        var actions = new List<EnhancedInputAction>();
        combined.CollectActions(actions);
        actions.Should().Equal(aim);
        combined.Describe().Should().Contain("aim held").And.Contain("not");
        AllOfCondition.Of(new DeviceCondition()).ReadsOtherActions.Should().BeFalse();
    }

    [Fact]
    public void Require_AtPress_MakesModifierFirstChords()
    {
        var lb = Make.Action("lb");
        var special = Make.Action("special");
        var plain = Make.Action("plain");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(lb, Key.Q),
            Make.Bind(special, Key.Space).When(ActionHeldCondition.Of(lb), atPress: true),
            Make.Bind(plain, Key.Space).When(ActionHeldCondition.Of(lb))));

        rig.Press(Key.Q).Tick().Press(Key.Space).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("LB, then A");
        rig.Release(Key.Q).Release(Key.Space).Tick();

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse();
        rig.Press(Key.Q).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse("A, then LB: LB was not held when A went down");
        rig.Player.IsTriggered(plain).Should().BeTrue("without AtPress the order does not matter");
        rig.Release(Key.Q).Release(Key.Space).Tick();

        rig.Press(Key.Q).Press(Key.Space).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("pressed in the same step counts as LB first");
    }

    [Fact]
    public void Block_AndFire_Modes()
    {
        var aim = Make.Action("aim");
        var crouch = Make.Action("crouch");
        var jump = Make.Action("jump");
        var both = Make.Action("both");
        var fire = new ConditionTrigger { Mode = ConditionTriggerMode.Fire, Condition = AllOfCondition.Of(ActionHeldCondition.Of(aim), ActionHeldCondition.Of(crouch)) };
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(both, InputSource.Nothing(), fire),
            Make.Bind(jump, Key.Space).Unless(ActionHeldCondition.Of(aim)),
            Make.Bind(aim, Key.Shift),
            Make.Bind(crouch, Key.C)));

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Press(Key.Shift).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("blocked while aiming");
        rig.Player.IsTriggered(both).Should().BeFalse();
        rig.Press(Key.C).Tick();
        rig.Player.IsTriggered(both).Should().BeTrue("fires while both are held, with no input of its own");
        fire.Role.Should().Be(TriggerRole.Explicit);
    }

    [Fact]
    public void Conditions_SeeOtherActionsChangesInTheSameStep()
    {
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        // The dependent action comes first in the context.
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(dash, Key.Space).When(ActionTriggeredCondition.Of(shift)),
            Make.Bind(shift, Key.Shift)));
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        rig.Player.IsTriggered(dash).Should().BeTrue();
    }

    [Fact]
    public void ASelfReferencingCondition_DoesNotLoop()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space).When(ActionTriggeredCondition.Of(jump))));
        rig.Press(Key.Space).Tick(5);
        rig.Player.IsTriggered(jump).Should().BeFalse("it sees its own previous phase, which never fired");
    }

    [Fact]
    public void Branch_ByACondition()
    {
        var look = Make.Action("look", ActionValueKind.Axis1D);
        var aim = Make.Action("aim");
        var branch = new BranchModifier { Condition = BranchCondition.Condition, When = ActionHeldCondition.Of(aim) };
        branch.Then.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(look, Key.L, branch), Make.Bind(aim, Key.Shift)));

        rig.Press(Key.L).Tick();
        rig.Player.ReadFloat(look).Should().BeApproximately(1f, 1e-5f);
        rig.Press(Key.Shift).Tick();
        rig.Player.ReadFloat(look).Should().BeApproximately(0.5f, 1e-5f, "slower while aiming");
        branch.ReadsOtherActions.Should().BeTrue();
        new BranchModifier { Condition = BranchCondition.Condition, When = new DeviceCondition() }.ReadsOtherActions.Should().BeFalse();
    }

    [Fact]
    public void HeldConditions_AllocateNothingPerTick()
    {
        var lb = Make.Action("lb");
        var aim = Make.Action("aim");
        var special = Make.Action("special");
        var condition = AllOfCondition.Of(ActionHeldCondition.Of(lb), NotCondition.Of(ActionTriggeredCondition.Of(aim)),
            new TimeCondition { Action = lb, MinSeconds = 0.1f }, new DeviceCondition { Kind = InputDeviceKind.KeyboardMouse });
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(lb, Key.Q),
            Make.Bind(aim, Key.Shift),
            Make.Bind(special, Key.Space).When(condition, atPress: false)));
        rig.Press(Key.Q).Press(Key.Space).Tick(30);
        rig.Player.IsTriggered(special).Should().BeTrue();

        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Tick(200);
        long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
        perTick.Should().BeLessThan(64, "conditions are stateless and read the player's states");
    }

    [Fact]
    public void Validator_ChecksConditions()
    {
        var jump = Make.Action("jump");
        var aim = Make.Action("aim");
        var unbound = Make.Action("unbound");
        var hold = new HoldTrigger { FireOnRelease = true, HoldSeconds = 0.5f, MaxSeconds = 0.3f };
        var branch = new BranchModifier { Condition = BranchCondition.Condition };
        var context = Make.Context("C",
            Make.Bind(aim, Key.Shift),
            Make.Bind(jump, Key.Space, new ConditionTrigger()),
            Make.Bind(jump, Key.J, new ConditionTrigger { Condition = new ActionHeldCondition() }),
            Make.Bind(jump, Key.K).When(ActionHeldCondition.Of(unbound)),
            Make.Bind(jump, Key.L).When(ActionTriggeredCondition.Of(jump)),
            Make.Bind(jump, Key.M).When(new AllOfCondition()),
            Make.Bind(jump, Key.N).When(AnyOfCondition.Of(ActionHeldCondition.Of(aim), new NotCondition())),
            Make.Bind(jump, Key.O, hold),
            Make.Bind(jump, Key.P, new TapTrigger { TapSeconds = 0f }),
            Make.Bind(aim, Key.R, branch),
            Make.Bind(jump, Key.S).When(new ContextCondition()),
            Make.Bind(jump, Key.T).When(ActionHeldCondition.Of(aim)));

        var issues = BindingValidator.Validate(new[] { context }).ToList();
        IEnumerable<BindingIssue> For(Key key) => issues.Where(i => i.Binding?.Source?.Key == key);

        For(Key.Space).Should().ContainSingle(i => i.Rule == IssueRules.MissingCondition && i.Severity == IssueSeverity.Error);
        For(Key.J).Should().ContainSingle(i => i.Rule == IssueRules.IncompleteCondition);
        For(Key.K).Should().ContainSingle(i => i.Rule == IssueRules.UnboundConditionAction && i.Severity == IssueSeverity.Warning);
        For(Key.L).Should().ContainSingle(i => i.Rule == IssueRules.SelfCondition && i.Severity == IssueSeverity.Info);
        For(Key.M).Should().ContainSingle(i => i.Rule == IssueRules.MissingCondition);
        For(Key.N).Should().ContainSingle(i => i.Rule == IssueRules.MissingCondition, "the Not inside the Any of");
        For(Key.O).Should().ContainSingle(i => i.Rule == IssueRules.ReleaseWindowTooShort);
        For(Key.P).Should().ContainSingle(i => i.Rule == IssueRules.TapOfAnyLength && i.Severity == IssueSeverity.Info);
        For(Key.R).Should().ContainSingle(i => i.Rule == IssueRules.MissingCondition, "a Branch asking a condition it does not have");
        For(Key.S).Should().ContainSingle(i => i.Rule == IssueRules.IncompleteCondition);
        For(Key.T).Should().BeEmpty("a filled-in condition on a bound action is fine");
        foreach (var rule in new[] { IssueRules.MissingCondition, IssueRules.IncompleteCondition, IssueRules.UnboundConditionAction, IssueRules.SelfCondition, IssueRules.ReleaseWindowTooShort, IssueRules.TapOfAnyLength })
            IssueRules.All.Should().Contain(rule);
    }

    [Fact]
    public void EveryBuiltInCondition_HasACategoryAndALine()
    {
        var types = typeof(InputCondition).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(InputCondition)) && !t.IsAbstract && t.Namespace == typeof(InputCondition).Namespace)
            .ToList();
        types.Should().HaveCountGreaterThanOrEqualTo(13);
        foreach (var type in types)
        {
            StackEntryInfo.ConditionCategories.Should().Contain(StackEntryInfo.CategoryOf(type));
            StackEntryInfo.CategoryOf(type).Should().NotBe(StackEntryInfo.OwnCategory, $"{type.Name} is the plugin's own");
            StackEntryInfo.SummaryOf(type).Should().NotBeNullOrWhiteSpace(type.Name);
            type.GetCustomAttribute<ToolAttribute>().Should().NotBeNull($"{type.Name} must run in the editor");
        }
        BindingEditing.ShortName(typeof(ActionHeldCondition)).Should().Be("ActionHeld", "lists show it without the suffix");
        StackEntryInfo.CategoriesFor(typeof(InputCondition)).Should().BeSameAs(StackEntryInfo.ConditionCategories);
        StackEntryInfo.CategoriesFor(typeof(HoldTrigger)).Should().BeSameAs(StackEntryInfo.TriggerCategories);
        StackEntryInfo.CategoriesFor(typeof(InputControlScheme)).Should().BeNull();
    }

    [Fact]
    public void ConditionsAndAuditedTriggers_DescribeEveryProperty()
    {
        // Godot's tooltips never read C# comments: the Inspector shows these lines instead.
        var types = typeof(InputCondition).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(InputCondition)) && !t.IsAbstract)
            .Concat(new[] { typeof(ConditionTrigger), typeof(HoldTrigger), typeof(TapTrigger), typeof(PulseTrigger), typeof(ThresholdTrigger) });
        foreach (var type in types)
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (property.GetCustomAttribute<ExportAttribute>(inherit: true) != null)
                    HelpAttribute.Of(type, property.Name).Should().NotBeNullOrWhiteSpace($"{type.Name}.{property.Name} needs a [Help] line");
        HelpAttribute.Of(typeof(HoldTrigger), nameof(InputTrigger.ActuationThreshold)).Should().NotBeNull("inherited from InputTrigger");
        HelpAttribute.Of(typeof(HoldTrigger), "NoSuchProperty").Should().BeNull();
    }

    [Fact]
    public void Rule_AsksActionsSettingsAndThePlayer()
    {
        var aim = Make.Action("aim");
        var brake = Make.Action("brake", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(aim, Key.Shift),
            Make.Bind(brake, Key.B, new ScaleModifier { Scale = new Vector3(0.6f, 0.6f, 0.6f) })));
        var rule = RuleCondition.Of("held(\"aim\") and value(\"brake\") > 0.5");

        rule.Error.Should().BeNull();
        rule.ActionNames.Should().Equal("aim", "brake");
        rule.ReadsOtherActions.Should().BeTrue();
        rig.Tick();
        rule.Evaluate(rig.Player).Should().BeFalse();
        rig.Press(Key.Shift).Tick();
        rule.Evaluate(rig.Player).Should().BeFalse("brake is not pressed");
        rig.Press(Key.B).Tick();
        rule.Evaluate(rig.Player).Should().BeTrue();

        RuleCondition.Of("device() == \"KeyboardMouse\" and not flag(\"precision\")").Evaluate(rig.Player).Should().BeTrue();
        rig.Player.Profile.SetSetting("sensitivity", 1.5);
        RuleCondition.Of("setting(\"sensitivity\") >= 1 and setting(\"sensitivity\") < 2").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("held_for(\"aim\") > 0 and since_triggered(\"aim\") < 1").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("scheme() == \"\" and context(\"C\")").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("abs(axis(\"brake\", 0) - 0.6) < 0.01").Evaluate(rig.Player).Should().BeTrue("Godot's math functions work too");
        RuleCondition.Of("device() == \"Joypad\"").ReadsOtherActions.Should().BeFalse();
    }

    [Fact]
    public void Rule_ThatDoesNotParse_NeverHolds()
    {
        using var rig = new Rig();
        var broken = RuleCondition.Of("held(\"aim\") and and");
        broken.Error.Should().NotBeNullOrEmpty();
        broken.Evaluate(rig.Player).Should().BeFalse();
        RuleCondition.Of("   ").Error.Should().NotBeNull();
        RuleCondition.Of("nonsense_function()").Evaluate(rig.Player).Should().BeFalse("a call that fails at run time never holds");
        RuleCondition.Of("1 + 1").Evaluate(rig.Player).Should().BeTrue("a number holds when it is not zero");
        broken.Describe().Should().Be("held(\"aim\") and and");
    }

    [Fact]
    public void Rule_OnABinding_SeesTheSameStep()
    {
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(dash, Key.Space).When(RuleCondition.Of("triggered(\"shift\") or held(\"shift\")")),
            Make.Bind(shift, Key.Shift)));
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(dash).Should().BeFalse();
        rig.Release(Key.Space).Tick();
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        rig.Player.IsTriggered(dash).Should().BeTrue();
    }

    [Fact]
    public void Validator_ChecksRules()
    {
        var jump = Make.Action("jump");
        var aim = Make.Action("aim");
        var context = Make.Context("C",
            Make.Bind(aim, Key.Shift),
            Make.Bind(jump, Key.A).When(RuleCondition.Of("held(\"aim\") and and")),
            Make.Bind(jump, Key.B).When(RuleCondition.Of("held(\"nobody\")")),
            Make.Bind(jump, Key.C).When(RuleCondition.Of("triggered(\"jump\")")),
            Make.Bind(jump, Key.D).When(RuleCondition.Of("held(\"aim\") and device() == \"Joypad\"")));
        var issues = BindingValidator.Validate(new[] { context }).ToList();
        IEnumerable<BindingIssue> For(Key key) => issues.Where(i => i.Binding?.Source?.Key == key);

        For(Key.A).Should().ContainSingle(i => i.Rule == IssueRules.InvalidRule && i.Severity == IssueSeverity.Error);
        For(Key.B).Should().ContainSingle(i => i.Rule == IssueRules.UnboundConditionAction);
        For(Key.C).Should().ContainSingle(i => i.Rule == IssueRules.SelfCondition);
        For(Key.D).Should().BeEmpty();
        IssueRules.All.Should().Contain(IssueRules.InvalidRule);
    }
}
