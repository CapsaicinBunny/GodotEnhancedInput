using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>Trigger timing defects at low frame rates (Step 8). See KnownDefects/README.md.</summary>
[Collection("Godot")]
public sealed class TimingKnownDefects
{
    // BufferTrigger: "a press stays triggered for BufferSeconds, held or not"; docs/concepts.md: "Each action's time
    // advances by exactly the frame's delta over the tick, split at the moments its input changed". A press 10 ms into a
    // 250 ms frame with a 0.15 s window has outlived it by the frame's end, yet the action is still triggered there and
    // can be consumed; it completes only at the end of the next frame. (A HoldTrigger or PulseTrigger in the same frame
    // keeps its time exactly.)
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#159")]
    public void ABufferedPress_EndsWhenItsWindowEnds_WithinALongFrame()
    {
        var dodge = Make.Action("dodge");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(dodge, Key.B, new BufferTrigger { BufferSeconds = 0.15f })));
        var player = rig.Player;
        ulong start = 1_000_000, now = start;
        player.Clock = () => now;
        player.UseEventTimes = true;
        rig.Tick(1, 0.0);
        now = start + 10_000; player.FeedEvent(Rig.KeyEvent(Key.B, true));
        now = start + 11_000; player.FeedEvent(Rig.KeyEvent(Key.B, false));
        now = start + 250_000; rig.Tick(1, 0.25);
        player.IsTriggered(dodge).Should().BeFalse("the window ended 0.15 s after the press, 0.09 s before the frame did");
        player.TryConsumeBufferedTrigger(dodge).Should().BeFalse("a press outside its window is not there to use");
    }
}
