using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// What a refused evaluation (a project's stage failing, <see cref="ExtensionFaultTests"/>) leaves behind and how the
/// binding comes back (owner decisions D2 and D5 of Step 7): only the refused binding's stage memories start over (its
/// modifiers', triggers', sequences' and the custom state they keep), or for the action's own stages only the action's;
/// a hold or a tap in progress starts over; input held through the failure is held all along when the binding evaluates
/// again, so it is not a press and a one-shot does not fire again; and the input a consuming binding claimed before it
/// failed stays claimed while it is held, and no longer, while input that comes in during the failure is never its own
/// (D8 of the Step 7 closure; a binding cut for its nesting still claims as Step 6 left it).
/// </summary>
[Collection("Godot")]
public sealed class ExtensionFaultRecoveryTests
{
    private sealed class Boom : System.Exception
    {
        public Boom(string message) : base(message) { }
    }

    private sealed class Count
    {
        public int Value;
    }

    /// <summary>
    /// A modifier of the project's that counts its own evaluations in its custom state (GetCustom) and gives the count as
    /// the value's second component; it throws while <see cref="Fail"/> is set.
    /// </summary>
    public partial class CountingModifier : InputModifier
    {
        public bool Fail;
        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            if (Fail) throw new Boom("counting");
            var count = context.Memory.GetCustom<Count>();
            count.Value++;
            return new Vector4(value.X, count.Value, 0, 0);
        }
    }

    /// <summary>A modifier of the project's that throws while <see cref="Fail"/> is set and otherwise changes nothing.</summary>
    public partial class FailingModifier : InputModifier
    {
        public bool Fail;
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => Fail ? throw new Boom("failing") : value;
    }

    /// <summary>A trigger of the project's that throws while <see cref="Fail"/> is set and is otherwise transparent.</summary>
    public partial class FailingTrigger : InputTrigger
    {
        public bool Fail;
        public override TriggerRole Role => TriggerRole.Implicit;
        public override bool ReadsOtherActions => false;
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
            => Fail ? throw new Boom("failing") : actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    private static List<string> Watch(InputPlayer player, EnhancedInputAction action)
    {
        var events = new List<string>();
        player.Bind(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event switch
            {
                ActionEvents.Started => "Started",
                ActionEvents.Triggered => "Triggered",
                _ => $"{e.Event} {e.EndReason}",
            }));
        return events;
    }

    private static List<string> Edges(List<string> events) => events.FindAll(e => e != "Triggered");

    // --- Memories ---------------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyTheRefusedBindingsCustomStateStartsOver()
    {
        var throttle = Make.Action("throttle", ActionValueKind.Axis2D);
        var other = Make.Action("other", ActionValueKind.Axis2D);
        var failing = new CountingModifier();
        var counting = new CountingModifier();
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(throttle, InputSource.ForKey(Key.T), failing),
            Make.Bind(other, InputSource.ForKey(Key.O), counting)));
        rig.Press(Key.T).Press(Key.O).Tick(10);
        float before = rig.Player.GetValue(throttle).AsVector2().Y, otherBefore = rig.Player.GetValue(other).AsVector2().Y;
        Assert.True(before >= 10, $"counted {before}");

        failing.Fail = true;
        rig.Tick(2);
        failing.Fail = false;
        rig.Tick();
        // Counts are of evaluations (one or more a tick): the refused binding's started over, the other's went on.
        Assert.True(rig.Player.GetValue(throttle).AsVector2().Y <= 2, "its count started over");
        Assert.True(rig.Player.GetValue(other).AsVector2().Y > otherBefore, "the other binding's kept counting");
    }

    [Fact]
    public void AnActionLevelRefusal_StartsOnlyTheActionsOwnStagesOver_NotItsBindings()
    {
        var throttle = Make.Action("throttle", ActionValueKind.Axis2D);
        var own = new FailingTrigger();
        throttle.Triggers.Add(own);
        var binding = new CountingModifier();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(throttle, InputSource.ForKey(Key.T), binding)));
        rig.Press(Key.T).Tick(10);
        float before = rig.Player.GetValue(throttle).AsVector2().Y;
        own.Fail = true;
        rig.Tick(2);
        own.Fail = false;
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(throttle));
        Assert.True(rig.Player.GetValue(throttle).AsVector2().Y > before, "the binding's modifier kept counting");
    }

    [Fact]
    public void ABindingsRefusal_LeavesTheActionsOwnStateAlone()
    {
        // The action's own modifier counts its evaluations in its memory; a binding of the action refused for two ticks,
        // while the other binding holds the action, does not start that count over.
        var throttle = Make.Action("throttle", ActionValueKind.Axis2D);
        var own = new CountingModifier();
        throttle.Modifiers.Add(own);
        var failing = new FailingModifier();
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(throttle, InputSource.ForKey(Key.T), failing),
            Make.Bind(throttle, InputSource.ForKey(Key.O))));
        rig.Press(Key.T).Press(Key.O).Tick(10);
        float before = rig.Player.GetValue(throttle).AsVector2().Y;
        Assert.True(before >= 10, $"counted {before}");
        failing.Fail = true;
        rig.Tick(2);
        Assert.True(rig.Player.IsTriggered(throttle), "the other binding holds the action");
        failing.Fail = false;
        rig.Tick();
        Assert.True(rig.Player.GetValue(throttle).AsVector2().Y > before + 2, "the action's own count went on");
    }

    [Fact]
    public void AnotherBindingsHold_KeepsItsTime_ThroughARefusal()
    {
        var charge = Make.Action("charge");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(charge, Key.C, failing),
            Make.Bind(charge, Key.V, new HoldTrigger { HoldSeconds = 0.3f })));
        rig.Press(Key.V).TickFor(0.2);
        failing.Fail = true;
        rig.Press(Key.C).TickFor(0.05);
        Assert.False(rig.Player.IsTriggered(charge));
        rig.TickFor(0.07);
        Assert.True(rig.Player.IsTriggered(charge), "the hold on V went on timing beside the refused binding");
    }

    // --- Progress and one-shots -------------------------------------------------------------------------------------

    [Fact]
    public void AHoldInProgress_IsCanceled_AndStartsOverWhenTheBindingComesBack()
    {
        var charge = Make.Action("charge");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(charge, Key.C, failing, new HoldTrigger { HoldSeconds = 0.3f })));
        var events = Watch(rig.Player, charge);
        rig.Press(Key.C).TickFor(0.2);
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(charge));
        events.Clear();

        failing.Fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        rig.TickFor(0.5);
        failing.Fail = false;
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, events);
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(charge));   // not triggered at once: the time held while refused does not count
        rig.TickFor(0.25);
        Assert.False(rig.Player.IsTriggered(charge));
        rig.TickFor(0.07);
        Assert.True(rig.Player.IsTriggered(charge));
        Assert.False(rig.Player.WasPressed(charge));
    }

    [Fact]
    public void ATapInProgress_ReleasedWhileRefused_IsNoTap()
    {
        var dodge = Make.Action("dodge");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(dodge, Key.D, failing, new TapTrigger { TapSeconds = 0.3f })));
        var events = Watch(rig.Player, dodge);
        rig.Press(Key.D).TickFor(0.05);
        failing.Fail = true;
        rig.Tick();
        rig.Release(Key.D).Tick();
        failing.Fail = false;
        rig.TickFor(0.1);
        Assert.DoesNotContain("Triggered", events);
        Assert.False(rig.Player.WasReleased(dodge));
    }

    [Fact]
    public void AOneShot_DoesNotFireAgainWhenTheBindingComesBack_WhileItsKeyIsStillDown()
    {
        var interact = Make.Action("interact");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(interact, Key.E, failing, new PressedTrigger())));
        var events = Watch(rig.Player, interact);
        rig.Press(Key.E).Tick(3);
        Assert.Single(events, "Triggered");
        failing.Fail = true;
        rig.Tick(2);
        failing.Fail = false;
        rig.Tick(3);
        Assert.Single(events, "Triggered");

        // A real press after the recovery fires it again.
        rig.Release(Key.E).Tick();
        rig.Press(Key.E).Tick();
        Assert.Equal(2, events.FindAll(e => e == "Triggered").Count);
        Assert.True(rig.Player.WasPressed(interact));
    }

    [Fact]
    public void ReleasedWhileRefused_EndsNothingMore_AndANewPressAfterTheRecoveryIsAPress()
    {
        var jump = Make.Action("jump");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing)));
        var events = Watch(rig.Player, jump);
        rig.Press(Key.Space).Tick();
        failing.Fail = true;
        rig.Tick();
        events.Clear();
        rig.Release(Key.Space).Tick();
        Assert.Empty(events);
        Assert.False(rig.Player.WasReleased(jump), "it was canceled already: no release");

        failing.Fail = false;
        rig.Tick();
        Assert.Empty(events);
        rig.Press(Key.Space).Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.True(rig.Player.WasPressed(jump));
    }

    // --- Buffered activations ---------------------------------------------------------------------------------------

    [Fact]
    public void APressWhileRefused_BuffersNothing_ForAfterTheRecovery()
    {
        var jump = Make.Action("jump");
        var failing = new FailingModifier { Fail = true };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing, new BufferTrigger { BufferSeconds = 0.2f })));
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick();
        failing.Fail = false;
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        Assert.Equal(0UL, rig.Player.GetState(jump).TriggerCount);
        Assert.False(rig.Player.TryConsumeBufferedTrigger(jump, 1));
    }

    [Fact]
    public void ABufferedPress_KeepsItsWindow_WhileAnotherActionIsRefused()
    {
        var jump = Make.Action("jump");
        var lean = Make.Action("lean");
        var failing = new FailingTrigger();
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(jump, Key.Space, new BufferTrigger { BufferSeconds = 0.2f }),
            Make.Bind(lean, Key.Q, failing)));
        rig.Press(Key.Q).Press(Key.Space).Tick();
        rig.Release(Key.Space);
        failing.Fail = true;
        rig.TickFor(0.1);
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.True(rig.Player.TryConsumeBufferedTrigger(jump, 1));
        Assert.False(rig.Player.TryConsumeBufferedTrigger(jump, 1), "used once");
        rig.TickFor(0.15);
        Assert.False(rig.Player.IsTriggered(jump), "its window ended as it would have");
    }

    [Fact]
    public void ABufferedPressOfTheRefusedBinding_EndsWithItsMemories()
    {
        // The buffer is the binding's trigger memory, which a refusal starts over (D5): the window ends canceled, not
        // completed, and is not opened again by the recovery.
        var jump = Make.Action("jump");
        var failing = new FailingModifier();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing, new BufferTrigger { BufferSeconds = 0.3f })));
        var events = Watch(rig.Player, jump);
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
        events.Clear();
        failing.Fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        failing.Fail = false;
        rig.TickFor(0.1);
        Assert.False(rig.Player.IsTriggered(jump));
    }

    // Input buffering at the action level (HasBufferedTrigger, TryConsumeBufferedTrigger) is the action's activation
    // count, not a memory of the binding's: a refusal resets the binding's memories, not that. What forgets a buffered
    // activation is the established cut-off rule (EnhancedInputAction.KeepBufferedWhenCanceled): an activation the
    // refusal cancels is forgotten as at any cut-off, unless the action keeps it (D9 of the Step 7 closure).

    [Fact]
    public void ABufferedActivation_MadeBeforeTheFault_StaysUsable_WhenTheBindingFailsAtRest_AndItsWindowEndsAsBefore()
    {
        var jump = Make.Action("jump");
        var failing = new FailingModifier();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing)));
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick();
        failing.Fail = true;
        rig.Tick();
        Assert.True(rig.Player.HasBufferedTrigger(jump, 0.2));
        Assert.True(rig.Player.TryConsumeBufferedTrigger(jump, 0.2));
        Assert.False(rig.Player.TryConsumeBufferedTrigger(jump, 0.2), "used once");

        rig.Press(Key.Space).Tick();   // a press made while it fails is not an activation
        rig.Release(Key.Space).Tick();
        Assert.False(rig.Player.HasBufferedTrigger(jump, 0.2));

        failing.Fail = false;
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick();
        failing.Fail = true;
        rig.TickFor(0.25);
        Assert.False(rig.Player.HasBufferedTrigger(jump, 0.2), "its window ended as it would have");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnActivationTheRefusalCancels_IsForgotten_AsAtAnyCutOff_UnlessTheActionKeepsIt(bool keep)
    {
        var jump = Make.Action("jump");
        jump.KeepBufferedWhenCanceled = keep;
        var failing = new FailingModifier();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing)));
        var events = Watch(rig.Player, jump);
        rig.Press(Key.Space).Tick();
        failing.Fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Started", "Canceled BindingChanged" }, Edges(events));
        Assert.Equal(keep, rig.Player.HasBufferedTrigger(jump, 0.2));
        Assert.Equal(keep, rig.Player.TryConsumeBufferedTrigger(jump, 0.2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABufferTriggersWindow_EndsWithTheBindingsMemories_ButItsActivationFollowsTheCutOffRule(bool keep)
    {
        var jump = Make.Action("jump");
        jump.KeepBufferedWhenCanceled = keep;
        var failing = new FailingModifier();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, failing, new BufferTrigger { BufferSeconds = 0.3f })));
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick();
        failing.Fail = true;
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump), "the window is trigger memory");
        Assert.Equal(keep, rig.Player.TryConsumeBufferedTrigger(jump, 0.3));
        Assert.False(rig.Player.TryConsumeBufferedTrigger(jump, 0.3));
    }

    [Fact]
    public void AnActivationConsumedBeforeTheFault_IsNotUsedAgain_AndARecoveryWhileHeldIsANewActivation_AsAfterABlock()
    {
        // Recovery while held starts the action as held all along (no press, WasPressed false), and that is a new
        // activation for input buffering, as when a blocked binding is shown again with its key held (behaviour from
        // before Step 7). Pinned side by side as found; whether either should count is reported, not decided here.
        int Recovered(bool fault)
        {
            var jump = Make.Action("jump");
            var failing = new FailingModifier();
            var game = Make.Context("game", Make.Bind(jump, Key.Space, failing));
            var blocker = Make.Context("blocker");
            blocker.BlockLowerPriority = true;
            using var rig = new Rig().Add(game);
            rig.Press(Key.Space).Tick();
            Assert.True(rig.Player.TryConsumeBufferedTrigger(jump, 0));
            if (fault) failing.Fail = true;
            else rig.Add(blocker, 10);
            rig.Tick(2);
            Assert.False(rig.Player.HasBufferedTrigger(jump, 0.5), "consumed");
            if (fault) failing.Fail = false;
            else rig.Player.ForceRemoveContext(blocker);
            rig.Tick();
            Assert.True(rig.Player.IsTriggered(jump));
            Assert.False(rig.Player.WasPressed(jump));
            return rig.Player.HasBufferedTrigger(jump, 0) ? 1 : 0;
        }
        Assert.Equal(1, Recovered(fault: false));
        Assert.Equal(1, Recovered(fault: true));
    }

    // --- Consumption ------------------------------------------------------------------------------------------------

    private static (Rig Rig, EnhancedInputAction Jump, EnhancedInputAction Menu, FailingTrigger Failing, EnhancedInputMappingContext Above) Layered()
    {
        var jump = Make.Action("jump");
        var menu = Make.Action("menu");
        var failing = new FailingTrigger();
        var above = Make.Context("menu", Make.Bind(menu, Key.Space, failing));
        var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)), 0).Add(above, 10);
        return (rig, jump, menu, failing, above);
    }

    [Fact]
    public void TheInputAConsumingBindingUses_StaysClaimedWhileHeld_SoTheActionBelowDoesNotStart()
    {
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            rig.Press(Key.Space).Tick();
            Assert.True(rig.Player.IsTriggered(menu));
            failing.Fail = true;
            rig.Tick(5);
            Assert.False(rig.Player.IsTriggered(menu));
            Assert.Empty(jumps);

            // Fixed while held: the menu comes back held all along, and jump below still sees nothing.
            failing.Fail = false;
            rig.Tick();
            Assert.True(rig.Player.IsTriggered(menu));
            Assert.False(rig.Player.WasPressed(menu));
            Assert.Empty(jumps);
        }
    }

    [Fact]
    public void TheClaim_EndsWithTheRelease_AndAPressBelowAfterwardsIsTheLowerActionsOwn()
    {
        // Released while the binding above is refused: nothing of its claim is left. The key below it (another key,
        // the lower context's own) was never reserved.
        var jump = Make.Action("jump");
        var crouch = Make.Action("crouch");
        var menu = Make.Action("menu");
        var failing = new FailingTrigger();
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(crouch, Key.C)), 0)
            .Add(Make.Context("menu", Make.Bind(menu, Key.Space, failing)), 10);
        rig.Press(Key.Space).Tick();
        failing.Fail = true;
        rig.Press(Key.C).Tick();
        Assert.True(rig.Player.IsTriggered(crouch));
        rig.Release(Key.Space).Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        Assert.False(rig.Player.IsTriggered(menu));

        // The menu context goes away while refused: Space is the game's again, and a press is a press.
        rig.Player.ForceRemoveContext(rig.Player.FindContext("menu"));
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.True(rig.Player.WasPressed(jump));
    }

    [Fact]
    public void TheClaimOfARefusedBinding_EndsWithItsContext_WhileTheKeyIsHeld()
    {
        var (rig, jump, _, failing, above) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            rig.Press(Key.Space).Tick();
            failing.Fail = true;
            rig.Tick();
            rig.Player.ForceRemoveContext(above);
            rig.Tick();
            Assert.Equal(new[] { "Started", "Triggered" }, jumps);
            Assert.False(rig.Player.WasPressed(jump), "held all along under the menu: not a press");
            jumps.Clear();
            rig.Release(Key.Space).Tick();
            Assert.Equal(new[] { "Completed Released" }, jumps);
        }
    }

    // A stage failure takes no new input: a press made while the binding above fails is the lower action's own (owner
    // decision D8 of the Step 7 closure), unlike a binding cut for its nesting, which claims its input as Step 6 left it.

    [Fact]
    public void AFreshPressWhileTheBindingAboveFails_IsTheLowerActionsOwn()
    {
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            rig.Tick();
            failing.Fail = true;
            rig.Tick();
            rig.Press(Key.Space).Tick();
            Assert.True(rig.Player.IsTriggered(jump));
            Assert.True(rig.Player.WasPressed(jump));
            Assert.False(rig.Player.IsTriggered(menu));
            rig.Tick(3);
            Assert.True(rig.Player.IsTriggered(jump));
            rig.Release(Key.Space).Tick();
            Assert.Equal(new[] { "Started", "Completed Released" }, Edges(jumps));
        }
    }

    [Fact]
    public void ABindingFailingFromItsFirstEvaluation_NeverClaims()
    {
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            failing.Fail = true;
            rig.Press(Key.Space).Tick();
            Assert.True(rig.Player.WasPressed(jump));
            Assert.False(rig.Player.IsTriggered(menu));
            rig.Release(Key.Space).Tick();
            Assert.Equal(new[] { "Started", "Completed Released" }, Edges(jumps));
        }
    }

    /// <summary>A modifier of the project's that throws on any input off rest: it fails from the very press.</summary>
    public partial class FailingOnInput : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value != Vector4.Zero ? throw new Boom("on input") : value;
    }

    [Fact]
    public void AStageFailingFromThePressItself_TakesNothingOfThatPress()
    {
        var jump = Make.Action("jump");
        var menu = Make.Action("menu");
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(jump, Key.Space)), 0)
            .Add(Make.Context("menu", Make.Bind(menu, Key.Space, new FailingOnInput())), 10);
        var jumps = Watch(rig.Player, jump);
        rig.Tick();
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.WasPressed(jump));
        Assert.False(rig.Player.IsTriggered(menu));
        rig.Tick(2);
        rig.Release(Key.Space).Tick();
        Assert.Equal(new[] { "Started", "Completed Released" }, Edges(jumps));
    }

    // An InputMap action polled live (no event of its own) under a consuming binding above, with fire below waiting for a
    // press (Pressed). fireAbove: fire also has a binding in the menu context, before the menu's, so it is evaluated
    // first in a step without an event.
    private static (Rig Rig, EnhancedInputAction Fire, EnhancedInputAction Menu) PolledLayers(string polled, bool fireAbove, Resource failing)
    {
        if (!InputMap.HasAction(polled)) InputMap.AddAction(polled);
        var fire = Make.Action("fire");
        var menu = Make.Action("menu");
        var above = fireAbove
            ? Make.Context("menu", Make.Bind(fire, Key.K), Make.Bind(menu, InputSource.ForInputMapAction(polled), failing))
            : Make.Context("menu", Make.Bind(menu, InputSource.ForInputMapAction(polled), failing));
        var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(fire, InputSource.ForInputMapAction(polled), new PressedTrigger())), 0)
            .Add(above, 10);
        rig.Player.PollInputMap = true;
        return (rig, fire, menu);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APolledPressWhileTheBindingAboveFails_IsTheLowerActionsOwn_WhicheverIsEvaluatedFirst(bool fireAbove)
    {
        const string polled = "fault_polled_fresh";
        var failing = new FailingTrigger();
        var (rig, fire, menu) = PolledLayers(polled, fireAbove, failing);
        using (rig)
        {
            try
            {
                var fires = Watch(rig.Player, fire);
                rig.Tick();
                failing.Fail = true;
                rig.Tick(2);
                Input.ActionPress(polled);
                rig.Tick();
                Assert.True(rig.Player.WasPressed(fire));
                Assert.True(rig.Player.WasTriggered(fire));
                Assert.False(rig.Player.IsTriggered(menu));
                Input.ActionRelease(polled);
                rig.Tick();
                Assert.Equal(new[] { "Started", "Completed Released" }, Edges(fires));
            }
            finally { Input.ActionRelease(polled); }
        }
    }

    [Fact]
    public void APolledPressTheBindingAboveFailsFrom_IsNotKeptAsHeld_ThoughThePollHasNoEarlierReading()
    {
        // Polled live, the InputMap action reads as down in the view before the step too: the failing binding must not
        // keep it as a claim it held. It gave nothing when last evaluated, so the press is new and goes below.
        const string polled = "fault_polled_onset";
        var (rig, fire, menu) = PolledLayers(polled, false, new FailingOnInput());
        using (rig)
        {
            try
            {
                var fires = Watch(rig.Player, fire);
                rig.Tick();
                Input.ActionPress(polled);
                rig.Tick();
                Assert.True(rig.Player.WasPressed(fire));
                Assert.True(rig.Player.WasTriggered(fire));
                Assert.False(rig.Player.IsTriggered(menu));
                rig.Tick(2);
                Input.ActionRelease(polled);
                rig.Tick();
                Assert.Equal(new[] { "Started", "Completed Released" }, Edges(fires));
            }
            finally { Input.ActionRelease(polled); }
        }
    }

    [Fact]
    public void APolledInputHeldBeforeTheFault_StaysClaimedUntilReleased()
    {
        const string polled = "fault_polled_held";
        var failing = new FailingTrigger();
        var (rig, fire, menu) = PolledLayers(polled, false, failing);
        using (rig)
        {
            try
            {
                var fires = Watch(rig.Player, fire);
                Input.ActionPress(polled);
                rig.Tick();
                Assert.True(rig.Player.IsTriggered(menu));
                failing.Fail = true;
                rig.Tick(3);
                Assert.Empty(fires);
                Input.ActionRelease(polled);
                rig.Tick(2);
                Input.ActionPress(polled);
                rig.Tick();
                Assert.True(rig.Player.WasPressed(fire));
                Assert.False(rig.Player.IsTriggered(menu));
            }
            finally { Input.ActionRelease(polled); }
        }
    }

    [Fact]
    public void AClaimHeldBeforeTheFault_EndsWithItsRelease_AndTheNextPressInTheSameFaultIsTheLowerActionsOwn()
    {
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            rig.Press(Key.Space).Tick();
            failing.Fail = true;
            rig.Tick(3);
            rig.Release(Key.Space).Tick(2);
            Assert.Empty(jumps);
            rig.Press(Key.Space).Tick();
            Assert.True(rig.Player.WasPressed(jump));
            Assert.False(rig.Player.IsTriggered(menu));
            rig.Release(Key.Space).Tick();
            Assert.Equal(new[] { "Started", "Completed Released" }, Edges(jumps));
        }
    }

    [Fact]
    public void ARecoveryWhileTheLowerActionHoldsThePress_ClaimsItAsAnyClaim_WithoutAPressAbove()
    {
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            var menus = Watch(rig.Player, menu);
            failing.Fail = true;
            rig.Tick();
            rig.Press(Key.Space).Tick(2);
            Assert.True(rig.Player.IsTriggered(jump));

            // Fixed while Space is down: the menu's binding claims it as a consuming binding claims what it uses; the jump
            // is taken away from it (blocked, not released), and the menu sees Space held all along, not a press.
            failing.Fail = false;
            rig.Tick();
            Assert.Equal(new[] { "Started", "Canceled Blocked" }, Edges(jumps));
            Assert.True(rig.Player.IsTriggered(menu));
            Assert.False(rig.Player.WasPressed(menu));
            rig.Release(Key.Space).Tick();
            Assert.Equal(new[] { "Started", "Completed Released" }, Edges(menus));
            Assert.Equal(new[] { "Started", "Canceled Blocked" }, Edges(jumps));
        }
    }

    [Fact]
    public void ARecoveryWhileAnotherBindingStillFails_ClaimsAsAnyClaim()
    {
        // Two broken stages at once: the one that recovers claims again even though the other still fails.
        var jump = Make.Action("jump");
        var menu = Make.Action("menu");
        var lean = Make.Action("lean");
        var failing = new FailingTrigger();
        var stillFailing = new FailingTrigger { Fail = true };
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(lean, Key.Q, stillFailing)), 0)
            .Add(Make.Context("menu", Make.Bind(menu, Key.Space, failing)), 10);
        var jumps = Watch(rig.Player, jump);
        rig.Tick();
        failing.Fail = true;
        rig.Tick();
        rig.Press(Key.Space).Tick(2);
        Assert.True(rig.Player.IsTriggered(jump));
        failing.Fail = false;
        rig.Tick(2);
        Assert.Equal(new[] { "Started", "Canceled Blocked" }, Edges(jumps));
        Assert.True(rig.Player.IsTriggered(menu));
    }

    [Fact]
    public void AFailingBindingWhoseActionIsDisabled_LosesItsClaim_AndDoesNotGetItBackWhenEnabledAgain()
    {
        // Disabled, the menu claims nothing (as any disabled action): the jump gets the held key, held all along. Enabled
        // again while it still fails, it takes nothing new: that claim ended with the availability change.
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            rig.Press(Key.Space).Tick();
            failing.Fail = true;
            rig.Tick(2);
            Assert.Empty(jumps);
            rig.Player.SetActionEnabled(menu, false);
            rig.Tick(2);
            Assert.True(rig.Player.IsTriggered(jump));
            Assert.False(rig.Player.WasPressed(jump), "held all along");
            rig.Player.SetActionEnabled(menu, true);
            rig.Tick(2);
            Assert.True(rig.Player.IsTriggered(jump), "the menu fails: no new claim");
            Assert.Equal(new[] { "Started" }, Edges(jumps));
        }
    }

    private static InputEventJoypadButton Pad(int device, bool down) => new() { Device = device, ButtonIndex = JoyButton.A, Pressed = down };

    [Fact]
    public void OnAnyPad_OnlyThePadHeldBeforeTheFaultStaysClaimed_AndAnotherPadsPressGoesBelow()
    {
        var menu = Make.Action("menu");
        var lows = new[] { Make.Action("pad0"), Make.Action("pad1") };
        var failing = new FailingTrigger();
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(lows[0], InputSource.ForJoyButton(JoyButton.A, device: 0)), Make.Bind(lows[1], InputSource.ForJoyButton(JoyButton.A, device: 1))), 0)
            .Add(Make.Context("menu", Make.Bind(menu, InputSource.ForJoyButton(JoyButton.A), failing)), 10);
        var pad0 = Watch(rig.Player, lows[0]);
        var pad1 = Watch(rig.Player, lows[1]);
        rig.Player.FeedEvent(Pad(0, true));
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(menu));
        failing.Fail = true;
        rig.Tick();

        rig.Player.FeedEvent(Pad(1, true));
        rig.Tick();
        Assert.True(rig.Player.WasPressed(lows[1]), "pad 1 went down while the menu fails: not the menu's");
        Assert.False(rig.Player.IsTriggered(lows[0]), "pad 0 is still the menu's while held");

        // Pad 0 let go and pressed again within the fault: its own now.
        rig.Player.FeedEvent(Pad(0, false));
        rig.Tick();
        rig.Player.FeedEvent(Pad(0, true));
        rig.Tick();
        Assert.True(rig.Player.WasPressed(lows[0]));
        Assert.True(rig.Player.IsTriggered(lows[1]));
        Assert.Equal(new[] { "Started" }, Edges(pad0));
        Assert.Equal(new[] { "Started" }, Edges(pad1));
    }

    private static InputEventScreenTouch Finger(int index, bool down) => new() { Index = index, Pressed = down, Position = new Vector2(10f + 40f * index, 10f) };

    [Fact]
    public void AContactOnAnyFinger_KeepsOnlyTheFingerItHeldBeforeTheFault_AndAFingerDownWithinItGoesBelow()
    {
        var drag = EnhancedInputAction.Contact("drag");
        var taps = new[] { Make.Action("tap0"), Make.Action("tap1") };
        var failing = new FailingTrigger();
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(taps[0], InputSource.ForTouch(TouchChannel.Pressed, finger: 0)),
                Make.Bind(taps[1], InputSource.ForTouch(TouchChannel.Pressed, finger: 1))), 0)
            .Add(Make.Context("hud", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Contact), failing)), 10);
        rig.Player.FeedEvent(Finger(0, true));
        rig.Tick(2);
        Assert.True(rig.Player.IsTriggered(drag));
        Assert.False(rig.Player.IsTriggered(taps[0]));
        failing.Fail = true;
        rig.Tick(2);
        Assert.False(rig.Player.IsTriggered(drag));
        Assert.False(rig.Player.IsTriggered(taps[0]), "finger 0 stays the drag's while it is down");

        rig.Player.FeedEvent(Finger(1, true));
        rig.Tick();
        Assert.True(rig.Player.WasPressed(taps[1]), "finger 1 went down while the drag fails: not the drag's");
        rig.Player.FeedEvent(Finger(0, false));
        rig.Tick();
        rig.Player.FeedEvent(Finger(0, true));
        rig.Tick();
        Assert.True(rig.Player.WasPressed(taps[0]), "finger 0 down again within the fault: a new contact, not the drag's");
        Assert.True(rig.Player.IsTriggered(taps[1]));
    }

    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }

        public void Pose(int device, bool tracked) => SetPose("ctl", device, "aim", tracked
            ? new InputPose { Position = new Vector3(device + 1, 0, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }
            : new InputPose { Tracking = TrackingFlags.None });

        public void Drop(int device) => RemoveDevice("ctl", device);
    }

    [Fact]
    public void ARefusedPoseKeepsTheControllerItFollowed_NotTheOneItsReadingWouldPickAfresh()
    {
        // The hand follows controller 1 (tracked first); controller 0 comes in later and is the lower action's. The
        // refusal starts the hand's reading memory over, so read afresh it would pick another controller: what it keeps
        // is the one it held when it failed.
        var hand = EnhancedInputAction.Pose("hand");
        var lows = new[] { EnhancedInputAction.Pose("p0"), EnhancedInputAction.Pose("p1") };
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        var failing = new FailingTrigger();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("below", Make.Bind(lows[0], InputSource.Pose("ctl", "aim", 0)), Make.Bind(lows[1], InputSource.Pose("ctl", "aim", 1))), 0);
            player.AddContext(Make.Context("above", Make.Bind(hand, InputSource.Pose("ctl", "aim"), failing)), 10);
            system.AddBackend(backend);
            var tracked = new[] { false, true };
            void Frame()
            {
                for (int d = 0; d < 2; d++) backend.Pose(d, tracked[d]);
                system.Tick(Rig.Dt);
            }
            Frame();
            Frame();
            tracked[0] = true;
            Frame();
            Frame();
            Assert.True(player.IsTriggered(lows[0]), "controller 0 is not the hand's");
            Assert.False(player.IsTriggered(lows[1]), "controller 1 is the hand's");

            failing.Fail = true;
            Frame();
            Frame();
            Assert.False(player.IsTriggered(lows[1]), "still the hand's while it is tracked");
            Assert.True(player.IsTriggered(lows[0]));
        }
        finally { system.Free(); }
    }

    [Fact]
    public void ARefusedPoseOnAnyController_KeepsOnlyTheControllerItHeld_AndNotPastItsTracking()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var lows = new[] { EnhancedInputAction.Pose("p0"), EnhancedInputAction.Pose("p1") };
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        var failing = new FailingTrigger();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("below", Make.Bind(lows[0], InputSource.Pose("ctl", "aim", 0)), Make.Bind(lows[1], InputSource.Pose("ctl", "aim", 1))), 0);
            player.AddContext(Make.Context("above", Make.Bind(hand, InputSource.Pose("ctl", "aim"), failing)), 10);
            system.AddBackend(backend);
            var tracked = new[] { true, false };
            void Frame()
            {
                for (int d = 0; d < 2; d++) backend.Pose(d, tracked[d]);
                system.Tick(Rig.Dt);
            }
            Frame();
            Frame();
            Assert.True(player.IsTriggered(hand));
            tracked[1] = true;
            Frame();
            Assert.False(player.IsTriggered(lows[0]), "controller 0 is the hand's");
            Assert.True(player.IsTriggered(lows[1]));

            failing.Fail = true;
            Frame();
            Frame();
            Assert.False(player.IsTriggered(hand));
            Assert.False(player.IsTriggered(lows[0]), "still the hand's while it is tracked");
            Assert.True(player.IsTriggered(lows[1]), "the other controller is not reserved");

            // Controller 0 loses tracking: its claim is gone. The failing hand takes nothing new: controller 1 stays the
            // lower action's, and controller 0 tracked again is new input, the lower action's too.
            tracked[0] = false;
            Frame();
            Assert.True(player.IsTriggered(lows[1]), "no new claim while the hand fails");
            tracked[0] = true;
            Frame();
            Frame();
            Assert.True(player.IsTriggered(lows[0]), "tracked again within the fault: not the hand's");
            Assert.True(player.IsTriggered(lows[1]));

            // Disconnected: nothing of controller 1 is held either. The hand evaluates again: it reads and claims as any
            // pose does (controller 0, the one left), tracked all along, so not a press; the action below is taken away.
            backend.Drop(1);
            tracked[1] = false;
            Frame();
            Frame();
            failing.Fail = false;
            Frame();
            Assert.True(player.IsTriggered(hand));
            Assert.False(player.WasPressed(hand), "tracked all along");
            Assert.False(player.IsTriggered(lows[0]), "controller 0 is the hand's again");
        }
        finally { system.Free(); }
    }
}
