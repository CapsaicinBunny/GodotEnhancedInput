using System.Linq;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A project's stage whose overridable members (ReadsOtherActions, Role, SupportedFieldsFor, CollectActions,
/// Describe…) throw where the plugin reads them (owner decision D12 of Step 7): while a plan is compiled the binding
/// whose stage threw is left out of the plan (as a disabled one is: an activation it held is canceled with
/// <see cref="InputEndReason.BindingChanged"/>), every other binding is compiled as before, and it comes back once a
/// plan compiles it (an edit of its stages or contexts, or RefreshBindings); while it is evaluated the evaluation is
/// refused (<see cref="ExtensionFaultTests"/>); the validator reports the stage that threw (stage-threw) instead of
/// whatever its fallback answers would have made it say. Outside these, a read throws as it always did.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionCompileFaultTests
{
    private sealed class Boom : System.Exception
    {
        public Boom(string message) : base(message) { }
    }

    /// <summary>A trigger of the project's whose ReadsOtherActions or Role throws while it is set to.</summary>
    public partial class ThrowingPropertiesTrigger : InputTrigger
    {
        public bool ThrowReads, ThrowRole;
        public override bool ReadsOtherActions => ThrowReads ? throw new Boom("ReadsOtherActions") : false;
        public override TriggerRole Role => ThrowRole ? throw new Boom("Role") : TriggerRole.Explicit;
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    /// <summary>A modifier of the project's whose SupportedFieldsFor or ReadsOtherActions throws while it is set to.</summary>
    public partial class ThrowingPropertiesModifier : InputModifier
    {
        public bool ThrowFields, ThrowReads;
        public override bool ReadsOtherActions => ThrowReads ? throw new Boom("ReadsOtherActions") : false;
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => ThrowFields ? throw new Boom("SupportedFieldsFor") : base.SupportedFieldsFor(kind);
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value;
    }

    /// <summary>A condition of the project's whose members throw while it is set to; it always holds.</summary>
    public partial class ThrowingPropertiesCondition : InputCondition
    {
        public bool ThrowReads, ThrowCollect, ThrowDescribe;
        public override bool ReadsOtherActions => ThrowReads ? throw new Boom("ReadsOtherActions") : true;
        public override void CollectActions(List<EnhancedInputAction> into)
        {
            if (ThrowCollect) throw new Boom("CollectActions");
        }
        public override bool Evaluate(in ConditionContext context) => true;
        public override string Describe() => ThrowDescribe ? throw new Boom("Describe") : "always";
    }

    private static List<string> Watch(InputPlayer player, EnhancedInputAction action)
    {
        var events = new List<string>();
        player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event == ActionEvents.Started ? "Started" : $"{e.Event} {e.EndReason}"));
        return events;
    }

    [Fact]
    public void ABindingWhoseStageThrowsWhileThePlanCompiles_IsLeftOut_AndTheOthersAreCompiled()
    {
        var lean = Make.Action("lean");
        var jump = Make.Action("jump");
        var crouch = Make.Action("crouch");
        var trigger = new ThrowingPropertiesTrigger { ThrowReads = true };
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(jump, Key.Space),
            Make.Bind(lean, Key.Q, trigger),
            Make.Bind(lean, Key.E),
            Make.Bind(crouch, Key.C)));
        rig.Press(Key.Q).Press(Key.Space).Press(Key.C).Tick();
        Assert.False(rig.Player.IsTriggered(lean), "Q's binding is out of the plan");
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.True(rig.Player.IsTriggered(crouch));
        rig.Press(Key.E).Tick();
        Assert.True(rig.Player.IsTriggered(lean), "the action's other binding is in the plan");
        Assert.Equal(1, rig.Player.StageFaultsLogged);
    }

    [Fact]
    public void ItComesBackWhenAPlanCompilesIt_HeldAllAlong_AndIsLoggedOnce()
    {
        var lean = Make.Action("lean");
        var trigger = new ThrowingPropertiesTrigger { ThrowReads = true };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(lean, Key.Q, trigger)));
        var events = Watch(rig.Player, lean);
        rig.Press(Key.Q).Tick();
        for (int i = 0; i < 100; i++)
        {
            rig.Player.RefreshBindings();   // every rebuild reads it again: still failing, nothing new is logged
            rig.Tick();
        }
        Assert.Empty(events);
        Assert.Equal(1, rig.Player.StageFaultsLogged);

        trigger.ThrowReads = false;
        rig.Tick();
        Assert.Empty(events);   // no plan was compiled since: still out
        rig.Player.RefreshBindings();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, events);
        Assert.False(rig.Player.WasPressed(lean), "held all along while it was out");
        Assert.Equal(1, rig.Player.StageRecoveriesLogged);
    }

    [Fact]
    public void AHeldActionWhoseBindingNoLongerCompiles_EndsCanceled()
    {
        var lean = Make.Action("lean");
        var trigger = new ThrowingPropertiesTrigger();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(lean, Key.Q, trigger)));
        var events = Watch(rig.Player, lean);
        rig.Press(Key.Q).Tick();
        events.Clear();
        trigger.ThrowReads = true;
        rig.Player.RefreshBindings();
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.False(rig.Player.WasReleased(lean));
    }

    [Fact]
    public void AProjectsConditionInsideTheBuiltInOnes_IsPutDownToItsBinding()
    {
        var gated = Make.Action("gated");
        var plain = Make.Action("plain");
        var condition = new ThrowingPropertiesCondition { ThrowReads = true };
        var all = new AllOfCondition();
        all.Conditions.Add(new NotCondition { Condition = new ThrowingPropertiesCondition() });
        all.Conditions.Add(condition);
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(gated, Key.G, new ConditionTrigger { Condition = all }),
            Make.Bind(plain, Key.P)));
        rig.Press(Key.G).Press(Key.P).Tick();
        Assert.False(rig.Player.IsTriggered(gated));
        Assert.True(rig.Player.IsTriggered(plain));
    }

    [Fact]
    public void AnActionsOwnStageThatThrowsWhileThePlanCompiles_LeavesTheActionsBindingsOut()
    {
        var sprint = Make.Action("sprint");
        var jump = Make.Action("jump");
        var modifier = new ThrowingPropertiesModifier { ThrowReads = true };
        sprint.Modifiers.Add(modifier);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(sprint, Key.Shift), Make.Bind(sprint, Key.Ctrl), Make.Bind(jump, Key.Space)));
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        Assert.False(rig.Player.IsTriggered(sprint));
        Assert.True(rig.Player.IsTriggered(jump));
        modifier.ThrowReads = false;
        rig.Player.RefreshBindings();
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(sprint));
    }

    [Fact]
    public void AMemberReadWhileTheBindingIsEvaluated_RefusesTheEvaluation()
    {
        // SupportedFieldsFor and Role are read as the binding is evaluated, not when the plan is compiled.
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        var use = Make.Action("use");
        var modifier = new ThrowingPropertiesModifier();
        var trigger = new ThrowingPropertiesTrigger();
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(aim, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), modifier),
            Make.Bind(use, Key.U, trigger)));
        var aims = Watch(rig.Player, aim);
        var uses = Watch(rig.Player, use);
        rig.Press(Key.W).Press(Key.U).Tick();
        aims.Clear();
        uses.Clear();
        modifier.ThrowFields = true;
        trigger.ThrowRole = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, aims);
        Assert.Equal(new[] { "Canceled BindingChanged" }, uses);
        modifier.ThrowFields = false;
        trigger.ThrowRole = false;
        aims.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, aims);
    }

    // --- The validator ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("reads")]
    [InlineData("collect")]
    [InlineData("describe")]
    public void TheValidator_ReportsTheStageThatThrew_NotWhatItsFallbackWouldSay(string member)
    {
        var gated = Make.Action("gated");
        var plain = Make.Action("plain");
        var condition = new ThrowingPropertiesCondition { ThrowReads = member == "reads", ThrowCollect = member == "collect", ThrowDescribe = member == "describe" };
        var sequence = InputSequence.Chain(new ConditionNode { Condition = condition });
        var throwing = Make.Bind(gated, Key.G, new SequenceTrigger { Sequence = sequence });
        var context = Make.Context("game", throwing, Make.Bind(plain, Key.P));
        var issues = BindingValidator.Validate(new[] { context });
        var threw = issues.Where(i => i.Rule == IssueRules.StageThrew).ToList();
        Assert.Single(threw);
        Assert.Same(throwing, threw[0].Binding);
        Assert.Contains(nameof(ThrowingPropertiesCondition), threw[0].Message);
        Assert.Equal(IssueSeverity.Error, threw[0].Severity);
        Assert.DoesNotContain(issues, i => ReferenceEquals(i.Binding, throwing) && i.Rule != IssueRules.StageThrew);
    }

    [Fact]
    public void TheValidator_ReportsAModifiersSupportedFieldsThatThrow_AndGoesOnWithTheOtherBindings()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        var other = Make.Action("other", ActionValueKind.Axis2D);
        var modifier = new ThrowingPropertiesModifier { ThrowFields = true };
        var throwing = Make.Bind(aim, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), modifier);
        // The other binding has a real issue (a scale modifier on a pose would be one; here a deadzone out of range).
        var dead = new DeadzoneModifier { Lower = 0.5f, Upper = 0.2f };
        var normal = Make.Bind(other, InputSource.ForJoyStick(JoyStickSide.Left), dead);
        var issues = BindingValidator.Validate(new[] { Make.Context("game", throwing, normal) });
        Assert.Contains(issues, i => i.Rule == IssueRules.StageThrew && ReferenceEquals(i.Binding, throwing) && i.Message.Contains("SupportedFieldsFor"));
        Assert.Contains(issues, i => i.Rule == IssueRules.SettingOutOfRange && ReferenceEquals(i.Binding, normal));
    }

    [Fact]
    public void TheValidator_ReportsAnActionsOwnStageThatThrows()
    {
        var sprint = Make.Action("sprint");
        sprint.Triggers.Add(new ThrowingPropertiesTrigger { ThrowReads = true, ThrowRole = true });
        sprint.Modifiers.Add(new ThrowingPropertiesModifier { ThrowFields = true });
        var issues = BindingValidator.Validate(new[] { Make.Context("game", Make.Bind(sprint, Key.Shift)) });
        Assert.Contains(issues, i => i.Rule == IssueRules.StageThrew && i.Action == sprint && i.Binding == null);
    }

    [Fact]
    public void TheRuleHasATitle()
        => Assert.Equal("A stage threw", IssueRules.TitleOf("stage-threw"));

    [Fact]
    public void OutsideAPlanAnEvaluationOrTheValidator_AMemberThrowsAsItAlwaysDid()
    {
        var trigger = new ThrowingPropertiesTrigger { ThrowReads = true };
        Assert.Throws<Boom>(() => trigger.ReadsOtherActions);
        Assert.Throws<Boom>(() => trigger.ReadsActions());
        var condition = new ThrowingPropertiesCondition { ThrowDescribe = true };
        Assert.Equal(nameof(ThrowingPropertiesCondition), condition.DescribeSafely());   // text falls back to the type's name
    }
}
