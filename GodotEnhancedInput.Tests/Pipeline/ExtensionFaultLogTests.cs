using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The log of a project's stage failing (owner decision D9 of Step 7): one line when a binding's stages start failing
/// and one when they evaluate normally again, whatever happens in between (ticks, plan rebuilds, other users); the same
/// failure coming back is logged once more and then no longer; a different failure is new. What is kept for it lasts
/// as long as the binding is in the plan.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionFaultLogTests
{
    private sealed class Boom : System.Exception
    {
        public Boom(string message) : base(message) { }
    }

    private sealed class Other : System.Exception
    {
        public Other(string message) : base(message) { }
    }

    private static (Rig Rig, EnhancedInputAction Broken, CodeTrigger Trigger) Failing(System.Func<TriggerContext, TriggerPhase> rule)
    {
        var broken = Make.Action("broken");
        var jump = Make.Action("jump");
        var trigger = new CodeTrigger { Rule = rule };
        var rig = new Rig().Add(Make.Context("game", Make.Bind(broken, Key.B, trigger), Make.Bind(jump, Key.Space)));
        return (rig, broken, trigger);
    }

    [Fact]
    public void FiveThousandTicksOfOneFailure_AreOneLine_AndTheRecoveryAnother()
    {
        var (rig, _, trigger) = Failing(_ => throw new Boom("always"));
        using (rig)
        {
            rig.Press(Key.B);
            for (int i = 0; i < 5_000; i++) rig.Tick();
            Assert.Equal(1, rig.Player.StageFaultsLogged);
            Assert.Equal(0, rig.Player.StageRecoveriesLogged);
            trigger.Rule = _ => TriggerPhase.Triggered;
            rig.Tick(10);
            Assert.Equal(1, rig.Player.StageRecoveriesLogged);
            Assert.Equal(1, rig.Player.StageFaultsLogged);
        }
    }

    [Fact]
    public void AFailureEveryOtherTick_IsLoggedTwice_AndRecoveredOnce_NotEveryTick()
    {
        int tick = 0;
        var (rig, _, _) = Failing(_ => tick % 2 == 0 ? throw new Boom("flapping") : TriggerPhase.Triggered);
        using (rig)
        {
            rig.Press(Key.B);
            for (; tick < 1_000; tick++) rig.Tick();
            Assert.Equal(2, rig.Player.StageFaultsLogged);
            Assert.Equal(1, rig.Player.StageRecoveriesLogged);
        }
    }

    [Fact]
    public void ADifferentFailure_IsLoggedAsNew()
    {
        bool other = false;
        var (rig, _, trigger) = Failing(_ => other ? throw new Other("another") : throw new Boom("first"));
        using (rig)
        {
            rig.Press(Key.B).Tick(5);
            other = true;
            rig.Tick(5);
            Assert.Equal(2, rig.Player.StageFaultsLogged);
            Assert.Equal(0, rig.Player.StageRecoveriesLogged);
        }
    }

    [Fact]
    public void PlanRebuildsWhileItFails_LogNothingNew()
    {
        var (rig, broken, _) = Failing(_ => throw new Boom("always"));
        using (rig)
        {
            var extra = Make.Context("extra", Make.Bind(Make.Action("other"), Key.O));
            rig.Press(Key.B).Tick();
            for (int i = 0; i < 50; i++)
            {
                if (i % 2 == 0) rig.Player.AddContext(extra, 5);
                else rig.Player.ForceRemoveContext(extra);
                rig.Player.RefreshBindings();
                rig.Tick();
            }
            Assert.Equal(1, rig.Player.StageFaultsLogged);
            Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(broken));
        }
    }

    [Fact]
    public void WhatIsKeptForAFailure_GoesWithItsBinding()
    {
        var broken = Make.Action("broken");
        var context = Make.Context("menu", Make.Bind(broken, Key.B, new CodeTrigger { Rule = _ => throw new Boom("always") }));
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(Make.Action("jump"), Key.Space)));
        rig.Press(Key.B);
        for (int i = 0; i < 20; i++)
        {
            rig.Player.AddContext(context, 5);
            rig.Tick(3);
            Assert.Equal(1, rig.Player.StageFaultsKept);
            rig.Player.ForceRemoveContext(context);
            rig.Tick();
            Assert.Equal(0, rig.Player.StageFaultsKept);
        }
        // Each time the context came back its binding was a binding that had not failed in the plan before.
        Assert.Equal(20, rig.Player.StageFaultsLogged);
    }

    [Fact]
    public void AStageSharedByThreeUsers_IsLoggedOncePerUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var broken = Make.Action("broken");
            var context = Make.Context("game", Make.Bind(broken, Key.B, new CodeTrigger { Rule = _ => throw new Boom("shared") }));
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            foreach (var user in users)
            {
                user.PushContext(context);
                user.Feed(Rig.KeyEvent(Key.B, true));
            }
            for (int i = 0; i < 100; i++) host.Tick(Rig.Dt);
            foreach (var user in users) Assert.Equal(1, user.State.Runtime.StageFaultsLogged);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AUserClosedWhileItsStageFails_LeavesTheOthersTicking()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var broken = Make.Action("broken");
            var jump = Make.Action("jump");
            var context = Make.Context("game", Make.Bind(broken, Key.B, new CodeTrigger { Rule = _ => throw new Boom("closing") }), Make.Bind(jump, Key.Space));
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(context);
            second.PushContext(context);
            first.Feed(Rig.KeyEvent(Key.B, true));
            host.Tick(Rig.Dt);
            first.Close();
            second.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.False(first.IsOpen);
            Assert.True(second.IsTriggered(jump));
        }
        finally { host.Free(); }
    }
}
