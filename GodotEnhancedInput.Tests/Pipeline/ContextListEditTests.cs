using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Edits to a context's binding list that keep its length (docs/ownership.md): replacing a binding in place and
/// reordering bindings take effect at the next tick like any other edit, for every user of the context.
/// </summary>
[Collection("Godot")]
public class ContextListEditTests
{
    [Fact]
    public void ReplacingABindingInPlace_TakesEffectAtTheNextTick()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(context);
        rig.Tick();
        int compiles = rig.Player.PlanCompileCount;
        context.Bindings[0] = Make.Bind(jump, Key.K);
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the binding reading Space was replaced");
        rig.Player.PlanCompileCount.Should().BeGreaterThan(compiles);
        rig.Release(Key.Space).Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the replacement reads K");
    }

    [Fact]
    public void ReplacingABindingInPlace_IsSeenByEveryUserOfTheContext()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        using var a = new Rig().Add(context);
        using var b = new Rig().Add(context);
        a.Tick(); b.Tick();
        context.Bindings[0] = Make.Bind(jump, Key.K);
        a.Press(Key.K).Tick();
        b.Press(Key.K).Tick();
        a.Player.IsTriggered(jump).Should().BeTrue();
        b.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void ReorderingBindings_IsSeen_AndLaterEditsToEitherBindingTakeEffect()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.F));
        using var rig = new Rig().Add(context);
        rig.Tick();
        int compiles = rig.Player.PlanCompileCount;
        (context.Bindings[0], context.Bindings[1]) = (context.Bindings[1], context.Bindings[0]);
        rig.Tick();
        rig.Player.PlanCompileCount.Should().BeGreaterThan(compiles, "the order changed");
        context.Bindings[0].Source.Key = Key.G;   // fire's binding, now first
        context.Bindings[1].Source.Key = Key.J;   // jump's binding, now second
        rig.Press(Key.G).Press(Key.J).Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Release(Key.G).Release(Key.J).Press(Key.F).Press(Key.Space).Tick();
        rig.Player.IsTriggered(fire).Should().BeFalse("F is no longer read");
        rig.Player.IsTriggered(jump).Should().BeFalse("Space is no longer read");
    }

    [Fact]
    public void ReorderingBindings_LeavesAHeldActionHeld()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.F));
        using var rig = new Rig().Add(context);
        var seen = new System.Collections.Generic.List<string>();
        foreach (var flag in new[] { ActionEvents.Started, ActionEvents.Completed, ActionEvents.Canceled })
            rig.Player.Bind(jump, flag, e => seen.Add(flag.ToString()));
        rig.Press(Key.Space).Tick(3);
        seen.Clear();
        (context.Bindings[0], context.Bindings[1]) = (context.Bindings[1], context.Bindings[0]);
        rig.Tick(3);
        seen.Should().BeEmpty("jump's binding only moved");
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void ANewlyInsertedBinding_EditedInPlace_TakesEffect()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(context);
        rig.Tick();
        var inserted = Make.Bind(fire, Key.F);
        context.Bindings.Insert(0, inserted);
        rig.Tick();
        inserted.Source.Key = Key.G;
        rig.Press(Key.G).Press(Key.Space).Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue("the inserted binding now reads G");
        rig.Player.IsTriggered(jump).Should().BeTrue("the binding it pushed down still works");
        rig.Release(Key.G).Press(Key.F).Tick();
        rig.Player.IsTriggered(fire).Should().BeFalse();
    }
}
