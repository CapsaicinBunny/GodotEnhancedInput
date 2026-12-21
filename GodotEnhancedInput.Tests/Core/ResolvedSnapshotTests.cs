using System.Collections.Generic;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// What a layout's resolution hands out: <c>Resolve</c> and <c>ResolveAction</c> (on a layout, statically, and on a
/// user) and their GDScript dictionaries give lists of their own, read-only in C#, taken when called. Changing them, or
/// trying to, changes neither the authored lists nor the next resolution nor what the user reads; the elements are the
/// authored resources themselves, and edits made where they are authored (the binding, the action, the layout) reach
/// both the next resolution and evaluation.
/// </summary>
[Collection("Godot")]
public sealed class ResolvedSnapshotTests
{
    private sealed class Setup : IDisposable
    {
        public readonly UserRig Rig = new();
        public readonly EnhancedInputAction Jump = Make.Action("snapshot_jump");
        public readonly EnhancedInputMappingContext Game = Make.Context("snapshot_game");
        public readonly EnhancedInputConfig Config = new() { Name = "snapshot" };
        public readonly InputBindingLayout Hold = new() { Id = "hold" };
        public readonly ActionBinding JumpKey;
        public readonly HoldTrigger BindingHold = new() { HoldSeconds = 0.3f };
        public readonly NegateModifier BaseNegate = new();
        public readonly HoldTrigger ActionHold = new() { HoldSeconds = 0.3f };
        public readonly ActionEventEffect Landed = ActionEventEffect.Named("snapshot_landed");

        public Setup(bool actionLayout = false)
        {
            JumpKey = Game.Add(Jump, InputSource.ForKey(Key.Space));
            JumpKey.Modifiers.Add(BaseNegate);
            JumpKey.Groups = new[] { "keyboard" };
            Config.Actions.Add(Jump);
            Config.Contexts.Add(Game);
            Config.StartupContexts.Add(Game);
            if (actionLayout)
            {
                Hold.SetActionTriggers(Jump, new InputTrigger[] { ActionHold });
                Hold.SetActionEvents(Jump, new[] { Landed });
            }
            else Hold.SetTriggers(Game, JumpKey, new InputTrigger[] { BindingHold });
            Config.Layouts.Add(Hold);
            Rig.User.LoadConfiguration(Config);
            Rig.User.Layouts.Set("hold");
            Rig.Tick();
        }

        public InputUser User => Rig.User;

        // The layout's own list of the binding's triggers: what the override authors.
        public Godot.Collections.Array<InputTrigger> AuthoredTriggers => Hold.FindOverride(Game, JumpKey).Triggers;

        public Godot.Collections.Array<InputTrigger> AuthoredActionTriggers => Hold.FindActionOverride(Jump).Triggers;

        public Godot.Collections.Array<ActionEventEffect> AuthoredEvents => Hold.FindActionOverride(Jump).Events;

        // Jump pressed for one tick: triggered at once without a hold, not yet with one.
        public bool TapTriggers()
        {
            User.Feed(GodotEnhancedInput.Tests.Rig.KeyEvent(Key.Space, true));
            Rig.Tick();
            bool triggered = User.IsTriggered(Jump);
            User.Feed(GodotEnhancedInput.Tests.Rig.KeyEvent(Key.Space, false));
            Rig.Tick(3);
            return triggered;
        }

        public void Dispose() => Rig.Dispose();
    }

    // Every way a caller could change a list it was handed: through IList<T> (a cast), element by element and whole.
    private static void TryToChange<T>(IEnumerable<T> list, T stranger)
    {
        var asList = list as IList<T>;
        if (asList == null) return;   // nothing to change it through
        asList.IsReadOnly.Should().BeTrue("a handed-out list is read-only");
        ((Action)(() => asList.Clear())).Should().Throw<NotSupportedException>();
        ((Action)(() => asList.Add(stranger))).Should().Throw<NotSupportedException>();
        if (asList.Count > 0) ((Action)(() => asList[0] = stranger)).Should().Throw<NotSupportedException>();
    }

    private static void ShouldBeACopyOf<T>(IReadOnlyList<T> handedOut, IList<T> authored, string because)
    {
        handedOut.Should().NotBeSameAs(authored, because);
        (handedOut is Godot.Collections.Array<T>).Should().BeFalse("no cast reaches an authored Godot array");
        (handedOut is T[]).Should().BeFalse("no cast reaches an array to write into");
        handedOut.Should().Equal(authored, (a, b) => ReferenceEquals(a, b), "the elements are the authored resources");
    }

