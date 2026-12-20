using System.Linq;
using FluentAssertions;
using Godot;
using Godot.Collections;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Lists handed in through a binding's setters (docs/ownership.md, "When an edit is seen"): whoever assigned a
/// modifier or trigger list keeps a reference to it, so an edit through that reference is an edit through an alias and
/// takes effect at the next tick, like one through a list the getters handed out.
/// </summary>
[Collection("Godot")]
public class LiveEditHandOffTests
{
    private const string Holder = """
        extends RefCounted
        var mine
        func give(binding):
            mine = []
            binding.Triggers = mine
        func add(trigger):
            mine.append(trigger)
        """;

    [Fact]
    public void ATriggerAddedThroughTheListTheCallerAssigned_TakesEffectAtTheNextTick()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        var mine = new Array<InputTrigger>();
        binding.Triggers = mine;   // the caller keeps its reference
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        mine.Add(new PressedTrigger());
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("Pressed fires on the press");
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the added Pressed trigger fires once, not while K is held");
    }

    [Fact]
    public void AModifierAddedThroughTheListTheCallerAssigned_TakesEffectAtTheNextTick()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var binding = Make.Bind(move, Key.K);
        var mine = new Array<InputModifier>();
        binding.Modifiers = mine;
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        mine.Add(new NegateModifier());
        rig.Press(Key.K).Tick();
        rig.Player.GetValue(move).AsFloat().Should().Be(-1f, "the added Negate modifier applies");
    }

    [Fact]
    public void ASameCountReplacementThroughTheListTheCallerAssigned_TakesEffectAtTheNextTick()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        var mine = new Array<InputTrigger> { new DownTrigger() };
        binding.Triggers = mine;
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        mine[0] = new PressedTrigger();   // same count, another trigger
        rig.Press(Key.K).Tick();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("Pressed replaced Down: it fires once, not while K is held");
    }

    [Fact]
    public void AListAssignedToTwoBindings_IsWatchedForBoth()
    {
        var jump = Make.Action("jump");
        var dash = Make.Action("dash");
        var shared = new Array<InputTrigger>();
        var a = Make.Bind(jump, Key.K);
        var b = Make.Bind(dash, Key.L);
        a.Triggers = shared;
        b.Triggers = shared;
        using var first = new Rig().Add(Make.Context("A", a));
        using var second = new Rig().Add(Make.Context("B", b));
        first.Tick();
        second.Tick();
        shared.Add(new PressedTrigger());
        first.Press(Key.K).Tick().Tick();
        second.Press(Key.L).Tick().Tick();
        first.Player.IsTriggered(jump).Should().BeFalse("the shared list now holds Pressed");
        second.Player.IsTriggered(dash).Should().BeFalse("the shared list now holds Pressed, for this binding too");
    }

    [Fact]
    public void ATriggerAddedFromGdscriptThroughTheListItAssigned_TakesEffectAtTheNextTick()
    {
        var script = new GDScript { SourceCode = Holder };
        script.Reload().Should().Be(Error.Ok);
        var holder = new RefCounted();
        holder.SetScript(script);
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        holder.Call("give", binding);
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        holder.Call("add", new PressedTrigger());
        binding.TriggerList.Count.Should().Be(1, "the script's array is the binding's list");
        rig.Press(Key.K).Tick();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the Pressed trigger the script added fires once, not while K is held");
    }

    [Fact]
    public void ACopiedBinding_HasListsNobodyElseHolds()
    {
        var binding = Make.Bind(Make.Action("jump"), Key.K);
        binding.Triggers.Add(new PressedTrigger());
        binding.Modifiers.Add(new NegateModifier());
        var copy = binding.CopyBinding();
        copy.ModifiersShared.Should().BeFalse("the copy's lists are its own: nobody holds a reference to them");
        copy.TriggersShared.Should().BeFalse();
    }

    [Fact]
    public void AListSetToNull_IsReplacedByOneNobodyElseHolds()
    {
        var binding = Make.Bind(Make.Action("jump"), Key.K);
        binding.Triggers = new Array<InputTrigger>();
        binding.TriggersShared.Should().BeTrue();
        binding.Triggers = null;
        binding.TriggersShared.Should().BeFalse("the empty list the binding made in its place was never handed out");
    }

    // Each list is tracked on its own: a game that edits only triggers through the getter pays nothing for the
    // modifier lists of the same bindings.
    [Fact]
    public void AHandedOutTriggerList_LeavesTheSameBindingsModifierListUnwatched()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        var triggers = binding.Triggers;   // handed out
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        Watched(rig.Player).Should().ContainSingle("the modifier list was never handed out or in").Which.Should().BeSameAs(triggers);
        binding.ModifiersShared.Should().BeFalse();

        // Handing the modifier list out later is seen (an edit through it before the next tick included).
        binding.Modifiers.Add(new NegateModifier());
        rig.Press(Key.K).Tick();
        Watched(rig.Player).Should().HaveCount(2);
        rig.Player.IsTriggered(jump).Should().BeTrue("negating a pressed key's value keeps it actuated");
    }

    [Fact]
    public void AModifierListHandedOutAfterTheCompile_IsComparedWithWhatWasCompiled()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var binding = Make.Bind(move, Key.D);
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Press(Key.D).Tick();
        rig.Player.GetValue(move).AsFloat().Should().Be(1f);
        binding.Modifiers.Add(new NegateModifier());   // the first hand-out and an edit, between two ticks
        rig.Tick();
        rig.Player.GetValue(move).AsFloat().Should().Be(-1f, "the list no longer holds what was compiled");
    }

    // The plugin's own reads (validation, lookups, a layout resolving an action) take no reference out, so they leave
    // every list unwatched; an edit through a list handed out afterwards is still seen.
    [Fact]
    public void ThePluginsOwnReads_HandNoListOut()
    {
        var jump = Make.Action("jump");
        jump.Stages.Triggers.Add(new DownTrigger());   // an action with a stage of its own, never handed out
        var context = Make.Context("C");
        var binding = context.Add(jump, InputSource.ForKey(Key.K), new NegateModifier(), new DownTrigger());
        var config = new EnhancedInputConfig { Contexts = new Array<EnhancedInputMappingContext> { context } };
        BindingValidator.Validate(new[] { context });
        config.FindAction("jump").Should().BeSameAs(jump);
        InputBindingLayout.ResolveAction(null, jump);
        using var rig = new Rig().Add(context);
        rig.Player.SetLayout(new InputBindingLayout { Id = "alt" });
        rig.Tick();
        binding.ModifiersShared.Should().BeFalse();
        binding.TriggersShared.Should().BeFalse();
        context.BindingList.Shared.Should().BeFalse();
        jump.Stages.Shared.Should().BeFalse("a layout resolving the action reads its lists, which hands nothing out");
        Watched(rig.Player).Should().BeEmpty();

        binding.Triggers[0] = new PressedTrigger();   // handed out now, and edited at once
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the Pressed trigger that replaced Down fires once");
    }

    internal static System.Collections.Generic.List<object> Watched(InputPlayer player)
    {
        var field = typeof(InputPlayer).GetField("_watchedByList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return new System.Collections.Generic.List<object>(((System.Collections.IDictionary)field.GetValue(player)!).Keys.Cast<object>());
    }
}
