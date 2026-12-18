using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Alternate binding layouts: sparse overrides, inheritance, added and disabled bindings, switching, rebinds on top, validation.</summary>
[Collection("Godot")]
public class LayoutTests
{
    private static (EnhancedInputConfig Config, EnhancedInputMappingContext Gameplay, EnhancedInputAction Jump, ActionBinding JumpKey) Setup()
    {
        var jump = EnhancedInputAction.Button("jump");
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        var jumpKey = gameplay.Add(jump, InputSource.ForKey(Key.Space));
        var config = new EnhancedInputConfig { Name = "game" };
        config.Actions.Add(jump);
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        return (config, gameplay, jump, jumpKey);
    }

    private static Rig Load(EnhancedInputConfig config)
    {
        var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        return rig;
    }

    [Fact]
    public void ALayout_OverridesWhatABindingReads_AndResetGoesBackToTheBase()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(southpaw);
        using var rig = Load(config);
        var player = rig.Player;
        string changedTo = null;
        player.LayoutChanged += id => changedTo = id;

        player.SetLayout("southpaw").Should().BeTrue();
        changedTo.Should().Be("southpaw");
        player.LayoutId.Should().Be("southpaw");
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeFalse("the layout moved jump off Space");
        rig.Release(Key.Space).Press(Key.J).Tick();
        player.IsTriggered(jump).Should().BeTrue();
        jumpKey.Source.Should().Match<InputSource>(s => s.Describe() == InputSource.ForKey(Key.Space).Describe(), "the base binding is never changed");

