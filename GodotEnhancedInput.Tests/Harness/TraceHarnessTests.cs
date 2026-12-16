using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// RTV-4, RTV-5: the trace harness (architecture.md §7.1). Golden traces pin the current runtime's step-by-step behavior
/// for intra-tick press and release, a same-step chord, a layout change under a held key and a callback-driven
/// transition; each also asserts the contract it shows, so a golden file never just records whatever happens. The
/// comparer must report the first divergent step. Rewrite golden files with <c>GEI_WRITE_GOLDEN=1</c> after an approved
/// behavior change.
/// </summary>
[Collection("Godot")]
public sealed class TraceHarnessTests
{
    private static InputTrace IntraTickPressRelease() => new TraceBuilder("standard", note: "Space and T pressed and let go inside one tick")
        .Tick()
        .At(3).Press(Key.Space).Press(Key.T)
        .At(9).Release(Key.Space).Release(Key.T)
        .Tick()
        .Tick()
        .Trace;

    private static InputTrace SameStepChord() => new TraceBuilder("standard", note: "Shift held, then Space: Jump and the chord Dash in one step")
        .At(2).Press(Key.Shift).Tick()
        .At(5).Press(Key.Space).Tick()
        .At(1).Release(Key.Space).Release(Key.Shift).Tick()
        .Trace;

    private static InputTrace LayoutChangeWhileHeld() => new TraceBuilder("standard", note: "Space held while the layout moves Jump to J")
        .At(4).Press(Key.Space).Tick()
        .SetLayout("alt").Tick()
        .At(4).Press(Key.J).Tick()
        .At(4).Release(Key.J).Release(Key.Space).Tick()
        .Trace;

    private static InputTrace CallbackOpensAMenu() => new TraceBuilder("standard", note: "Jump's Started opens the menu, which takes Space, mid-tick")
        .OnEvent("jump", ActionEvents.Started, new TraceOp { Kind = TraceOpKind.AddContext, Name = "menu", Priority = 10 })
        .Tick()
        .At(6).Press(Key.Space).Tick()
        .Tick()
        .At(1).Release(Key.Space).Tick()
        .Trace;

    public static TheoryData<string> GoldenNames => new() { "intra_tick_press_release", "same_step_chord", "layout_change_while_held", "callback_opens_a_menu" };

    private static InputTrace GoldenTrace(string name) => name switch
    {
        "intra_tick_press_release" => IntraTickPressRelease(),
        "same_step_chord" => SameStepChord(),
        "layout_change_while_held" => LayoutChangeWhileHeld(),
        "callback_opens_a_menu" => CallbackOpensAMenu(),
        _ => throw new ArgumentException(name),
    };

    // A golden re-recorded after an approved behavior change goes in a folder of its version; the file it replaces stays
    // where it was, byte for byte, as history (README, Traces, goldens and seeds).
    private static readonly Dictionary<string, string> GoldenVersions = new(StringComparer.Ordinal)
    {
        ["callback_opens_a_menu"] = "v4",
    };

    private static string GoldenPath(string name) => GoldenVersions.TryGetValue(name, out var version)
        ? Path.Combine(TraceFiles.GoldenDir, version, name + ".json")
        : Path.Combine(TraceFiles.GoldenDir, name + ".json");

