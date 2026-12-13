using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>CTX-1 … CTX-7.</summary>
[Collection("Godot")]
public class ContextTests
{
    [Fact]
    public void AddRemove_ChangesWhatIsBound()
    {
        var jump = Make.Action("Jump");
        var context = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        using var rig = new Rig();

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("no context is active");

        rig.Add(context).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Player.HasContext(context).Should().BeTrue();

        rig.Player.ForceRemoveContext(context).Should().BeTrue();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse();
        rig.Player.HasContext(context).Should().BeFalse();
        rig.Player.ForceRemoveContext(context).Should().BeFalse();
    }

    [Fact]
    public void ReAdd_UpdatesPriority()
    {
        var a = Make.Context("A");
        var b = Make.Context("B");
        using var rig = new Rig().Add(a, 5).Add(b, 1);
        rig.Player.GetContexts().Should().Equal(a, b);

        rig.Add(b, 10);
        rig.Player.GetContexts().Should().Equal(b, a);
        rig.Player.GetContextPriority(b).Should().Be(10);
        rig.Player.GetContexts().Should().HaveCount(2, "re-adding does not duplicate");
    }

    [Fact]
    public void EqualPriority_MostRecentlyAddedComesFirst()
    {
        var a = Make.Context("A");
        var b = Make.Context("B");
        using var rig = new Rig().Add(a).Add(b);
        rig.Player.GetContexts().Should().Equal(b, a);
    }

    [Fact]
    public void ContextsWithSameName_AreDistinct()
    {
        var jump = Make.Action("Jump");
        var first = Make.Context("Same", Make.Bind(jump, Key.Space));
        var second = Make.Context("Same");
        using var rig = new Rig().Add(first).Add(second);

        rig.Player.GetContexts().Should().HaveCount(2);
        rig.Player.ForceRemoveContext(second);
        rig.Player.HasContext(first).Should().BeTrue();
    }

    [Fact]
    public void HigherContext_ConsumesSharedKey()
    {
        var confirm = Make.Action("Confirm");
        var jump = Make.Action("Jump");
        var menu = Make.Context("Menu", Make.Bind(confirm, Key.Space, new PressedTrigger()));
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(gameplay, 0).Add(menu, 10);

        rig.Press(Key.Space).Tick();
        rig.Player.WasTriggered(confirm).Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeFalse();

        rig.Tick(5);
        rig.Player.IsTriggered(jump).Should().BeFalse("the key stays consumed while held, not only while the menu action fires");
    }

    [Fact]
    public void NonConsumingAction_LetsKeyThrough()
    {
        var peek = Make.Action("Peek");
        peek.ConsumeInput = false;
        var jump = Make.Action("Jump");
        using var rig = new Rig()
            .Add(Make.Context("Gameplay", Make.Bind(jump, Key.Space)), 0)
            .Add(Make.Context("Overlay", Make.Bind(peek, Key.Space)), 10);

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(peek).Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void ConsumptionChangesOnAnActiveActionWithoutRecompiling()
    {
        var upper = Make.Action("Upper");
        var lower = Make.Action("Lower");
        using var rig = new Rig()
            .Add(Make.Context("Gameplay", Make.Bind(lower, Key.Space)))
            .Add(Make.Context("Overlay", Make.Bind(upper, Key.Space)), 10);

        rig.Tick();
        int compiles = rig.Player.PlanCompileCount;
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(upper));
        Assert.False(rig.Player.IsTriggered(lower));

        upper.ConsumeInput = false;
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(lower));

