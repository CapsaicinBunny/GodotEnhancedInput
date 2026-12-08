using Godot;

namespace GodotEnhancedInput.Tests.Harness;

[Collection("Godot")]
public sealed class DifferentialTraceTests
{
    [Theory]
    [InlineData("structured-pose")]
    [InlineData("ownership-and-handoff")]
    [InlineData("timers-sequence-layout-and-callback")]
    public void MatchesPreCutoverMain(string name)
    {
        // Captured on afedfe5 using the pre-cutover host and player API.
        var expected = GoldenTrace.FromJson(File.ReadAllText(Path.Combine(TraceFiles.GoldenDir, $"phase3-{name}.json")));
        var actual = TraceRunner.Run(expected.Trace);
        var divergence = TraceComparer.Compare(expected.Log, actual);
        Assert.True(divergence == null, divergence == null ? null : TraceComparer.Report(divergence, expected.Trace, expected.Log, actual, name));
    }

    [Fact(Explicit = true)]
    public void ComparePreCutoverCorpus()
    {
        string path = System.Environment.GetEnvironmentVariable("GEI_DIFFERENTIAL_OUT");
        Assert.False(string.IsNullOrEmpty(path), "Set GEI_DIFFERENTIAL_OUT to a directory containing the baseline corpus.");
        bool write = System.Environment.GetEnvironmentVariable("GEI_DIFFERENTIAL_WRITE") == "1";
        if (write) Directory.CreateDirectory(path);
        var differences = new List<string>();
        foreach (var (name, generated) in Corpus())
        {
            string file = Path.Combine(path, name + ".json");
            if (write)
            {
                File.WriteAllText(file, new GoldenTrace { Trace = generated, Log = TraceRunner.Run(generated) }.ToJson());
                continue;
            }

            var expected = GoldenTrace.FromJson(File.ReadAllText(file));
            var actual = TraceRunner.Run(expected.Trace);
            if (TraceComparer.Compare(expected.Log, actual) is { } divergence)
                differences.Add(TraceComparer.Report(divergence, expected.Trace, expected.Log, actual, name));
        }

        Assert.True(differences.Count == 0, string.Join("\n\n", differences));
    }

    internal static ActionValue InjectionValue(EnhancedInputAction action, Vector4 value)
        => action.ValueKind == ActionValueKind.Pose3D
            ? ActionValue.FromPose(new InputPose
            {
                Position = new Vector3(value.X, value.Y, value.Z),
                Rotation = new Quaternion(Vector3.Up, value.W),
                Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
            })
            : ActionValue.From(action.ValueKind, value);

    private static IEnumerable<(string Name, InputTrace Trace)> Corpus()
    {
        for (int seed = 1; seed <= 24; seed++)
            yield return ($"seed-{seed:D2}", TraceGenerator.Generate(seed, 1 + seed % 3, ticks: 40));

        yield return ("structured-pose", new TraceBuilder("standard", 2)
            .At(9).Add(new TraceOp { Kind = TraceOpKind.Inject, Name = "pose", X = 1.25f, Y = 1.8f, Z = -3f, W = 0.75f })
            .At(12).Add(new TraceOp { Kind = TraceOpKind.StartInjecting, Name = "pose", User = 1, X = -2f, Y = 1.4f, Z = 2f, W = -0.6f })
            .Tick().Tick().At(3).StopInjecting("pose", 1).Tick().Trace);

        yield return ("ownership-and-handoff", new TraceBuilder("standard", 2)
            .Add(new TraceOp { Kind = TraceOpKind.SelectBinding, Name = "owned", Text = "left" })
            .At(4).Virtual("take_left", 0.3f).Virtual("take_right", 0.9f)
            .At(10).JoyButton(JoyButton.A, true, 1).Tick()
            .Add(new TraceOp { Kind = TraceOpKind.SelectBinding, Name = "owned", Text = "right" })
            .At(7).Add(new TraceOp { Kind = TraceOpKind.TransferDevice, Device = 1, User = 0 }).Tick()
            .At(2).JoyButton(JoyButton.A, false, 1).At(8).JoyButton(JoyButton.A, true, 1).Tick()
            .Disconnect(1).Tick().Trace);

        yield return ("timers-sequence-layout-and-callback", new TraceBuilder("standard")
            .OnEvent("jump", ActionEvents.Started,
                new TraceOp { Kind = TraceOpKind.AddContext, Name = "menu", Priority = 10 })
            .At(2).Press(Key.Space).At(4).Release(Key.Space).Tick()
            .RemoveContext("menu").SetLayout("alt").At(5).Press(Key.J).Tick()
            .At(4).Release(Key.J).Press(Key.T).Press(Key.F).Press(Key.Q).Tick(0.1)
            .At(4).Release(Key.Q).Press(Key.E).At(10).Release(Key.T).Tick(0.15)
            .At(5).Release(Key.F).Release(Key.E).Tick().Trace);
    }
}
