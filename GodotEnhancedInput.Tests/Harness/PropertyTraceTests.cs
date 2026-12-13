using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// RTV-6: seeded property-based traces (architecture.md §7.2). Fixed seeds run in every suite; longer runs rotate
/// seeds (<c>GEI_FUZZ_RUNS</c>, <c>GEI_FUZZ_START</c>). A failing trace is shrunk to a small reproduction, saved, and
/// reported with its replay command; pin it by copying its <c>trace.json</c> into <c>Harness/Regressions</c>, where
/// <see cref="PinnedRegressionTraces_KeepEveryProperty"/> runs it from then on.
/// </summary>
[Collection("Godot")]
public sealed class PropertyTraceTests
{
    public static TheoryData<int, int> FixedSeeds()
    {
        var data = new TheoryData<int, int>();
        for (int seed = 1; seed <= 12; seed++) data.Add(seed, 1 + seed % 3);   // one to three users
        return data;
    }

    [Theory]
    [MemberData(nameof(FixedSeeds))]
    public void GeneratedTrace_KeepsEveryProperty(int seed, int users) => Check(TraceGenerator.Generate(seed, users), $"seed{seed}");

    /// <summary>Longer, rotating runs (opt-in): <c>GEI_FUZZ_RUNS</c> traces from seed <c>GEI_FUZZ_START</c> (default: today's date).</summary>
    [Fact(Explicit = true)]
    public void RotatingSeeds_KeepEveryProperty()
    {
        int runs = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_FUZZ_RUNS"), out int r) ? r : 200;
        int start = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_FUZZ_START"), out int s) ? s : int.Parse(DateTime.UtcNow.ToString("yyyyMMdd"));
        for (int i = 0; i < runs; i++)
        {
            int seed = start + i;
            Check(TraceGenerator.Generate(seed, 1 + seed % 3, ticks: 80), $"seed{seed}");
        }
    }

    [Fact]
    public void PinnedRegressionTraces_KeepEveryProperty()
    {
        if (!Directory.Exists(TraceFiles.RegressionDir)) return;
        foreach (var file in Directory.GetFiles(TraceFiles.RegressionDir, "*.json"))
            Check(InputTrace.FromJson(File.ReadAllText(file)), Path.GetFileNameWithoutExtension(file), shrink: false);
    }

    private static void Check(InputTrace trace, string name, bool shrink = true)
    {
        var failure = TraceProperties.CheckAll(trace);
        if (failure == null) return;
        var minimal = shrink ? TraceShrinker.Shrink(trace, TraceProperties.CheckAll, failure) : trace;
        var again = TraceProperties.CheckAll(minimal) ?? failure;
        string dir = TraceFiles.SaveFailure(name, minimal, null, TraceRunner.Run(minimal));
        Assert.Fail($"{again}\n\nMinimal trace ({minimal.Ops.Count} of {trace.Ops.Count} operations), saved in {dir}:\n"
            + string.Join("\n", minimal.Ops)
            + $"\n\nReplay: $env:GEI_TRACE = \"{Path.Combine(dir, "trace.json")}\"; dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --explicit only --filter-method \"*TraceReplayTests.ReplayTraceFile\""
            + $"\nPin it: copy trace.json to {Path.Combine(TraceFiles.RegressionDir, name + ".json")}");
    }

    // ------------------------------------------------------------------
    //  The generator and the shrinker themselves
    // ------------------------------------------------------------------

    [Fact]
    public void Generator_IsDeterministic_AndCoversTheIntendedCases()
    {
        var a = TraceGenerator.Generate(7, 3);
        Assert.Equal(a.ToJson(), TraceGenerator.Generate(7, 3).ToJson());
        Assert.NotEqual(a.ToJson(), TraceGenerator.Generate(8, 3).ToJson());

        var kinds = new HashSet<TraceOpKind>();
        bool burst = false, zeroTick = false, longTick = false, equalTimes = false;
        foreach (int seed in Enumerable.Range(1, 12))
        {
            var trace = TraceGenerator.Generate(seed, 1 + seed % 3);
            int sinceTick = 0;
            ulong previous = 0;
            foreach (var op in trace.Ops)
            {
                kinds.Add(op.Kind);
                if (op.Kind == TraceOpKind.Tick)
                {
                    burst |= sinceTick > InputPlayer.MaxStepsPerTick;
                    zeroTick |= op.Delta == 0.0;
                    longTick |= op.Delta >= 0.25;
                    sinceTick = 0;
                    continue;
                }
                sinceTick++;
                equalTimes |= op.At == previous;
                previous = op.At;
            }
        }
        foreach (var kind in Enum.GetValues<TraceOpKind>())
            if (kind is not (TraceOpKind.OnEvent or TraceOpKind.MouseButton or TraceOpKind.TransferDevice or TraceOpKind.SelectBinding) && !WorldRunner.WorldOnlyOps.Contains(kind)) Assert.Contains(kind, kinds);
        Assert.True(burst, "a burst past the step limit");
        Assert.True(zeroTick, "a zero-length tick");
        Assert.True(longTick, "a long frame");
        Assert.True(equalTimes, "events at equal times");
    }

