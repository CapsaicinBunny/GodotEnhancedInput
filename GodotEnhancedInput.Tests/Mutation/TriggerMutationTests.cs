using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Mutation;

/// <summary>
/// Triggers (TRG): cases that no other test pinned, found by mutation testing. Each test names the source change it kills.
/// </summary>
[Collection("Godot")]
public class TriggerMutationTests
{
    private static Func<float, TriggerPhase> Feed(InputTrigger trigger, double delta = 0.1)
    {
        var memory = new TriggerMemory();
        return v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0f, 0f), ActionValueKind.Digital, delta, null, memory));
    }

    // Kills: TapTrigger (several taps) not checking the gap again at the next press. The gap is otherwise only measured
    // while released, so this matters when the gap (or the tap time scale) shrinks between a release and the next press.
    [Fact]
    public void ADoubleTap_WhoseGapWasShortenedMeanwhile_StartsAgainAtTheNextPress()
    {
        var tap = new TapTrigger { Taps = 2, GapSeconds = 0.3f };
        var feed = Feed(tap);
        new[] { feed(1), feed(0), feed(0), feed(0) }.Should().Equal(TriggerPhase.Ongoing, TriggerPhase.Ongoing, TriggerPhase.Ongoing, TriggerPhase.Ongoing);

        tap.GapSeconds = 0.15f;   // 0.2 s have passed since the release
        feed(1).Should().Be(TriggerPhase.Ongoing);
        feed(0).Should().Be(TriggerPhase.Ongoing, "a first tap again: the gap after the first one was over");
        feed(1);
        feed(0).Should().Be(TriggerPhase.Triggered, "the second tap of the new sequence");
    }
}
