using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>A user whose own trigger or modifier throws in a tick does not keep the other users from ticking.</summary>
[Collection("Godot")]
public sealed class UserTickIsolationTests
{
    private sealed class StageFailed : System.Exception
    {
        public StageFailed() : base("a custom stage failed") { }
    }

    [Fact]
    public void AThrowingTriggerOfOneUser_LetsTheOthersTick_AndIsThrownAfterwards()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var broken = Make.Action("iso_broken");
            var jump = Make.Action("iso_jump");
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            var third = host.CreateUser(InputRoute.Manual());
            first.PushContext(Make.Context("a", Make.Bind(broken, Key.Space, new CodeTrigger { Rule = _ => throw new StageFailed() })));
            second.PushContext(Make.Context("b", Make.Bind(jump, Key.Space)));
            third.PushContext(Make.Context("c", Make.Bind(jump, Key.Space)));
            first.Feed(Rig.KeyEvent(Key.Space, true));
            second.Feed(Rig.KeyEvent(Key.Space, true));
            third.Feed(Rig.KeyEvent(Key.Space, true));

            Assert.Throws<StageFailed>(() => host.Tick(Rig.Dt));
            Assert.True(second.WasTriggered(jump), "the second user ticked");
            Assert.True(third.WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TwoUsersThatThrow_AreBothReported_AndTheRestTick()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var broken = Make.Action("iso_broken2");
            var jump = Make.Action("iso_jump2");
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            var third = host.CreateUser(InputRoute.Manual());
            foreach (var user in new[] { first, second })
            {
                user.PushContext(Make.Context("a", Make.Bind(broken, Key.Space, new CodeTrigger { Rule = _ => throw new StageFailed() })));
                user.Feed(Rig.KeyEvent(Key.Space, true));
            }
            third.PushContext(Make.Context("c", Make.Bind(jump, Key.Space)));
            third.Feed(Rig.KeyEvent(Key.Space, true));

            var thrown = Assert.Throws<System.AggregateException>(() => host.Tick(Rig.Dt));
            Assert.Equal(2, thrown.InnerExceptions.Count);
            Assert.All(thrown.InnerExceptions, e => Assert.IsType<StageFailed>(e));
            Assert.True(third.WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); }
    }
}
