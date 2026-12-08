using System.IO.Compression;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

[Collection("Godot")]
public sealed class DifferentialTraceTests
{
    private const string ArchiveName = "phase3-afedfe5-v1.zip";
    private const int SeedCount = 24;
    private static readonly string[] MigrationNames =
        ["structured-pose", "ownership-and-handoff", "timers-sequence-layout-and-callback"];

    public static IEnumerable<object[]> MigrationTraces() => MigrationNames.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(MigrationTraces))]
    public void MatchesPreCutoverMain(string name)
    {
        using var archive = OpenBaseline();
        var expected = ReadTrace(archive, name);
        var actual = TraceRunner.Run(expected.Trace);
        var divergence = TraceComparer.Compare(expected.Log, actual);
        Assert.True(divergence == null, divergence == null ? null : TraceComparer.Report(divergence, expected.Trace, expected.Log, actual, name));
    }

    [Fact(Explicit = true)]
    public void ComparePreCutoverCorpus()
    {
        string path = System.Environment.GetEnvironmentVariable("GEI_DIFFERENTIAL_OUT");
        if (System.Environment.GetEnvironmentVariable("GEI_DIFFERENTIAL_WRITE") == "1")
        {
            Assert.False(string.IsNullOrWhiteSpace(path), "Set GEI_DIFFERENTIAL_OUT to the directory for the new capture.");
            Directory.CreateDirectory(path);
            foreach (var (name, trace) in Corpus())
            {
                var capture = new GoldenTrace { Trace = trace, Log = TraceRunner.Run(trace) };
                File.WriteAllText(Path.Combine(path, name + ".json"), capture.ToJson());
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            CompareCorpus(name => GoldenTrace.FromJson(File.ReadAllText(Path.Combine(path, name + ".json"))));
            return;
        }

        using var archive = OpenBaseline();
        Assert.Equal(CorpusNames().Select(name => name + ".json").Order(StringComparer.Ordinal),
            archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        CompareCorpus(name => ReadTrace(archive, name));
    }

    private static ZipArchive OpenBaseline() => ZipFile.OpenRead(Path.Combine(TraceFiles.HarnessDir, "Baselines", ArchiveName));

    private static GoldenTrace ReadTrace(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name + ".json") ?? throw new InvalidDataException($"Missing trace {name} in {ArchiveName}.");
        using var reader = new StreamReader(entry.Open());
        return GoldenTrace.FromJson(reader.ReadToEnd());
    }

    private static IEnumerable<string> CorpusNames() =>
        Enumerable.Range(1, SeedCount).Select(SeedName).Concat(MigrationNames);

    private static string SeedName(int seed) => $"seed-{seed:D2}";

    private static void CompareCorpus(Func<string, GoldenTrace> read)
    {
        var differences = new List<string>();
        foreach (var name in CorpusNames())
        {
            var expected = read(name);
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
        for (int seed = 1; seed <= SeedCount; seed++)
            yield return (SeedName(seed), TraceGenerator.Generate(seed, 1 + seed % 3, ticks: 40));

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
