using System.Globalization;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// The owner's Scenario 01, simultaneous multi-device input, as the proof of the world harness. One player on
/// keyboard, mouse and a pad: Move (W+D) 0–100 ms, Look (right stick) 10–110, Jump (Space) 20–50, Sprint (Shift)
/// 30–90, Fire (mouse) 40–80, Ability (pad A) 50–70. At every evaluation step and every publication the set of active
/// actions is the one an independent model of the timeline gives; actions are independent (no override or
/// suppression, a release never resets another action, each has its own value, phase, elapsed time and device); the
/// arrival order is kept; no event is lost or duplicated; there is no cap on active actions. Run with plain Down
/// triggers and with timed triggers (tap, hold), at the cadences of the timing matrix, and with 1 … 256 (and, opt-in,
/// 1024) unrelated extra actions, which must not change any of it, and with 1 … 256 more actions active at once.
/// </summary>
[Collection("Godot")]
public sealed class Scenario01MultiDeviceTests
{
    /// <summary>What an action of the scenario does: its input window and its trigger.</summary>
    internal sealed record Plan(string Action, double PressMs, double ReleaseMs, string Device, string Trigger, double Seconds);

    // Hold thresholds sit off every cadence grid (integer ms, 1/fps), so no step lands on one.
    internal static Plan[] Plans(bool timed, int active = 0) => BasePlans(timed).Concat(ActivePlans(active)).ToArray();

    /// <summary>
    /// <paramref name="count"/> synthetic actions, each on its own control of a synthetic backend device, pressed one
    /// after another over 0.5–60.5 ms and released over 120.5–180.5 ms: all of them are active together from the last
    /// press to the first release. Spread so that no tick at 60 fps holds more than 128 changes (the step budget is a
    /// separate limit, not an active-action limit).
    /// </summary>
    internal static Plan[] ActivePlans(int count) => Enumerable.Range(0, count)
        .Select(i => new Plan(string.Create(CultureInfo.InvariantCulture, $"syn_{i:D4}"), 0.5 + Math.Round(i * 60.0 / count, 3), 120.5 + Math.Round(i * 60.0 / count, 3), "synth0", "down", 0))
        .ToArray();

    private static Plan[] BasePlans(bool timed) => new[]
    {
        new Plan("move", 0, 100, "kbm", "down", 0),
        new Plan("look", 10, 110, "pad0", "down", 0),
        new Plan("jump", 20, 50, "kbm", timed ? "tap" : "down", 0.1),
        new Plan("sprint", 30, 90, "kbm", timed ? "hold" : "down", 0.0455),
        new Plan("fire", 40, 80, "kbm", timed ? "hold" : "down", 0.0255),
        new Plan("ability", 50, 70, "pad0", timed ? "tap" : "down", 0.1),
    };

