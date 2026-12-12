using FluentAssertions;
using Godot;
using GodotEnhancedInput.Samples.Brawler;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>
/// The brawler sample (samples/brawler_replay): a custom trigger (mash to escape) and a custom modifier, and a player
/// recording their input to a file and replaying it into the same game.
/// </summary>
[Collection("Godot")]
public sealed class BrawlerSampleTests(EngineFixture fixture)
{
    private const string Scene = "res://samples/brawler_replay/brawler.tscn";

    private static void Mash(SampleRig rig, int flips)
    {
        for (int i = 0; i <= flips; i++)
        {
            var key = i % 2 == 0 ? Key.A : Key.D;
            rig.Press(key).Frame(3).Release(key).Frame();
        }
    }

    [Fact]
    public void MashingLeftRight_Escapes_AndTheProgressCountsFlips()
    {
        using var rig = new SampleRig(fixture, Scene);
        var game = rig.Get<Brawler>();
        Mash(rig, 3);
        game.StruggleFlips.Should().Be(3);
        game.Escapes.Should().Be(0);
        Mash(rig, 3);
        game.Escapes.Should().Be(1);
    }

    [Fact]
    public void MashingTooSlowly_StartsOver()
    {
        using var rig = new SampleRig(fixture, Scene);
        var game = rig.Get<Brawler>();
        for (int i = 0; i < 8; i++)
        {
            var key = i % 2 == 0 ? Key.A : Key.D;
            rig.Press(key).Frame(3).Release(key).For(0.4);
        }
        game.Escapes.Should().Be(0);
    }

    [Fact]
    public void PeakHold_KeepsAHardSqueeze_WhileTheTriggerEasesOff()
    {
        const int pad = 9;
        EnhancedInput.Instance.NotifyJoypadConnection(pad, true, "03000000000000000000000000000009", "", "Test Pad 9");
        try
        {
            using var rig = new SampleRig(fixture, Scene);
            var game = rig.Get<Brawler>();
            var user = game.Player.User;
            user.SetRoute(user.Route.WithDevices(EnhancedInput.Instance.GetJoypadDevice(pad)));
            rig.Axis(JoyAxis.TriggerRight, 1f, pad).Frame(2);
            game.PunchStrength.Should().BeApproximately(1f, 0.01f);
            rig.Axis(JoyAxis.TriggerRight, 0.4f, pad).Frame(6);   // 0.1 s later
            game.PunchStrength.Should().BeApproximately(0.9f, 0.03f, "the docs' PeakHoldModifier falls one unit a second");
            rig.Axis(JoyAxis.TriggerRight, 0f, pad).Frame(2);
            game.PunchStrength.Should().Be(0, "let go, the example passes the zero through");
        }
        finally { EnhancedInput.Instance.NotifyJoypadConnection(pad, false); }
    }

    [Fact]
    public void ARecordedEscape_ReplaysIntoTheSameGame()
    {
        if (Godot.FileAccess.FileExists(Brawler.ReplayPath)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(Brawler.ReplayPath));
        using var rig = new SampleRig(fixture, Scene);
        var game = rig.Get<Brawler>();
        rig.Tap(Key.F9);
        Mash(rig, 6);
        game.Escapes.Should().Be(1);
        rig.Tap(Key.F9);
        game.LastSave.Should().Be(Error.Ok);
        Godot.FileAccess.FileExists(Brawler.ReplayPath).Should().BeTrue();

        rig.Tap(Key.F10);
        game.Escapes.Should().Be(0, "the replay starts over");
        game.Player.User.Recording.IsReplaying.Should().BeTrue();
        for (int i = 0; i < 200 && !game.ReplayFinished; i++) rig.Frame();
        game.ReplayFinished.Should().BeTrue();
        game.Escapes.Should().Be(1, "the replay escapes the same way");
        game.Player.User.Recording.IsRecording.Should().BeFalse("the replayed F9 press did not start a new recording");
    }

    [Fact]
    public void InAnInputTester_TheSameRecording_GivesTheSameEscapeOnTheSameTick()
    {
        // Determinism, as a game's own test would check it: record with the tester's fixed steps, replay into a new
        // tester, compare tick by tick.
        var game = new Brawler();
        game._EnterTree();   // builds the actions and contexts
        var config = game.Player.Configuration;

        List<int> EscapeTicks(InputTester tester)
        {
            var ticks = new List<int>();
            int tick = 0;
            tester.User.OnTriggered(game.Struggle, () => ticks.Add(tick));
            void Step(int n) { for (int i = 0; i < n; i++) { tick++; tester.Tick(); } }
            if (!tester.User.Recording.IsReplaying)
            {
                for (int i = 0; i <= 6; i++)
                {
                    var key = i % 2 == 0 ? Key.A : Key.D;
                    tester.Press(key); Step(3); tester.Release(key); Step(1);
                }
                Step(10);
            }
            else Step(40);
            return ticks;
        }

        using var recorder = new InputTester(config);
        recorder.User.Recording.Start("tester");
        var live = EscapeTicks(recorder);
        var recording = recorder.User.Recording.Stop();
        RecordingInspector.Summarize(recording).Ticks.Should().BeGreaterThan(20);

        string path = "user://brawler_replay/tester.json";
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("user://brawler_replay"));
        recording.Save(path).Should().Be(Error.Ok);

        using var player = new InputTester(config);
        player.User.Recording.StartReplay(InputRecording.Load(path));
        var replayed = EscapeTicks(player);

        live.Should().HaveCount(1);
        replayed.Should().Equal(live);
        game.Player.Free();
        game.Free();
    }
}
