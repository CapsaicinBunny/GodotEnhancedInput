using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// Recording and replay defects under the supported conditions of docs/recording-and-tools.md ("replay into a player with
/// the same contexts, control scheme, profile and settings"). See KnownDefects/README.md.
/// </summary>
[Collection("Godot")]
public sealed class ReplayKnownDefects
{
    // docs/concepts.md: injections "work whether or not the action is in an active context — useful for AI, replays,
    // tutorials"; docs/recording-and-tools.md: a recording plays back "so the same action values, phases and events happen
    // on the same ticks". Both users have the same (no) contexts; the recorded injection is dropped on replay, because the
    // replay looks the action up by id among the actions the replaying player knows.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#156")]
    public void AnInjectionIntoAnActionInNoContext_Replays()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var ai = Make.Action("known_defect_ai_steer", ActionValueKind.Axis1D);
            var source = host.CreateUser(InputRoute.Manual());
            source.Recording.Start();
            source.Inject(ai, 0.5f);
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            source.Read(ai).AsFloat().Should().Be(0.5f, "live, the injection works without a context");

            var replay = host.CreateUser(InputRoute.Manual());
            recording.ReplayInto(replay);
            replay.Read(ai).AsFloat().Should().Be(0.5f);
        }
        finally { host.Free(); }
    }
}
