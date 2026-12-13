using System.Globalization;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// The world harness itself (WorldSpec, WorldClock, WorldRunner, WorldInvariants, WorldChecks): its clock cuts any
/// schedule exactly, a timeline means the same under every schedule, a world trace survives its file, pinned world
/// regressions still hold, and a mixed world (several users, pads, a synthetic backend device, contexts with priority,
/// blocking and consumption, timed triggers, conditions, a sequence, haptics) passes every invariant after every step.
/// </summary>
[Collection("Godot")]
public sealed class WorldHarnessTests
{
    // ------------------------------------------------------------------
    //  The virtual clock
    // ------------------------------------------------------------------

    public static TheoryData<double> MatrixFps() => new(ScheduleSpec.MatrixFps);

    [Theory]
    [MemberData(nameof(MatrixFps))]
    public void AFixedCadence_CutsTheClockIntoEqualFramesWithoutDrift(double fps)
    {
        // 2 s of trace: the k-th tick ends at round(k·10⁶/fps) µs, so the frame count is exact and nothing drifts.
        ulong end = WorldTimeline.Usec(2000);
        var ends = ScheduleSpec.FixedFps(fps).TickEnds(end).ToList();
        Assert.Equal((int)Math.Ceiling(2 * fps - 1e-9), ends.Count);
        ulong previous = TraceRunner.StartUsec;
        double nominal = 1_000_000.0 / fps;
        for (int k = 0; k < ends.Count; k++)
        {
            Assert.Equal(TraceRunner.StartUsec + (ulong)Math.Round((k + 1) * nominal), ends[k]);
            Assert.InRange(ends[k] - previous, (ulong)Math.Floor(nominal), (ulong)Math.Ceiling(nominal));
            previous = ends[k];
        }
    }

    [Fact]
    public void ZeroDeltaTicks_StallsAndIrregularDeltas_AreWhatTheScheduleSays()
    {
        ulong end = WorldTimeline.Usec(500);
        var zero = ScheduleSpec.FixedFps(100).WithZeroTicks(3).TickEnds(end).ToList();
        // Every third tick is followed by one that repeats its end: a zero-delta tick.
        Assert.Equal(50 + 16, zero.Count);
        for (int i = 0, ticks = 0; i < zero.Count; i++)
        {
            ticks++;
            if (ticks % 3 == 0) { Assert.Equal(zero[i], zero[i + 1]); i++; }
        }

        var stall = ScheduleSpec.FixedFps(60).WithStall(100, 5000).TickEnds(WorldTimeline.Usec(5300)).ToList();
        var deltas = stall.Zip(new[] { TraceRunner.StartUsec }.Concat(stall), (e, s) => e - s).ToList();
        Assert.Single(deltas, d => d == 5_000_000);
        int at = deltas.IndexOf(5_000_000UL);
        Assert.Equal(WorldTimeline.Usec(100.0), stall[at - 1]);   // ticks 1-6 end at 16.667 … 100 ms; the stall follows

        var a = ScheduleSpec.Irregular(7, 0.5, 40).TickEnds(end).ToList();
        var b = ScheduleSpec.Irregular(7, 0.5, 40).TickEnds(end).ToList();
        var c = ScheduleSpec.Irregular(8, 0.5, 40).TickEnds(end).ToList();
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        foreach (var d in a.Zip(new[] { TraceRunner.StartUsec }.Concat(a), (e, s) => e - s)) Assert.InRange(d, 500UL, 40_000UL);
    }

    [Fact]
    public void ATimeline_PutsEachOperationInTheTickWhoseWindowHoldsIt()
    {
        var world = new WorldBuilder("compile").Keyboard().User("P", true).Spec;
        var timeline = new WorldTimeline()
            .At(10).Key(Key.A, true).Key(Key.B, true)   // equal times keep the order they were added in
            .At(20).Key(Key.A, false)                     // exactly at a tick's end (50 fps): in that tick
            .At(20.001).Key(Key.B, false);                // 1 µs later: the next tick
        var trace = timeline.Compile(world, ScheduleSpec.FixedFps(50), tailMs: 0, tailTicks: 0);
        var lines = trace.Ops.Select(o => o.Kind == TraceOpKind.Tick ? $"tick {(o.At - TraceRunner.StartUsec) / 1000.0}" : $"{o.Name} {(o.Pressed ? "down" : "up")}").ToList();
        Assert.Equal(new[] { "A down", "B down", "A up", "tick 20", "B up", "tick 40" }, lines);
        // The deltas add up to the clock.
        Assert.Equal(0.04, trace.Ops.Where(o => o.Kind == TraceOpKind.Tick).Sum(o => o.Delta), 9);
    }

    // ------------------------------------------------------------------
    //  The invariants catch hand-made violations (no production code involved)
    // ------------------------------------------------------------------