    [Fact]
    public void Shrinker_ReducesAFailingTrace_ToWhatTheFailureNeeds()
    {
        // A made-up property that fails whenever Tap fires: the shrinker must find a press, a release and the ticks.
        static PropertyFailure TapNeverFires(InputTrace t)
            => TraceRunner.Run(t).Steps.Any(s => s.Events.Any(e => e is { Action: "tap", Event: ActionEvents.Triggered }))
                ? new PropertyFailure("tap never fires", "it fired")
                : null;

        InputTrace failing = null;
        for (int seed = 1; failing == null && seed < 200; seed++)
        {
            var trace = TraceGenerator.Generate(seed, users: 1, ticks: 30);
            if (TapNeverFires(trace) != null) failing = trace;
        }
        Assert.NotNull(failing);

        var minimal = TraceShrinker.Shrink(failing, TapNeverFires, TapNeverFires(failing));
        Assert.NotNull(TapNeverFires(minimal));
        Assert.True(minimal.Ops.Count <= 5, $"{minimal.Ops.Count} operations left:\n{string.Join("\n", minimal.Ops)}");
        Assert.Contains(minimal.Ops, op => op.Kind == TraceOpKind.Key && op.Name == nameof(Key.T) && op.Pressed
            || op.Kind == TraceOpKind.JoyButton && op.Code == (int)JoyButton.Y && op.Pressed);
    }

    [Fact]
    public void ShrinkerPreservesElapsedTimeAndRejectsADifferentFailureOfTheSameProperty()
    {
        var original = new TraceBuilder("standard")
            .At(3).Press(Key.F).Tick(0.01)
            .At(6).Press(Key.T).Tick(0.02)
            .Trace;
        ulong tapStamp = original.Ops.Single(op => op.Name == nameof(Key.T)).At;
        ulong endStamp = original.Ops[^1].At;

        PropertyFailure WithElapsedTime(InputTrace candidate)
        {
            var last = candidate.Ops.LastOrDefault(op => op.Kind == TraceOpKind.Tick);
            if (last?.At == endStamp && candidate.Ops.Where(op => op.Kind == TraceOpKind.Tick).Sum(op => op.Delta) > 0.029)
            {
                var tap = candidate.Ops.Find(op => op.Name == nameof(Key.T) && op.At == tapStamp);
                if (tap != null) return new PropertyFailure("lost input", "Tap remained down", "tap/user0");
            }
            return candidate.Ops.Any(op => op.Name == nameof(Key.F))
                ? new PropertyFailure("lost input", "Hold remained down", "hold/user0")
                : null;
        }

        var minimal = TraceShrinker.Shrink(original, WithElapsedTime, WithElapsedTime(original));
        Assert.Collection(minimal.Ops,
            op => { Assert.Equal(nameof(Key.T), op.Name); Assert.Equal(tapStamp, op.At); },
            op => { Assert.Equal(endStamp, op.At); Assert.Equal(0.03, op.Delta, 9); });
    }

    [Fact]
    public void Properties_CatchABrokenLog()
    {
        // The checks themselves must fail on logs that break them.
        var log = TraceRunner.Run(new TraceBuilder("standard").At(1).Press(Key.Space).Tick().Trace);
        Assert.Null(TraceProperties.LegalTransitions(log));
        Assert.NotNull(TraceProperties.NothingStuck(log));   // Space is still down

        var broken = TraceLog.FromJson(log.ToJson());
        var started = broken.Steps.First(s => s.Events.Any(e => e.Event == ActionEvents.Started));
        started.Events.RemoveAll(e => e.Event == ActionEvents.Started);
        Assert.NotNull(TraceProperties.LegalTransitions(broken));
    }
}
