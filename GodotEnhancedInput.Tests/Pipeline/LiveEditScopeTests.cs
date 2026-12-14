using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The reach of the live-edit contract (docs/ownership.md) beyond one binding's own properties: a composite's parts
/// edited through the handed-out list, edits seen by every player using the resource, and edits to a resource no
/// player uses leaving every plan as it was (the change tracking is per resource, not process-wide).
/// </summary>
[Collection("Godot")]
public class LiveEditScopeTests
{
    private static (EnhancedInputAction Jump, InputSource Source, EnhancedInputMappingContext Context) AnyOfKAndL()
    {
        var jump = Make.Action("jump");
        var source = InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.K), InputSource.ForKey(Key.L));
        return (jump, source, Make.Context("C", Make.Bind(jump, source)));
    }

    // A lower context reading K: while the upper binding's plan still lists K, the upper context consumes it there.
    private static (EnhancedInputAction Below, EnhancedInputMappingContext Low) LowerOnK()
    {
        var below = Make.Action("below");
        return (below, Make.Context("low", Make.Bind(below, Key.K)));
    }

    [Fact]
    public void MovingAPartsKey_TakesEffectAtTheNextTick()
    {
        var (jump, source, context) = AnyOfKAndL();
        var (below, low) = LowerOnK();
        using var rig = new Rig().Add(context, 1).Add(low, 0);
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(below).Should().BeFalse("the composite above reads K and consumes it");
        rig.Release(Key.K).Tick();
        source.Parts[0].Key = Key.M;
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the part no longer reads K");
        rig.Player.IsTriggered(below).Should().BeTrue("K is no longer the composite's, so the context below gets it");
        rig.Release(Key.K).Press(Key.M).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the part reads M now");
    }

    [Fact]
    public void ReplacingAPartInTheHandedOutList_TakesEffectAtTheNextTick()
    {
        var (jump, source, context) = AnyOfKAndL();
        var (below, low) = LowerOnK();
        var parts = source.Parts;   // an alias: the edit below raises nothing
        using var rig = new Rig().Add(context, 1).Add(low, 0);
        rig.Tick();
        parts[0] = InputSource.ForKey(Key.M);
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the part reading K was replaced in place");
        rig.Player.IsTriggered(below).Should().BeTrue("K is no longer the composite's, so the context below gets it");
        rig.Release(Key.K).Press(Key.M).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the replacement reads M");
    }

    [Fact]
    public void AddingAPartToTheHandedOutList_TakesEffectAtTheNextTick()
    {
        var (jump, source, context) = AnyOfKAndL();
        var parts = source.Parts;
        using var rig = new Rig().Add(context);
        rig.Tick();
        parts.Add(InputSource.ForKey(Key.M));
        rig.Press(Key.M).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the added part reads M");
    }

    [Fact]
    public void ATriggerAddedThroughAListHandedOutBeforeTheCompile_TakesEffectAtTheNextTick()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        var triggers = binding.Triggers;   // handed out before any player compiles the binding
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        triggers.Add(new HoldTrigger { HoldSeconds = 0.5f });
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the hold added through the alias applies: K must be held first");
        rig.TickFor(0.6);
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void AModifierAddedThroughAListHandedOutBeforeTheCompile_TakesEffectAtTheNextTick()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var binding = Make.Bind(steer, Key.K);
        var modifiers = binding.Modifiers;
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Tick();
        modifiers.Add(new NegateModifier());
        rig.Press(Key.K).Tick();
        rig.Player.GetState(steer).Value.Raw.X.Should().Be(-1f, "the negate added through the alias applies");
    }

    [Fact]
    public void AnEditToASharedBinding_IsSeenByEveryUserOfIt()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.K);
        using var first = new Rig().Add(Make.Context("A", binding));
        using var second = new Rig().Add(Make.Context("B", binding));   // another context holding the same binding
        first.Tick();
        second.Tick();
        int[] compiles = { first.Player.PlanCompileCount, second.Player.PlanCompileCount };
        binding.Source.Key = Key.M;
        foreach (var rig in new[] { first, second })
        {
            rig.Press(Key.M).Tick();
            rig.Player.IsTriggered(jump).Should().BeTrue("every player reading the binding sees its edit");
        }
        first.Player.PlanCompileCount.Should().BeGreaterThan(compiles[0], "the edited source is one this player compiled");
        second.Player.PlanCompileCount.Should().BeGreaterThan(compiles[1]);
    }

    [Fact]
    public void EditingASourceNoPlayerReads_LeavesThePlanAsItWas()
    {
        var (jump, _, context) = AnyOfKAndL();
        using var rig = new Rig().Add(context);
        rig.Tick();
        int compiles = rig.Player.PlanCompileCount;
        var unrelated = InputSource.ForKey(Key.Z);
        unrelated.Key = Key.X;
        unrelated.Parts.Add(InputSource.ForKey(Key.Y));
        Make.Bind(Make.Action("elsewhere"), Key.Q).Source = InputSource.ForKey(Key.W);
        rig.Tick(3);
        rig.Player.PlanCompileCount.Should().Be(compiles, "only edits to what this player compiled rebuild its plan");
        rig.Press(Key.K).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void EditingABindingInAnotherContext_KeepsThisContextsHeldAction()
    {
        var (jump, _, context) = AnyOfKAndL();
        var fire = Make.Action("fire");
        var other = Make.Context("other", Make.Bind(fire, Key.F));
        using var rig = new Rig().Add(context).Add(other);
        var events = new System.Collections.Generic.List<string>();
        rig.Player.Bind(jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(e.EndReason?.ToString() ?? "event"));
        rig.Press(Key.K).Tick(2);
        events.Clear();
        other.Bindings[0].Source = InputSource.ForKey(Key.G);
        rig.Tick(2);
        events.Should().BeEmpty("jump's binding was not edited, so its memory is kept");
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void ASourceReplacedFromACallback_IsSeenFromTheNextStepOfTheSameTick()
    {
        // A property set is counted on the binding, so the plan is rebuilt before the next step, not only at the next
        // tick (docs/ownership.md, "When an edit is seen").
        var open = Make.Action("open");
        var jump = Make.Action("jump");
        var jumpBinding = Make.Bind(jump, Key.Space);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(open, Key.Tab), jumpBinding));
        rig.Player.Bind(open, ActionEvents.Triggered, _ => jumpBinding.Source = InputSource.ForKey(Key.J));
        rig.Tick();
        rig.Press(Key.Tab).Press(Key.J).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the J press is a later step than the Tab press whose callback moved jump to J");
    }
}
