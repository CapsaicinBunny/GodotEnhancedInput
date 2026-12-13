using Godot;

namespace GodotEnhancedInput.Tests.Harness;

[Collection("Godot")]
public sealed class ZzProbeTests
{
    [Theory]
    [InlineData(true, "fps:60")]
    [InlineData(false, "fps:60")]
    public void Probe(bool timed, string cadence)
    {
        var trace = Scenario01MultiDeviceTests.Timeline().Compile(Scenario01MultiDeviceTests.World(timed), Scenario01MultiDeviceTests.Schedule(cadence));
        var run = WorldRunner.Run(trace, WorldInvariants.With(new Scenario01Oracle(Scenario01MultiDeviceTests.Plans(timed))));
        var text = new System.Text.StringBuilder();
        foreach (var r in run.Log.Records) text.AppendLine(r.ToString());
        foreach (var f in run.Failures) text.AppendLine("FAIL " + f);
        foreach (var p in run.Log.TeardownProblems) text.AppendLine("TEARDOWN " + p);
        File.WriteAllText($"/tmp/probe/log-{timed}-{cadence.Replace(':','-')}.txt", text.ToString());
        Assert.Fail(run.Failures.Count + " failures");
    }
}

[Collection("Godot")]
public sealed class ZzProbe2Tests
{
    [Fact]
    public void Elapsed()
    {
        var text = new System.Text.StringBuilder();
        WorldSpec World() => new WorldBuilder("p").Keyboard().Pad("pad0", 0).User("P", true, "pad0").Starts("g")
            .Action("a").Action("b").Context("g").Bind("a", "pad:a", "a").Bind("b", "key:space", "b").Spec;
        void Case(string name, WorldTimeline t, string cadence = "fps:60")
        {
            var run = WorldRunner.Run(t.Compile(World(), Scenario01MultiDeviceTests.Schedule(cadence)));
            foreach (var r in run.Log.Records.Where(r => r.Kind == WorldRecordKind.Event && r.Event.Event is ActionEvents.Started or ActionEvents.Completed))
                text.AppendLine($"{name} {cadence}: {r.Event}");
        }
        Case("A alone at tick end 50", new WorldTimeline().At(50).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false));
        Case("A alone mid-tick 45", new WorldTimeline().At(45).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false));
        Case("Space up + A down at 45", new WorldTimeline().At(20).Key(Key.Space, true).At(45).Key(Key.Space, false).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false));
        Case("Space up + A down at 50", new WorldTimeline().At(20).Key(Key.Space, true).At(50).Key(Key.Space, false).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false));
        Case("A down + Space up at 45", new WorldTimeline().At(20).Key(Key.Space, true).At(45).Button(0, JoyButton.A, true).Key(Key.Space, false).At(70).Button(0, JoyButton.A, false));
        Case("Space down at 50", new WorldTimeline().At(50).Key(Key.Space, true).At(70).Key(Key.Space, false));
        Case("Space up + A down at 45 15fps", new WorldTimeline().At(20).Key(Key.Space, true).At(45).Key(Key.Space, false).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false), "fps:15");
        Case("Space up + A down at 45 hostfeed", new WorldTimeline().At(20).Key(Key.Space, true).At(45).Key(Key.Space, false).Button(0, JoyButton.A, true).At(70).Button(0, JoyButton.A, false));
        File.WriteAllText("/tmp/probe/elapsed.txt", text.ToString());
    }
}