        upper.ConsumeInput = true;
        rig.Tick();
        Assert.True(rig.Player.WasCanceled(lower));
        Assert.Equal(InputEndReason.Blocked, rig.Player.GetState(lower).EndReason);
        Assert.Equal(compiles, rig.Player.PlanCompileCount);
    }

    [Theory]
    [InlineData(KeyMatch.Logical)]
    [InlineData(KeyMatch.Label)]
    public void ConsumptionFollowsAKeyAliasWhenItMoves(KeyMatch match)
    {
        var upper = Make.Action("Upper");
        var first = Make.Action("First");
        var second = Make.Action("Second");
        using var rig = new Rig()
            .Add(Make.Context("Gameplay", Make.Bind(first, Key.B), Make.Bind(second, Key.C)))
            .Add(Make.Context("Overlay", Make.Bind(upper, InputSource.ForKey(Key.A, match))), 10);

        void Feed(Key physical, bool pressed) => rig.Player.FeedEvent(new InputEventKey
        {
            PhysicalKeycode = physical,
            Keycode = match == KeyMatch.Logical ? Key.A : Key.None,
            KeyLabel = match == KeyMatch.Label ? Key.A : Key.None,
            Pressed = pressed,
        });

        rig.Tick();
        int compiles = rig.Player.PlanCompileCount;
        Feed(Key.B, true);
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(upper));
        Assert.False(rig.Player.IsTriggered(first));

        Feed(Key.B, false);
        rig.Tick();
        Feed(Key.C, true);
        rig.Press(Key.B).Tick();
        Assert.True(rig.Player.IsTriggered(upper));
        Assert.True(rig.Player.IsTriggered(first));
        Assert.False(rig.Player.IsTriggered(second));
        Assert.Equal(compiles, rig.Player.PlanCompileCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingAnAliasedBindingArrayRecompilesBeforeTheNextEvent(bool assignArray)
    {
        var menu = EnhancedInputMappingContext.Create("menu");
        var added = Make.Action("added");
        var opener = Make.Action("opener");
        menu.Add(opener, InputSource.ForKey(Key.A));
        var alias = assignArray ? new Godot.Collections.Array<ActionBinding> { Make.Bind(opener, Key.A) } : null;
        if (alias != null) menu.Bindings = alias;
        using var rig = new Rig().Add(menu).Tick(3);
        rig.Player.Bind(opener, ActionEvents.Started, _ =>
            (alias ?? menu.Bindings).Add(Make.Bind(added, Key.B)));

        rig.Press(Key.A).Press(Key.B).Tick();

        Assert.True(rig.Player.WasTriggered(added));
        Assert.Equal(1UL, rig.Player.GetState(added).TriggerCount);
    }

    [Fact]
    public void SettledKeyActionKeepsIdleFactsAndWakesOnLiveChanges()
    {
        var action = Make.Action("Shortcut");
        var binding = Make.Bind(action, Key.Space);
        binding.Triggers.Add(new PressedTrigger());
        using var rig = new Rig().Add(Make.Context("Gameplay", binding));
        rig.Tick(3);
        var state = rig.Player.GetState(action);
        Assert.Equal(rig.Player.TickCount, state.LastTick);
        Assert.True(state.EvalTick < rig.Player.TickCount);
        Assert.Same(binding, state.SourceBinding);
        Assert.Equal(ActionEvents.None, state.Events);

        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.WasTriggered(action));
        rig.Release(Key.Space).Tick(3);
        Assert.Equal(rig.Player.TickCount, state.LastTick);
        Assert.Equal(ActionEvents.None, state.Events);
        Assert.Equal(InputEdges.None, state.InputEdges);

        // The action's own stack is live even when the compiled binding stays the same.
        int compiles = rig.Player.PlanCompileCount;
        var modifiers = action.Modifiers;
        rig.Tick();
        modifiers.Add(new ConstantInputModifier());
        rig.Tick();
        Assert.Equal(1f, state.Value.AsFloat());
        Assert.Equal(compiles, rig.Player.PlanCompileCount);
        action.Modifiers.Clear();
        rig.Tick(3);

        var profiler = rig.Player.StartProfiling();
        profiler.IncludeIdle = true;
        rig.Tick();
        Assert.NotNull(profiler.Latest.Final(action.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalSchedulerWakesASuppressedActionWhenItsKeyStopsBeingConsumed(bool withModifier)
    {
        var lower = Make.Action("lower");
        var higher = Make.Action("higher");
        int modifiersRun = 0;
        var binding = Make.Bind(lower, Key.Space, new PressedTrigger());
        var modifier = new EditInputModifier();
        if (withModifier) binding.Modifiers.Add(modifier);
        using var rig = new Rig()
            .Add(Make.Context("Lower", binding))
            .Add(Make.Context("Higher", Make.Bind(higher, Key.Space)), 10);

        // At rest Space is nobody's: the binding above claims it only while it is pressed.
        rig.Tick(3);
        var state = rig.Player.GetState(lower);
        Assert.Null(state.InputCut);

        // Pressed, it is in use above from its press: the action below sleeps, suppressed, without running its stack.
        modifier.Edit = () => modifiersRun++;   // counts its first run from here on
        rig.Press(Key.Space).Tick(3);
        Assert.True(state.EvalTick < rig.Player.TickCount);
        Assert.Equal(InputEndReason.Blocked, state.InputCut);
        Assert.False(rig.Player.WasTriggered(lower));
        Assert.Equal(0, modifiersRun);

        higher.ConsumeInput = false;
        rig.Tick();
        Assert.Null(state.InputCut);
        Assert.True(state.IsInputDown);
        Assert.Equal(withModifier ? 1 : 0, modifiersRun);
        Assert.False(rig.Player.WasTriggered(lower));

        rig.Release(Key.Space).Tick().Press(Key.Space).Tick();
        Assert.True(rig.Player.WasTriggered(lower));
    }

    [Fact]
    public void FinalSchedulerWakesWhenASourceChangesToAnAlreadyHeldKey()
    {
        var action = Make.Action("shortcut");
        var source = InputSource.ForKey(Key.A);
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(action, source)));
        rig.Tick(3);
        rig.Press(Key.B).Tick();
        var state = rig.Player.GetState(action);
        Assert.True(state.EvalTick < rig.Player.TickCount);
        Assert.False(rig.Player.WasTriggered(action));

        source.Key = Key.B;
        rig.Tick();
        Assert.Equal(1, rig.Player.LastTickSteps);
        Assert.True(rig.Player.WasTriggered(action));
    }

    [Fact]
    public void FinalSchedulerPreservesOrderWhenAnExtensionMutatesDormantActions()
    {
        var before = Make.Action("before");
        var edit = Make.Action("edit");
        var after = Make.Action("after");
        var modifier = new EditInputModifier();
        var context = Make.Context("Gameplay", Make.Bind(before, Key.A), Make.Bind(edit, Key.B, modifier));
        for (int i = 0; i < 70; i++) context.Add(Make.Action($"idle{i}"), InputSource.ForKey(Key.F));
        context.Add(after, InputSource.ForKey(Key.C));
        using var rig = new Rig().Add(context);
        rig.Tick(3);
        Assert.True(rig.Player.GetState(before).EvalTick < rig.Player.TickCount);
        Assert.True(rig.Player.GetState(after).EvalTick < rig.Player.TickCount);

        modifier.Edit = () =>
        {
            before.ValueKind = ActionValueKind.Axis1D;
            after.ValueKind = ActionValueKind.Axis1D;
        };
        rig.Tick();

        Assert.Equal(ActionValueKind.Digital, rig.Player.GetValue(before).Kind);
        Assert.Equal(ActionValueKind.Axis1D, rig.Player.GetValue(after).Kind);

        rig.Press(Key.C).Tick();
        Assert.Equal(ActionValueKind.Axis1D, rig.Player.GetValue(before).Kind);
        Assert.True(rig.Player.WasTriggered(after));
    }

    public partial class EditInputModifier : InputModifier
    {
        public Action Edit { get; set; }

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            var edit = Edit;
            Edit = null;
            edit?.Invoke();
            return value;
        }
    }

    [Fact]
    public void SettledHoldKeepsTimingAndWakesForAChangedHoldMode()
    {
        var hold = new HoldTrigger { HoldSeconds = 0.04f, OneShot = true };
        var action = Make.Action("Hold");
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(action, Key.Space, hold)));
        rig.Tick(4);

        rig.Press(Key.Space).Tick();
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(action));
        rig.Tick(2);
        Assert.True(rig.Player.WasTriggered(action));
        rig.Release(Key.Space).Tick(4);

        hold.FireOnRelease = true;
        rig.Press(Key.Space).Tick(3);
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(action));
        Assert.False(rig.Player.WasTriggered(action));
        rig.Release(Key.Space).Tick();
        Assert.True(rig.Player.WasTriggered(action));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CustomHoldSubclassObservesExternalStateOnIdleTicks(bool profiling)
    {
        var trigger = new ExternalHoldTrigger();
        var action = Make.Action("External");
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(action, Key.Space, trigger)));
        if (profiling) rig.Player.StartProfiling().IncludeIdle = true;
        rig.Tick(4);
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(action));

        trigger.Ready = true;
        rig.Tick();
        Assert.True(rig.Player.WasTriggered(action));
    }

    public partial class ExternalHoldTrigger : HoldTrigger
    {
        public bool Ready { get; set; }

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => Ready ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    [Fact]
    public void CustomActionReaderSeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        var trigger = new UpstreamEventTrigger { Upstream = upstream };
        using var rig = new Rig().Add(Make.Context("Gameplay",
            Make.Bind(downstream, Key.D, trigger),
            Make.Bind(upstream, Key.A, new PressedTrigger())));

        rig.Press(Key.A).Release(Key.A).Tick();

        Assert.True(rig.Player.WasTriggered(downstream));
    }

    public partial class UpstreamEventTrigger : InputTrigger
    {
        public EnhancedInputAction Upstream { get; set; }
        public override bool ReadsOtherActions => true;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => (context.GetEvents(Upstream) & ActionEvents.Triggered) != 0 ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    // A chord added to a trigger group after the plan was made still sees an upstream event within the tick: a group's
    // action is evaluated at every step, so no new plan is needed.
    [Fact]
    public void AChordAddedToAGroupAfterThePlan_SeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        var group = TriggerGroup.Of(TriggerGroupMode.Any, new GodotEnhancedInput.Tests.Core.FixedTrigger(TriggerRole.Explicit, TriggerPhase.Idle));
        using var rig = new Rig().Add(Make.Context("Gameplay",
            Make.Bind(downstream, Key.D, group),
            Make.Bind(upstream, Key.A, new PressedTrigger())));
        rig.Tick();   // the plan is made

        group.Triggers.Add(new ConditionTrigger { Condition = new ActionTriggeredCondition { Action = upstream }, Mode = ConditionTriggerMode.Fire });
        rig.Press(Key.A).Release(Key.A).Tick();

        Assert.True(rig.Player.WasTriggered(downstream));
    }

    // A project's own stage that reads another action without saying so is scheduled as if it did: what it reads cannot
    // be known, so its action is evaluated at every step and sees the upstream event within the tick.
    [Fact]
    public void UndeclaredCustomTriggerSeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        using var rig = new Rig().Add(Make.Context("Gameplay",
            Make.Bind(downstream, Key.D, new UndeclaredUpstreamTrigger { Upstream = upstream }),
            Make.Bind(upstream, Key.A, new PressedTrigger())));

        rig.Press(Key.A).Release(Key.A).Tick();

        Assert.True(rig.Player.WasTriggered(downstream));
    }

    [Fact]
    public void UndeclaredCustomConditionSeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        var trigger = new ConditionTrigger { Condition = new UndeclaredUpstreamCondition { Upstream = upstream }, Mode = ConditionTriggerMode.Fire };
        using var rig = new Rig().Add(Make.Context("Gameplay",
            Make.Bind(downstream, Key.D, trigger),
            Make.Bind(upstream, Key.A, new PressedTrigger())));

        rig.Press(Key.A).Release(Key.A).Tick();

        Assert.True(rig.Player.WasTriggered(downstream));
    }

    [Fact]
    public void UndeclaredCustomModifierSeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        using var rig = new Rig().Add(Make.Context("Gameplay",
            Make.Bind(downstream, Key.D, new UndeclaredUpstreamModifier { Upstream = upstream }, new PressedTrigger()),
            Make.Bind(upstream, Key.A, new PressedTrigger())));

        rig.Press(Key.A).Release(Key.A).Tick();

        Assert.True(rig.Player.WasTriggered(downstream));
    }

    [Fact]
    public void ReadsOtherActions_DefaultsToTrueOnlyForUndeclaredCustomTypes()
    {
        Assert.False(new PressedTrigger().ReadsOtherActions);
        Assert.False(new HoldTrigger().ReadsOtherActions);
        Assert.False(new DeadzoneModifier().ReadsOtherActions);
        Assert.False(new ActionHeldCondition().ReadsOtherActions);   // no action set: reads nothing
        Assert.True(new UndeclaredUpstreamTrigger().ReadsOtherActions);
        Assert.True(new UndeclaredUpstreamModifier().ReadsOtherActions);
        Assert.True(new UndeclaredUpstreamCondition().ReadsOtherActions);
        Assert.True(new ExternalHoldTrigger().ReadsOtherActions, "a subclass of a built-in trigger is the project's own");
        Assert.False(new SelfOnlyTrigger().ReadsOtherActions, "an override that says it reads nothing is kept");
        Assert.True(new ConditionTrigger { Condition = new UndeclaredUpstreamCondition() }.ReadsOtherActions);
    }

    // The plugin's stages carry BuiltInStage; nothing else counts (in a game the plugin compiles into the game's own
    // assembly, and a project's stage may sit in the plugin's namespace). The inventory here does not use the marker.
    [Fact]
    public void EveryBuiltInStage_IsMarked_AndNothingElseCounts()
    {
        var stages = typeof(InputTrigger).Assembly.GetTypes().Where(t => !t.IsAbstract && t.Namespace == "GodotEnhancedInput" &&
            (typeof(InputTrigger).IsAssignableFrom(t) || typeof(InputModifier).IsAssignableFrom(t) || typeof(InputCondition).IsAssignableFrom(t))).ToList();
        // The generated table (tools/BindingGenerator, from [BuiltInStage]) holds exactly the plugin's stages, sequence steps too.
        var steps = typeof(SequenceNode).Assembly.GetTypes().Where(t => !t.IsAbstract && t.Namespace == "GodotEnhancedInput" && typeof(SequenceNode).IsAssignableFrom(t));
        Assert.Equal(stages.Concat(steps).OrderBy(t => t.Name).ToList(), BuiltInStages.All.Select(s => s.Type).OrderBy(t => t.Name).ToList());
        foreach (var type in stages) Assert.True(BuiltInTypes.Contains(type), $"{type.FullName} lacks [BuiltInStage]");
        foreach (var stage in BuiltInStages.All)
        {
            Assert.Contains(stage.Category, StackEntryInfo.CategoriesFor(stage.Type));
            Assert.NotEqual(StackEntryInfo.OwnCategory, stage.Category);
            Assert.Equal(stage.Category, StackEntryInfo.CategoryOf(stage.Type));
            Assert.Equal(stage.Summary, StackEntryInfo.SummaryOf(stage.Type));
        }
        Assert.False(BuiltInTypes.Contains(typeof(GodotEnhancedInput.ProjectTriggerInPluginNamespace)), "a project's stage in the plugin's namespace is the project's");
        Assert.True(new GodotEnhancedInput.ProjectTriggerInPluginNamespace().ReadsOtherActions);
        Assert.False(BuiltInTypes.Contains(typeof(ExternalHoldTrigger)), "a subclass of a built-in is the project's");
    }

    public partial class UndeclaredUpstreamTrigger : InputTrigger
    {
        public EnhancedInputAction Upstream { get; set; }

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => (context.GetEvents(Upstream) & ActionEvents.Triggered) != 0 ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    public partial class UndeclaredUpstreamCondition : InputCondition
    {
        public EnhancedInputAction Upstream { get; set; }

        public override bool Evaluate(in ConditionContext context) => (context.GetEvents(Upstream) & ActionEvents.Triggered) != 0;

        public override string Describe() => "upstream triggered";
    }

    // Presses its own action at the step the upstream action triggers, whatever its own key does.
    public partial class UndeclaredUpstreamModifier : InputModifier
    {
        public EnhancedInputAction Upstream { get; set; }

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
            => (context.GetEvents(Upstream) & ActionEvents.Triggered) != 0 ? Vector4.One : value;
    }

    public partial class SelfOnlyTrigger : InputTrigger
    {
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveChangesKeepKeyResultsAcrossOptimizedAndProfiledEvaluation(bool profiling)
    {
        var action = Make.Action("Shortcut");
        var trigger = new PressedTrigger();
        var binding = Make.Bind(action, Key.K, trigger);
        var gameplay = Make.Context("Gameplay", binding);
        using var rig = new Rig().Add(gameplay);
        if (profiling) rig.Player.StartProfiling().IncludeIdle = true;
        rig.Tick(4);

        trigger.ActuationThreshold = 1.1f;
        rig.Press(Key.K).Tick();
        Assert.True(rig.Player.GetState(action).IsInputDown);
        Assert.False(rig.Player.WasTriggered(action));
        rig.Release(Key.K).Tick(4);

        trigger.ActuationThreshold = 0.5f;
        action.Evaluation = ActionEvaluation.EventDriven;
        rig.Press(Key.K).Tick();
        Assert.True(rig.Player.WasTriggered(action));
        rig.Release(Key.K).Tick(4);

        var overlay = Make.Context("Overlay");
        overlay.BlockLowerPriority = true;
        rig.Add(overlay, 10).Tick();
        rig.Press(Key.K).Tick();
        Assert.False(rig.Player.GetState(action).IsInputDown);
        Assert.False(rig.Player.WasTriggered(action));
        rig.Release(Key.K).Tick();
        rig.Player.ForceRemoveContext(overlay);

        var replacement = Make.Bind(action, Key.L, trigger);
        gameplay.Bindings[0] = replacement;
        gameplay.NotifyBindingsChanged();
        action.ValueKind = ActionValueKind.Axis1D;
        rig.Tick();
        Assert.Equal(ActionValueKind.Axis1D, rig.Player.GetValue(action).Kind);
        rig.Press(Key.K).Tick();
        Assert.False(rig.Player.WasTriggered(action));
        rig.Press(Key.L).Tick();
        Assert.True(rig.Player.WasTriggered(action));
        Assert.Same(replacement, rig.Player.GetState(action).SourceBinding);
    }

    [Fact]
    public void SettledMultiBindingAxisWakesForAFinalStepOnlySample()
    {
        var action = Make.Action("move", ActionValueKind.Axis2D);
        var context = Make.Context("Gameplay");
        context.Add(action, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        context.Add(action, InputSource.ForVirtual("motion"));
        using var rig = new Rig().Add(context);
        rig.Tick(4);

        rig.Player.AddToVirtualControl("motion", new Vector2(2f, -1f));
        rig.Tick();
        Assert.Equal(1, rig.Player.LastTickSteps);
        Assert.Equal(new Vector2(2f, -1f), rig.Player.GetValue(action).AsVector2());
        Assert.True(rig.Player.WasTriggered(action));
        rig.Tick();
        Assert.Equal(Vector2.Zero, rig.Player.GetValue(action).AsVector2());
        Assert.True(rig.Player.WasCompleted(action));
    }

    public partial class ConstantInputModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => Vector4.One;
    }

    [Fact]
    public void SameContext_BothBindingsSeeKey()
    {
        var a = Make.Action("A");
        var b = Make.Action("B");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(a, Key.E), Make.Bind(b, Key.E)));

        rig.Press(Key.E).Tick();
        rig.Player.IsTriggered(a).Should().BeTrue();
        rig.Player.IsTriggered(b).Should().BeTrue();
    }

    [Fact]
    public void Consumption_IsPerKey_ForComposites()
    {
        var move = Make.Action("Move", ActionValueKind.Axis2D);
        var interact = Make.Action("Interact");
        using var rig = new Rig()
            .Add(Make.Context("Gameplay", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))), 0)
            .Add(Make.Context("Prompt", Make.Bind(interact, Key.W)), 10);

        rig.Press(Key.W).Press(Key.D).Tick();
        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(1f, 0f), "W is consumed, D is not");
        rig.Player.IsTriggered(interact).Should().BeTrue();
    }

    [Fact]
    public void BlockingContext_SilencesLowerContexts()
    {
        var jump = Make.Action("Jump");
        var pause = Make.Context("Pause");
        pause.BlockLowerPriority = true;
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(jump, Key.Space)), 0).Add(pause, 100);

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse();

        rig.Player.ForceRemoveContext(pause);
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void IgnoreHeldUntilRelease()
    {
        var close = Make.Action("Close");
        var menu = Make.Context("Menu", Make.Bind(close, Key.Escape));
        using var rig = new Rig();

        rig.Press(Key.Escape).Tick();
        rig.Add(menu, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        rig.Tick(3);
        rig.Player.IsTriggered(close).Should().BeFalse("the key that opened the menu is still held");

        rig.Release(Key.Escape).Tick();
        rig.Press(Key.Escape).Tick();
        rig.Player.IsTriggered(close).Should().BeTrue();
    }

    [Fact]
    public void RemovingContext_CancelsTriggeredAction_WithItsReason()
    {
        var jump = Make.Action("Jump");
        var context = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        int completed = 0, canceled = 0;
        using var rig = new Rig().Add(context);
        rig.Player.Bind(jump, ActionEvents.Completed, _ => completed++);
        rig.Player.Bind(jump, ActionEvents.Canceled, _ => canceled++);

        rig.Press(Key.Space).Tick();
        rig.Player.ForceRemoveContext(context);
        rig.Tick();

        completed.Should().Be(0, "the key was not released");
        canceled.Should().Be(1);
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.ContextRemoved);
        rig.Player.GetPhase(jump).Should().Be(TriggerPhase.Idle);
    }

    [Fact]
    public void RemovingContext_CancelsOngoingAction()
    {
        var charge = Make.Action("Charge");
        var context = Make.Context("Gameplay", Make.Bind(charge, Key.F, new HoldTrigger { HoldSeconds = 1f }));
        using var rig = new Rig().Add(context);

        rig.Press(Key.F).Tick();
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        rig.Player.ForceRemoveContext(context);
        rig.Tick();
        rig.Player.WasCanceled(charge).Should().BeTrue();
    }

    [Fact]
    public void Signals_AddedRemoved()
    {
        var context = Make.Context("C");
        using var rig = new Rig();
        EnhancedInputMappingContext added = null, removed = null;
        int addedPriority = -1;
        rig.Player.ContextAdded += (c, p) => { added = c; addedPriority = p; };
        rig.Player.ContextRemoved += c => removed = c;

        rig.Add(context, 7);
        rig.Player.ForceRemoveContext(context);

        added.Should().BeSameAs(context);
        addedPriority.Should().Be(7);
        removed.Should().BeSameAs(context);
    }
}
