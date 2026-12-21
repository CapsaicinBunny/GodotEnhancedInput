using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// API-3 (scopes, api-proposal.md §2.3), edges: what a scope releases and in which order, items kept after it ended,
/// nested scopes, a scope made by Godot, a player's scope and its script forms, and switching or turning actions off with
/// nothing to act on.
/// </summary>
[Collection("Godot")]
public class ScopeCoverageTests
{
    private sealed class Logged(List<string> log, string name) : IDisposable
    {
        public int Disposals { get; private set; }

        public void Dispose()
        {
            Disposals++;
            log.Add(name);
        }
    }

    [Fact]
    public void Release_EndsItemsNewestFirst_AndOnlyOnce()
    {
        using var rig = new Rig();
        var log = new List<string>();
        var scope = rig.Player.CreateScope();
        var first = scope.Keep(new Logged(log, "first"));
        var second = scope.Keep(new Logged(log, "second"));
        var third = scope.Keep(new Logged(log, "third"));

        scope.Release();
        log.Should().Equal("third", "second", "first");
        scope.IsActive.Should().BeFalse();

        scope.Release();
        scope.Dispose();
        new[] { first.Disposals, second.Disposals, third.Disposals }.Should().AllBeEquivalentTo(1, "a scope ends once");
    }

    [Fact]
    public void Keep_ReturnsWhatItKeeps_AndNullStaysNull()
    {
        using var rig = new Rig();
        var scope = rig.Player.CreateScope();
        var item = new Logged(new List<string>(), "x");
        scope.Keep(item).Should().BeSameAs(item);
        scope.Keep<object>(null).Should().BeNull();
        scope.Release();
        item.Disposals.Should().Be(1);
    }

    [Fact]
    public void Keep_AfterTheScopeEnded_ReleasesAtOnce()
    {
        var vehicle = Make.Context("vehicle");
        using var rig = new Rig();
        var scope = rig.Player.CreateScope();
        scope.Release();

        var log = new List<string>();
        var late = scope.Keep(new Logged(log, "late"));
        late.Disposals.Should().Be(1, "kept after the scope ended: released at once");

        var hold = scope.Keep(rig.Player.PushContext(vehicle));
        hold.IsActive.Should().BeFalse();
        rig.Player.HasContext(vehicle).Should().BeFalse("the context it held is released at once");

        var pushed = scope.PushContext(Make.Context("other"));
        pushed.IsActive.Should().BeFalse("pushing through an ended scope releases the hold at once");
    }

    [Fact]
    public void AScopeKeptInAScope_EndsWithIt()
    {
        var vehicle = Make.Context("vehicle");
        using var rig = new Rig();
        var outer = rig.Player.CreateScope();
        var inner = outer.Keep(rig.Player.CreateScope());
        inner.PushContext(vehicle);
        rig.Player.HasContext(vehicle).Should().BeTrue();

        outer.Release();
        inner.IsActive.Should().BeFalse();
        rig.Player.HasContext(vehicle).Should().BeFalse();
    }

    [Fact]
    public void ReleasingTheInnerScopeFirst_LeavesTheOuterScopeWorking()
    {
        var a = Make.Context("a");
        var b = Make.Context("b");
        using var rig = new Rig();
        var outer = rig.Player.CreateScope();
        var inner = outer.Keep(rig.Player.CreateScope());
        inner.PushContext(a);
        outer.PushContext(b);

        inner.Release();
        rig.Player.HasContext(a).Should().BeFalse();
        rig.Player.HasContext(b).Should().BeTrue();
        outer.Release();
        rig.Player.HasContext(b).Should().BeFalse();
    }

    [Fact]
    public void AScopeHoldsAContext_AlongsideAnotherHolder()
    {
        var vehicle = Make.Context("vehicle");
        using var rig = new Rig();
        var scope = rig.Player.CreateScope();
        scope.PushContext(vehicle, 7);
        using var other = rig.Player.PushContext(vehicle, 99);
        rig.Player.GetContextPriority(vehicle).Should().Be(7, "the first push set the priority");

        scope.Release();
        rig.Player.HasContext(vehicle).Should().BeTrue("the other handle still holds it");
    }

    [Fact]
    public void AContextRemovedBeforeTheScopeEnds_IsNotRemovedAgain()
    {
        var vehicle = Make.Context("vehicle");
        using var rig = new Rig();
        var scope = rig.Player.CreateScope();
        var hold = scope.PushContext(vehicle);
        rig.Player.ForceRemoveContext(vehicle).Should().BeTrue();
        hold.IsActive.Should().BeFalse("removed another way");

        rig.Player.AddContext(vehicle);
        scope.Release();
        rig.Player.HasContext(vehicle).Should().BeTrue("the hold ended with the removal: the later add is not the scope's to undo");
    }

    [Fact]
    public void AScopeMadeByGodot_IsInactive_AndEndsWhatItIsGivenAtOnce()
    {
        var scope = new InputScope();
        try
        {
            scope.IsActive.Should().BeFalse();
            scope.User.Should().BeNull();
            var item = scope.Keep(new Logged(new List<string>(), "x"));
            item.Disposals.Should().Be(1);
        }
        finally { scope.Dispose(); }
    }

    [Fact]
    public void APlayersScope_HasNoUser_AndRefusesScriptCallables()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var scope = rig.Player.CreateScope();
        scope.User.Should().BeNull();
        scope.get_user().Should().BeNull();
        scope.is_active().Should().BeTrue();
        scope.ToString().Should().Be("scope of a player");

        scope.ScriptCall<ActionSubscription>("on_triggered", jump, Callable.From(() => { })).Should().BeNull("a player's scope takes no script callables");
        scope.ScriptCall<ContextHandle>("push_context", Make.Context("x")).Should().BeNull();
        scope.ScriptCall<VirtualControlHandle>("hold_virtual_control", "v", 1f).Should().BeNull();

        scope.release();
        scope.is_active().Should().BeFalse();
        scope.ToString().Should().Be("scope of a player (released)");
    }

    [Fact]
    public void Callbacks_NeedACallback()
    {
        using var rig = new Rig();
        var scope = rig.Player.CreateScope();
        var jump = Make.Action("jump");
        FluentActions.Invoking(() => scope.OnTriggered(jump, (Action)null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => scope.OnCompleted(jump, (Action)null)).Should().Throw<ArgumentNullException>();
        scope.Release();
    }

    [Fact]
    public void SwitchContext_WithNothingOnEitherSide()
    {
        var a = Make.Context("a");
        var b = Make.Context("b");
        using var rig = new Rig().Add(a);
        rig.Player.ForceSwitchContext(null, b);
        rig.Player.HasContext(a).Should().BeTrue("nothing to remove");
        rig.Player.HasContext(b).Should().BeTrue();
        rig.Player.ForceSwitchContext(a, null);
        rig.Player.HasContext(a).Should().BeFalse();
        rig.Player.HasContext(b).Should().BeTrue("nothing to add");
    }

    [Fact]
    public void TurningActionsOff_NoActionIsNeverEnabled_AndTwiceIsOnce()
    {
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fire, Key.F)));
        rig.Player.SetActionEnabled(null, false);
        rig.Player.IsActionEnabled(null).Should().BeFalse("no action is no enabled action");

        rig.Player.SetActionEnabled(fire, false);
        rig.Player.SetActionEnabled(fire, false);
        rig.Player.SetActionEnabled(fire, true);
        rig.Player.IsActionEnabled(fire).Should().BeTrue("turning it off twice is undone by turning it on once");
        rig.Press(Key.F).Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue();
    }
}
