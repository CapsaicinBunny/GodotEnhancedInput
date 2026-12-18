using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// EDT-1, CND-5, STV-13, SEQ-5, MOD-15, TRG-15, DEV-16: the binding validator rule by rule — each rule found with its
/// severity, message, binding and subject, and the corrected setup found clean of it.
/// </summary>
[Collection("Godot")]
public class ValidatorCoverageTests
{
    private static List<BindingIssue> Validate(params EnhancedInputMappingContext[] contexts) => BindingValidator.Validate(contexts);

    private static List<BindingIssue> Of(string rule, params EnhancedInputMappingContext[] contexts)
        => Validate(contexts).Where(i => i.Rule == rule).ToList();

    private static BindingIssue Single(string rule, params EnhancedInputMappingContext[] contexts)
    {
        var all = Validate(contexts);
        var matching = all.Where(i => i.Rule == rule).ToList();
        matching.Should().ContainSingle($"one {rule} issue is expected among:\n{string.Join("\n", all)}");
        return matching[0];
    }

    // ------------------------------------------------------------------
    //  Contexts and bindings
    // ------------------------------------------------------------------

    [Fact]
    public void NullContexts_AreSkipped_AndNoContexts_GiveNoIssues()
    {
        BindingValidator.Validate(Array.Empty<EnhancedInputMappingContext>()).Should().BeEmpty();
        BindingValidator.Validate(new EnhancedInputMappingContext[] { null, null }).Should().BeEmpty();
    }

    [Fact]
    public void AnEmptyContext_IsInfo_AboutTheContext()
    {
        var context = Make.Context("Empty");
        var issue = Single(IssueRules.EmptyContext, context);

        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.Message.Should().Be("The context has no bindings.");
        issue.Context.Should().BeSameAs(context);
        issue.Binding.Should().BeNull();
        issue.BindingIndex.Should().Be(-1);
        issue.ToString().Should().Be("[Info] Empty: The context has no bindings.");

        Of(IssueRules.EmptyContext, Make.Context("Full", Make.Bind(Make.Action("a"), Key.A))).Should().BeEmpty();
    }

    [Fact]
    public void AnEmptyBindingSlot_IsAWarning_WithItsSlotAsSubject()
    {
        var context = Make.Context("C", Make.Bind(Make.Action("a"), Key.A));
        context.Bindings.Add(null);

        var issue = Single(IssueRules.EmptySlot, context);
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("Empty binding slot.");
        issue.BindingIndex.Should().Be(1);
        issue.Subject.Should().Be("slot 1");
        issue.ToString().Should().Be("[Warning] C #1: Empty binding slot.");
    }

    [Fact]
    public void ABindingWithoutAnAction_IsAnError()
    {
        var context = Make.Context("C", Make.Bind(Make.Action("a"), Key.A), Make.Bind(null, Key.Q));
        var issue = Single(IssueRules.NoAction, context);

        issue.Severity.Should().Be(IssueSeverity.Error);
        issue.Message.Should().Be("The binding has no action.");
        issue.BindingIndex.Should().Be(1);
        issue.Action.Should().BeNull();
        issue.Key.Should().Be("no-action||key:q");
    }

    [Fact]
    public void NoInput_IsAWarning_ButOnlyInfoForARebindableSlot_AndNothingForAMacro()
    {
        var jump = Make.Action("jump");
        var plain = Single(IssueRules.NoInput, Make.Context("C", Make.Bind(jump, (InputSource)null)));
        plain.Severity.Should().Be(IssueSeverity.Warning);
        plain.Message.Should().Be("The binding has no input.");

        var none = Single(IssueRules.NoInput, Make.Context("C", Make.Bind(jump, new InputSource { Kind = SourceKind.None })));
        none.Severity.Should().Be(IssueSeverity.Warning, "a None source reads nothing, like no source");

        var slot = Make.Bind(jump, (InputSource)null).Rebindable("jump_slot");
        var rebindable = Single(IssueRules.NoInput, Make.Context("C", slot));
        rebindable.Severity.Should().Be(IssueSeverity.Info);
        rebindable.Message.Should().Be("No default input (left for the player to choose).");

        var other = Make.Action("other");
        var macro = Make.Bind(jump, (InputSource)null, Make.Macro(new[] { Make.Step(other), Make.Step(other) }));
        Of(IssueRules.NoInput, Make.Context("C", macro, Make.Bind(other, Key.O))).Should().BeEmpty("a macro fires from its steps");
    }

