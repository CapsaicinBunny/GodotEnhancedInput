using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// What a refused evaluation (a project's stage failing, <see cref="ExtensionFaultTests"/>) leaves behind and how the
/// binding comes back (owner decisions D2 and D5 of Step 7): only the refused binding's stage memories start over (its
/// modifiers', triggers', sequences' and the custom state they keep), or for the action's own stages only the action's;
/// a hold or a tap in progress starts over; input held through the failure is held all along when the binding evaluates
/// again, so it is not a press and a one-shot does not fire again; and the input a consuming binding uses stays claimed
/// while it is held, exactly as when a binding is cut for its nesting (Step 6), and no longer.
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

    [Fact]
    public void APressWhileTheBindingAboveIsRefused_IsClaimedByIt_AsWhenItIsCutForItsNesting()
    {
        // The claim is the binding's own input in use (consumption as Step 6 left it): a press of Space while the menu's
        // binding is refused is still the menu's, so the jump below does not start because the menu failed.
        var (rig, jump, menu, failing, _) = Layered();
        using (rig)
        {
            var jumps = Watch(rig.Player, jump);
            failing.Fail = true;
            rig.Press(Key.Space).Tick(3);
            Assert.Empty(jumps);
            Assert.False(rig.Player.IsTriggered(menu));
            rig.Release(Key.Space).Tick();
            Assert.Empty(jumps);
        }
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
    public void ARefusedPoseOnAnyController_ClaimsOnlyTheControllerItsReadingTakes_AndNotPastItsTracking()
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

            // Controller 0 loses tracking: its claim is gone, and the hand's reading moves on to controller 1, which
            // the hand now holds instead (one controller at a time, the one its reading takes).
            tracked[0] = false;
            Frame();
            Assert.False(player.IsTriggered(lows[1]));
            tracked[0] = true;
            Frame();
            Frame();
            Assert.True(player.IsTriggered(lows[0]) != player.IsTriggered(lows[1]), "one controller is the hand's, the other free");

            // Disconnected: nothing of controller 1 is held either.
            backend.Drop(1);
            tracked[1] = false;
            Frame();
            Frame();
            failing.Fail = false;
            Frame();
            Assert.True(player.IsTriggered(hand));
            Assert.False(player.WasPressed(hand), "tracked all along");
        }
        finally { system.Free(); }
    }
}