    internal static WorldSpec World(bool timed, int fillers = 0, WorldIntake intake = WorldIntake.Godot, int active = 0)
    {
        StageSpec[] Trigger(string action)
        {
            var plan = Plans(timed).First(p => p.Action == action);
            return plan.Trigger switch
            {
                "tap" => new[] { WorldStages.Tap(plan.Seconds) },
                "hold" => new[] { WorldStages.Hold(plan.Seconds) },
                _ => null,
            };
        }

        var b = new WorldBuilder(timed ? "scenario01-timed" : "scenario01", intake)
            .Keyboard().Mouse().Pad("pad0", 0)
            .User("P1", window: true, "pad0").Starts("gameplay")
            .Action("move", ActionValueKind.Axis2D)
            .Action("look", ActionValueKind.Axis2D)
            .Action("jump").Action("sprint").Action("fire").Action("ability")
            .Context("gameplay")
            .Bind("move", InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), "move_keys")
            .Bind("look", InputSource.ForJoyStick(JoyStickSide.Right), "look_stick")
            .Bind("jump", InputSource.ForKey(Key.Space), "jump_key", Trigger("jump"))
            .Bind("sprint", InputSource.ForKey(Key.Shift), "sprint_key", Trigger("sprint"))
            .Bind("fire", InputSource.ForMouseButton(MouseButton.Left), "fire_mouse", Trigger("fire"))
            .Bind("ability", InputSource.ForJoyButton(JoyButton.A), "ability_pad", Trigger("ability"));
        if (fillers > 0) b.Fillers(fillers, "gameplay");
        if (active > 0)
        {
            b.BackendDevice("synth0", "synth", 0);
            b.Spec.Users[0].Devices.Add("synth0");
            foreach (var plan in ActivePlans(active))
            {
                b.Action(plan.Action);
                b.Spec.Contexts[0].Bindings.Add(new BindingSpec { Id = plan.Action, Action = plan.Action, Source = "@synth:" + plan.Action });
            }
        }
        return b.Spec;
    }

    internal static WorldTimeline Timeline(int active = 0)
    {
        var timeline = BaseTimeline();
        foreach (var plan in ActivePlans(active))
            timeline.At(plan.PressMs).Control("synth0", plan.Action, 1f).At(plan.ReleaseMs).Control("synth0", plan.Action, 0f);
        return timeline;
    }

    private static WorldTimeline BaseTimeline() => new WorldTimeline()
        .At(0).Key(Key.W, true).Key(Key.D, true)
        .At(10).Axis(0, JoyAxis.RightX, 0.8f)
        .At(20).Key(Key.Space, true)
        .At(30).Key(Key.Shift, true)
        .At(40).Mouse(MouseButton.Left, true)
        .At(50).Key(Key.Space, false).Button(0, JoyButton.A, true)
        .At(70).Button(0, JoyButton.A, false)
        .At(80).Mouse(MouseButton.Left, false)
        .At(90).Key(Key.Shift, false)
        .At(100).Key(Key.W, false).Key(Key.D, false)
        .At(110).Axis(0, JoyAxis.RightX, 0f);

    public static TheoryData<string> Cadences()
    {
        var data = new TheoryData<string>();
        foreach (double fps in ScheduleSpec.MatrixFps) data.Add(string.Create(CultureInfo.InvariantCulture, $"fps:{fps}"));
        data.Add("irregular:1");
        data.Add("irregular:2");
        data.Add("zero:60");
        data.Add("stall:100");
        data.Add("stall:5000");
        return data;
    }

    internal static ScheduleSpec Schedule(string name)
    {
        var parts = name.Split(':');
        double n = double.Parse(parts[1], CultureInfo.InvariantCulture);
        return parts[0] switch
        {
            "fps" => ScheduleSpec.FixedFps(n),
            "irregular" => ScheduleSpec.Irregular((int)n, 0.5, 40),
            "zero" => ScheduleSpec.FixedFps(n).WithZeroTicks(2),
            "stall" => ScheduleSpec.FixedFps(60).WithStall(25, n),
            _ => throw new ArgumentException(name),
        };
    }

    // ------------------------------------------------------------------
    //  The scenario at every cadence, with plain and timed triggers
    // ------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Cadences))]
    public void DownTriggers_ExpectedActiveSetAtEveryStep(string cadence)
        => WorldChecks.Assert(Timeline().Compile(World(timed: false), Schedule(cadence)), "scenario01-" + cadence.Replace(':', '-'),
            cadence == "fps:60" ? PairedChecks.All : PairedChecks.None, () => new IWorldInvariant[] { new Scenario01Oracle(Plans(false)) });

    [Theory]
    [MemberData(nameof(Cadences))]
    public void TimedTriggers_ExpectedPhasesAtEveryStep(string cadence)
        => WorldChecks.Assert(Timeline().Compile(World(timed: true), Schedule(cadence)), "scenario01-timed-" + cadence.Replace(':', '-'),
            cadence == "fps:60" ? PairedChecks.All : PairedChecks.None, () => new IWorldInvariant[] { new Scenario01Oracle(Plans(true)) });

    /// <summary>
    /// INV-TIME-4: the same timestamped trace gives the same logical outcome at every cadence. Per action: the same
    /// events in the same order (repeats of a steady event collapsed: how many frames a held action spans is the one
    /// documented difference), the same phases, end reasons and devices. The values the events carry are compared by
    /// the opt-in SuspectedBugs/HarnessSuspectedBugTests.TheEventValues_AreTheSameAtEveryCadence: at 15 fps Move's
    /// diagonal is never dispatched (the release frame drops its steady Triggered, as in PublishedEvents_AreTheDispatchedEvents).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEventSequence_IsTheSameAtEveryCadence(bool timed) => CheckCadences(timed, values: false);

    internal static void CheckCadences(bool timed, bool values)
    {
        var reference = Logical(WorldRunner.Run(Timeline().Compile(World(timed), ScheduleSpec.FixedFps(60))).Log, values);
        foreach (var row in Cadences())
        {
            string cadence = row.Data;
            var run = WorldRunner.Run(Timeline().Compile(World(timed), Schedule(cadence)));
            Assert.True(run.First == null, run.First?.ToString());
            var actual = Logical(run.Log, values);
            foreach (var plan in Plans(timed))
                Assert.True(reference[plan.Action].SequenceEqual(actual[plan.Action]),
                    $"[INV-TIME-4] {plan.Action} at {cadence}:\n  expected (60 fps): {string.Join(" | ", reference[plan.Action])}\n  actual:            {string.Join(" | ", actual[plan.Action])}");
        }
    }

    private static Dictionary<string, List<string>> Logical(WorldLog log, bool values)
    {
        var result = new Dictionary<string, List<string>>();
        foreach (var r in log.OfKind(WorldRecordKind.Event))
        {
            var e = r.Event;
            if (!result.TryGetValue(e.Action, out var list)) result[e.Action] = list = new();
            string line = string.Create(CultureInfo.InvariantCulture, $"{e.Event} {e.Phase}{(values ? " " + WorldFormat.Value(e.Value) : "")} {e.Reason} {e.Device}");
            if (list.Count == 0 || list[^1] != line || e.Event is not (ActionEvents.Triggered or ActionEvents.Ongoing)) list.Add(line);
        }
        return result;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HostFeedIntake_MatchesGodotIntake(bool timed)
    {
        // The two intakes deliver the same events at the same times: the records of every action must agree.
        var schedule = ScheduleSpec.FixedFps(60);
        var godot = WorldRunner.Run(Timeline().Compile(World(timed), schedule));
        var feed = WorldRunner.Run(Timeline().Compile(World(timed, intake: WorldIntake.HostFeed), schedule), WorldInvariants.With(new Scenario01Oracle(Plans(timed))));
        Assert.True(godot.First == null, godot.First?.ToString());
        Assert.True(feed.First == null, feed.First?.ToString());
        foreach (var plan in Plans(timed))
            Assert.Equal(godot.Log.Projection(0, plan.Action), feed.Log.Projection(0, plan.Action));
    }

    // ------------------------------------------------------------------
    //  At scale: 1, 2, 4 … 256 and 1024 unrelated actions; 1 … 256 active ones
    // ------------------------------------------------------------------

    public static TheoryData<int, bool> Scales()
    {
        var data = new TheoryData<int, bool>();
        foreach (int n in new[] { 1, 2, 4, 8, 16, 32, 64, 128, 256 })
        {
            data.Add(n, false);
            data.Add(n, true);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void WithExtraActions_NothingChanges(int fillers, bool timed) => CheckScale(fillers, timed);

    /// <summary>
    /// INV-IND-3: no cap on active actions. Scenario 01 with 1 … 256 more actions active at once (each from its own
    /// synthetic backend control): the oracle checks every one of them, at every step, and the six original actions
    /// must not change at all.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scales))]
    public void WithManyActiveActions_AllAreActiveTogether(int active, bool timed)
    {
        var schedule = ScheduleSpec.FixedFps(60);
        var trace = Timeline(active).Compile(World(timed, active: active), schedule);
        // The same trace without the synthetic actions' input (same ticks, same world).
        var baseline = WorldRunner.Run(trace.Where((op, _) => op.Kind != TraceOpKind.BackendControl));
        var run = WorldRunner.Run(trace, WorldInvariants.With(new Scenario01Oracle(Plans(timed, active))));
        if (run.First != null) Assert.Fail(WorldChecks.Report(trace, $"scenario01-active{active}", run.First, t => WorldRunner.Run(t, WorldInvariants.With(new Scenario01Oracle(Plans(timed, active)))).First, shrink: false));
        // At 100 ms every synthetic action is active.
        var at100 = run.Log.OfKind(WorldRecordKind.Publication).First(r => r.Clock >= WorldTimeline.Usec(100));
        Assert.Equal(active, at100.Snapshots.Count(s => s.Action.StartsWith("syn_", StringComparison.Ordinal) && s.Phase == TriggerPhase.Triggered));
        foreach (var plan in Plans(timed))
        {
            var expected = baseline.Log.Projection(0, plan.Action);
            var actual = run.Log.Projection(0, plan.Action);
            int i = Enumerable.Range(0, Math.Max(expected.Count, actual.Count)).FirstOrDefault(k => k >= expected.Count || k >= actual.Count || expected[k] != actual[k], -1);
            if (i >= 0) Assert.Fail($"[INV-IND-2] with {active} active actions, {plan.Action} changed at its record {i}:\n  expected: {(i < expected.Count ? expected[i] : "(nothing)")}\n  actual:   {(i < actual.Count ? actual[i] : "(nothing)")}");
        }
    }

    /// <summary>
    /// 1024 extra actions (or the count in <c>GEI_SCENARIO01_FILLERS</c>). In the default run: it costs about a second.
    /// (Active actions stop at 256 in <see cref="WithManyActiveActions_AllAreActiveTogether"/>: 1024 presses spread
    /// over 60 ms put more than 128 changes in one 60 fps tick, which the step budget defers by design.)
    /// </summary>
    [Fact]
    public void WithManyExtraActions_NothingChanges()
    {
        int n = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_SCENARIO01_FILLERS"), out int v) ? v : 1024;
        CheckScale(n, timed: false);
        CheckScale(n, timed: true);
    }

    private static void CheckScale(int fillers, bool timed)
    {
        var schedule = ScheduleSpec.FixedFps(60);
        var baseline = WorldRunner.Run(Timeline().Compile(World(timed), schedule));
        Assert.True(baseline.First == null, baseline.First?.ToString());
        var trace = Timeline().Compile(World(timed, fillers), schedule);
        var scaled = WorldRunner.Run(trace, WorldInvariants.With(new Scenario01Oracle(Plans(timed))));
        if (scaled.First != null) Assert.Fail(WorldChecks.Report(trace, $"scenario01-scale{fillers}", scaled.First, t => WorldRunner.Run(t, WorldInvariants.With(new Scenario01Oracle(Plans(timed)))).First, shrink: false));
        foreach (var plan in Plans(timed))
        {
            var expected = baseline.Log.Projection(0, plan.Action);
            var actual = scaled.Log.Projection(0, plan.Action);
            int i = Enumerable.Range(0, Math.Max(expected.Count, actual.Count)).FirstOrDefault(k => k >= expected.Count || k >= actual.Count || expected[k] != actual[k], -1);
            if (i >= 0) Assert.Fail($"[{WorldChecks.ActionIndependence}] with {fillers} extra actions, {plan.Action} changed at its record {i}:\n  expected: {(i < expected.Count ? expected[i] : "(nothing)")}\n  actual:   {(i < actual.Count ? actual[i] : "(nothing)")}");
        }
    }
}

/// <summary>
/// Scenario 01's own invariant (an independent model of the timeline, no production code): at every step and every
/// publication each action's phase is the one its input window and trigger give at that moment; each action starts
/// and ends exactly once, in arrival order, ends as released, with an elapsed time equal to how long its input was
/// held, from its own device, and with its own value.
/// </summary>
internal sealed class Scenario01Oracle : IWorldInvariant
{
    public const string ActiveSet = "S01-ACTIVE";

    // Steps fall exactly on event times, up to the µs rounding of the trace clock.
    private const double TimeTolerance = 2e-6;

    private readonly Scenario01MultiDeviceTests.Plan[] _plans;
    private ulong _tickStart = TraceRunner.StartUsec;
    private readonly List<string> _starts = new(), _ends = new();
    private readonly Dictionary<string, string> _devices = new();
    private readonly Dictionary<string, float[]> _values = new();

    public Scenario01Oracle(Scenario01MultiDeviceTests.Plan[] plans) => _plans = plans;

    public string Id => ActiveSet;
    public string Title => "Scenario 01: the expected phase of every action at every step";

    private static double Seconds(double ms) => ms / 1000.0;

    /// <summary>
    /// The phases an action may have at time <paramref name="t"/> (seconds from the start). <paramref name="applied"/>:
    /// whether a change exactly at <paramref name="t"/> is already applied (null: either).
    /// </summary>
    private static HashSet<TriggerPhase> Expected(Scenario01MultiDeviceTests.Plan plan, double t, bool? applied, bool inReleaseTick)
    {
        var result = new HashSet<TriggerPhase>();
        foreach (bool after in applied is { } a ? new[] { a } : new[] { false, true })
        {
            double p = Seconds(plan.PressMs), r = Seconds(plan.ReleaseMs);
            bool pressed = Math.Abs(t - p) <= TimeTolerance ? after : t > p;
            bool released = Math.Abs(t - r) <= TimeTolerance ? after : t > r;
            bool held = pressed && !released;
            switch (plan.Trigger)
            {
                case "down":
                    result.Add(held ? TriggerPhase.Triggered : TriggerPhase.Idle);
                    break;
                case "hold":
                    double crossing = p + plan.Seconds;
                    if (!held) result.Add(TriggerPhase.Idle);
                    else if (Math.Abs(t - crossing) <= TimeTolerance) { result.Add(TriggerPhase.Ongoing); result.Add(TriggerPhase.Triggered); }
                    else result.Add(t > crossing ? TriggerPhase.Triggered : TriggerPhase.Ongoing);
                    break;
                case "tap":
                    // Ongoing while held within the tap time; released within it: triggered at the release
                    // (docs/triggers.md), and as a one-shot it stays triggered to the frame's end (EVT-9); idle after.
                    if (held) result.Add(TriggerPhase.Ongoing);
                    else if (!pressed) result.Add(TriggerPhase.Idle);
                    else result.Add(inReleaseTick ? TriggerPhase.Triggered : TriggerPhase.Idle);
                    break;
            }
        }
        return result;
    }

    /// <summary>Whether <paramref name="plan"/>'s press arrives at the same time as an earlier change of another action's input.</summary>
    private bool PressSharesAStep(Scenario01MultiDeviceTests.Plan plan)
    {
        int index = Array.IndexOf(_plans, plan);
        return _plans.Any(o => o != plan && (o.ReleaseMs == plan.PressMs || (o.PressMs == plan.PressMs && Array.IndexOf(_plans, o) < index)));
    }

    // Whether a tap released at r is in the tick (start, end]: then it reads triggered to the frame's end (EVT-9).
    private static bool InReleaseTick(Scenario01MultiDeviceTests.Plan plan, double tickStart) => Seconds(plan.ReleaseMs) - tickStart > TimeTolerance;

    public void OnRecord(WorldRecord r, WorldCheckContext c)
    {
        double tickStart = (_tickStart - TraceRunner.StartUsec) / 1_000_000.0;
        switch (r.Kind)
        {
            case WorldRecordKind.Step:
            {
                double t = tickStart + r.TimeInTick;
                bool? applied = r.StepKind switch { "BeforeEvent" => false, "Frame" => true, _ => null };
                foreach (var plan in _plans)
                {
                    // An action's time passes only when a step evaluates it (EVT-8): an action a step leaves alone keeps
                    // the state of its last evaluation. Plain Down actions change only at their own input, so their
                    // carried phase is checked at every step; timed ones where a step evaluates them (every Frame step
                    // evaluates every action).
                    bool evaluated = r.Actions.Any(a => a.Action == plan.Action);
                    if (plan.Trigger != "down" && !evaluated) continue;
                    var phase = c.PhaseOf(r.User, plan.Action);
                    var allowed = Expected(plan, t, applied, InReleaseTick(plan, tickStart));
                    if (!allowed.Contains(phase))
                        c.Fail(this, r, $"{plan.Action} at {t * 1000:0.###} ms ({r.StepKind} step{(evaluated ? "" : ", not evaluated")}): {phase}",
                            $"{string.Join(" or ", allowed)} (input {plan.PressMs}-{plan.ReleaseMs} ms, {plan.Trigger}{(plan.Seconds > 0 ? " " + plan.Seconds + " s" : "")}); active set {ActiveSetAt(t, applied, tickStart)}",
                            $"{phase}; active set {Active(c, r.User)}", $"{plan.Action}/step");
                }
                break;
            }
            case WorldRecordKind.Publication:
            {
                double t = (r.Clock - TraceRunner.StartUsec) / 1_000_000.0;
                foreach (var plan in _plans)
                {
                    var s = r.Snapshots.Find(x => x.Action == plan.Action);
                    var allowed = Expected(plan, t, applied: true, InReleaseTick(plan, tickStart));
                    if (!allowed.Contains(s.Phase))
                        c.Fail(this, r, $"{plan.Action} published {s.Phase} at {t * 1000:0.###} ms", string.Join(" or ", allowed), s.ToString(), $"{plan.Action}/published");
                }
                _tickStart = r.Clock;
                break;
            }
            case WorldRecordKind.Event:
                OnEvent(r, c);
                break;
        }
    }

    private void OnEvent(WorldRecord r, WorldCheckContext c)
    {
        var e = r.Event;
        var plan = _plans.FirstOrDefault(p => p.Action == e.Action);
        if (plan == null) return;
        if (e.Event == ActionEvents.Started) _starts.Add(e.Action);
        if (e.Event == ActionEvents.Canceled)
            c.Fail(this, r, $"{e.Action} was canceled", "Completed (every input is released, nothing is taken away)", e.ToString(), $"{e.Action}/canceled");
        // The event that answers the release: Completed for Down and Hold, Triggered for a tap (it then stays triggered
        // to the frame's end and completes in a later frame, EVT-9).
        bool answersRelease = plan.Trigger == "tap" ? e.Event == ActionEvents.Triggered : e.Event == ActionEvents.Completed;
        if (answersRelease)
        {
            _ends.Add(e.Action);
            // Time is split at each change (docs/timing.md; EVT-8): at the release the elapsed time is how long the input was held.
            double held = Seconds(plan.ReleaseMs - plan.PressMs);
            if (Math.Abs(e.Elapsed - held) > 1e-5)
                c.Fail(PressSharesAStep(plan) ? WorldInvariants.Named(WorldInvariants.SharedStepElapsed, "a press sharing a step counts its time from the press") : this, r,
                    $"{e.Action} {e.Event} with elapsed {e.Elapsed * 1000:0.######} ms", $"{held * 1000:0.###} ms (held {plan.PressMs}-{plan.ReleaseMs} ms)", $"{e.Elapsed * 1000:0.######} ms", $"{e.Action}/elapsed", e.Action);
        }
        // Provenance: an action's events name its own device; actions on one device name the same, on two devices different ones.
        if (e.Device != null)
        {
            if (_devices.TryGetValue(e.Action, out var seen) && seen != e.Device)
                c.Fail(this, r, $"{e.Action}'s events name two devices", seen, e.Device, $"{e.Action}/device");
            _devices[e.Action] = e.Device;
            foreach (var other in _plans)
                if (_devices.TryGetValue(other.Action, out var od) && (other.Device == plan.Device) != (od == e.Device))
                    c.Fail(this, r, $"{e.Action} ({plan.Device}) and {other.Action} ({other.Device}) name {(od == e.Device ? "the same" : "different")} devices", other.Device == plan.Device ? "the same device" : "different devices", $"{e.Device} / {od}", $"{e.Action}/{other.Action}/device");
        }
        else c.Fail(this, r, $"{e.Action} {e.Event} names no device", plan.Device, "(none)", $"{e.Action}/nodevice");
        // Each action has its own value: Down and Hold actions read 1 while triggered, Look reads the stick, Move its
        // keys, and none of them changes while only other actions' input changes.
        if (e.Event != ActionEvents.Triggered) return;
        if (plan.Action == "look" && (Math.Abs(e.Value[0] - 0.8f) > 1e-6 || e.Value[1] != 0f))
            c.Fail(this, r, $"look reads {WorldFormat.Value(e.Value)}", "(0.8, 0) from the right stick", WorldFormat.Value(e.Value), "look/value");
        if (plan.Action is not ("look" or "move") && plan.Trigger != "tap" && e.Value[0] != 1f)
            c.Fail(this, r, $"{e.Action} reads {WorldFormat.Value(e.Value)}", "1", WorldFormat.Value(e.Value), $"{e.Action}/value");
        if (plan.Action == "move" && e.Timestamp > Seconds(plan.PressMs) + 1.0 + TimeTolerance)
        {
            // After both W and D (both at 0 ms) and before their release.
            if (_values.TryGetValue("move", out var first) && !first.SequenceEqual(e.Value))
                c.Fail(this, r, $"move changed to {WorldFormat.Value(e.Value)} while only other input changed", WorldFormat.Value(first), WorldFormat.Value(e.Value), "move/value");
            if (!_values.ContainsKey("move"))
            {
                if (e.Value[0] == 0f || e.Value[1] == 0f) c.Fail(this, r, "move with W and D held is not diagonal", "both components non-zero", WorldFormat.Value(e.Value), "move/diagonal");
                _values["move"] = e.Value;
            }
        }
    }

    public void OnEnd(WorldCheckContext c)
    {
        // Exactly one start and one release answer per action, both in arrival order (ties: the order the changes arrived in).
        var startOrder = _plans.OrderBy(p => p.PressMs).Select(p => p.Action).ToList();
        if (!_starts.SequenceEqual(startOrder))
            c.Fail(this, null, "actions did not start once each, in arrival order", string.Join(", ", startOrder), string.Join(", ", _starts), "start order");
        var endOrder = _plans.OrderBy(p => p.ReleaseMs).ThenBy(p => p.PressMs).Select(p => p.Action).ToList();
        if (!_ends.SequenceEqual(endOrder))
            c.Fail(this, null, "actions did not answer their release once each, in release order", string.Join(", ", endOrder), string.Join(", ", _ends), "end order");
    }

    private string ActiveSetAt(double t, bool? applied, double tickStart)
        => "{" + string.Join(", ", _plans.Where(p => !Expected(p, t, applied, InReleaseTick(p, tickStart)).SetEquals(new[] { TriggerPhase.Idle })).Select(p => p.Action)) + "}";

    private string Active(WorldCheckContext c, int user)
        => "{" + string.Join(", ", _plans.Where(p => c.PhaseOf(user, p.Action) != TriggerPhase.Idle).Select(p => p.Action)) + "}";
}