    [Fact]
    public void AMacroThatIsDisabled_StillNeedsAnInput()
    {
        var jump = Make.Action("jump");
        var other = Make.Action("other");
        var macro = Make.Macro(new[] { Make.Step(other), Make.Step(other) });
        macro.Enabled = false;

        Of(IssueRules.NoInput, Make.Context("C", Make.Bind(jump, (InputSource)null, macro), Make.Bind(other, Key.O)))
            .Should().ContainSingle("a disabled macro fires nothing, so the binding reads nothing");
    }

    [Fact]
    public void FewerAxesThanTheAction_IsInfo_UnlessASwizzleMovesTheAxis()
    {
        var move = Make.Action("move", ActionValueKind.Axis3D);
        var issue = Single(IssueRules.FewerAxes, Make.Context("C", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))));
        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.Message.Should().Be("keys:w/s/a/d gives 2 axis value(s) but move is Axis3D; only the first axis moves (add a swizzle to use another).");

        Of(IssueRules.FewerAxes, Make.Context("C", Make.Bind(move, Key.W, new SwizzleModifier { Order = SwizzleOrder.YXZ }))).Should().BeEmpty();
        Of(IssueRules.FewerAxes, Make.Context("C", Make.Bind(Make.Action("look", ActionValueKind.Axis2D), InputSource.ForJoyStick(JoyStickSide.Right)))).Should().BeEmpty();
        Of(IssueRules.FewerAxes, Make.Context("C", Make.Bind(Make.Action("aim", ActionValueKind.Axis2D), InputSource.ForVirtual("v"))))
            .Should().BeEmpty("a virtual control can carry any shape, so it is not checked");
    }

    [Fact]
    public void ALimitToControllers_OnInputThatIsNoPad_IsInfo()
    {
        var jump = Make.Action("jump");
        var keyBinding = Make.Bind(jump, Key.Space);
        keyBinding.Controllers = ControllerFamilies.Xbox360;
        var issue = Single(IssueRules.ControllersWithoutPad, Make.Context("C", keyBinding));
        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.Message.Should().StartWith("key:space reads no pad or XR controller: limiting it to ").And.EndWith(" changes nothing.");

        var padBinding = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        padBinding.Controllers = ControllerFamilies.Xbox360;
        Of(IssueRules.ControllersWithoutPad, Make.Context("C", padBinding)).Should().BeEmpty();
        Of(IssueRules.ControllersWithoutPad, Make.Context("C", Make.Bind(jump, Key.Space))).Should().BeEmpty("an unlimited mapping");
    }

    [Fact]
    public void ARebindIdSharedByOneAction_IsFine_ButByTwoActionsIsAWarningOnTheLaterBinding()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var same = Make.Context("C", Make.Bind(jump, Key.Space).Rebindable("slot"), Make.Bind(jump, Key.J).Rebindable("slot"));
        Of(IssueRules.SharedRebindId, same).Should().BeEmpty("one action's bindings may share a slot");

        var shared = Make.Context("C", Make.Bind(jump, Key.Space).Rebindable("slot"), Make.Bind(fire, Key.F).Rebindable("slot"));
        var issue = Single(IssueRules.SharedRebindId, shared);
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.BindingIndex.Should().Be(1);
        issue.Message.Should().Be("Rebind id \"slot\" is also used by binding #0 for another action.");

        Of(IssueRules.SharedRebindId,
            Make.Context("A", Make.Bind(jump, Key.Space).Rebindable("slot")),
            Make.Context("B", Make.Bind(fire, Key.F).Rebindable("slot"))).Should().BeEmpty("rebind ids are per context");
    }

    [Fact]
    public void OneInputBoundTwiceToOneAction_IsInfo()
    {
        var jump = Make.Action("jump");
        var issue = Single(IssueRules.DuplicateInput, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(jump, Key.Space)));
        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.BindingIndex.Should().Be(1);
        issue.Message.Should().Be("key:space is bound to jump twice (also #0).");

        Of(IssueRules.DuplicateInput, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(jump, Key.J))).Should().BeEmpty();
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(jump, Key.Space)))
            .Should().BeEmpty("it is one action");
    }

    [Fact]
    public void AnInputDrivingTwoPlainActions_IsAWarning_NamingTheOtherAction()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var issue = Single(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.Space)));

        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.BindingIndex.Should().Be(1);
        issue.Action.Should().BeSameAs(fire);
        issue.Subject.Should().Be("jump");
        issue.Message.Should().Be("key:space drives both fire and jump (#0) in this context.");
    }

    [Fact]
    public void AnInputDrivingTwoActions_IsFine_WhenEitherHasATrigger_OrTheyAreOnOtherControllersOrContexts()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.Space, new HoldTrigger())))
            .Should().BeEmpty("a hold on one of them tells them apart");

        var held = Make.Action("held");
        held.Triggers.Add(new HoldTrigger());
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(held, Key.Space)))
            .Should().BeEmpty("an action-level trigger counts too");

        var xbox = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        xbox.Controllers = ControllerFamilies.Xbox360;
        var ps = Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A));
        ps.Controllers = ControllerFamilies.PlayStation3;
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", xbox, ps)).Should().BeEmpty("controller limits that never overlap");

        Of(IssueRules.InputDrivesTwoActions, Make.Context("A", Make.Bind(jump, Key.Space)), Make.Context("B", Make.Bind(fire, Key.Space)))
            .Should().BeEmpty("contexts are checked one by one");

        Of(IssueRules.InputDrivesTwoActions, Make.Context("C",
                Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A, 0)),
                Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A, 1))))
            .Should().BeEmpty("one button on two different pads");
    }

    [Fact]
    public void Chords_DriveTwoActions_AsRebindConflictsDo()
    {
        var crouch = Make.Action("crouch");
        var save = Make.Action("save");
        var ctrlS = InputSource.WithModifiers(Key.S, Key.Ctrl);
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(crouch, Key.Ctrl), Make.Bind(save, ctrlS)))
            .Should().BeEmpty("Ctrl is only the chord's modifier: pressing Ctrl does not save");
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(crouch, InputSource.WithModifiers(Key.S, Key.Shift)), Make.Bind(save, ctrlS)))
            .Should().BeEmpty("modifiers that differ");
        Of(IssueRules.InputDrivesTwoActions, Make.Context("C", Make.Bind(crouch, Key.S), Make.Bind(save, ctrlS)))
            .Should().ContainSingle("Ctrl + S fires S too");
    }

    [Fact]
    public void ACompositeSharingOneKeyWithAPlainBinding_DrivesTwoActions()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var use = Make.Action("use");
        var issue = Single(IssueRules.InputDrivesTwoActions,
            Make.Context("C", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)), Make.Bind(use, Key.D)));
        issue.Message.Should().Be("key:d drives both use and move (#0) in this context.");
    }

    // ------------------------------------------------------------------
    //  Actions
    // ------------------------------------------------------------------

    [Fact]
    public void UnnamedAndSameNamedActions_AreWarnings_AboutTheAction()
    {
        var nameless = Make.Action("");
        var unnamed = Single(IssueRules.UnnamedAction, Make.Context("C", Make.Bind(nameless, Key.N)));
        unnamed.Severity.Should().Be(IssueSeverity.Warning);
        unnamed.Context.Should().BeNull("it is about the action, not one context");
        unnamed.Action.Should().BeSameAs(nameless);
        unnamed.Message.Should().Be("An action has no name (lookups by name, recordings and saved settings need one).");

        var first = Make.Action("jump");
        var second = Make.Action("jump");
        var duplicate = Single(IssueRules.DuplicateActionName, Make.Context("A", Make.Bind(first, Key.Space)), Make.Context("B", Make.Bind(second, Key.J)));
        duplicate.Severity.Should().Be(IssueSeverity.Warning);
        duplicate.Action.Should().BeSameAs(second, "the second one met carries the issue");
        duplicate.Message.Should().Be("Two different actions are named \"jump\".");

        Of(IssueRules.DuplicateActionName, Make.Context("A", Make.Bind(first, Key.Space), Make.Bind(first, Key.J))).Should().BeEmpty("the same action twice");
    }

    [Fact]
    public void AnEnumActionsOptions_AreChecked()
    {
        var mode = Make.Action("mode", ActionValueKind.Enum);
        var noOptions = Single(IssueRules.NoOptions, Make.Context("C", Make.Bind(mode, Key.M)));
        noOptions.Severity.Should().Be(IssueSeverity.Error);
        noOptions.Message.Should().Be("mode: An enum action has no options.");

        mode.Options.Add(InputEnumOption.Create("walk"));
        mode.Options.Add(InputEnumOption.Create("walk"));
        mode.Options.Add(InputEnumOption.Create(""));
        mode.Options.Add(null);
        mode.DefaultOptionId = "fly";
        var issues = Validate(Make.Context("C", Make.Bind(mode, Key.M).Selects("walk")));
        string all = string.Join("\n", issues);

        issues.Where(i => i.Rule == IssueRules.DuplicateOptionId).Should().ContainSingle(all)
            .Which.Message.Should().Be("mode: Option id \"walk\" is used twice.");
        issues.Where(i => i.Rule == IssueRules.OptionWithoutId).Should().HaveCount(2, "the empty id and the empty slot");
        issues.Where(i => i.Rule == IssueRules.OptionWithoutId).Should().OnlyContain(i => i.Severity == IssueSeverity.Error && i.Message == "mode: An option has no id.");
        issues.Where(i => i.Rule == IssueRules.UnknownDefaultOption).Should().ContainSingle(all)
            .Which.Message.Should().Be("mode: Default option \"fly\" is not one of the options (the first is used).");

        var clean = Make.Action("mode", ActionValueKind.Enum);
        clean.Options.Add(InputEnumOption.Create("walk"));
        clean.Options.Add(InputEnumOption.Create("run"));
        clean.DefaultOptionId = "run";
        Validate(Make.Context("C", Make.Bind(clean, Key.M).Selects("walk")))
            .Should().NotContain(i => i.Severity >= IssueSeverity.Warning);
    }

    [Fact]
    public void ASwappedIntegerRange_IsAWarning_OnlyWhileClamping()
    {
        var count = Make.Action("count", ActionValueKind.Integer);
        count.IntegerMinimum = 5;
        count.IntegerMaximum = 1;
        Of(IssueRules.IntegerRangeSwapped, Make.Context("C", Make.Bind(count, Key.C))).Should().BeEmpty("the range is not used while not clamping");

        count.ClampInteger = true;
        var issue = Single(IssueRules.IntegerRangeSwapped, Make.Context("C", Make.Bind(count, Key.C)));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("count: The integer minimum is larger than its maximum (they are swapped).");

        count.IntegerMaximum = 5;
        Of(IssueRules.IntegerRangeSwapped, Make.Context("C", Make.Bind(count, Key.C))).Should().BeEmpty("an equal minimum and maximum is a range of one");
    }

    [Fact]
    public void AccumulationOnAStructuredAction_IsInfo()
    {
        var aim = Make.Action("aim", ActionValueKind.Ray3D);
        Of(IssueRules.AccumulationIgnored, Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("ray")))).Should().BeEmpty();

        aim.Accumulation = ValueAccumulation.Sum;
        var issue = Single(IssueRules.AccumulationIgnored, Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("ray"))));
        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.Message.Should().Be("aim: Accumulation does not apply to Ray3D actions: one binding's whole sample is the value.");

        var move = Make.Action("move", ActionValueKind.Axis2D);
        move.Accumulation = ValueAccumulation.Sum;
        Of(IssueRules.AccumulationIgnored, Make.Context("C", Make.Bind(move, InputSource.ForVirtual("v")))).Should().BeEmpty("numeric actions accumulate");
    }

    [Fact]
    public void AContactOrPenActionBoundToAPositionOnlyInput_IsAWarning()
    {
        var touch = Make.Action("touch", ActionValueKind.TouchContact);
        var contact = Single(IssueRules.PositionOnly, Make.Context("C", Make.Bind(touch, InputSource.ForTouch(TouchChannel.Position))));
        contact.Severity.Should().Be(IssueSeverity.Warning);
        contact.Message.Should().EndWith(" only gives a position: contact phases, pressure and the finger come from touch:contact.");
        Of(IssueRules.PositionOnly, Make.Context("C", Make.Bind(touch, InputSource.ForTouch(TouchChannel.Contact)))).Should().BeEmpty();

        var pen = Make.Action("pen", ActionValueKind.PenSample);
        Single(IssueRules.PositionOnly, Make.Context("C", Make.Bind(pen, InputSource.ForMousePosition())))
            .Message.Should().Be("mouse:position only gives a position: pressure, tilt and the eraser come from pen:sample.");
        Of(IssueRules.PositionOnly, Make.Context("C", Make.Bind(pen, InputSource.ForPen(PenChannel.Sample)))).Should().BeEmpty();
    }

    [Fact]
    public void APoseActionOnAButton_IsAnError()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        var issue = Single(IssueRules.WrongSource, Make.Context("C", Make.Bind(hand, Key.H)));
        issue.Severity.Should().Be(IssueSeverity.Error);
        issue.Message.Should().StartWith("key:h cannot give a Pose3D: bind a tracked pose");

        Of(IssueRules.WrongSource, Make.Context("C", Make.Bind(hand, InputSource.ForVirtual("hand")))).Should().BeEmpty();
    }

    [Fact]
    public void DeltaTimeOnAnActionMixingMotionWithHeldInput_IsAWarning()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        look.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        var mouse = Make.Bind(look, InputSource.ForMouseMotion());
        var stick = Make.Bind(look, InputSource.ForJoyStick(JoyStickSide.Right));

        var issue = Single(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", mouse, stick));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Subject.Should().Be("modifier 1");
        issue.Message.Should().StartWith("look: Scale by delta time on the action also multiplies mouse:motion by delta time, because the action mixes it with ");

        Of(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", mouse)).Should().BeEmpty("mouse motion alone");
        Of(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", stick)).Should().BeEmpty("a stick alone");

        look.Modifiers[0] = new ScaleModifier { ByDeltaTime = true, ScaleDeltaValues = true };
        Of(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", mouse, stick)).Should().BeEmpty("the scale is meant for the motion too");

        look.Modifiers[0] = new IntegrateModifier { PerSecond = true };
        Single(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", mouse, stick)).Message.Should().StartWith("look: Integrate per second on the action");

        look.Modifiers[0] = new IntegrateModifier { PerSecond = true, Enabled = false };
        Of(IssueRules.DeltaTimeOnMixedInputs, Make.Context("C", mouse, stick)).Should().BeEmpty("a disabled modifier never runs");
    }

    // ------------------------------------------------------------------
    //  Modifiers and triggers
    // ------------------------------------------------------------------

    [Fact]
    public void ACombineModifier_NeedsItsAction_BoundSomewhere()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var missing = Single(IssueRules.MissingModifierAction, Make.Context("C", Make.Bind(move, Key.M, new CombineModifier())));
        missing.Severity.Should().Be(IssueSeverity.Error);
        missing.Subject.Should().Be("modifier 1");
        missing.Message.Should().Be("A Combine modifier has no action to read.");

        var sprint = Make.Action("sprint");
        var unbound = Single(IssueRules.UnboundModifierAction, Make.Context("C", Make.Bind(move, Key.M, new CombineModifier { Action = sprint })));
        unbound.Severity.Should().Be(IssueSeverity.Warning);
        unbound.Message.Should().Be("A Combine modifier reads sprint, which is not bound in any of these contexts.");

        Validate(Make.Context("C", Make.Bind(move, Key.M, new CombineModifier { Action = sprint })), Make.Context("D", Make.Bind(sprint, Key.Shift)))
            .Should().NotContain(i => i.Rule == IssueRules.UnboundModifierAction || i.Rule == IssueRules.MissingModifierAction,
                "the action may be bound in another of the contexts checked");
    }

    [Fact]
    public void ALatchModifier_NeedsAnActionOnlyInSampleMode()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        Of(IssueRules.MissingModifierAction, Make.Context("C", Make.Bind(move, Key.M, new LatchModifier()))).Should().BeEmpty();

        Single(IssueRules.MissingModifierAction, Make.Context("C", Make.Bind(move, Key.M, new LatchModifier { Mode = LatchMode.Sample })))
            .Message.Should().Be("A Latch modifier in Sample mode has no action to read.");
    }

    [Fact]
    public void EmptyModifierAndTriggerSlots_AreWarnings_OnBindingsAndActions()
    {
        var jump = Make.Action("jump");
        jump.Triggers.Add(null);
        var binding = Make.Bind(jump, Key.Space);
        binding.Triggers.Add(null);
        binding.Triggers.Add(null);

        var slots = Of(IssueRules.EmptySlot, Make.Context("C", binding));
        slots.Should().HaveCount(3);
        slots.Where(i => i.Binding == binding).Select(i => i.Subject).Should().Equal("trigger 1", "trigger 2");
        slots.Where(i => i.Binding == binding).Should().OnlyContain(i => i.Message == "Empty trigger slot.");
        slots.Single(i => i.Binding == null).Message.Should().Be("jump: Empty trigger slot.");
    }

    [Fact]
    public void AHoldThatFiresOnReleaseAfterItsWindowCloses_NeverFires()
    {
        var charge = Make.Action("charge");
        var broken = new HoldTrigger { HoldSeconds = 1f, FireOnRelease = true, MaxSeconds = 0.5f };
        var issue = Single(IssueRules.ReleaseWindowTooShort, Make.Context("C", Make.Bind(charge, Key.C, broken)));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("A Hold trigger fires on release after 1 s but only up to 0.5 s (it never fires).");

        Of(IssueRules.ReleaseWindowTooShort, Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f, FireOnRelease = true, MaxSeconds = 1f })))
            .Should().BeEmpty("a window as long as the hold");
        Of(IssueRules.ReleaseWindowTooShort, Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f, FireOnRelease = true, MaxSeconds = 0f })))
            .Should().BeEmpty("no window");
        Of(IssueRules.ReleaseWindowTooShort, Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f, FireOnRelease = false, MaxSeconds = 0.5f })))
            .Should().BeEmpty("not on release");
        Of(IssueRules.ReleaseWindowTooShort, Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f, FireOnRelease = true, MaxSeconds = 0.5f, Enabled = false })))
            .Should().BeEmpty("a disabled trigger is not checked");
    }

    [Fact]
    public void ASingleTapOfAnyLength_IsInfo()
    {
        var tap = Make.Action("tap");
        var issue = Single(IssueRules.TapOfAnyLength, Make.Context("C", Make.Bind(tap, Key.T, new TapTrigger { Taps = 1, TapSeconds = 0f })));
        issue.Severity.Should().Be(IssueSeverity.Info);
        issue.Message.Should().Be("A single Tap of any length fires on every release (a Released trigger says so more plainly).");

        Of(IssueRules.TapOfAnyLength, Make.Context("C", Make.Bind(tap, Key.T, new TapTrigger { Taps = 1, TapSeconds = 0.2f }))).Should().BeEmpty();
        Of(IssueRules.TapOfAnyLength, Make.Context("C", Make.Bind(tap, Key.T, new TapTrigger { Taps = 2, TapSeconds = 0f }))).Should().BeEmpty("a double tap");
    }

    [Fact]
    public void ATriggerGroupWithNoEnabledTrigger_IsAWarning_WithAMessageForItsRole()
    {
        var jump = Make.Action("jump");
        var empty = new TriggerGroup();
        var issue = Single(IssueRules.EmptyTriggerGroup, Make.Context("C", Make.Bind(jump, Key.Space, empty)));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Subject.Should().Be("trigger 1");
        issue.Message.Should().StartWith("A trigger group with no enabled trigger acts as an empty set");

        var blocker = new TriggerGroup { GroupRole = TriggerRole.Blocker };
        blocker.Triggers.Add(new HoldTrigger { Enabled = false });
        Single(IssueRules.EmptyTriggerGroup, Make.Context("C", Make.Bind(jump, Key.Space, blocker)))
            .Message.Should().Be("A blocker trigger group with no enabled trigger never blocks.");

        var full = new TriggerGroup();
        full.Triggers.Add(new HoldTrigger());
        Of(IssueRules.EmptyTriggerGroup, Make.Context("C", Make.Bind(jump, Key.Space, full))).Should().BeEmpty();
    }

    [Fact]
    public void IssuesInsideATriggerGroup_NameTheGroupsSlot()
    {
        var jump = Make.Action("jump");
        var group = new TriggerGroup();
        group.Triggers.Add(new HoldTrigger());
        group.Triggers.Add(new ConditionTrigger());
        var issue = Single(IssueRules.MissingCondition, Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger(), group)));
        issue.Subject.Should().Be("trigger 2, trigger 2");
        issue.Message.Should().Be("A Condition trigger has no condition.");
    }

    // ------------------------------------------------------------------
    //  Conditions
    // ------------------------------------------------------------------

    private static BindingIssue ConditionIssue(string rule, InputCondition condition, params ActionBinding[] others)
    {
        var dash = Make.Action("dash");
        var bindings = new List<ActionBinding> { Make.Bind(dash, Key.D, new ConditionTrigger { Condition = condition }) };
        bindings.AddRange(others);
        return Single(rule, Make.Context("C", bindings.ToArray()));
    }

    [Fact]
    public void EmptyCombinations_AreMissingConditions()
    {
        var all = ConditionIssue(IssueRules.MissingCondition, new AllOfCondition());
        all.Severity.Should().Be(IssueSeverity.Error);
        all.Message.Should().Be("An All of condition has no conditions (it never holds).");

        ConditionIssue(IssueRules.MissingCondition, new AnyOfCondition()).Message.Should().Be("An Any of condition has no conditions (it never holds).");
        ConditionIssue(IssueRules.MissingCondition, new NotCondition()).Message.Should().Be("A Not condition has nothing to invert.");
    }

    [Fact]
    public void AnEmptyConditionSlot_IsAWarning_AndTheOthersInTheListAreStillChecked()
    {
        var any = new AnyOfCondition();
        any.Conditions.Add(null);
        any.Conditions.Add(new ActionHeldCondition());
        var dash = Make.Action("dash");
        var issues = Validate(Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = any })));

        var slot = issues.Single(i => i.Rule == IssueRules.EmptySlot);
        slot.Severity.Should().Be(IssueSeverity.Warning);
        slot.Message.Should().Be("Empty condition slot.");
        slot.Subject.Should().Be("trigger 1 condition 1");
        var incomplete = issues.Single(i => i.Rule == IssueRules.IncompleteCondition);
        incomplete.Message.Should().Be("ActionHeldCondition has no action.");
        incomplete.Subject.Should().Be("trigger 1 condition 2");
        issues.Should().NotContain(i => i.Rule == IssueRules.MissingCondition, "one slot is filled");
    }

    [Fact]
    public void ConditionsThatNameNothing_AreIncomplete()
    {
        ConditionIssue(IssueRules.IncompleteCondition, new ContextCondition()).Message.Should().Be("A Context condition names no context.");
        ConditionIssue(IssueRules.IncompleteCondition, new ControlSchemeCondition()).Message.Should().Be("A Control scheme condition names no scheme.");
        ConditionIssue(IssueRules.IncompleteCondition, new SettingCondition()).Message.Should().Be("A Setting condition names no setting.");
        ConditionIssue(IssueRules.IncompleteCondition, new ActionTriggeredCondition()).Message.Should().Be("ActionTriggeredCondition has no action.");
        ConditionIssue(IssueRules.IncompleteCondition, new ActionEventCondition()).Severity.Should().Be(IssueSeverity.Error);

        var dash = Make.Action("dash");
        Validate(Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = new ControlSchemeCondition { Scheme = "pad" } })))
            .Should().NotContain(i => i.Rule == IssueRules.IncompleteCondition);
        Validate(Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = new SettingCondition { Setting = "assist" } })))
            .Should().NotContain(i => i.Rule == IssueRules.IncompleteCondition);
        Validate(Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = new ContextCondition { ContextId = "menu" } })))
            .Should().NotContain(i => i.Rule == IssueRules.IncompleteCondition, "a context id is enough");
    }

    [Fact]
    public void AConditionReadingItsOwnAction_IsInfo_AndOneReadingAnUnboundAction_IsAWarning()
    {
        var dash = Make.Action("dash");
        var self = Single(IssueRules.SelfCondition, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = ActionHeldCondition.Of(dash) })));
        self.Severity.Should().Be(IssueSeverity.Info);
        self.Message.Should().Be("ActionHeldCondition reads its own action (it sees the previous step's state).");

        var sprint = Make.Action("sprint");
        var unbound = Single(IssueRules.UnboundConditionAction, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = ActionHeldCondition.Of(sprint) })));
        unbound.Severity.Should().Be(IssueSeverity.Warning);
        unbound.Message.Should().Be("ActionHeldCondition reads sprint, which is not bound in any of these contexts.");

        Of(IssueRules.UnboundConditionAction, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = ActionHeldCondition.Of(sprint) }), Make.Bind(sprint, Key.Shift)))
            .Should().BeEmpty();
    }

    [Fact]
    public void ANotConditionIsCheckedThrough()
    {
        var sprint = Make.Action("sprint");
        var issue = ConditionIssue(IssueRules.UnboundConditionAction, NotCondition.Of(ActionHeldCondition.Of(sprint)));
        issue.Subject.Should().Be("trigger 1 not");
    }

    [Fact]
    public void AnActionEventConditionWithNoEvents_NeverHolds()
    {
        var sprint = Make.Action("sprint");
        var issue = ConditionIssue(IssueRules.ConditionNoEvents, ActionEventCondition.Of(sprint, ActionEvents.None), Make.Bind(sprint, Key.Shift));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("An Action Event condition has no event picked: it never holds.");
    }

    [Fact]
    public void AStatusConditionTheKindNeverHas_IsAWarning_AndAJointStatusNeedsAJoint()
    {
        var sprint = Make.Action("sprint");
        var issue = ConditionIssue(IssueRules.StatusKindMismatch, ActionStatusCondition.Of(sprint, ActionStatus.Hovering), Make.Bind(sprint, Key.Shift));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().StartWith("A Status condition asks whether sprint is ").And.EndWith(", which a Digital action never is.");

        var hand = Make.Action("hand", ActionValueKind.Skeleton);
        var joint = ConditionIssue(IssueRules.IncompleteCondition, ActionStatusCondition.Of(hand, ActionStatus.JointTracked, " "),
            Make.Bind(hand, InputSource.ForDeviceControl("xr", "hand")));
        joint.Message.Should().Be("A Status condition asks about a joint but names none.");
    }

    [Fact]
    public void AnOptionConditionOnAnActionWithoutThatOption_NeverHolds()
    {
        var sprint = Make.Action("sprint");
        ConditionIssue(IssueRules.UnknownOption, new OptionCondition { Action = sprint, Option = "a" }, Make.Bind(sprint, Key.Shift))
            .Message.Should().Be("An Option condition asks for an option of sprint, which is not an Enum action (it has none).");

        var mode = Make.Action("mode", ActionValueKind.Enum);
        mode.Options.Add(InputEnumOption.Create("walk"));
        var issue = ConditionIssue(IssueRules.UnknownOption, new OptionCondition { Action = mode, Option = "fly" }, Make.Bind(mode, Key.M).Selects("walk"));
        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("Option \"fly\" is not one of mode's options (the condition never holds).");
    }

    [Fact]
    public void ARuleCondition_IsCheckedForParsing_DynamicNames_ItsOwnAction_AndUnboundNames()
    {
        var dash = Make.Action("dash");
        var sprint = Make.Action("sprint");

        var bad = Single(IssueRules.InvalidRule, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = RuleCondition.Of("held(") })));
        bad.Severity.Should().Be(IssueSeverity.Error);
        bad.Message.Should().StartWith("A Rule condition does not parse: ");

        var own = Single(IssueRules.SelfCondition, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = RuleCondition.Of("held(\"dash\")") })));
        own.Message.Should().Be("A Rule condition reads its own action \"dash\" (it sees the previous step's state).");

        var unbound = Single(IssueRules.UnboundConditionAction, Make.Context("C", Make.Bind(dash, Key.D, new ConditionTrigger { Condition = RuleCondition.Of("held(\"sprint\")") })));
        unbound.Message.Should().Be("A Rule condition reads \"sprint\", which no action bound in these contexts is called.");

        Validate(Make.Context("C",
                Make.Bind(dash, Key.D, new ConditionTrigger { Condition = RuleCondition.Of("held(\"sprint\")") }),
                Make.Bind(sprint, Key.Shift)))
            .Should().NotContain(i => i.Rule == IssueRules.UnboundConditionAction || i.Rule == IssueRules.InvalidRule);
    }

    // ------------------------------------------------------------------
    //  Sequences
    // ------------------------------------------------------------------

    [Fact]
    public void ASequenceTriggerWithoutASequence_IsAnError()
    {
        var combo = Make.Action("combo");
        var issue = Single(IssueRules.MissingSequence, Make.Context("C", Make.Bind(combo, Key.C, new SequenceTrigger())));
        issue.Severity.Should().Be(IssueSeverity.Error);
        issue.Message.Should().Be("A Sequence trigger has no sequence.");
        issue.Subject.Should().Be("trigger 1");
    }

    [Fact]
    public void AMacroStepWaitingForAnUnboundAction_IsAWarning()
    {
        var combo = Make.Action("combo");
        var punch = Make.Action("punch");
        var kick = Make.Action("kick");
        var macro = Make.Macro(new[] { Make.Step(punch), Make.Step(kick) });
        var issue = Single(IssueRules.UnboundTriggerAction, Make.Context("C", Make.Bind(combo, (InputSource)null, macro), Make.Bind(punch, Key.P)));

        issue.Severity.Should().Be(IssueSeverity.Warning);
        issue.Message.Should().Be("This step waits for kick, which is not bound in any of these contexts.");
        issue.Subject.Should().StartWith("trigger 1 node ");

        Of(IssueRules.UnboundTriggerAction, Make.Context("C", Make.Bind(combo, (InputSource)null, macro), Make.Bind(punch, Key.P), Make.Bind(kick, Key.K)))
            .Should().BeEmpty();
    }

    [Fact]
    public void AWellFormedMacro_HasNoIssues()
    {
        var combo = Make.Action("combo");
        var punch = Make.Action("punch");
        var kick = Make.Action("kick");
        var macro = Make.Macro(new[] { Make.Step(punch), Make.Step(kick) });

        Validate(Make.Context("C", Make.Bind(combo, (InputSource)null, macro), Make.Bind(punch, Key.P), Make.Bind(kick, Key.K)))
            .Should().BeEmpty();
    }
}