        rig.Release(Key.J).Tick();
        player.ResetLayout();
        changedTo.Should().BeEmpty();
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeTrue("back on the base bindings");
        player.SetLayout("no such layout").Should().BeFalse();
        player.Layout.Should().BeNull("an unknown id changes nothing");
    }

    [Fact]
    public void Properties_AreInheritedOneByOne_ThroughParentLayouts()
    {
        var move = EnhancedInputAction.Create("throttle", ActionValueKind.Axis1D);
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        var binding = gameplay.Add(move, InputSource.ForKey(Key.W));
        var config = new EnhancedInputConfig();
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);

        var parent = new InputBindingLayout { Id = "parent" };
        parent.SetSource(gameplay, binding, InputSource.ForKey(Key.Up));
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        child.SetModifiers(gameplay, binding, new InputModifier[] { new NegateModifier() });
        config.Layouts.Add(parent);
        config.Layouts.Add(child);

        var resolved = child.Resolve(gameplay, binding);
        resolved.Inherited.Should().Be(BindingOverrideFields.Source, "the source comes from the parent");
        resolved.Overridden.Should().Be(BindingOverrideFields.Modifiers);

        using var rig = Load(config);
        rig.Player.SetLayout("child");
        rig.Press(Key.Up).Tick();
        rig.Player.ReadFloat(move).Should().Be(-1f, "the parent's source with the child's modifier");

        // A change to the parent reaches the child, which does not override the source.
        parent.SetSource(gameplay, binding, InputSource.ForKey(Key.Down));
        rig.Release(Key.Up).Press(Key.Down).Tick();
        rig.Player.ReadFloat(move).Should().Be(-1f);
    }

    [Fact]
    public void AnEmptyChain_ThatIsOverridden_DiffersFromOneThatIsInherited()
    {
        var axis = EnhancedInputAction.Create("axis", ActionValueKind.Axis1D);
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        var binding = gameplay.Add(axis, InputSource.ForKey(Key.A), new NegateModifier());
        var config = new EnhancedInputConfig();
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        var plain = new InputBindingLayout { Id = "plain" };
        plain.SetModifiers(gameplay, binding, System.Array.Empty<InputModifier>());
        var inherits = new InputBindingLayout { Id = "inherits" };
        config.Layouts.Add(plain);
        config.Layouts.Add(inherits);

        using var rig = Load(config);
        rig.Player.SetLayout("inherits");
        rig.Press(Key.A).Tick();
        rig.Player.ReadFloat(axis).Should().Be(-1f, "the modifier chain is inherited");
        rig.Player.SetLayout("plain");
        rig.Tick();
        rig.Player.ReadFloat(axis).Should().Be(1f, "the layout overrides the chain with an empty one");
    }

    [Fact]
    public void Bindings_CanBeDisabled_AndAdded_PerLayout()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var parent = new InputBindingLayout { Id = "parent" };
        var extra = parent.AddBinding(gameplay, ActionBinding.Create(jump, InputSource.ForKey(Key.K)));
        parent.SetEnabled(gameplay, jumpKey, false);
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        config.Layouts.Add(parent);
        config.Layouts.Add(child);
        extra.HasOwnId.Should().BeTrue("an added binding gets an id so layouts can override it");

        using var rig = Load(config);
        var player = rig.Player;
        player.SetLayout("child");
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeFalse("disabled in the parent, inherited by the child");
        rig.Release(Key.Space).Press(Key.K).Tick();
        player.IsTriggered(jump).Should().BeTrue("added in the parent, inherited by the child");
        player.GetBindings(gameplay).Should().Equal(extra);

        // The child disables the inherited added binding; the parent keeps it.
        child.SetEnabled(gameplay, extra, false);
        rig.Tick();
        player.IsTriggered(jump).Should().BeFalse();
        child.RemoveAddedBinding(gameplay, extra).Should().BeFalse("it was added by the parent, not deleted by the child");
        parent.RemoveAddedBinding(gameplay, extra).Should().BeTrue();
        parent.AddedBindings(gameplay).Should().BeEmpty();
        gameplay.Bindings.Should().ContainSingle().Which.Should().BeSameAs(jumpKey, "neither disabling nor deleting a layout binding touches the context");

        parent.Reset(gameplay, jumpKey).Should().BeTrue();
        parent.OverrideCount.Should().Be(0);
        parent.Overrides.Should().BeEmpty("an override with nothing left is removed");
    }

    [Fact]
    public void ThePlayersOwnRebinds_ApplyOnTopOfTheLayout_AndResetToIt()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        jumpKey.Rebindable("jump", "Jump");
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(southpaw);
        jumpKey.Id.Should().Be("jump", "the rebind id is pinned as the binding's id");

        using var rig = Load(config);
        var player = rig.Player;
        player.SetLayout("southpaw");
        player.GetRebindSlot("jump").DefaultSource.Describe().Should().Be(InputSource.ForKey(Key.J).Describe(), "the layout's input is the slot's default");
        player.Rebind("jump", InputSource.ForKey(Key.L)).Applied.Should().BeTrue();
        rig.Press(Key.L).Tick();
        player.IsTriggered(jump).Should().BeTrue("the player's rebind wins over the layout");
        rig.Release(Key.L).Tick();
        player.ResetRebind("jump");
        rig.Press(Key.J).Tick();
        player.IsTriggered(jump).Should().BeTrue("resetting a rebind goes back to the layout's input");
    }

    [Fact]
    public void Switching_KeepsTheStateOfUnchangedBindings_AndRestartsChangedOnes()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var charge = EnhancedInputAction.Button("charge");
        var chargeKey = gameplay.Add(charge, InputSource.ForKey(Key.F)).Hold(0.3f);
        var other = new InputBindingLayout { Id = "other" };
        other.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(other);

        using var rig = Load(config);
        var player = rig.Player;
        rig.Press(Key.F).TickFor(0.2);
        int compiles = player.PlanCompileCount;
        player.SetLayout("other");
        rig.TickFor(0.1).Tick();
        player.PlanCompileCount.Should().Be(compiles + 1, "the bindings are compiled once when the layout changes");
        player.IsTriggered(charge).Should().BeTrue("charge is the same in both layouts: its hold went on");

        // A change made to the layout in place is noticed.
        other.SetTriggers(gameplay, chargeKey, new InputTrigger[] { new HoldTrigger { HoldSeconds = 1f } });
        rig.Tick();
        player.PlanCompileCount.Should().Be(compiles + 2);
        player.IsTriggered(charge).Should().BeFalse("its triggers changed: the hold starts afresh");
    }

    [Fact]
    public void Duplicates_AreIndependentSiblings()
    {
        var (_, gameplay, _, jumpKey) = Setup();
        var root = new InputBindingLayout { Id = "root" };
        var alt = new InputBindingLayout { Id = "alt", Parent = root };
        alt.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        var copy = alt.DuplicateLayout("alt2", "Alt 2");
        copy.Parent.Should().BeSameAs(root, "a duplicate keeps the source layout's parent");
        copy.Resolve(gameplay, jumpKey).Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe());
        copy.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.K));
        alt.Resolve(gameplay, jumpKey).Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe(), "editing the copy leaves the original alone");
        alt.InheritsFrom(root).Should().BeTrue();
        root.InheritsFrom(alt).Should().BeFalse();
    }

    [Fact]
    public void Layouts_SurviveSavingAndLoading()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        southpaw.SetModifiers(gameplay, jumpKey, System.Array.Empty<InputModifier>());
        southpaw.AddBinding(gameplay, ActionBinding.Create(jump, InputSource.ForKey(Key.K)));
        var child = new InputBindingLayout { Id = "child", Parent = southpaw };
        config.Layouts.Add(southpaw);
        config.Layouts.Add(child);
        const string path = "user://layout_round_trip.tres";
        ResourceSaver.Save(config, path).Should().Be(Error.Ok);

        var loaded = ResourceLoader.Load<EnhancedInputConfig>(path, cacheMode: ResourceLoader.CacheMode.Ignore);
        var context = loaded.FindContext("gameplay");
        var binding = context.Bindings[0];
        binding.Id.Should().Be(jumpKey.Id, "the pinned binding id is saved");
        var layout = loaded.FindLayout("southpaw");
        loaded.FindLayout("child").Parent.Should().BeSameAs(layout, "the parent is the same resource after loading");
        var resolved = loaded.FindLayout("child").Resolve(context, binding);
        resolved.Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe());
        resolved.Inherited.Should().Be(BindingOverrideFields.Source | BindingOverrideFields.Modifiers, "the field mask is saved");
        resolved.Modifiers.Should().BeEmpty();
        layout.AddedBindings(context).Should().ContainSingle().Which.Action.Should().BeSameAs(context.Bindings[0].Action, "an added binding still drives the shared action");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    [Fact]
    public void EditorSnapshots_PutEveryLayoutBack_ForUndo()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(southpaw);
        var before = LayoutSnapshot.Capture(config);

        // Everything an editor action can do: overrides, added bindings, properties, the list itself.
        southpaw.SetEnabled(gameplay, jumpKey, false);
        southpaw.Reset(gameplay, jumpKey, BindingOverrideFields.Source);
        var extra = southpaw.AddBinding(gameplay, ActionBinding.Create(jump, InputSource.ForKey(Key.K)));
        southpaw.DisplayName = "Renamed";
        var other = new InputBindingLayout { Id = "other", Parent = southpaw };
        config.Layouts.Add(other);
        var after = LayoutSnapshot.Capture(config);

        LayoutSnapshot.Restore(config, before);
        config.Layouts.Should().ContainSingle().Which.Should().BeSameAs(southpaw);
        southpaw.DisplayName.Should().Be("Southpaw");
        var resolved = southpaw.Resolve(gameplay, jumpKey);
        resolved.Enabled.Should().BeTrue();
        resolved.Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe());
        southpaw.AddedBindings(gameplay).Should().BeEmpty();

        LayoutSnapshot.Restore(config, after);
        config.Layouts.Should().HaveCount(2);
        southpaw.DisplayName.Should().Be("Renamed");
        southpaw.Resolve(gameplay, jumpKey).Enabled.Should().BeFalse();
        southpaw.Resolve(gameplay, jumpKey).Source.Should().BeSameAs(jumpKey.Source, "the source override was reset");
        southpaw.AddedBindings(gameplay).Should().Equal(extra);
    }

    [Fact]
    public void CopyOnWrite_CopiesEverythingInside_ButSharesActions()
    {
        var shift = EnhancedInputAction.Button("shift");
        var held = new ActionHeldCondition { Action = shift };
        var trigger = new ConditionTrigger { Condition = new AllOfCondition { Conditions = new Godot.Collections.Array<InputCondition> { held } } };
        var sequence = new InputSequence();
        var macro = new SequenceTrigger { Sequence = sequence };

        var copy = LayoutCopy.Of(trigger);
        copy.Should().NotBeSameAs(trigger);
        var all = (AllOfCondition)copy.Condition;
        all.Should().NotBeSameAs(trigger.Condition, "the condition tree is the layout's own");
        all.Conditions.Should().NotBeSameAs(((AllOfCondition)trigger.Condition).Conditions, "and so are its lists");
        var copiedHeld = (ActionHeldCondition)all.Conditions[0];
        copiedHeld.Should().NotBeSameAs(held);
        copiedHeld.Action.Should().BeSameAs(shift, "actions are shared, never copied");

        // Editing the copy leaves the original alone.
        all.Conditions.Clear();
        ((AllOfCondition)trigger.Condition).Conditions.Should().ContainSingle();
        LayoutCopy.Of(macro).Sequence.Should().NotBeSameAs(sequence, "a macro's sequence is copied on write");
    }

    [Fact]
    public void LayoutIds_AreMadeFromDisplayNames()
    {
        LayoutIds.FromName("Bumper Jumper").Should().Be("bumper_jumper");
        LayoutIds.FromName("  Left-handed (v2) ").Should().Be("left_handed_v2");
        LayoutIds.FromName("").Should().BeEmpty();
    }

    [Fact]
    public void Prompts_ShowTheLayoutsInput_AndItsGlyph()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var glyph = new ImageTexture();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        southpaw.SetGlyph(gameplay, jumpKey, glyph);
        config.Layouts.Add(southpaw);
        using var rig = Load(config);
        var player = rig.Player;

        player.GetPrompts(jump, InputDeviceKind.KeyboardMouse).Should().ContainSingle().Which.LayoutSetsGlyph.Should().BeFalse("the base sets no glyph");
        player.SetLayout("southpaw");
        var prompt = player.GetPrompts(jump, InputDeviceKind.KeyboardMouse).Should().ContainSingle().Subject;
        prompt.Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe());
        prompt.LayoutSetsGlyph.Should().BeTrue();
        prompt.LayoutGlyph.Should().BeSameAs(glyph);
        new PromptIconSet().GetIcon(prompt).Should().BeSameAs(glyph);
        player.GetEffectivePromptGlyph(jumpKey).Should().BeSameAs(glyph);
    }

    [Fact]
    public void Validation_FindsMissingAndDuplicateIds_Cycles_AndOrphans()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var a = new InputBindingLayout { Id = "a" };
        var b = new InputBindingLayout { Id = "a", Parent = a };
        var nameless = new InputBindingLayout();
        a.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        a.Overrides.Add(new ContextLayoutOverride { ContextId = "gone" });
        a.ContextOverride(gameplay, true).Bindings.Add(new BindingLayoutOverride { BindingId = "deleted", Fields = BindingOverrideFields.Enabled });
        a.Parent = b;   // a → b → a
        config.Layouts.Add(a);
        config.Layouts.Add(b);
        config.Layouts.Add(nameless);
        var twin = gameplay.Add(jump, InputSource.ForKey(Key.Enter));
        twin.Id = jumpKey.Id;

        var issues = InputBindingLayout.Validate(config);
        issues.Should().Contain(i => i.IsError && i.Message.Contains("Two layouts have the id 'a'"));
        issues.Should().Contain(i => i.IsError && i.Layout == nameless && i.Message.Contains("no id"));
        issues.Should().Contain(i => i.IsError && i.Message.Contains("inherits from itself"));
        issues.Should().Contain(i => i.ContextId == "gone" && !i.IsError);
        issues.Should().Contain(i => i.BindingId == "deleted" && i.Message.Contains("no longer exists"));
        issues.Should().Contain(i => i.Layout == null && i.Message.Contains("share the id"));
        a.Chain().Should().HaveCount(2, "a cycle stops the chain");
    }

    [Fact]
    public void CopyingToAnotherLayout_GivesItTheSameBinding_WithCopiesOfItsOwn()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var parent = new InputBindingLayout { Id = "parent" };
        parent.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        var southpaw = new InputBindingLayout { Id = "southpaw", Parent = parent };
        var negate = new NegateModifier();
        southpaw.SetModifiers(gameplay, jumpKey, new InputModifier[] { negate });
        var extra = southpaw.AddBinding(gameplay, ActionBinding.Create(jump, InputSource.ForKey(Key.K)));
        southpaw.SetEnabled(gameplay, extra, false);
        var other = new InputBindingLayout { Id = "other" };
        config.Layouts.Add(parent);
        config.Layouts.Add(southpaw);
        config.Layouts.Add(other);

        // A base binding: what southpaw changes (itself and through its parent) is set in the other layout.
        LayoutTransfer.Copy(southpaw, other, gameplay, jumpKey).Should().BeSameAs(jumpKey);
        var copied = other.Resolve(gameplay, jumpKey);
        copied.Overridden.Should().Be(BindingOverrideFields.Source | BindingOverrideFields.Modifiers);
        copied.Source.Describe().Should().Be(InputSource.ForKey(Key.J).Describe(), "the input the parent gives it comes along");
        copied.Modifiers.Should().ContainSingle().Which.Should().BeOfType<NegateModifier>().And.NotBeSameAs(negate, "the other layout gets a copy");

        // A binding southpaw added: the other layout gets one of its own, off as it is in southpaw.
        var added = LayoutTransfer.Copy(southpaw, other, gameplay, extra);
        added.Should().NotBeNull().And.NotBeSameAs(extra);
        added.Id.Should().NotBe(extra.Id);
        added.Action.Should().BeSameAs(jump);
        other.AddedBindings(gameplay).Should().ContainSingle().Which.Should().BeSameAs(added);
        other.Resolve(gameplay, added).Enabled.Should().BeFalse();
        southpaw.AddedBindings(gameplay).Should().ContainSingle().Which.Should().BeSameAs(extra, "the source layout is unchanged");

        // A child of southpaw already has its added binding: only the changes are copied.
        var child = new InputBindingLayout { Id = "child", Parent = southpaw };
        child.SetEnabled(gameplay, extra, true);
        LayoutTransfer.Copy(other, child, gameplay, added);
        child.AddedBindings(gameplay).Should().HaveCount(2);
        LayoutTransfer.Copy(southpaw, child, gameplay, extra).Should().BeSameAs(extra);
        child.Resolve(gameplay, extra).Enabled.Should().BeFalse("copied from southpaw, where it is off");

        LayoutTransfer.Copy(other, southpaw, gameplay, gameplay.Bindings[0]).Should().NotBeNull();
        LayoutTransfer.HasChanges(new InputBindingLayout { Id = "empty" }, gameplay, jumpKey).Should().BeFalse();
        LayoutTransfer.Copy(new InputBindingLayout { Id = "empty" }, other, gameplay, jumpKey).Should().BeNull("nothing to copy");
    }

    [Fact]
    public void ModesControllersAndRebindIds_CanBeOverridden_PerLayout()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        jumpKey.Rebindable("jump", "Jump");
        var junior = new InputBindingLayout { Id = "junior" };
        junior.SetGroups(gameplay, jumpKey, new[] { "pad" });
        junior.SetControllers(gameplay, jumpKey, ControllerFamilies.PlayStation5);
        junior.SetRebindId(gameplay, jumpKey, "jump_junior");
        config.Layouts.Add(junior);

        var resolved = junior.Resolve(gameplay, jumpKey);
        resolved.Overridden.Should().Be(BindingOverrideFields.Groups | BindingOverrideFields.Controllers | BindingOverrideFields.RebindId);
        resolved.Groups.Should().Equal("pad");
        resolved.Controllers.Should().Be(ControllerFamilies.PlayStation5);
        resolved.RebindId.Should().Be("jump_junior");
        new InputBindingLayout { Id = "child", Parent = junior }.Resolve(gameplay, jumpKey).Inherited.Should().Be(resolved.Overridden, "a child inherits them");
        jumpKey.Groups.Should().BeEmpty("the base binding is never changed");
        jumpKey.RebindId.Should().Be("jump");

        using var rig = Load(config);
        var player = rig.Player;
        player.SetLayout("junior");
        player.GetEffectiveGroups(jumpKey).Should().Equal("pad");
        player.GetEffectiveControllers(jumpKey).Should().Be(ControllerFamilies.PlayStation5);
        player.GetRebindSlot("jump_junior").Should().NotBeNull("the layout rebinds it by its own slot");
        player.GetRebindSlot("jump").Should().BeNull("so the base's rebinds stay apart");
        player.Rebind("jump_junior", InputSource.ForKey(Key.L)).Applied.Should().BeTrue();
        player.LockMode(new InputControlScheme { Groups = new[] { "keyboard" } });
        player.IsBindingActive(jumpKey).Should().BeFalse("in the layout it belongs to the pad mode only");

        player.ResetLayout();
        player.IsBindingActive(jumpKey).Should().BeTrue("the base binding belongs to every mode");
        player.GetRebindSlot("jump").Should().NotBeNull();
        player.UnlockMode();
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeTrue("the layout's rebind does not reach the base");
    }

    [Fact]
    public void ALayout_ChangesTheActionsOwnTriggers_AndHowItsBindingsAddUp()
    {
        var (config, gameplay, jump, _) = Setup();
        var throttle = EnhancedInputAction.Create("throttle", ActionValueKind.Axis1D);
        gameplay.Add(throttle, InputSource.ForKey(Key.W));
        gameplay.Add(throttle, InputSource.ForKey(Key.Up));
        config.Actions.Add(throttle);
        var easy = new InputBindingLayout { Id = "easy" };
        easy.SetActionTriggers(jump, new InputTrigger[] { new HoldTrigger { HoldSeconds = 0.3f } });
        easy.SetActionAccumulation(throttle, ValueAccumulation.Sum);
        easy.SetActionEvents(jump, new[] { ActionEventEffect.Named("jump_held") });
        config.Layouts.Add(easy);

        easy.ResolveAction(jump).Overridden.Should().Be(ActionOverrideFields.Triggers | ActionOverrideFields.Events);
        var child = new InputBindingLayout { Id = "child", Parent = easy };
        child.ResolveAction(throttle).Inherited.Should().Be(ActionOverrideFields.Accumulation);
        child.ResolveAction(throttle).Accumulation.Should().Be(ValueAccumulation.Sum);
        throttle.Accumulation.Should().Be(ValueAccumulation.Strongest, "the action itself is never changed");

        using var rig = Load(config);
        var player = rig.Player;
        player.SetLayout("easy");
        player.GetEffectiveActionSettings(jump).Events.Should().ContainSingle().Which.Name.ToString().Should().Be("jump_held");
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeFalse("the layout makes jump a hold");
        rig.TickFor(0.4).Tick();
        player.IsTriggered(jump).Should().BeTrue("held long enough");
        rig.Release(Key.Space).Press(Key.W).Press(Key.Up).Tick();
        player.ReadFloat(throttle).Should().Be(2f, "the layout sums the bindings");

        player.ResetLayout();
        rig.Tick();
        player.ReadFloat(throttle).Should().Be(1f, "the base takes the strongest");
        rig.Press(Key.Space).Tick();
        player.IsTriggered(jump).Should().BeTrue("the base jump fires on press");
        easy.ResetAction(jump).Should().BeTrue();
        easy.ResetAction(throttle).Should().BeTrue();
        easy.Actions.Should().BeEmpty("an action override with nothing left is removed");
    }

    [Fact]
    public void EditorSnapshots_PutBackActionOverrides_AndBindingSettings()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(southpaw);
        var before = LayoutSnapshot.Capture(config);

        southpaw.SetGroups(gameplay, jumpKey, new[] { "pad" });
        southpaw.SetControllers(gameplay, jumpKey, ControllerFamilies.SwitchPro);
        southpaw.SetRebindId(gameplay, jumpKey, "jump_southpaw");
        southpaw.SetActionAccumulation(jump, ValueAccumulation.Sum);
        southpaw.SetActionTriggers(jump, new InputTrigger[] { new HoldTrigger() });
        var after = LayoutSnapshot.Capture(config);

        LayoutSnapshot.Restore(config, before);
        southpaw.Resolve(gameplay, jumpKey).Overridden.Should().Be(BindingOverrideFields.Source);
        southpaw.FindActionOverride(jump).Should().BeNull();

        LayoutSnapshot.Restore(config, after);
        var resolved = southpaw.Resolve(gameplay, jumpKey);
        resolved.Groups.Should().Equal("pad");
        resolved.Controllers.Should().Be(ControllerFamilies.SwitchPro);
        resolved.RebindId.Should().Be("jump_southpaw");
        var action = southpaw.ResolveAction(jump);
        action.Accumulation.Should().Be(ValueAccumulation.Sum);
        action.Triggers.Should().ContainSingle().Which.Should().BeOfType<HoldTrigger>();
    }

    [Fact]
    public void Validation_FlagsLayoutBindings_ThatReadNothing_OrTakeAnotherActionsRebindSlot()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var dash = EnhancedInputAction.Button("dash");
        var dashKey = gameplay.Add(dash, InputSource.ForKey(Key.D));
        dashKey.Rebindable("dash", "Dash");
        config.Actions.Add(dash);
        var bad = new InputBindingLayout { Id = "bad" };
        bad.SetSource(gameplay, jumpKey, InputSource.Nothing());
        var extra = bad.AddBinding(gameplay, ActionBinding.Create(jump, InputSource.ForKey(Key.K)));
        bad.SetRebindId(gameplay, extra, "dash");
        config.Layouts.Add(bad);

        var issues = InputBindingLayout.Validate(config);
        InputBindingLayout.IssuesOf(issues, bad, gameplay, jumpKey).Should().ContainSingle().Which.Message.Should().Contain("reads no input");
        InputBindingLayout.IssuesOf(issues, bad, gameplay, extra).Should().ContainSingle().Which.Message.Should().Contain("slot 'dash'");
        InputBindingLayout.IssuesOf(issues, bad, gameplay, dashKey).Should().BeEmpty("dash keeps its own slot; the layout gave jump's binding the same one");

        bad.Reset(gameplay, jumpKey);
        bad.Reset(gameplay, extra, BindingOverrideFields.RebindId);
        InputBindingLayout.Validate(config).Should().BeEmpty();
    }

    [Fact]
    public void ThePlayersLayout_IsKeptInTheirProfile_AndComesBackWithIt()
    {
        var (config, gameplay, jump, jumpKey) = Setup();
        var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
        southpaw.SetSource(gameplay, jumpKey, InputSource.ForKey(Key.J));
        config.Layouts.Add(southpaw);

        using var rig = Load(config);
        rig.Player.SetLayout("Southpaw");
        rig.Player.Profile.Layout.Should().Be("southpaw", "the profile keeps the layout's id");
        string json = rig.Player.Profile.ToJson();
        InputProfile.FromJson(json).Layout.Should().Be("southpaw");
        InputProfile.FromJson(new InputProfile().ToJson()).Layout.Should().BeNull("a profile that never chose one does not say");

        using var other = Load(config);
        other.Player.Profile = InputProfile.FromJson(json);
        other.Player.LayoutId.Should().Be("southpaw");
        other.Press(Key.J).Tick();
        other.Player.IsTriggered(jump).Should().BeTrue();

        // A profile given before the configuration waits for it.
        using var early = new Rig();
        early.Player.Profile = InputProfile.FromJson(json);
        early.Player.LayoutId.Should().BeEmpty();
        early.Player.LoadConfiguration(config);
        early.Player.LayoutId.Should().Be("southpaw");

        // The base is a choice too, and a preset with a layout switches to it.
        other.Player.ResetLayout();
        other.Player.Profile.Layout.Should().BeEmpty();
        other.Player.Profile.Apply(new InputProfile { Layout = "southpaw" });
        other.Player.LayoutId.Should().Be("southpaw");
        other.Player.Profile.Layout = "no such layout";
        other.Player.LayoutId.Should().Be("southpaw", "a layout the configuration lacks changes nothing");
    }

    // ------------------------------------------------------------------
    //  A binding that shared an id keeps what every layout did to it
    // ------------------------------------------------------------------

    private static (EnhancedInputMappingContext Context, ActionBinding Jump, ActionBinding Dash) SharedSlot()
    {
        var jump = EnhancedInputAction.Button("jump");
        var dash = EnhancedInputAction.Button("dash");
        var context = EnhancedInputMappingContext.Create("gameplay");
        var jumpKey = context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        var dashKey = context.Add(dash, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        return (context, jumpKey, dashKey);
    }

    // An override saved while both bindings went by the shared slot: it disables both.
    private static void DisableByShared(InputBindingLayout layout, EnhancedInputMappingContext context)
        => layout.ContextOverride(context, true).Bindings.Add(new BindingLayoutOverride { BindingId = "jump_key", Enabled = false, Fields = BindingOverrideFields.Enabled });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditingTheSourceOfADisabledSharedBinding_LeavesItDisabled_HereAndThroughItsParents(bool idsSaved)
    {
        var (context, jump, dash) = SharedSlot();
        if (idsSaved) jump.Id = dash.Id = "jump_key";
        var parent = new InputBindingLayout { Id = "parent" };
        DisableByShared(parent, context);
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        var sibling = new InputBindingLayout { Id = "sibling" };
        DisableByShared(sibling, context);
        child.Resolve(context, jump).Enabled.Should().BeFalse();

        var edit = () => child.SetSource(context, jump, InputSource.ForKey(Key.J));
        edit.Should().Throw<InvalidOperationException>().WithMessage("*PinId*");
        jump.HasOwnId.Should().Be(idsSaved);
        jump.Id.Should().Be("jump_key");
        child.Overrides.Should().BeEmpty();
        sibling.Resolve(context, jump).Enabled.Should().BeFalse();

        InputBindingLayout.PinId(context, jump, new[] { child, sibling });
        child.SetSource(context, jump, InputSource.ForKey(Key.J));
        jump.HasOwnId.Should().BeTrue();
        jump.Id.Should().NotBe("jump_key", "dash goes by the slot");
        var resolved = child.Resolve(context, jump);
        resolved.Enabled.Should().BeFalse("only the input was changed");
        InputSourcePath.Format(resolved.Source).Should().Be(InputSourcePath.Format(InputSource.ForKey(Key.J)));
        child.Resolve(context, dash).Enabled.Should().BeFalse();
        parent.Resolve(context, jump).Enabled.Should().BeFalse("the parent keeps it disabled under its new id too");
        sibling.Resolve(context, jump).Enabled.Should().BeFalse("editing the child leaves the sibling's override in force");
        sibling.Resolve(context, jump).Source.Key.Should().Be(Key.Space);
    }

    [Fact]
    public void SeparatingSharedIds_KeepsWhatAnotherConfigsLayoutsDid()
    {
        var (context, jump, dash) = SharedSlot();
        var config = new EnhancedInputConfig { Name = "pc" };
        config.Contexts.Add(context);
        var other = new EnhancedInputConfig { Name = "console" };
        other.Contexts.Add(context);
        var handheld = new InputBindingLayout { Id = "handheld" };
        DisableByShared(handheld, context);
        other.Layouts.Add(handheld);

        var unscoped = () => InputBindingLayout.SeparateSharedIds(config);
        unscoped.Should().Throw<InvalidOperationException>().WithMessage("*other configs*");
        dash.Id.Should().Be("jump_key");
        handheld.Resolve(context, dash).Enabled.Should().BeFalse();

        InputBindingLayout.SeparateSharedIds(config, other.Layouts).Should().NotBeEmpty();
        jump.Id.Should().Be("jump_key", "the first keeps the id");
        dash.Id.Should().NotBe("jump_key");
        handheld.Resolve(context, dash).Enabled.Should().BeFalse("the other config's layout still disables it under its new id");
        handheld.Resolve(context, jump).Enabled.Should().BeFalse();
    }
}
