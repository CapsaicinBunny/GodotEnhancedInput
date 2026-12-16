using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// CTX-1 … CTX-7, EVT-11: the edges of the context stack — null and unknown contexts, default priorities, ties,
/// re-adding, blocking and consumption by rank, ignored held keys, lookups by name, and contexts changed from
/// callbacks while a tick runs.
/// </summary>
[Collection("Godot")]
public class ContextCoverageTests
{
    [Fact]
    public void NullAndUnknownContexts_AreNoOps()
    {
        using var rig = new Rig();
        int added = 0, removed = 0;
        rig.Player.ContextAdded += (_, _) => added++;
        rig.Player.ContextRemoved += _ => removed++;

        rig.Player.AddContext(null);
        rig.Player.AddContext(null, 5);
        rig.Player.ForceRemoveContext(null).Should().BeFalse();
        rig.Player.ForceRemoveContext(Make.Context("Never added")).Should().BeFalse();
        rig.Player.ClearAllContexts();

        rig.Player.HasContext(null).Should().BeFalse();
        rig.Player.GetContextPriority(null).Should().BeNull();
        rig.Player.GetContextPriority(Make.Context("Unknown")).Should().BeNull();
        rig.Player.GetContexts().Should().BeEmpty();
        added.Should().Be(0);
        removed.Should().Be(0);
    }

    [Fact]
    public void WithoutAPriority_TheContextsDefaultIsUsed_AndAnExplicitZeroStaysZero()
    {
        var a = Make.Context("A");
        a.DefaultPriority = 7;
        var b = Make.Context("B");
        b.DefaultPriority = 7;
        using var rig = new Rig();
        var priorities = new List<int>();
        rig.Player.ContextAdded += (_, p) => priorities.Add(p);

        rig.Player.AddContext(a);
        rig.Player.AddContext(b, 0);

        rig.Player.GetContextPriority(a).Should().Be(7);
        rig.Player.GetContextPriority(b).Should().Be(0, "an explicit 0 is not 'no priority'");
        rig.Player.GetContexts().Should().Equal(a, b);
        priorities.Should().Equal(7, 0);
    }

    [Fact]
    public void NegativePriorities_SortBelowZero()
    {
        var low = Make.Context("Low");
        var zero = Make.Context("Zero");
        var high = Make.Context("High");
        using var rig = new Rig().Add(zero, 0).Add(low, -5).Add(high, int.MaxValue);

        rig.Player.GetContexts().Should().Equal(high, zero, low);
    }

    [Fact]
    public void ReAddingAtTheSamePriority_MovesItAheadOfItsTies_AndRaisesContextAddedAgain()
    {
        var a = Make.Context("A");
        var b = Make.Context("B");
        using var rig = new Rig();
        var log = new List<string>();
        rig.Player.ContextAdded += (c, p) => log.Add($"{c.Name}@{p}");
        rig.Add(a, 3).Add(b, 3);
        rig.Player.GetContexts().Should().Equal(b, a);

        rig.Add(a, 3);

        rig.Player.GetContexts().Should().Equal(new[] { a, b }, "re-adding counts as the most recent addition");
        log.Should().Equal("A@3", "B@3", "A@3");
    }

    [Fact]
    public void GetContexts_ReturnsACopy()
    {
        var a = Make.Context("A");
        using var rig = new Rig().Add(a);

        var list = rig.Player.GetContexts();
        list.Clear();

        rig.Player.GetContexts().Should().Equal(a);
        rig.Player.HasContext(a).Should().BeTrue();
    }

