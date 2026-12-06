using System.Collections.Generic;
using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>AUD-9 … AUD-16: the code audit's findings in triggers, modifiers, calibration, resource cycles and validation.</summary>
[Collection("Godot")]
public class ReviewSixResourceTests
{
    // ------------------------------------------------------------------
    //  AUD-9: combos — an empty step, and one completion per step
    // ------------------------------------------------------------------

    [Fact]
    public void AComboWithAnEmptyStep_StaysIdle_TheTickGoesOn_AndFillingItMakesItWork()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var other = Make.Action("other");
        var special = Make.Action("special");
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(a));
        combo.Steps.Add(null);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(a, Key.A, new PressedTrigger()),
            Make.Bind(b, Key.B, new PressedTrigger()),
            Make.Bind(other, Key.O),
            Make.Bind(special, InputSource.Nothing(), combo)));

        rig.Press(Key.A).Tick().Release(Key.A).Tick();
        rig.Press(Key.O).Tick();
        rig.Player.IsTriggered(other).Should().BeTrue("the tick was not aborted");
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "a combo with an empty step never progresses");
        rig.Release(Key.O).Tick();

        combo.Steps[1] = ComboStep.Create(b);
        rig.Player.RefreshBindings();   // changed in place while active: what the combo reads is compiled again
        int fired = 0;
        rig.Player.Bind(special, ActionEvents.Triggered, _ => fired++);
        rig.Press(Key.A).Tick().Release(Key.A).Tick();
        rig.Press(Key.B).Tick();
        fired.Should().Be(1, "filled in, it works");
    }

    [Fact]
    public void OnePress_CompletesOneStep_EvenWithATolerance()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var twice = Make.Action("twice");
        var either = Make.Action("either");
        var aa = new ComboTrigger { ToleranceSeconds = 0.1f };
        aa.Steps.Add(ComboStep.Create(a));
        aa.Steps.Add(ComboStep.Create(a));
        var ab = new ComboTrigger { ToleranceSeconds = 0.1f };
        ab.Steps.Add(ComboStep.Create(a));
        ab.Steps.Add(ComboStep.Create(b));
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(a, Key.A, new PressedTrigger()),
            Make.Bind(b, Key.B, new PressedTrigger()),
            Make.Bind(twice, InputSource.Nothing(), aa),
            Make.Bind(either, InputSource.Nothing(), ab)));
        int twiceFired = 0, eitherFired = 0;
        rig.Player.Bind(twice, ActionEvents.Triggered, _ => twiceFired++);
        rig.Player.Bind(either, ActionEvents.Triggered, _ => eitherFired++);

        rig.Press(Key.A).Tick();
        twiceFired.Should().Be(0, "one press is one step");
        rig.Player.GetPhase(twice).Should().Be(TriggerPhase.Ongoing);
        rig.Release(Key.A).Tick();
        rig.Press(Key.A).Tick();
        twiceFired.Should().Be(1, "the second press");
        rig.Release(Key.A).Tick(30);

        rig.Press(Key.B).Tick().Press(Key.A).Tick();
        eitherFired.Should().Be(1, "two different presses within the tolerance still come in either order");
    }

    // ------------------------------------------------------------------
    //  AUD-10: the spring stays finite and exact
    // ------------------------------------------------------------------

    private static Vector4 Spring(SpringDamperModifier spring, ModifierMemory memory, Vector4 value, double dt)
        => spring.Run(value, new ModifierContext(ActionValueKind.Axis1D, dt, null, memory));

    [Theory]
    [InlineData(30f, 4f)]
    [InlineData(30f, 0f)]
    [InlineData(30f, 1f)]
    [InlineData(0.1f, 4f)]
    [InlineData(12f, 0.999999f)]
    [InlineData(12f, 1.000001f)]
    public void TheSpring_IsFiniteAndSettles_AcrossItsSettings(float frequency, float damping)
    {
        var spring = new SpringDamperModifier { Frequency = frequency, DampingRatio = damping };
        var memory = new ModifierMemory();
        Spring(spring, memory, Vector4.Zero, 1.0 / 60.0);
        var target = new Vector4(1f, 0f, 0f, 0f);
        for (int i = 0; i < 60; i++)
        {
            var x = Spring(spring, memory, target, 1.0 / 60.0);
            float.IsFinite(x.X).Should().BeTrue($"frame {i}");
            Mathf.Abs(x.X).Should().BeLessThan(2.5f, "a damped spring never runs away");
        }
        var afterLongFrame = Spring(spring, memory, target, 5.0);
        float.IsFinite(afterLongFrame.X).Should().BeTrue("a long frame is one exact step, not thousands");
        if (damping > 0f && frequency >= 1f) afterLongFrame.X.Should().BeApproximately(1f, 1e-3f);
    }

    [Fact]
    public void TheSpring_LandsInTheSamePlace_WhateverTheFrameRate()
    {
        var spring = new SpringDamperModifier { Frequency = 3f, DampingRatio = 0.3f };
        float At(double dt, int steps)
        {
            var memory = new ModifierMemory();
            Spring(spring, memory, Vector4.Zero, dt);
            var x = Vector4.Zero;
            for (int i = 0; i < steps; i++) x = Spring(spring, memory, new Vector4(1f, 0f, 0f, 0f), dt);
            return x.X;
        }
        At(1.0 / 240.0, 120).Should().BeApproximately(At(1.0 / 20.0, 10), 1e-4f, "the exact motion over half a second, in any number of steps");
    }

    // ------------------------------------------------------------------
    //  AUD-11: resources that hold themselves
    // ------------------------------------------------------------------

    [Fact]
    public void ACompositeInputHoldingItself_IsReported_ReadsNothing_AndEverythingThatWalksItStops()
    {
        var loop = InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.A));
        loop.Parts.Add(loop);
        var shared = InputSource.ForKey(Key.B);
        var fine = InputSource.Composite(CompositeMode.Axis1D, shared, shared);   // a part used twice is no cycle

        loop.FindPartCycle().Should().NotBeNull();
        fine.FindPartCycle().Should().BeNull();
        InputSource.WouldCycle(fine, fine).Should().BeTrue();
        InputSource.WouldCycle(fine, shared).Should().BeFalse();

        // Everything that walks an input finishes.
        loop.Nature.Should().Be(ValueNature.State);
        loop.Describe().Should().NotBeNullOrEmpty();
        InputSourcePath.Format(loop).Should().NotBeNullOrEmpty();
        InputPrompts.GetName(loop).Should().NotBeNull();
        InputPrompts.GetIconKey(loop).Should().NotBeNull();
        InputPrompts.DeviceKindOf(loop).Should().BeDefined();
        FluentActions.Invoking(() => InputSourceJson.ToJson(loop)).Should().Throw<InvalidOperationException>("saving refuses it rather than writing part of it");
        InputGlyphs.GetGlyphPaths(loop).Should().NotBeNull();
        var keys = new List<SourceKey>();
        loop.CollectKeys(keys);
        loop.Overlaps(InputSource.ForKey(Key.A)).Should().BeTrue();

        var jump = Make.Action("jump");
        var other = Make.Action("other");
        var context = Make.Context("C", Make.Bind(jump, loop), Make.Bind(other, Key.O));
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.SourceCycle && i.Action == jump && i.Severity == IssueSeverity.Error);
        using var rig = new Rig().Add(context);
        rig.Press(Key.A).Press(Key.O).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("a source holding itself reads nothing");
        rig.Player.IsTriggered(other).Should().BeTrue();
    }

    [Fact]
    public void ABranchHoldingItself_IsReported_PassesItsValueThrough_AndASharedChildIsFine()
    {
        var loop = new BranchModifier { Condition = BranchCondition.Setting, Setting = "never" };
        loop.Else.Add(new ScaleModifier { Scale = new Vector3(2f, 2f, 2f) });
        loop.Else.Add(loop);
        var shared = new NegateModifier();
        var fine = new BranchModifier { Condition = BranchCondition.Setting, Setting = "never" };
        fine.Then.Add(shared);
        fine.Else.Add(shared);

        BranchModifier.FindCycle(loop).Should().NotBeNull();
        BranchModifier.FindCycle(fine).Should().BeNull("one modifier in two chains is not a cycle");
        BranchModifier.WouldCycle(fine, fine).Should().BeTrue();
        loop.ReadsOtherActions.Should().BeFalse("asking finishes");

        var move = Make.Action("move", ActionValueKind.Axis1D);
        var context = Make.Context("C", Make.Bind(move, InputSource.ForVirtual("v"), loop));
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.ModifierCycle && i.Severity == IssueSeverity.Error);
        using var rig = new Rig().Add(context);
        rig.Player.SetVirtualControl("v", 0.25f);
        rig.Tick();
        rig.Player.GetValue(move).AsFloat().Should().BeApproximately(0.5f, 1e-5f, "the scale ran; the branch met inside itself passed the value through");
    }

    [Fact]
    public void AMacroHoldingItself_IsReported_AndItsNestedCopyNeverFires()
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var press = sequence.Add(PressNode.Of(InputSource.ForKey(Key.A)));
        var nested = sequence.Add(new TriggerNode { Input = InputSource.ForKey(Key.B) });
        nested.Triggers.Add(new SequenceTrigger { Sequence = sequence });
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, press.Id);
        sequence.Link(press.Id, nested.Id);
        sequence.Link(nested.Id, end.Id);

        sequence.FindNestedCycle().Should().NotBeNull();
        InputSequence.Chain(PressNode.Of(InputSource.ForKey(Key.A))).FindNestedCycle().Should().BeNull();
        var inputs = new List<InputSource>();
        sequence.CollectInputs(inputs);
        inputs.Should().HaveCount(2, "A and B, each once");

        var special = Make.Action("special");
        var other = Make.Action("other");
        var context = Make.Context("C", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }), Make.Bind(other, Key.O));
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.SequenceNestedCycle && i.Severity == IssueSeverity.Error);
        using var rig = new Rig().Add(context);
        rig.Press(Key.A).Tick().Release(Key.A).Tick();
        rig.Press(Key.B).Press(Key.O).Tick();
        rig.Player.IsTriggered(other).Should().BeTrue("the tick finished");
        rig.Player.IsTriggered(special).Should().BeFalse("the step waits for a copy of itself, which never fires");
    }

    [Fact]
    public void ALongChainOfLayouts_IsNotACycle_ButIsReportedAsTooDeep()
    {
        var config = new EnhancedInputConfig { Name = "game" };
        InputBindingLayout parent = null;
        for (int i = 0; i <= InputBindingLayout.MaxDepth; i++)
        {
            var layout = new InputBindingLayout { Id = $"l{i}", DisplayName = $"L{i}", Parent = parent };
            config.Layouts.Add(layout);
            parent = layout;
        }
        parent.HasCycle.Should().BeFalse();
        parent.IsTooDeep.Should().BeTrue();
        var issues = InputBindingLayout.Validate(config);
        issues.Should().Contain(i => i.Layout == parent && i.Message.Contains("more than"));
        issues.Should().NotContain(i => i.Message.Contains("inherits from itself"));

        config.Layouts[0].Parent = parent;
        config.Layouts[0].HasCycle.Should().BeTrue();
        config.Layouts[0].IsTooDeep.Should().BeFalse("a cycle is reported as one");
    }

    // ------------------------------------------------------------------
    //  AUD-12: triggers at their edges — thresholds, changes, macro steps
    // ------------------------------------------------------------------

    [Fact]
    public void AThresholdWithoutABand_CrossesOnceAtItsEdge_EachWay()
    {
        var threshold = new ThresholdTrigger { Threshold = 0.5f, Band = 0f, Direction = CrossingDirection.Both };
        var memory = new TriggerMemory();
        TriggerPhase At(float v) => threshold.Evaluate(new TriggerContext(new Vector3(v, 0f, 0f), ActionValueKind.Axis1D, 1.0 / 60.0, null, memory));
        At(0.5f).Should().Be(TriggerPhase.Triggered, "reaching the threshold is a crossing");
        At(0.5f).Should().Be(TriggerPhase.Idle, "resting on it is not another");
        At(0.6f).Should().Be(TriggerPhase.Idle);
        At(0.5f).Should().Be(TriggerPhase.Idle, "back to the edge is still above");
        At(0.49f).Should().Be(TriggerPhase.Triggered, "below it is the crossing down");
        At(0.49f).Should().Be(TriggerPhase.Idle);
        At(0f).Should().Be(TriggerPhase.Idle);

        var fromZero = new ThresholdTrigger { Threshold = 0f, Band = 0f, Direction = CrossingDirection.Rising };
        var zeroMemory = new TriggerMemory();
        fromZero.Evaluate(new TriggerContext(Vector3.Zero, ActionValueKind.Axis1D, 1.0 / 60.0, null, zeroMemory)).Should().Be(TriggerPhase.Idle, "a value at rest never crosses up");
    }

    private sealed class Record : ICustomInputPayload
    {
        public string TypeId => "test.record/v1";
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => default;
    }

    [Fact]
    public void Changed_HearsANewRecordWithTheSameNumbers_ButNotANewerTimeAlone()
    {
        var changed = new ChangedTrigger();
        var memory = new TriggerMemory();
        TriggerPhase Feed(in ActionValue sample) => changed.Evaluate(new TriggerContext(sample, sample.Raw, 1.0 / 60.0, null, memory));
        var flags = ActionValueFlags.Present | ActionValueFlags.Actuated;
        var first = new Record();
        Feed(ActionValue.FromCustom(first, flags, new Vector4(0.5f, 0f, 0f, 0f), sample: new InputSampleInfo(100, 1, 0))).Should().Be(TriggerPhase.Triggered);
        Feed(ActionValue.FromCustom(first, flags, new Vector4(0.5f, 0f, 0f, 0f), sample: new InputSampleInfo(200, 2, 0))).Should().Be(TriggerPhase.Idle, "only the time moved on");
        Feed(ActionValue.FromCustom(new Record(), flags, new Vector4(0.5f, 0f, 0f, 0f), sample: new InputSampleInfo(300, 3, 0))).Should().Be(TriggerPhase.Triggered, "a new record is a change");

        var tolerant = new ChangedTrigger { Tolerance = 0.1f };
        var tolerantMemory = new TriggerMemory();
        TriggerPhase FeedTolerant(in ActionValue sample) => tolerant.Evaluate(new TriggerContext(sample, sample.Raw, 1.0 / 60.0, null, tolerantMemory));
        var record = new Record();
        FeedTolerant(ActionValue.FromCustom(record, flags, new Vector4(0.5f, 0f, 0f, 0f)));
        FeedTolerant(ActionValue.FromCustom(record, flags, new Vector4(0.55f, 0f, 0f, 0f))).Should().Be(TriggerPhase.Idle, "within the tolerance");
        FeedTolerant(ActionValue.FromCustom(new Record(), flags, new Vector4(0.55f, 0f, 0f, 0f))).Should().Be(TriggerPhase.Triggered, "the tolerance is for numbers only");
    }

    [Fact]
    public void AMacroTriggerStep_CombinesItsTriggers_ExactlyAsAMappingDoes()
    {
        var never = Make.Action("never");
        var mapped = Make.Action("mapped");
        var macro = Make.Action("macro");
        var step = TriggerNode.Of(InputSource.ForVirtual("t"), new ChordBlockerTrigger { BlockingAction = never });
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(never, Key.N),
            Make.Bind(mapped, InputSource.ForVirtual("t"), new ChordBlockerTrigger { BlockingAction = never }),
            Make.Bind(macro, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(step) })));
        int macroFired = 0;
        rig.Player.Bind(macro, ActionEvents.Triggered, _ => macroFired++);
        rig.Tick();
        rig.Player.SetVirtualControl("t", 0.25f);
        rig.Tick();
        rig.Player.IsTriggered(mapped).Should().BeTrue("a mapping with only a blocker fires on any non-zero value");
        macroFired.Should().Be(1, "and so does the same step in a macro");
    }

    // ------------------------------------------------------------------
    //  AUD-13: adaptive smoothing through a real input change
    // ------------------------------------------------------------------

    [Fact]
    public void AdaptiveSmoothing_SmoothsAQueuedChange_InsteadOfPassingItThrough()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis1D);
        var smoothing = new SmoothingModifier { Mode = SmoothingMode.Adaptive, MinCutoff = 0.01f, SpeedResponse = 0f };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("stick"), smoothing)));
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(30);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick();
        rig.Player.GetValue(aim).AsFloat().Should().BeLessThan(0.01f, "a 0.01 Hz filter barely moves in one frame, even when the change arrives as an event");
        rig.Tick(60);
        float later = rig.Player.GetValue(aim).AsFloat();
        later.Should().BeGreaterThan(0f).And.BeLessThan(1f, "it is on its way, smoothly");
    }

    // ------------------------------------------------------------------
    //  AUD-15: validation — inputs a binding does not need, ids layouts can tell apart, a validator that scales
    // ------------------------------------------------------------------

    [Fact]
    public void AComboOrMacroBinding_NeedsNoInputOfItsOwn_InTheBaseOrALayout()
    {
        var jump = Make.Action("jump");
        var dash = Make.Action("dash");
        var spin = Make.Action("spin");
        var combo = new ComboTrigger();
        combo.Steps.Add(ComboStep.Create(jump));
        combo.Steps.Add(ComboStep.Create(dash));
        var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(dash, Key.Shift), Make.Bind(spin, InputSource.Nothing(), combo));
        BindingValidator.Validate(new[] { gameplay }).Should().NotContain(i => i.Rule == IssueRules.NoInput, "the combo fires it");

        var config = new EnhancedInputConfig { Name = "game" };
        config.Contexts.Add(gameplay);
        var layout = new InputBindingLayout { Id = "extra", DisplayName = "Extra" };
        var twice = new ComboTrigger();
        twice.Steps.Add(ComboStep.Create(dash));
        twice.Steps.Add(ComboStep.Create(dash));
        layout.AddBinding(gameplay, Make.Bind(spin, InputSource.Nothing(), twice));
        config.Layouts.Add(layout);
        InputBindingLayout.Validate(config).Should().NotContain(i => i.Message.Contains("reads no input"), "a combo added by a layout is fired by its steps too");
        BindingValidator.Validate(new[] { Make.Context("other", Make.Bind(spin, InputSource.Nothing())) })
            .Should().Contain(i => i.Rule == IssueRules.NoInput, "without a combo or macro it does need one");
    }

    private static (EnhancedInputConfig Config, EnhancedInputMappingContext Gameplay, ActionBinding JumpSpace, ActionBinding DashSpace) SharedSlot(EnhancedInputAction jump, EnhancedInputAction dash)
    {
        var gameplay = Make.Context("gameplay");
        var jumpSpace = gameplay.Add(jump, InputSource.ForKey(Key.Space));
        jumpSpace.RebindId = "jump_key";
        var dashSpace = gameplay.Add(dash, InputSource.ForKey(Key.Space));
        dashSpace.RebindId = "jump_key";
        var config = new EnhancedInputConfig { Name = "game" };
        config.Actions.Add(jump);
        config.Actions.Add(dash);
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        return (config, gameplay, jumpSpace, dashSpace);
    }

    [Fact]
    public void TwoActionsOnOneRebindSlot_GetIdsOfTheirOwn_WhenALayoutChangesOne()
    {
        var jump = Make.Action("jump");
        var dash = Make.Action("dash");
        var (config, gameplay, jumpSpace, dashSpace) = SharedSlot(jump, dash);
        var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
        config.Layouts.Add(southpaw);
        InputBindingLayout.PinId(gameplay, jumpSpace, config.Layouts);
        southpaw.SetSource(gameplay, jumpSpace, InputSource.ForKey(Key.J));

        jumpSpace.Id.Should().NotBe(dashSpace.Id, "pinned apart from the binding that shares its slot");
        jumpSpace.RebindId.Should().Be("jump_key", "the rebind slot is kept");
        InputBindingLayout.Validate(config).Should().NotContain(i => i.Message.Contains("share the id"));
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Player.SetLayout("southpaw");
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(dash).Should().BeTrue("dash keeps Space");
        rig.Player.IsTriggered(jump).Should().BeFalse("only jump moved");

        // Across contexts, one slot is still one id: a layout changes both together.
        var vehicle = Make.Context("vehicle");
        var hop = vehicle.Add(jump, InputSource.ForKey(Key.Space));
        hop.RebindId = "fly_key";
        var ground = Make.Context("ground");
        var groundJump = ground.Add(jump, InputSource.ForKey(Key.Space));
        groundJump.RebindId = "fly_key";
        groundJump.EnsureId(ground).Should().Be("fly_key", "no other binding of its context goes by it");
        hop.Id.Should().Be(groundJump.Id);
    }

    [Fact]
    public void SeparatingSharedIds_GivesEachItsOwn_AndKeepsWhatLayoutsDidToBoth()
    {
        var jump = Make.Action("jump");
        var dash = Make.Action("dash");
        var (config, gameplay, jumpSpace, dashSpace) = SharedSlot(jump, dash);
        jumpSpace.Id = "jump_key";   // saved by an earlier version: both pinned to the shared slot
        dashSpace.Id = "jump_key";
        var layout = new InputBindingLayout { Id = "slow", DisplayName = "Slow" };
        layout.ContextOverride(gameplay, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = "jump_key",
            Fields = BindingOverrideFields.Modifiers,
            Modifiers = { new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) } },
        });
        config.Layouts.Add(layout);
        InputBindingLayout.Validate(config).Should().Contain(i => i.Message.Contains("share the id"));
        layout.Resolve(gameplay, dashSpace).Overridden.Should().HaveFlag(BindingOverrideFields.Modifiers, "the old override reached both");

        var changes = InputBindingLayout.SeparateSharedIds(config, Array.Empty<InputBindingLayout>());
        changes.Should().ContainSingle();
        jumpSpace.Id.Should().Be("jump_key");
        dashSpace.Id.Should().NotBe("jump_key");
        dashSpace.RebindId.Should().Be("jump_key");
        InputBindingLayout.Validate(config).Should().NotContain(i => i.Message.Contains("share the id"));
        var jumpResolved = layout.Resolve(gameplay, jumpSpace);
        var dashResolved = layout.Resolve(gameplay, dashSpace);
        dashResolved.Overridden.Should().HaveFlag(BindingOverrideFields.Modifiers, "nothing plays differently");
        dashResolved.Modifiers[0].Should().NotBeSameAs(jumpResolved.Modifiers[0], "each has a copy of its own to edit");
        InputBindingLayout.SeparateSharedIds(config).Should().BeEmpty("done once");
    }

    [Fact]
    public void TheValidator_ComparesOnlyBindingsThatShareAChannel()
    {
        var context = Make.Context("many");
        for (int i = 0; i < 256; i++) context.Add(Make.Action($"a{i}"), InputSource.ForVirtual($"v{i}"));
        BindingValidator.Validate(new[] { context });   // warm up
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        var issues = BindingValidator.Validate(new[] { context });
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
        issues.Should().BeEmpty();
        bytes.Should().BeLessThan(1_500_000, "the audit measured about 10 MB here when every pair was compared");

        var shared = Make.Context("shared", Make.Bind(Make.Action("x"), Key.Q), Make.Bind(Make.Action("y"), Key.Q));
        BindingValidator.Validate(new[] { shared }).Should().Contain(i => i.Rule == IssueRules.InputDrivesTwoActions, "pairs on one channel are still found");
    }

    [Fact]
    public void ALayoutsOwnProblems_AreFoundOnItsResolvedBindings_AndNamedThere()
    {
        var jump = Make.Action("jump");
        var sprint = Make.Action("sprint");
        var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(sprint, Key.Shift));
        var jumpSpace = gameplay.Bindings[0];
        var config = new EnhancedInputConfig { Name = "game" };
        config.Actions.Add(jump);
        config.Actions.Add(sprint);
        config.Contexts.Add(gameplay);
        var broken = new InputBindingLayout { Id = "broken", DisplayName = "Broken" };
        var emptyCombo = new ComboTrigger();
        emptyCombo.Steps.Add(null);
        broken.SetTriggers(gameplay, jumpSpace, new InputTrigger[] { emptyCombo });
        var clash = new InputBindingLayout { Id = "clash", DisplayName = "Clash" };
        clash.SetSource(gameplay, jumpSpace, InputSource.ForKey(Key.Shift));
        config.Layouts.Add(broken);
        config.Layouts.Add(clash);

        BindingValidator.Validate(new[] { gameplay }).Should().BeEmpty("the base is fine");
        var issues = InputBindingLayout.Validate(config);
        issues.Should().Contain(i => i.Layout == broken && i.IsError && i.BindingId == jumpSpace.Id && i.Message.Contains("combo step has no action"));
        var sprintShift = gameplay.Bindings[1];
        issues.Should().Contain(i => i.Layout == clash && i.Message.Contains("drives both"), "Shift now drives jump and sprint");
        (InputBindingLayout.IssuesOf(issues, clash, gameplay, jumpSpace).Count + InputBindingLayout.IssuesOf(issues, clash, gameplay, sprintShift).Count)
            .Should().BePositive("the editor finds it on a card of the pair");
        issues.Should().NotContain(i => i.Layout == broken && i.Message.Contains("drives both"), "only the layout that moved jump has the clash");
    }

    [Fact]
    public void ActionsThatReadEachOther_AreReported_ApartFromEventLoops()
    {
        var jump = Make.Action("jump");
        var dash = Make.Action("dash", ActionValueKind.Axis1D);
        var alone = Make.Action("alone");
        var context = Make.Context("C",
            Make.Bind(jump, Key.Space, new ChordTrigger { ChordAction = dash }),
            Make.Bind(dash, Key.Shift, new CombineModifier { Action = jump, Operation = CombineOperation.Gate }),
            Make.Bind(alone, Key.A, new ChordTrigger { ChordAction = dash }));
        var issues = BindingValidator.Validate(new[] { context });
        issues.Should().Contain(i => i.Rule == IssueRules.ActionReadCycle && i.Action == jump && i.Message.Contains("jump → dash → jump"));
        issues.Should().Contain(i => i.Rule == IssueRules.ActionReadCycle && i.Action == dash);
        issues.Should().NotContain(i => i.Rule == IssueRules.ActionReadCycle && i.Action == alone, "it reads dash, but nothing reads it back");
        issues.Should().NotContain(i => i.Rule == IssueRules.ActionEventLoop, "reading is not firing");
    }
}
