using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// A BufferTrigger keeps its action triggered for the window, so a second press inside the window never leaves
/// Triggered: it is still a new activation, consumable once, live and through a loop's frame.
/// </summary>
[Collection("Godot")]
public sealed class BufferTriggerRepressTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASecondPressInsideTheWindow_IsConsumableOnce(bool onAction)
    {
        var jump = Make.Action("jump");
        var buffer = new BufferTrigger { BufferSeconds = 0.5f };
        var binding = Make.Bind(jump, Key.Space);
        if (onAction) jump.Triggers.Add(buffer);
        else binding.Triggers.Add(buffer);
        using var rig = new Rig().Add(Make.Context("C", binding));

        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue("the first press");
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse("used once");
        rig.Player.HasBufferedTrigger(jump, 0).Should().BeFalse();
        ulong before = rig.Player.GetState(jump).TriggerCount;

        rig.Tick(3);
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("still inside the window");
        rig.Player.GetState(jump).TriggerCount.Should().Be(before + 1, "the press restarted the window: a new activation");
        rig.Player.HasBufferedTrigger(jump, 0).Should().BeTrue("the second press is there to use");
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue("the second press");
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse("used once too");
        rig.Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse("the window going on is not a press");
    }

    [Fact]
    public void TwoPressesBeforeAConsume_CountOnce()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new BufferTrigger { BufferSeconds = 0.5f })));
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue();
        rig.Player.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse("the buffer holds the latest activation only");
    }

    [Fact]
    public void ThroughALoopsFrame_TheSecondPressIsConsumableOnce()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var jump = Make.Action("jump");
            user.PushContext(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("jump"), new BufferTrigger { BufferSeconds = 0.5f })));
            _ = user.Physics;
            void Press()
            {
                user.SetVirtualControl("jump", 1f);
                host.Tick(Rig.Dt);
                user.SetVirtualControl("jump", 0f);
                host.Tick(Rig.Dt);
            }

            Press();
            host.PublishFrames(InputLoop.Physics);
            user.Physics.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue();
            user.Physics.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse();

            Press();
            user.Physics.HasBufferedTrigger(jump, 0).Should().BeFalse("not published yet");
            host.PublishFrames(InputLoop.Physics);
            user.Physics.HasBufferedTrigger(jump, 0).Should().BeTrue("the second press, published");
            user.Physics.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue();
            user.Physics.TryConsumeBufferedTrigger(jump, 0).Should().BeFalse();
            user.HasBufferedTrigger(jump, 0).Should().BeFalse("used up for the user too");
        }
        finally { host.Free(); }
    }
}
