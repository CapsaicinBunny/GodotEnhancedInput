using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// The rich scenario's seeded traces (Step 8 R3): every operation kind, including callbacks, pad transfers, binding
/// selections, reconnections, stage faults and buffered consumption, checked against the properties of
/// <see cref="TraceProperties"/> and <see cref="RichTraceProperties"/>. Fixed seeds run in every suite; longer runs rotate
/// seeds (<c>GEI_FUZZ_RUNS</c>, <c>GEI_FUZZ_START</c>). A failure is shrunk, saved and reported as PropertyTraceTests does.
/// </summary>
[Collection("Godot")]
public sealed class RichTraceTests
{
    // One to three users; pads change hands in the seeds with three users (isolation is checked in the others).
    public static TheoryData<int, int> FixedSeeds()
    {
        var data = new TheoryData<int, int>();
        for (int seed = 1; seed <= 12; seed++) data.Add(seed, 1 + seed % 3);
        return data;
    }

    private static InputTrace Rich(int seed, int users, int ticks = 40) => RichTraceGenerator.Generate(seed, users, ticks, transfers: seed % 3 == 2);

    [Theory]
    [MemberData(nameof(FixedSeeds))]
    public void GeneratedRichTrace_KeepsEveryProperty(int seed, int users) => PropertyTraceTests.Check(Rich(seed, users), $"rich-seed{seed}", RichTraceProperties.CheckAll);

    /// <summary>Longer, rotating runs (opt-in): <c>GEI_FUZZ_RUNS</c> traces from seed <c>GEI_FUZZ_START</c> (default: today's date).</summary>
    [Fact(Explicit = true)]
    public void RotatingRichSeeds_KeepEveryProperty()
    {
        int runs = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_FUZZ_RUNS"), out int r) ? r : 200;
        int start = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_FUZZ_START"), out int s) ? s : int.Parse(DateTime.UtcNow.ToString("yyyyMMdd"));
        for (int i = 0; i < runs; i++)
        {
            int seed = start + i;
            PropertyTraceTests.Check(Rich(seed, 1 + seed % 3, ticks: 80), $"rich-seed{seed}", RichTraceProperties.CheckAll);
        }
    }

    // The recording contract covers input: each seed's input, recorded and replayed into fresh users, gives the same log.
    [Theory]
    [MemberData(nameof(FixedSeeds))]
    public void ARecordedTrace_ReplaysTheSame(int seed, int users)
        => PropertyTraceTests.Check(RichTraceProperties.RecordableInputOnly(Rich(seed, users)), $"rich-replay-seed{seed}", RichTraceProperties.RecordingReplaysTheSame);

    [Fact]
    public void RichGenerator_IsDeterministic_AndWritesEveryOperation()
    {
        Assert.Equal(Rich(7, 3).ToJson(), Rich(7, 3).ToJson());
        Assert.NotEqual(Rich(7, 3).ToJson(), Rich(8, 3).ToJson());
        var kinds = new HashSet<TraceOpKind>();
        for (int seed = 1; seed <= 12; seed++)
            foreach (var op in Rich(seed, 1 + seed % 3).Ops) kinds.Add(op.Kind);
        foreach (var kind in Enum.GetValues<TraceOpKind>()) Assert.Contains(kind, kinds);   // no kind left out
    }

    // ---- each property fails on a hand-made violation ----------------------------------------------------------------

    private static TraceBuilder Rich1() => new("rich", users: 1);

    private static TraceEvent Event(string action, ActionEvents e, string binding = null) => new() { Action = action, Event = e, Binding = binding };

