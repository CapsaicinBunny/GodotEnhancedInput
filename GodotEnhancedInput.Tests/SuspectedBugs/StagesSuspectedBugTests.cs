using FluentAssertions;
using Godot;
using static GodotEnhancedInput.Tests.Core.CustomStageSafetyTests;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Behaviour the custom-stage and source-path audit believes is wrong. Each test asserts what should happen and is
/// opt-in (<c>Explicit</c>), so the default suite stays green while the bug stands; run them with
/// <c>-- --explicit only --filter-class "*StagesSuspectedBugTests"</c>. Each comment says what is expected and what
/// happens instead. Remove the <c>Explicit</c> flag when the bug is fixed (or the test, if the behaviour is decided to
/// be the contract and documented).
/// </summary>
[Collection("Godot")]
public sealed class StagesSuspectedBugTests
{
    private const ActionEvents Every = ActionEvents.Started | ActionEvents.Ongoing | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    // ------------------------------------------------------------------
    //  A stage that throws
    // ------------------------------------------------------------------

    /// <summary>
    /// Expected: one user's failing custom stage does not stop the host from ticking its other users (each user's input
    /// is its own; docs/api-tiers.md has no rule for a stage's exception, and nothing says one user's code may freeze
    /// another's input). Actual: <c>EnhancedInput.TickUsers</c> has no guard, so the exception leaves
    /// <c>Host.Tick</c> at the failing user and every user after it in the list is not ticked that frame (in a game,
    /// every frame the stage keeps throwing: the second player's input freezes).
    /// </summary>
    [Fact(Explicit = true)]
    public void AThrowingStage_OfOneUser_StillLetsTheOtherUsersTick()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var fire = Make.Action("sb_throw_users");
            var trigger = new ThrowingTrigger();
            var failing = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            failing.PushContext(Make.Context("sb_throw_users", Make.Bind(fire, Key.F, trigger)));
            other.PushContext(Make.Context("sb_throw_users_other", Make.Bind(fire, Key.F)));
            host.Tick(Rig.Dt);
            failing.Feed(Rig.KeyEvent(Key.F, true));
            other.Feed(Rig.KeyEvent(Key.F, true));
            trigger.Armed = true;
            try { host.Tick(Rig.Dt); }
            catch (InvalidOperationException) { }   // reporting the failure (thrown or logged) is fine either way
            other.IsTriggered(fire).Should().BeTrue("the other user's own input was evaluated in the same frame");
        }
        finally { host.Free(); }
    }

    /// <summary>
    /// Expected: after a tick in which a custom modifier threw, the next tick raises the action's Started and Triggered
    /// once each for the one press. Actual: the next tick raises Started, Triggered, Started, Triggered, all at one
    /// timestamp and with no Completed or Canceled between: a second start of an action that never ended. (The tick
    /// that threw had counted itself, TickCount went up, but its delta never reached InputTime; nothing documents
    /// what a failing stage leaves behind.)
    /// </summary>
    [Fact(Explicit = true)]
    public void AfterAThrowingModifier_TheNextTick_StartsTheActionOnce()
    {
        var fire = Make.Action("sb_throw_modifier_events");
        var modifier = new ThrowingModifier();
        using var rig = new UserRig().Add(Make.Context("sb_throw_modifier_events", Make.Bind(fire, Key.F, modifier)));
        rig.Tick();
        var log = new List<ActionEvents>();
        rig.User.On(fire, Every, e => log.Add(e.Event));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        modifier.Armed = true;
        try { rig.Tick(); }
        catch (InvalidOperationException) { }
        modifier.Armed = false;
        log.Clear();
        rig.Tick();
        log.Should().Equal(ActionEvents.Started, ActionEvents.Triggered);
    }

    /// <summary>The same as <see cref="AfterAThrowingModifier_TheNextTick_StartsTheActionOnce"/>, for a custom trigger.</summary>
    [Fact(Explicit = true)]
    public void AfterAThrowingTrigger_TheNextTick_StartsTheActionOnce()
    {
        var fire = Make.Action("sb_throw_trigger_events");
        var trigger = new ThrowingTrigger();
        using var rig = new UserRig().Add(Make.Context("sb_throw_trigger_events", Make.Bind(fire, Key.F, trigger)));
        rig.Tick();
        var log = new List<ActionEvents>();
        rig.User.On(fire, Every, e => log.Add(e.Event));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        trigger.Armed = true;
        try { rig.Tick(); }
        catch (InvalidOperationException) { }
        trigger.Armed = false;
        log.Clear();
        rig.Tick();
        log.Should().Equal(ActionEvents.Started, ActionEvents.Triggered);
    }
}