    public static TheoryData<string> Violations() => new() { "started-twice", "orphan-end", "lost-press", "suppressed-by-lower", "fires-below-blocker", "foreign-user", "stale-publication", "not-finite" };

    [Theory]
    [MemberData(nameof(Violations))]
    public void AnInvariant_CatchesAHandMadeViolation(string violation)
    {
        var world = new WorldBuilder("violations").Keyboard().User("P1", window: true).Starts("low").Starts("high", 5)
            .Action("jump").Action("menu")
            .Context("low").Bind("jump", "key:space", "jump_key")
            .Context("high", 5, block: violation != "lost-press").Bind("menu", "key:escape", "menu_key")   // the press model leaves blocking worlds out
            .Spec;
        var checker = new WorldChecker(world, WorldInvariants.Standard());
        var log = new WorldLog();
        int seq = 0;
        void Add(WorldRecord r)
        {
            r.Seq = seq++;
            log.Records.Add(r);
            checker.OnRecord(r, log);
        }
        WorldRecord Ev(ActionEvents e, TriggerPhase phase, string user = "P1", float x = 1f, InputEndReason? reason = null) => new()
        {
            Kind = WorldRecordKind.Event, Tick = 1,
            Event = new EventRecord { Action = "jump", Event = e, Phase = phase, Kind = ActionValueKind.Digital, Value = new[] { x, 0f, 0f, 0f }, EventUser = user, Reason = reason, Device = "keyboard_mouse" },
        };
        WorldRecord Step(TriggerPhase phase, ActionEvents events, string firing = null, string suppressed = null) => new()
        {
            Kind = WorldRecordKind.Step, Tick = 1, StepKind = "Event",
            Actions = new() { new ActionStepRecord { Action = "jump", Phase = phase, Value = new[] { phase == TriggerPhase.Idle ? 0f : 1f, 0f, 0f, 0f }, Events = events, Firing = firing == null ? null : new() { firing }, Suppressed = suppressed == null ? null : new() { suppressed } } },
        };
        WorldRecord Pub(TriggerPhase phase, ActionEvents events, int started, int triggered, int presses, bool down, float x = 1f) => new()
        {
            Kind = WorldRecordKind.Publication, Tick = 1,
            Snapshots = new()
            {
                new SnapshotRecord { Action = "jump", Phase = phase, Kind = ActionValueKind.Digital, Value = new[] { x, 0f, 0f, 0f }, Events = events, Started = started, Triggered = triggered, Presses = presses, Down = down, Log = new[] { "Started", "Triggered" }.Take(started + triggered).ToList() },
                new SnapshotRecord { Action = "menu", Kind = ActionValueKind.Digital, Value = new float[4], Log = new() },
            },
        };
        var press = new WorldRecord { Kind = WorldRecordKind.Input, User = 0, Source = "key:space", InputValue = 1f, Device = "kb", OpKind = TraceOpKind.Key, Tick = 1 };
        string expectedId;
        switch (violation)
        {
            case "started-twice":
                Add(press); Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered, "low@0/key:space"));
                Add(Ev(ActionEvents.Started, TriggerPhase.Triggered)); Add(Ev(ActionEvents.Started, TriggerPhase.Triggered));
                expectedId = WorldInvariants.Ordering;
                break;
            case "orphan-end":
                Add(Ev(ActionEvents.Completed, TriggerPhase.Idle, reason: InputEndReason.Released));
                expectedId = WorldInvariants.Ordering;
                break;
            case "lost-press":
                Add(press); Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered, "low@0/key:space"));
                Add(Ev(ActionEvents.Started, TriggerPhase.Triggered)); Add(Ev(ActionEvents.Triggered, TriggerPhase.Triggered));
                Add(Pub(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered, 1, 1, presses: 0, down: false));
                expectedId = WorldInvariants.Presses;
                break;
            case "suppressed-by-lower":
                Add(Step(TriggerPhase.Idle, ActionEvents.None, suppressed: "high@5/key:escape: low"));
                expectedId = WorldInvariants.ContextOrder;
                break;
            case "fires-below-blocker":
                Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered, "low@0/key:space"));
                expectedId = WorldInvariants.Blocking;
                break;
            case "foreign-user":
                Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered));
                Add(Ev(ActionEvents.Started, TriggerPhase.Triggered, user: "P2"));
                expectedId = WorldInvariants.Identity;
                break;
            case "stale-publication":
                Add(press); Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered));
                Add(Ev(ActionEvents.Started, TriggerPhase.Triggered)); Add(Ev(ActionEvents.Triggered, TriggerPhase.Triggered));
                Add(Pub(TriggerPhase.Idle, ActionEvents.Started | ActionEvents.Triggered, 1, 1, presses: 1, down: true, x: 0f));
                expectedId = WorldInvariants.Publication;
                break;
            case "not-finite":
                Add(Step(TriggerPhase.Triggered, ActionEvents.Started | ActionEvents.Triggered));
                Add(Ev(ActionEvents.Started, TriggerPhase.Triggered, x: float.NaN));
                expectedId = WorldInvariants.Values;
                break;
            default: throw new ArgumentException(violation);
        }
        Assert.Contains(checker.Failures, f => f.Id == expectedId);
    }

    // ------------------------------------------------------------------
    //  Files: a failure replays from its trace alone
    // ------------------------------------------------------------------

    [Fact]
    public void AWorldTrace_ReplaysTheSameFromItsJson()
    {
        var trace = MixedTimeline().Compile(MixedWorld(), ScheduleSpec.Irregular(3, 1, 30), seed: 3);
        var json = trace.ToJson();
        var back = InputTrace.FromJson(json);
        Assert.Equal(json, back.ToJson());
        Assert.Equal(trace.World.Describe(), back.World.Describe());
        var first = WorldRunner.Run(trace);
        var second = WorldRunner.Run(back);
        Assert.Null(WorldChecks.Compare(WorldChecks.Determinism, "replay from JSON", first.Log, second.Log, "from JSON"));
    }

    /// <summary>Replays a saved world trace (<c>GEI_TRACE</c>: a trace.json a failure report saved) with every check.</summary>
    [Fact(Explicit = true)]
    public void ReplayWorldTraceFile()
    {
        string path = System.Environment.GetEnvironmentVariable("GEI_TRACE");
        Assert.False(string.IsNullOrEmpty(path), "set GEI_TRACE to a world trace.json");
        var trace = InputTrace.FromJson(File.ReadAllText(path));
        WorldChecks.Assert(trace, "replay-" + Path.GetFileNameWithoutExtension(Path.GetDirectoryName(path) ?? "trace"), PairedChecks.All, shrink: false);
    }

    /// <summary>The pinned world regressions (Harness/Regressions/World/*.json), with every check.</summary>
    public static TheoryData<string> PinnedWorldTraces()
    {
        var data = new TheoryData<string>();
        string dir = Path.Combine(TraceFiles.RegressionDir, "World");
        if (Directory.Exists(dir))
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal)) data.Add(Path.GetFileName(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(PinnedWorldTraces))]
    public void APinnedWorldRegression_StillHolds(string file)
    {
        var trace = InputTrace.FromJson(File.ReadAllText(Path.Combine(TraceFiles.RegressionDir, "World", file)));
        var failure = WorldChecks.CheckAll(trace, PairedChecks.Determinism);
        Assert.True(failure == null, failure == null ? null : WorldChecks.Report(trace, "pinned-" + Path.GetFileNameWithoutExtension(file), failure, t => WorldChecks.CheckAll(t, PairedChecks.Determinism), shrink: false));
    }

    // ------------------------------------------------------------------
    //  A mixed world: everything the builder offers at once
    // ------------------------------------------------------------------

    internal static WorldSpec MixedWorld(int fillers = 0)
    {
        var b = new WorldBuilder("mixed")
            .Keyboard().Mouse().Pad("pad0", 0).Pad("pad1", 1).BackendDevice("wheel0", "wheel", 0)
            .User("P1", window: true, "pad0").Starts("gameplay").Starts("menu", 10)
            .User("P2", window: false, "pad1", "wheel0").Starts("gameplay").Starts("vehicle", 5)
            .Action("move", ActionValueKind.Axis2D)
            .Action("jump")
            .Action("charge", triggers: new[] { WorldStages.Hold(0.12) })
            .Action("dash")
            .Action("combo")
            .Action("steer", ActionValueKind.Axis1D)
            .Action("throttle", ActionValueKind.Axis1D, consume: true)
            .Action("confirm", consume: true)
            .Action("aim", ActionValueKind.Axis2D, modifiers: new[] { WorldStages.Deadzone(0.2) })
            .Context("gameplay")
            .Bind("move", InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), "move_keys")
            .Bind("move", InputSource.ForJoyStick(JoyStickSide.Left), "move_stick")
            .Bind("jump", InputSource.ForKey(Key.Space), "jump_key")
            .Bind("jump", InputSource.ForJoyButton(JoyButton.A), "jump_pad")
            .Bind("charge", InputSource.ForMouseButton(MouseButton.Right), "charge_mouse")
            .Bind("charge", InputSource.ForJoyButton(JoyButton.X), "charge_pad")
            .Bind("dash", InputSource.ForKey(Key.Shift), "dash_key", conditions: new[] { WorldStages.Held("jump") })
            .Bind("combo", InputSource.ForKey(Key.E), "combo_seq", triggers: new[] { WorldStages.Sequence(0.3, "key:Q", "key:E") })
            .Bind("aim", InputSource.ForJoyStick(JoyStickSide.Right), "aim_stick")
            .Bind("throttle", "@wheel:throttle", "throttle_gameplay")
            .Context("menu", 10)
            .Bind("confirm", InputSource.ForKey(Key.Enter), "confirm_key")
            .Bind("confirm", InputSource.ForJoyButton(JoyButton.B), "confirm_pad")
            .Context("vehicle", 5, block: true)
            .Bind("steer", "@wheel:steering", "steer_wheel")
            .Bind("throttle", "@wheel:throttle", "throttle_vehicle")
            .Bind("jump", InputSource.ForJoyButton(JoyButton.A), "horn_pad");
        if (fillers > 0) b.Fillers(fillers, "gameplay");
        return b.Spec;
    }

    internal static WorldTimeline MixedTimeline() => new WorldTimeline()
        .At(0).Key(Key.W, true)
        .At(5).Axis(0, JoyAxis.LeftX, 0.6f).Control("wheel0", "steering", -0.4f)
        .At(12).Key(Key.Space, true).Button(1, JoyButton.A, true)
        .At(18).Key(Key.Shift, true)
        .At(25).Mouse(MouseButton.Right, true).Control("wheel0", "throttle", 0.9f)
        .At(31).Key(Key.Enter, true).Axis(0, JoyAxis.RightX, 0.1f)
        .At(40).Key(Key.Q, true).Rumble("wheel0", 0.5f, 0.8f, 0.2f, user: 1)
        .At(44).Key(Key.Q, false).Axis(0, JoyAxis.RightX, 0.7f)
        .At(52).Key(Key.E, true).Button(1, JoyButton.A, false)
        .At(60).Key(Key.E, false).Key(Key.Enter, false)
        .At(75).RemoveContext("vehicle", user: 1)
        .At(80).Key(Key.Shift, false).Control("wheel0", "throttle", 0.3f)
        .At(95).Key(Key.Space, false).SetPriority("menu", -1)
        .At(110).Key(Key.Enter, true)
        .At(160).Mouse(MouseButton.Right, false).Key(Key.Enter, false).Axis(0, JoyAxis.LeftX, 0f)
        .At(170).Key(Key.W, false).Control("wheel0", "steering", 0f).Control("wheel0", "throttle", 0f).Axis(0, JoyAxis.RightX, 0f);

    public static TheoryData<string> MixedCadences() => new() { "fps:30", "fps:144", "irregular:5", "zero:60", "stall:300" };

    [Theory]
    [MemberData(nameof(MixedCadences))]
    public void AMixedWorld_KeepsEveryInvariantAtEveryStep(string cadence)
        => WorldChecks.Assert(MixedTimeline().Compile(MixedWorld(), Scenario01MultiDeviceTests.Schedule(cadence)), "mixed-" + cadence.Replace(':', '-'),
            cadence == "fps:144" ? PairedChecks.All : PairedChecks.Determinism);

    [Fact]
    public void AMixedWorld_IsActuallyDriven()
    {
        // A harness that delivered nothing would pass every invariant: check that the input reached the actions.
        var run = WorldRunner.Run(MixedTimeline().Compile(MixedWorld(), ScheduleSpec.FixedFps(60)));
        Assert.True(run.First == null, run.First?.ToString());
        string Started(int user) => string.Join(" ", run.Log.OfKind(WorldRecordKind.Event).Where(r => r.User == user && r.Event.Event == ActionEvents.Started).Select(r => r.Event.Action).Distinct().OrderBy(a => a, StringComparer.Ordinal));
        Assert.Equal("aim charge combo confirm dash jump move", Started(0));
        Assert.Equal("jump steer throttle", Started(1));
        Assert.True(run.Log.OfKind(WorldRecordKind.Mutation).Any(r => r.What.Contains("Rumble: playing", StringComparison.Ordinal)), string.Join("\n", run.Log.OfKind(WorldRecordKind.Mutation).Select(r => r.ToString())));
        // A backend device's rumble reaches its backend (a synthetic pad cannot report vibration support through a
        // public API, so a pad's motors are never commanded in a world run: see Strategy/Harness.md).
        Assert.True(run.Log.OfKind(WorldRecordKind.Haptic).Any(r => r.User == 1 && r.What.Contains("rumble 0.5/0.8", StringComparison.Ordinal)), "haptics: " + string.Join("\n", run.Log.OfKind(WorldRecordKind.Haptic).Select(r => r.ToString())));
        Assert.Contains(run.Log.OfKind(WorldRecordKind.Step), r => r.Actions.Any(a => a.Suppressed != null));
        Assert.Contains(run.Log.OfKind(WorldRecordKind.Event), r => r.User == 1 && r.Event.Device != null && r.Event.Device.Contains("wheel", StringComparison.Ordinal));
    }
}