    [Fact]
    public void EachRichProperty_CatchesAHandMadeViolation()
    {
        var scenario = TraceScenarios.Build("rich");

        // A plain action's fresh press must start it, and only once.
        var press = Rich1().At(1).Press(Key.C).Tick().At(1).Release(Key.C).Tick().Trace;
        var log = TraceRunner.Run(press);
        Assert.Null(RichTraceProperties.PlainInputStartsItsAction_OncePerPress(press, log, scenario));
        var missed = TraceLog.FromJson(log.ToJson());
        foreach (var step in missed.Steps) step.Events.RemoveAll(e => e.Action == "crouch" && e.Event == ActionEvents.Started);
        Assert.Equal("activates on a valid cause", RichTraceProperties.PlainInputStartsItsAction_OncePerPress(press, missed, scenario)?.Property);
        var twice = TraceLog.FromJson(log.ToJson());
        twice.Steps.Last(s => s.User == 0).Events.Add(Event("crouch", ActionEvents.Started));
        Assert.Equal("no duplicate press", RichTraceProperties.PlainInputStartsItsAction_OncePerPress(press, twice, scenario)?.Property);

        // A pad's button reaches the pad's user only.
        var pads = new TraceBuilder("rich", users: 2).At(1).JoyButton(JoyButton.B, true, 1).Tick().At(1).JoyButton(JoyButton.B, false, 1).Tick().Trace;
        var padLog = TraceRunner.Run(pads);
        Assert.Null(RichTraceProperties.APadsButtonReachesOnlyThePadsUser(pads, padLog, scenario));
        var stale = TraceLog.FromJson(padLog.ToJson());
        stale.Steps.First(s => s.User == 0).Events.Add(Event("pad_only", ActionEvents.Started));
        Assert.Equal("pad ownership", RichTraceProperties.APadsButtonReachesOnlyThePadsUser(pads, stale, scenario)?.Property);
        var lost = TraceLog.FromJson(padLog.ToJson());
        foreach (var step in lost.Steps) step.Events.RemoveAll(e => e.Action == "pad_only");
        Assert.Equal("pad ownership", RichTraceProperties.APadsButtonReachesOnlyThePadsUser(pads, lost, scenario)?.Property);

        // Space under the menu is confirm's, not jump's.
        var menu = Rich1().AddContext("menu", 10).Tick().At(1).Press(Key.Space).Tick().At(1).Release(Key.Space).Tick().Trace;
        var menuLog = TraceRunner.Run(menu);
        Assert.Null(RichTraceProperties.ContextPriorityTakesSpaceFromJump(menu, menuLog));
        var noConfirm = TraceLog.FromJson(menuLog.ToJson());
        foreach (var step in noConfirm.Steps) step.Events.RemoveAll(e => e.Action == "confirm");
        Assert.Equal("context priority", RichTraceProperties.ContextPriorityTakesSpaceFromJump(menu, noConfirm)?.Property);
        var jumped = TraceLog.FromJson(menuLog.ToJson());
        jumped.Steps.First(s => s.Tick == 1).Events.Add(Event("jump", ActionEvents.Started, "jump_key"));
        Assert.Equal("context priority", RichTraceProperties.ContextPriorityTakesSpaceFromJump(menu, jumped)?.Property);

        // A faulted binding gives nothing.
        var fault = Rich1().Fault("aim", true).Tick().At(1).Press(Key.G).Tick().At(1).Release(Key.G).Tick().Fault("aim", false).Tick().Trace;
        var faultLog = TraceRunner.Run(fault);
        Assert.Null(RichTraceProperties.AFaultedBindingGivesNothing(fault, faultLog, scenario));
        var gave = TraceLog.FromJson(faultLog.ToJson());
        gave.Steps.First(s => s.Tick == 1).Events.Add(Event("aim", ActionEvents.Started));
        Assert.Equal("faulted binding gives nothing", RichTraceProperties.AFaultedBindingGivesNothing(fault, gave, scenario)?.Property);

        // One press, one consumption.
        var buffered = Rich1().At(1).Press(Key.B).Tick().ConsumeBuffered("dodge").ConsumeBuffered("dodge").Tick().Trace;
        var bufferedLog = TraceRunner.Run(buffered);
        Assert.Equal(new[] { true, false }, bufferedLog.Consumed);
        Assert.Null(RichTraceProperties.ABufferedPressIsConsumedOnce(buffered, bufferedLog));
        bufferedLog.Consumed[1] = true;
        Assert.Equal("buffered press consumed once", RichTraceProperties.ABufferedPressIsConsumedOnce(buffered, bufferedLog)?.Property);

        // Independence: jump is not independent of the menu, which takes Space from it; declared independent, it is caught.
        var taken = Rich1().At(1).AddContext("menu", 10).Tick().At(1).Press(Key.Space).Tick().At(1).Release(Key.Space).Tick().Trace;
        var takenLog = TraceRunner.Run(taken);
        Assert.Null(RichTraceProperties.IndependentOfConsumingContexts(taken, takenLog, scenario));
        scenario.Independent.Add("jump");
        Assert.Equal("independent of consuming contexts", RichTraceProperties.IndependentOfConsumingContexts(taken, takenLog, scenario)?.Property);
    }

    // The replay comparison is TraceComparer's, which TraceHarnessTests checks; here: a replay of other input differs.
    [Fact]
    public void RecordAndReplay_SeesAReplayOfOtherInput()
    {
        var a = Rich1().At(1).Press(Key.C).Tick().At(1).Release(Key.C).Tick(Rig.Dt, 3).Trace;
        var (live, replayed) = TraceRunner.RecordAndReplay(a);
        Assert.Null(TraceComparer.Compare(live.OfUser(0), replayed.OfUser(0), TraceComparer.DefaultTolerance));
        var b = Rich1().At(1).Press(Key.P).Tick().At(1).Release(Key.P).Tick(Rig.Dt, 3).Trace;
        var (_, other) = TraceRunner.RecordAndReplay(b);
        Assert.NotNull(TraceComparer.Compare(live.OfUser(0), other.OfUser(0), TraceComparer.DefaultTolerance));
    }
}