    [Theory]
    [MemberData(nameof(GoldenNames))]
    public void GoldenTrace_MatchesItsLog(string name)
    {
        var trace = GoldenTrace(name);
        var log = TraceRunner.Run(trace);
        string path = GoldenPath(name);
        if (TraceFiles.WriteGolden)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, new GoldenTrace { Trace = trace, Log = log }.ToJson());
            return;
        }
        Assert.True(File.Exists(path), $"no golden file {path}: run with GEI_WRITE_GOLDEN=1 to write it");
        var golden = Harness.GoldenTrace.FromJson(File.ReadAllText(path));
        Assert.Equal(golden.Trace.ToJson(), trace.ToJson());
        var divergence = TraceComparer.Compare(golden.Log, log);
        Assert.True(divergence == null, divergence == null ? null : TraceComparer.Report(divergence, trace, golden.Log, log, name));
    }

    // ------------------------------------------------------------------
    //  What each golden trace shows (the contract, asserted independently of the file)
    // ------------------------------------------------------------------

    private static List<(TraceStep Step, TraceEvent Event)> EventsOf(TraceLog log, string action)
        => log.Steps.SelectMany(s => s.Events.Where(e => e.Action == action).Select(e => (s, e))).ToList();

    [Fact]
    public void IntraTickPressAndRelease_AreSeparateSteps_WithTheTimeBetweenThem()
    {
        var log = TraceRunner.Run(IntraTickPressRelease());
        var jump = EventsOf(log, "jump");
        Assert.Equal(new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed }, jump.Select(j => j.Event.Event));
        Assert.All(jump, j => Assert.Equal(1, j.Step.Tick));
        Assert.Equal("Event", jump[0].Step.Kind);
        Assert.Equal(0.003, jump[0].Step.Time, 6);
        Assert.Equal(0.009, jump[2].Step.Time, 6);
        Assert.Equal(InputEndReason.Released, jump[2].Event.Reason);
        Assert.Equal("jump_key", jump[0].Event.Binding);
        // The tap (pressed and let go 6 ms apart) fires inside the same tick.
        Assert.Contains(EventsOf(log, "tap"), t => t.Event.Event == ActionEvents.Triggered && t.Step.Tick == 1);
    }

    [Fact]
    public void SameStepChord_TriggersWithItsKeyInOneStep()
    {
        var log = TraceRunner.Run(SameStepChord());
        var jump = EventsOf(log, "jump").First(e => e.Event.Event == ActionEvents.Triggered);
        var dash = EventsOf(log, "dash").First(e => e.Event.Event == ActionEvents.Triggered);
        Assert.Same(jump.Step, dash.Step);
        Assert.Equal("Event", dash.Step.Kind);
    }

    [Fact]
    public void LayoutChange_CutsTheHeldBinding_AndTheNewKeyWorks()
    {
        var log = TraceRunner.Run(LayoutChangeWhileHeld());
        var jump = EventsOf(log, "jump");
        var end = jump.First(e => e.Event.Event is ActionEvents.Completed or ActionEvents.Canceled);
        Assert.Equal(ActionEvents.Canceled, end.Event.Event);
        Assert.Equal(InputEndReason.LayoutChanged, end.Event.Reason);
        Assert.Contains(jump, e => e.Event.Event == ActionEvents.Started && e.Step.Tick == 2);   // J, in the new layout
    }

    [Fact]
    public void CallbackOpeningAMenu_TakesSpaceForTheRestOfTheTick()
    {
        var log = TraceRunner.Run(CallbackOpensAMenu());
        var started = EventsOf(log, "jump").First(e => e.Event.Event == ActionEvents.Started);
        var ended = EventsOf(log, "jump").First(e => e.Event.Event is ActionEvents.Completed or ActionEvents.Canceled);
        Assert.Equal(started.Step.Tick, ended.Step.Tick);
        Assert.Equal(ActionEvents.Canceled, ended.Event.Event);
        Assert.Equal(InputEndReason.Blocked, ended.Event.Reason);
        Assert.True(ended.Step.Step > started.Step.Step, "the menu applies from the next step of the same tick");
    }

    // ------------------------------------------------------------------
    //  The comparer and the trace format
    // ------------------------------------------------------------------

    [Fact]
    public void Comparer_ReportsTheFirstDivergentStep()
    {
        var log = TraceRunner.Run(IntraTickPressRelease());
        Assert.Null(TraceComparer.Compare(log, TraceRunner.Run(IntraTickPressRelease()), 0f));

        // Same trace, the release 1 ms later: the first difference is the step where time passes up to the release.
        var later = IntraTickPressRelease();
        foreach (var op in later.Ops)
            if (op.Kind == TraceOpKind.Key && !op.Pressed) op.At += 1000;
        var divergence = TraceComparer.Compare(log, TraceRunner.Run(later));
        Assert.NotNull(divergence);
        Assert.Contains("a different step", divergence.What);
        Assert.Equal(log.Steps.FindIndex(s => s.Tick == 1 && s.Time > 0.0085), divergence.StepIndex);
        Assert.Equal(("BeforeEvent", 0.009, 0.010), (divergence.Expected.Kind, Math.Round(divergence.Expected.Time, 6), Math.Round(divergence.Actual.Time, 6)));

        // A value off by more than the tolerance is reported with the action.
        var copy = TraceLog.FromJson(log.ToJson());
        var sample = copy.Steps.First(s => s.Changed.Any(c => c.Action == "jump")).Changed.First(c => c.Action == "jump");
        sample.Value[0] += 0.5f;
        divergence = TraceComparer.Compare(log, copy);
        Assert.NotNull(divergence);
        Assert.StartsWith("jump:", divergence.What);
    }

    [Fact]
    public void Traces_RoundTripThroughJson()
    {
        foreach (var name in new[] { "intra_tick_press_release", "callback_opens_a_menu" })
        {
            var trace = GoldenTrace(name);
            var reloaded = InputTrace.FromJson(trace.ToJson());
            Assert.Equal(trace.ToJson(), reloaded.ToJson());
            Assert.Null(TraceComparer.Compare(TraceRunner.Run(trace), TraceRunner.Run(reloaded), 0f));
        }
    }

    [Fact]
    public void TwoUsers_ShareActions_AndKeepTheirOwnState()
    {
        var trace = new TraceBuilder("standard", users: 2)
            .At(2).JoyButton(JoyButton.A, true, 1).Press(Key.Space).Tick()
            .At(2).JoyButton(JoyButton.A, false, 1).Tick()
            .Trace;
        var log = TraceRunner.Run(trace);
        Assert.Contains(log.OfUser(1).Steps, s => s.Events.Any(e => e is { Action: "jump", Event: ActionEvents.Completed, Binding: "jump_pad" }));
        Assert.DoesNotContain(log.OfUser(0).Steps, s => s.Events.Any(e => e.Event == ActionEvents.Completed));
        Assert.Null(TraceProperties.Isolated(trace, log));
    }
}

/// <summary>Replays a saved trace (opt-in): <c>GEI_TRACE</c> names the file; an <c>expected.json</c> beside it is compared.</summary>
[Collection("Godot")]
public sealed class TraceReplayTests
{
    [Fact(Explicit = true)]
    public void ReplayTraceFile()
    {
        string path = System.Environment.GetEnvironmentVariable("GEI_TRACE");
        Assert.False(string.IsNullOrEmpty(path), "set GEI_TRACE to a trace.json file");
        var trace = InputTrace.FromJson(File.ReadAllText(path));
        var log = TraceRunner.Run(trace);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", log.Steps.Where(s => s.Changed.Count > 0 || s.Events.Count > 0)));
        string expectedPath = Path.Combine(Path.GetDirectoryName(path) ?? ".", "expected.json");
        if (File.Exists(expectedPath))
        {
            var divergence = TraceComparer.Compare(TraceLog.FromJson(File.ReadAllText(expectedPath)), log);
            Assert.True(divergence == null, divergence?.ToString());
        }
        var failure = PropertyTraceTests.PropertiesOf(trace)(trace);   // its scenario's properties, as the pinned corpus checks it
        Assert.True(failure == null, failure?.ToString());
    }
}