    [Fact]
    public void AtEqualPriority_TheMostRecentlyAddedContextConsumesTheKey()
    {
        var first = Make.Action("First");
        var second = Make.Action("Second");
        var older = Make.Context("Older", Make.Bind(first, Key.Space));
        var newer = Make.Context("Newer", Make.Bind(second, Key.Space));
        using var rig = new Rig().Add(older, 4).Add(newer, 4);

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(second).Should().BeTrue();
        rig.Player.IsTriggered(first).Should().BeFalse("the newer context ranks first and consumes the key");

        rig.Release(Key.Space).Tick();
        rig.Add(older, 4);   // now older is the most recent
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(first).Should().BeTrue();
        rig.Player.IsTriggered(second).Should().BeFalse();
    }

    [Fact]
    public void ConsumptionHidesTheKeyOnlyBelow_NeverAbove()
    {
        var top = Make.Action("Top");
        var middle = Make.Action("Middle");
        var bottom = Make.Action("Bottom");
        top.ConsumeInput = false;
        using var rig = new Rig()
            .Add(Make.Context("Bottom", Make.Bind(bottom, Key.E)), 0)
            .Add(Make.Context("Middle", Make.Bind(middle, Key.E)), 5)
            .Add(Make.Context("Top", Make.Bind(top, Key.E)), 10);

        rig.Press(Key.E).Tick();

        rig.Player.IsTriggered(top).Should().BeTrue("a consumer below never hides a key from a context above");
        rig.Player.IsTriggered(middle).Should().BeTrue("the top action lets the key through");
        rig.Player.IsTriggered(bottom).Should().BeFalse("the middle action consumes it");
    }

    [Fact]
    public void ABlockingContext_SilencesOnlyWhatRanksBelowIt_AndKeepsItsOwnBindings()
    {
        var above = Make.Action("Above");
        var own = Make.Action("Own");
        var tie = Make.Action("Tie");
        var below = Make.Action("Below");
        var blocker = Make.Context("Blocker", Make.Bind(own, Key.B));
        blocker.BlockLowerPriority = true;
        using var rig = new Rig()
            .Add(Make.Context("Below", Make.Bind(below, Key.A)), 0)
            .Add(Make.Context("Tie", Make.Bind(tie, Key.T)), 5)   // added before the blocker: ranks after it
            .Add(blocker, 5)
            .Add(Make.Context("Above", Make.Bind(above, Key.U)), 10);

        rig.Press(Key.A).Press(Key.T).Press(Key.B).Press(Key.U).Tick();

        rig.Player.IsTriggered(above).Should().BeTrue();
        rig.Player.IsTriggered(own).Should().BeTrue("a blocker blocks lower contexts, not itself");
        rig.Player.IsTriggered(tie).Should().BeFalse("an equal priority added earlier ranks below the blocker");
        rig.Player.IsTriggered(below).Should().BeFalse();
    }