    [Fact]
    public void Resolve_HandsOutReadOnlyCopies_ThatCannotChangeTheAuthoredLists_OrTheNextResolve()
    {
        using var s = new Setup();
        var stranger = new PressedTrigger();
        var resolutions = new (string Name, Func<ResolvedBinding> Resolve)[]
        {
            ("layout.Resolve", () => s.Hold.Resolve(s.Game, s.JumpKey)),
            ("InputBindingLayout.Resolve", () => InputBindingLayout.Resolve(s.Hold, s.Game, s.JumpKey)),
            ("the base", () => InputBindingLayout.Resolve(null, s.Game, s.JumpKey)),
            ("user.Layouts.Resolve", () => s.User.Layouts.Resolve(s.Game, s.JumpKey)),
        };
        foreach (var (name, resolve) in resolutions)
        {
            var r = resolve();
            var authoredTriggers = name == "the base" ? s.JumpKey.Triggers : s.AuthoredTriggers;
            ShouldBeACopyOf(r.Triggers, authoredTriggers, name);
            ShouldBeACopyOf(r.Modifiers, s.JumpKey.Modifiers, name);
            ShouldBeACopyOf(r.Groups, s.JumpKey.Groups, name);
            TryToChange(r.Triggers, stranger);
            TryToChange(r.Modifiers, new ScaleModifier());
            TryToChange(r.Groups, "touch");

            s.AuthoredTriggers.Should().Equal(new InputTrigger[] { s.BindingHold }, name);
            s.JumpKey.Triggers.Should().BeEmpty(name);
            s.JumpKey.Modifiers.Should().Equal(new InputModifier[] { s.BaseNegate }, name);
            s.JumpKey.Groups.Should().Equal(new[] { "keyboard" }, name);
            var next = resolve();
            next.Triggers.Should().Equal(r.Triggers, name);
            next.Modifiers.Should().Equal(new InputModifier[] { s.BaseNegate }, name);
            next.Groups.Should().Equal(new[] { "keyboard" }, name);
        }
        s.TapTriggers().Should().BeFalse("the layout's hold still applies");
    }

    [Fact]
    public void Resolve_IsASnapshot_AndEditsWhereTheBindingIsAuthored_ReachTheNextResolve_AndEvaluation()
    {
        using var s = new Setup();
        var before = s.User.Layouts.Resolve(s.Game, s.JumpKey);
        before.Triggers[0].Should().BeSameAs(s.BindingHold, "the triggers are the layout's own resources, not copies");
        s.TapTriggers().Should().BeFalse("held for 0.3 s first");

        // The proper path: the layout's override (it raises Changed; the user picks the change up on its next tick).
        s.Hold.SetTriggers(s.Game, s.JumpKey, System.Array.Empty<InputTrigger>());
        before.Triggers.Should().Equal(new InputTrigger[] { s.BindingHold }, "a resolution taken before does not follow the edit");
        s.User.Layouts.Resolve(s.Game, s.JumpKey).Triggers.Should().BeEmpty("the next one sees it");
        s.TapTriggers().Should().BeTrue("and so does evaluation");

        // The binding's own list, edited in place, then the bindings refreshed.
        s.Hold.Reset(s.Game, s.JumpKey);
        s.JumpKey.Triggers.Add(new HoldTrigger { HoldSeconds = 0.3f });
        s.User.RefreshBindings();
        s.User.Layouts.Resolve(s.Game, s.JumpKey).Triggers.Should().ContainSingle().Which.Should().BeSameAs(s.JumpKey.Triggers[0]);
        s.TapTriggers().Should().BeFalse("the binding's own hold");
    }

    [Fact]
    public void ResolveAction_HandsOutReadOnlyCopies_ThatCannotChangeTheAuthoredLists_OrTheNextResolve()
    {
        using var s = new Setup(actionLayout: true);
        s.Jump.Modifiers.Add(new ScaleModifier());
        s.User.RefreshBindings();
        var resolutions = new (string Name, Func<ResolvedAction> Resolve)[]
        {
            ("layout.ResolveAction", () => s.Hold.ResolveAction(s.Jump)),
            ("InputBindingLayout.ResolveAction", () => InputBindingLayout.ResolveAction(s.Hold, s.Jump)),
            ("user.Layouts.ResolveAction", () => s.User.Layouts.ResolveAction(s.Jump)),
        };
        foreach (var (name, resolve) in resolutions)
        {
            var r = resolve();
            ShouldBeACopyOf(r.Triggers, s.AuthoredActionTriggers, name);
            ShouldBeACopyOf(r.Events, s.AuthoredEvents, name);
            ShouldBeACopyOf(r.Modifiers, s.Jump.Modifiers, name);
            TryToChange(r.Triggers, new PressedTrigger());
            TryToChange(r.Events, ActionEventEffect.Named("stranger"));
            TryToChange(r.Modifiers, new NegateModifier());

            s.AuthoredActionTriggers.Should().Equal(new InputTrigger[] { s.ActionHold }, name);
            s.AuthoredEvents.Should().Equal(new[] { s.Landed }, name);
            s.Jump.Modifiers.Should().ContainSingle(name);
            var next = resolve();
            next.Triggers.Should().Equal(new InputTrigger[] { s.ActionHold }, name);
            next.Events.Should().Equal(new[] { s.Landed }, name);
        }
        s.TapTriggers().Should().BeFalse("the layout's hold on the action still applies");

        var before = s.User.Layouts.ResolveAction(s.Jump);
        s.Hold.SetActionTriggers(s.Jump, System.Array.Empty<InputTrigger>());
        before.Triggers.Should().Equal(new InputTrigger[] { s.ActionHold }, "a resolution taken before does not follow the edit");
        s.User.Layouts.ResolveAction(s.Jump).Triggers.Should().BeEmpty("the next one sees it");
        s.TapTriggers().Should().BeTrue("and so does evaluation");
    }

