using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>A user whose own trigger or modifier throws in a tick does not keep anyone from ticking: the fault is isolated (ExtensionFaults).</summary>
[Collection("Godot")]
public sealed class UserTickIsolationTests
{
    private sealed class StageFailed : System.Exception
    {
        public StageFailed() : base("a custom stage failed") { }
    }

    [Fact]
    public void AThrowingTriggerOfOneUser_LetsTheOthersTick_AndIsReported()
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

            ExtensionFaults.Clear();
            host.Tick(Rig.Dt);
            Assert.False(first.WasTriggered(broken), "the throwing trigger fails closed");
            Assert.NotEmpty(ExtensionFaults.Recent);   // once per evaluation of the binding (a tick may evaluate it at several steps)
            Assert.All(ExtensionFaults.Recent, fault =>
            {
                Assert.IsType<StageFailed>(fault.Exception);
                Assert.Equal(ExtensionSlot.Trigger, fault.Slot);
                Assert.Equal(first.Id, fault.User);
            });
            Assert.True(second.WasTriggered(jump), "the second user ticked");
            Assert.True(third.WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); ExtensionFaults.Clear(); }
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

            ExtensionFaults.Clear();
            host.Tick(Rig.Dt);
            Assert.All(ExtensionFaults.Recent, f => Assert.IsType<StageFailed>(f.Exception));
            Assert.Equal(new[] { first.Id, second.Id }, ExtensionFaults.Recent.Select(f => f.User).Distinct().OrderBy(id => id == first.Id ? 0 : 1).ToArray());
            Assert.True(third.WasTriggered(jump), "the third user ticked");
        }
        finally { host.Free(); ExtensionFaults.Clear(); }
    }
}
