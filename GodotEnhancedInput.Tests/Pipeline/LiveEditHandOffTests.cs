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
        binding.CopyBinding().ListsShared.Should().BeFalse("the copy's lists are its own: nobody holds a reference to them");
    }
}