    [Fact]
    public void TheGdscriptDictionaries_HoldArraysOfTheirOwn_SoChangingThemChangesNothing()
    {
        using var s = new Setup();
        var stranger = new PressedTrigger();
        var d = s.User.Layouts.ScriptDictionary("resolve", s.Game, s.JumpKey);
        var triggers = d["triggers"].AsGodotArray<InputTrigger>();
        var modifiers = d["modifiers"].AsGodotArray<InputModifier>();
        triggers.Should().Equal(new InputTrigger[] { s.BindingHold }, "the elements are the layout's resources");
        triggers.Clear();
        triggers.Add(stranger);
        modifiers.Clear();

        s.AuthoredTriggers.Should().Equal(new InputTrigger[] { s.BindingHold });
        s.JumpKey.Modifiers.Should().Equal(new InputModifier[] { s.BaseNegate });
        var again = s.User.Layouts.ScriptDictionary("resolve", s.Game, s.JumpKey);
        again["triggers"].AsGodotArray<InputTrigger>().Should().Equal(new InputTrigger[] { s.BindingHold });
        again["modifiers"].AsGodotArray<InputModifier>().Should().Equal(new InputModifier[] { s.BaseNegate });
        again["groups"].AsStringArray().Should().Equal("keyboard");
        s.User.Layouts.Resolve(s.Game, s.JumpKey).Triggers.Should().Equal(new InputTrigger[] { s.BindingHold });
        s.User.RefreshBindings();
        s.TapTriggers().Should().BeFalse("the hold still applies");
    }

    [Fact]
    public void TheGdscriptActionDictionary_HoldsArraysOfItsOwn_SoChangingThemChangesNothing()
    {
        using var s = new Setup(actionLayout: true);
        var d = s.User.Layouts.ScriptDictionary("resolve_action", s.Jump);
        var triggers = d["triggers"].AsGodotArray<InputTrigger>();
        var events = d["events"].AsGodotArray<ActionEventEffect>();
        var modifiers = d["modifiers"].AsGodotArray<InputModifier>();
        triggers.Should().Equal(new InputTrigger[] { s.ActionHold });
        triggers.Clear();
        events.Clear();
        modifiers.Add(new NegateModifier());

        s.AuthoredActionTriggers.Should().Equal(new InputTrigger[] { s.ActionHold });
        s.AuthoredEvents.Should().Equal(new[] { s.Landed });
        s.Jump.Modifiers.Should().BeEmpty();
        var again = s.User.Layouts.ScriptDictionary("resolve_action", s.Jump);
        again["triggers"].AsGodotArray<InputTrigger>().Should().Equal(new InputTrigger[] { s.ActionHold });
        again["events"].AsGodotArray<ActionEventEffect>().Should().Equal(new[] { s.Landed });
        again["modifiers"].AsGodotArray<InputModifier>().Should().BeEmpty();
        s.User.RefreshBindings();
        s.TapTriggers().Should().BeFalse("the layout's hold on the action still applies");
    }

    [Fact]
    public void ResolveAction_AnswersForTheLayoutAsItIsNow_BeforeTheNextTick()
    {
        using var s = new Setup(actionLayout: true);
        var other = new InputBindingLayout { Id = "other" };
        var tap = new TapTrigger();
        other.SetActionTriggers(s.Jump, new InputTrigger[] { tap });
        s.Config.Layouts.Add(other);
        s.User.Layouts.ResolveAction(s.Jump).Triggers.Should().Equal(new InputTrigger[] { s.ActionHold });

        s.User.Layouts.Set("other");
        s.User.Layouts.ResolveAction(s.Jump).Triggers.Should().Equal(new InputTrigger[] { tap }, "the layout switched to");
        s.User.Layouts.ScriptDictionary("resolve_action", s.Jump)["triggers"].AsGodotArray<InputTrigger>().Should().Equal(new InputTrigger[] { tap });
        s.Rig.Tick();

        var press = new PressedTrigger();
        other.SetActionTriggers(s.Jump, new InputTrigger[] { press });
        s.User.Layouts.ResolveAction(s.Jump).Triggers.Should().Equal(new InputTrigger[] { press }, "the layout as edited, as Resolve answers for a binding");
        s.User.Layouts.ScriptDictionary("resolve_action", s.Jump)["triggers"].AsGodotArray<InputTrigger>().Should().Equal(new InputTrigger[] { press });
    }
}
