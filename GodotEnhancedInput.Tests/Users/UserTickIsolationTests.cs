using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A user whose tick throws does not keep the other users from ticking (Step 7, decision D6). A project's stage that
/// throws never gets this far (its binding is refused, see the Pipeline.ExtensionFault* tests); what does is a failure of
/// the plugin's own code, simulated here by a built-in modifier whose curve was freed.
/// </summary>
[Collection("Godot")]
public sealed class UserTickIsolationTests
{
    private static (CurveModifier Modifier, Curve Curve) BuiltInThatWillFail()
    {
        var curve = new Curve();
        curve.AddPoint(new Vector2(0, 0));
        curve.AddPoint(new Vector2(1, 1));
        return (new CurveModifier { CurveX = curve }, curve);
    }

    private static List<string> Record(InputUser user)
    {
        var log = new List<string>();
        user.State.Runtime.ActionEventRaised += a => log.Add($"{a.Action.Name}:{a.Event}");
        return log;
    }

    [Fact]
    public void AUserWhoseTickThrows_LetsTheUsersAfterItTick_AndTheExceptionIsThrownAsItWas()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var broken = Make.Action("iso_broken");
            var jump = Make.Action("iso_jump");
            var (modifier, curve) = BuiltInThatWillFail();
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            var third = host.CreateUser(InputRoute.Manual());
            first.PushContext(Make.Context("a", Make.Bind(broken, Key.Space, modifier)));
            second.PushContext(Make.Context("b", Make.Bind(jump, Key.Space)));
            third.PushContext(Make.Context("c", Make.Bind(jump, Key.Space)));
            curve.Dispose();
            foreach (var user in new[] { first, second, third }) user.Feed(Rig.KeyEvent(Key.Space, true));

            var thrown = Assert.Throws<System.ObjectDisposedException>(() => host.Tick(Rig.Dt));
            Assert.Contains(nameof(CurveModifier), thrown.StackTrace);   // its own stack trace, not the host's
            Assert.True(second.WasTriggered(jump), "the second user ticked");
            Assert.True(third.WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TwoUsersThatThrow_TheFirstIsThrown_TheSecondLogged_AndTheRestTick()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var broken = Make.Action("iso_broken2");
            var jump = Make.Action("iso_jump2");
            var (modifier, curve) = BuiltInThatWillFail();
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            users[0].PushContext(Make.Context("a", Make.Bind(broken, Key.Space, modifier)));
            users[1].PushContext(Make.Context("b", Make.Bind(broken, Key.Space, new ScaleModifier(), new CurveModifier { CurveX = curve })));
            users[2].PushContext(Make.Context("c", Make.Bind(jump, Key.Space)));
            curve.Dispose();
            foreach (var user in users) user.Feed(Rig.KeyEvent(Key.Space, true));

            var thrown = Assert.ThrowsAny<System.Exception>(() => host.Tick(Rig.Dt));
            Assert.IsType<System.ObjectDisposedException>(thrown);   // one exception, not an AggregateException
            Assert.True(users[2].WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AUserWhoseTickThrewOnce_EvaluatesTheEventAgain_WithoutRaisingAnythingTwice()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var lean = Make.Action("iso_lean");
            var dash = Make.Action("iso_dash");
            var jump = Make.Action("iso_jump3");
            var (modifier, curve) = BuiltInThatWillFail();
            var leanBinding = Make.Bind(lean, Key.Q, modifier);
            var user = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            // dash is evaluated before lean in the event step that fails.
            user.PushContext(Make.Context("a", Make.Bind(jump, Key.Space), Make.Bind(dash, Key.Q), leanBinding));
            other.PushContext(Make.Context("b", Make.Bind(jump, Key.Space)));
            var log = Record(user);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { "iso_jump3:Started", "iso_jump3:Triggered" }, log);
            log.Clear();

            curve.Dispose();
            user.Feed(Rig.KeyEvent(Key.Q, true));
            other.Feed(Rig.KeyEvent(Key.Space, true));
            Assert.Throws<System.ObjectDisposedException>(() => host.Tick(Rig.Dt));
            Assert.True(other.WasTriggered(jump), "the other user ticked");
            Assert.Empty(log);   // the failed tick raised nothing

            leanBinding.Modifiers.Clear();
            host.Tick(Rig.Dt);
            // The Q press is evaluated again, once: lean starts once (at 95d80fa5, and before the reset of the failed
            // step's list, its Started and Triggered came twice in this tick).
            Assert.Equal(new[] { "iso_lean:Started", "iso_lean:Triggered", "iso_jump3:Triggered", "iso_dash:Triggered" }, log);
            log.Clear();
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { "iso_jump3:Triggered", "iso_dash:Triggered", "iso_lean:Triggered" }, log);
            // A known limit, reported (Step 7, D6): dash was evaluated in the step that failed, so its new phase stayed
            // without the events of that step. It is not raised twice, but its Started was not raised at all. Taking
            // that back would need the step's state changes undone (a transaction), which is not part of this change.
            Assert.Equal(TriggerPhase.Triggered, user.GetPhase(dash));
        }
        finally { host.Free(); }
    }
}