    [Fact]
    public void TurningBlockingOnForAnActiveContext_CancelsHeldLowerActions_AsBlocked()
    {
        var jump = Make.Action("Jump");
        var overlay = Make.Context("Overlay");
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(jump, Key.Space)), 0).Add(overlay, 10);
        var events = new List<ActionEvents>();
        rig.Player.Bind(jump, ActionEvents.All, e => events.Add(e.Event));

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();

        overlay.BlockLowerPriority = true;
        rig.Tick();

        rig.Player.WasCanceled(jump).Should().BeTrue();
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.Blocked);
        events.Should().Equal(ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Canceled);

        overlay.BlockLowerPriority = false;
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("a plain binding fires again once the key is no longer blocked");
    }

    [Fact]
    public void ReAddingAContextWithoutTheIgnoreOption_StopsIgnoringItsHeldKeys()
    {
        var close = Make.Action("Close");
        var menu = Make.Context("Menu", Make.Bind(close, Key.Escape));
        using var rig = new Rig();

        rig.Press(Key.Escape).Tick();
        rig.Add(menu, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }).Tick();
        rig.Player.IsTriggered(close).Should().BeFalse();

        rig.Add(menu, 10);
        rig.Tick();
        rig.Player.IsTriggered(close).Should().BeTrue("re-adding replaces the options, and with them the ignored keys");
    }

    [Fact]
    public void IgnoringHeldKeys_LeavesKeysThatWereUpWhenTheContextWasAdded()
    {
        var close = Make.Action("Close");
        var confirm = Make.Action("Confirm");
        var menu = Make.Context("Menu", Make.Bind(close, Key.Escape), Make.Bind(confirm, Key.Enter));
        using var rig = new Rig();

        rig.Press(Key.Escape).Tick();
        rig.Add(menu, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        rig.Press(Key.Enter).Tick();

        rig.Player.IsTriggered(confirm).Should().BeTrue("Enter was up when the menu opened");
        rig.Player.IsTriggered(close).Should().BeFalse("Escape was held when the menu opened");
    }

    [Fact]
    public void IgnoringHeldKeys_ReadsZeroOnlyInThatContext()
    {
        var jump = Make.Action("Jump");
        jump.ConsumeInput = false;
        var close = Make.Action("Close");
        close.ConsumeInput = false;
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        var menu = Make.Context("Menu", Make.Bind(close, Key.Space));
        using var rig = new Rig().Add(gameplay, 0);

        rig.Press(Key.Space).Tick();
        rig.Add(menu, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }).Tick();

        rig.Player.IsTriggered(close).Should().BeFalse();
        rig.Player.IsTriggered(jump).Should().BeTrue("the context below still reads the held key");
    }

    [Fact]
    public void ClearAllContexts_RemovesEveryContext_RaisesEachRemoval_AndCancelsTheirActions()
    {
        var jump = Make.Action("Jump");
        var fire = Make.Action("Fire");
        var a = Make.Context("A", Make.Bind(jump, Key.Space));
        var b = Make.Context("B", Make.Bind(fire, Key.F));
        using var rig = new Rig().Add(a, 1).Add(b, 2);
        var removed = new List<EnhancedInputMappingContext>();
        rig.Player.ContextRemoved += removed.Add;

        rig.Press(Key.Space).Press(Key.F).Tick();
        rig.Player.ClearAllContexts();
        rig.Tick();

        rig.Player.GetContexts().Should().BeEmpty();
        // Each context once, by identity (the order of the removals is not promised).
        removed.Should().HaveCount(2).And.Contain(a).And.Contain(b);
        rig.Player.WasCanceled(jump).Should().BeTrue();
        rig.Player.WasCanceled(fire).Should().BeTrue();
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.ContextRemoved);
        rig.Player.GetState(fire).EndReason.Should().Be(InputEndReason.ContextRemoved);
    }

    [Fact]
    public void ActivatingAndDeactivatingByIdOrName_FindsContextsOfTheConfiguration()
    {
        var jump = Make.Action("Jump");
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        gameplay.DefaultPriority = 3;
        var config = new EnhancedInputConfig();
        config.Contexts.Add(gameplay);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);

        rig.Player.HasContext(gameplay).Should().BeFalse("only startup contexts are activated on load");
        rig.Player.ActivateContext("Nope").Should().BeFalse();
        rig.Player.ActivateContext(null).Should().BeFalse();
        rig.Player.DeactivateContext("Gameplay").Should().BeFalse("it is known but not active");

        rig.Player.ActivateContext("Gameplay").Should().BeTrue();
        rig.Player.GetContextPriority(gameplay).Should().Be(3, "by name, at its default priority");
        rig.Player.ActivateContext(gameplay.Id, 9).Should().BeTrue();
        rig.Player.GetContextPriority(gameplay).Should().Be(9, "by id, at the priority given");
        rig.Player.FindContext(gameplay.Id).Should().BeSameAs(gameplay);

        rig.Player.DeactivateContext("Nope").Should().BeFalse();
        rig.Player.DeactivateContext("Gameplay").Should().BeTrue();
        rig.Player.HasContext(gameplay).Should().BeFalse();
        rig.Player.PushContext("Nope").Should().BeNull();
    }

    [Fact]
    public void StartupContexts_AreActivatedAtTheirDefaultPriority_UnlessAskedNotTo()
    {
        var menu = Make.Context("Menu");
        menu.DefaultPriority = 4;
        var config = new EnhancedInputConfig();
        config.StartupContexts.Add(menu);

        using (var rig = new Rig())
        {
            rig.Player.LoadConfiguration(config);
            rig.Player.GetContextPriority(menu).Should().Be(4);
        }
        using (var rig = new Rig())
        {
            rig.Player.LoadConfiguration(config, activateStartupContexts: false);
            rig.Player.HasContext(menu).Should().BeFalse();
            rig.Player.FindContext("Menu").Should().BeSameAs(menu, "a startup context is still known by name");
        }
    }

    [Fact]
    public void RemovingALowerContextFromACallback_CancelsItsActionWithinTheSameTick()
    {
        var open = Make.Action("Open");
        var jump = Make.Action("Jump");
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(gameplay, 0).Add(Make.Context("Menu", Make.Bind(open, Key.Escape)), 10);
        rig.Player.Bind(open, ActionEvents.Started, _ => rig.Player.ForceRemoveContext(gameplay));

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();

        rig.Press(Key.Escape).Tick();

        rig.Player.HasContext(gameplay).Should().BeFalse();
        rig.Player.WasCanceled(jump).Should().BeTrue("a callback's context change takes effect for the rest of the tick");
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.ContextRemoved);
        rig.Player.GetPhase(jump).Should().Be(TriggerPhase.Idle);
    }

    [Fact]
    public void AddingAContextFromACallback_EvaluatesItForTheRestOfTheTick()
    {
        var open = Make.Action("Open");
        var confirm = Make.Action("Confirm");
        var menu = Make.Context("Menu", Make.Bind(confirm, Key.Enter));
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(open, Key.Escape)), 0);
        rig.Player.Bind(open, ActionEvents.Started, _ => rig.Player.AddContext(menu, 10));

        rig.Press(Key.Enter).Tick();
        rig.Player.IsTriggered(confirm).Should().BeFalse("the menu is not active yet");

        rig.Press(Key.Escape).Tick();

        rig.Player.HasContext(menu).Should().BeTrue();
        rig.Player.IsTriggered(confirm).Should().BeTrue("the menu added by the callback is evaluated in the frame step of the same tick");
    }

    [Fact]
    public void RemovingAContextFromItsOwnActionsCallback_CancelsThatAction()
    {
        var jump = Make.Action("Jump");
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(gameplay);
        var events = new List<ActionEvents>();
        rig.Player.Bind(jump, ActionEvents.All, e => events.Add(e.Event));
        rig.Player.Bind(jump, ActionEvents.Triggered, _ => rig.Player.ForceRemoveContext(gameplay));

        rig.Press(Key.Space).Tick();
        rig.Tick();

        events.Should().Equal(ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Canceled);
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.ContextRemoved);
        rig.Player.HasContext(gameplay).Should().BeFalse();
    }

    [Fact]
    public void RemovingAndReAddingAContextInOneCallback_KeepsItActive()
    {
        var jump = Make.Action("Jump");
        var swap = Make.Action("Swap");
        var gameplay = Make.Context("Gameplay", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(gameplay, 0).Add(Make.Context("Tools", Make.Bind(swap, Key.Tab)), 10);
        rig.Player.Bind(swap, ActionEvents.Started, _ =>
        {
            rig.Player.ForceRemoveContext(gameplay);
            rig.Player.AddContext(gameplay, 2);
        });

        rig.Press(Key.Tab).Tick();
        rig.Press(Key.Space).Tick();

        rig.Player.GetContextPriority(gameplay).Should().Be(2);
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    [Fact]
    public void PushingANullContext_GivesAHandleThatHoldsNothing()
    {
        using var rig = new Rig();
        using var handle = rig.Player.PushContext((EnhancedInputMappingContext)null);

        handle.Should().NotBeNull();
        handle.IsActive.Should().BeFalse();
        handle.Context.Should().BeNull();
        handle.Invoking(h => h.Release()).Should().NotThrow();
        rig.Player.GetContexts().Should().BeEmpty();
        handle.ToString().Should().Be("(no context) (released)");
    }

    [Fact]
    public void ADefaultConstructedHandle_HoldsNothing()
    {
        using var handle = new ContextHandle();
        handle.IsActive.Should().BeFalse();
        handle.Invoking(h => h.Release()).Should().NotThrow();
    }

    [Fact]
    public void ReleasingAHandleAfterItsPlayerWasFreed_DoesNotThrow()
    {
        var rig = new Rig();
        var handle = rig.Player.PushContext(Make.Context("C"));
        rig.Dispose();

        handle.Invoking(h => h.Release()).Should().NotThrow();
        handle.IsActive.Should().BeFalse();
        handle.Dispose();
    }

    [Fact]
    public void ADisposedHandle_ThrowsOnEveryMember()
    {
        using var rig = new Rig();
        var handle = rig.Player.PushContext(Make.Context("C"));
        handle.Dispose();

        handle.Invoking(h => h.IsActive).Should().Throw<ObjectDisposedException>();
        handle.Invoking(h => h.Context).Should().Throw<ObjectDisposedException>();
        handle.Invoking(h => h.Release()).Should().Throw<ObjectDisposedException>();
        handle.ToString().Should().EndWith("(disposed handle)");
        rig.Player.GetContexts().Should().BeEmpty("disposing released the hold");
    }

    [Fact]
    public void ReleasingAHandleFromACallback_CancelsItsActionsWithinTheSameTick()
    {
        var jump = Make.Action("Jump");
        var leave = Make.Action("Leave");
        using var rig = new Rig().Add(Make.Context("Base", Make.Bind(leave, Key.Escape)), 10);
        var handle = rig.Player.PushContext(Make.Context("Vehicle", Make.Bind(jump, Key.Space)));
        rig.Player.Bind(leave, ActionEvents.Started, _ => handle.Release());

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Press(Key.Escape).Tick();

        handle.IsActive.Should().BeFalse();
        rig.Player.WasCanceled(jump).Should().BeTrue();
        rig.Player.GetState(jump).EndReason.Should().Be(InputEndReason.ContextRemoved);
    }

    [Fact]
    public void SwitchContext_ReplacesOneContextByAnother_InOneTick()
    {
        var walk = Make.Action("Walk");
        var drive = Make.Action("Drive");
        var onFoot = Make.Context("OnFoot", Make.Bind(walk, Key.W));
        var vehicle = Make.Context("Vehicle", Make.Bind(drive, Key.W));
        vehicle.DefaultPriority = 6;
        using var rig = new Rig().Add(onFoot, 3);
        var log = new List<string>();
        rig.Player.ContextAdded += (c, p) => log.Add($"+{c.Name}@{p}");
        rig.Player.ContextRemoved += c => log.Add($"-{c.Name}");

        rig.Press(Key.W).Tick();
        rig.Player.ForceSwitchContext(onFoot, vehicle);
        rig.Tick();

        log.Should().Equal("-OnFoot", "+Vehicle@6");
        rig.Player.GetContexts().Should().Equal(vehicle);
        rig.Player.WasCanceled(walk).Should().BeTrue();
        rig.Player.GetState(walk).EndReason.Should().Be(InputEndReason.ContextRemoved);
        rig.Player.IsTriggered(drive).Should().BeTrue("the held key drives the new context's binding at once");

        rig.Player.ForceSwitchContext(null, onFoot, 1);
        rig.Player.ForceSwitchContext(vehicle, null);
        rig.Player.GetContexts().Should().Equal(onFoot);
        rig.Player.GetContextPriority(onFoot).Should().Be(1);
    }
}
