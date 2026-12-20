using System.Diagnostics;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// RTV-7: latency in ticks and time (architecture.md §7.3), measured on the current runtime.
/// <list type="bullet">
/// <item><b>First eligible update</b>: events go through Godot's own input path (<c>Input.ParseInputEvent</c>) and
/// real engine frames run; a consumer node reads a user of the autoload in its process or physics callback. An event
/// admitted before a frame is readable in that frame; one that arrives after the autoload ticked is readable in the next.</item>
/// <item><b>Intra-tick order and timers</b>: timestamped edges at equal times and at known offsets inside long frames, with
/// event timing on and off.</item>
/// <item><b>Wall-clock cost</b> (opt-in, <see cref="Latency_WallClock"/>): intake, evaluation and dispatch, and frame
/// publication timed apart over idle, steady, burst and context-churn workloads.</item>
/// </list>
/// </summary>
[Collection("Godot")]
public sealed class LatencyTests(EngineFixture fixture)
{
    // ------------------------------------------------------------------
    //  First eligible update, through real frames
    // ------------------------------------------------------------------

    /// <summary>
    /// A node that reads the probe in its callbacks, after the autoload (which processes first). It is GDScript, made at
    /// run time: the test assembly is built without Godot's source generators, so a C# node of its own would never be
    /// called back. It reads through the user's script methods, as a GDScript game does.
    /// </summary>
    private sealed class Consumer
    {
        private const string Source = """
            extends Node
            var frame := 0
            var physics_step := 0
            var seen_in_process := -1
            var seen_in_physics := -1
            var press_late := false
            var pressed_at := -1
            var tick_manually := false
            var user: Object

            func _process(delta: float) -> void:
                frame += 1
                if tick_manually:
                    EnhancedInput.tick(delta)
                if seen_in_process < 0 and user.is_triggered("latency_probe") and user.was_pressed("latency_probe"):
                    seen_in_process = frame
                if press_late and pressed_at < 0:
                    pressed_at = frame
                    var key := InputEventKey.new()
                    key.physical_keycode = KEY_F12
                    key.pressed = true
                    Input.parse_input_event(key)

            func _physics_process(_delta: float) -> void:
                physics_step += 1
                if seen_in_physics < 0 and user.physics.was_pressed("latency_probe"):
                    seen_in_physics = physics_step
            """;

        public readonly Node Node;

        public Consumer()
        {
            var script = new GDScript { SourceCode = Source };
            var error = script.Reload();
            if (error != Error.Ok) throw new InvalidOperationException($"the consumer script does not compile: {error}");
            Node = new Node();
            Node.SetScript(script);
        }

        public int Frame => Node.Get("frame").AsInt32();
        public int PhysicsStep => Node.Get("physics_step").AsInt32();
        public int SeenInProcess { get => Node.Get("seen_in_process").AsInt32(); set => Node.Set("seen_in_process", value); }
        public int SeenInPhysics { get => Node.Get("seen_in_physics").AsInt32(); set => Node.Set("seen_in_physics", value); }
        public bool PressLate { set => Node.Set("press_late", value); }
        public int PressedAt => Node.Get("pressed_at").AsInt32();
        public bool TickManually { set => Node.Set("tick_manually", value); }
        public InputUser User { set => Node.Set("user", value); }
    }

    private sealed class Probe : IDisposable
    {
        private readonly EngineFixture _fixture;
        private readonly EnhancedInputMappingContext _context;
        public readonly Consumer Consumer;
        public readonly InputUser User;

        public Probe(EngineFixture fixture)
        {
            _fixture = fixture;
            var action = Make.Action("latency_probe");
            _context = Make.Context("latency_probe", Make.Bind(action, Godot.Key.F12));
            // The consumer first: if its script fails to compile, nothing is left on the shared autoload.
            Consumer = new Consumer();
            User = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(fixture.Tree.Root));
            _ = User.Physics;   // the physics view exists before the first press
            User.PushContext(_context, 1000);
            Consumer.User = User;
            fixture.Tree.Root.AddChild(Consumer.Node);
            Frame();
        }

        public void Frame(double seconds = 1.0 / 60.0) => _fixture.Frame(seconds);

        public static void Key(Godot.Key key, bool pressed) => Input.ParseInputEvent(Rig.KeyEvent(key, pressed));

        public void Reset()
        {
            Key(Godot.Key.F12, false);
            Frame();
            Frame();
            Consumer.SeenInProcess = Consumer.SeenInPhysics = -1;
        }

        public void Dispose()
        {
            Key(Godot.Key.F12, false);
            Frame();
            Consumer.Node.GetParent()?.RemoveChild(Consumer.Node);
            Consumer.Node.Free();
            User.Close();
        }
    }

    [Fact]
    public void AnEventBeforeAFrame_IsReadableInThatFramesProcessAndPhysics()
    {
        Assert.NotNull(EnhancedInput.Instance);
        using var probe = new Probe(fixture);
        for (int trial = 0; trial < 20; trial++)
        {
            probe.Reset();
            int frame = probe.Consumer.Frame + 1, step = probe.Consumer.PhysicsStep + 1;
            Probe.Key(Key.F12, true);
            probe.Frame();
            Assert.Equal(frame, probe.Consumer.SeenInProcess);
            Assert.Equal(step, probe.Consumer.SeenInPhysics);
        }
    }

    [Fact]
    public void AnEventAfterTheAutoloadTicked_IsReadableInTheNextFrame()
    {
        using var probe = new Probe(fixture);
        probe.Reset();
        probe.Consumer.PressLate = true;   // pressed in the consumer's process, after the autoload's tick: past the cutoff
        probe.Frame();
        int pressedAt = probe.Consumer.PressedAt;
        Assert.True(pressedAt > 0);
        Assert.Equal(-1, probe.Consumer.SeenInProcess);
        probe.Frame();
        Assert.Equal(pressedAt + 1, probe.Consumer.SeenInProcess);
    }

    [Fact]
    public void ManualTicking_BeforeReading_SeesTheEventInTheSameFrame()
    {
        var system = EnhancedInput.Instance;
        var mode = system.TickMode;
        using var probe = new Probe(fixture);
        try
        {
            system.TickMode = TickMode.Manual;
            probe.Consumer.TickManually = true;
            probe.Reset();
            int frame = probe.Consumer.Frame + 1;
            Probe.Key(Key.F12, true);
            probe.Frame();
            Assert.Equal(frame, probe.Consumer.SeenInProcess);
        }
        finally
        {
            probe.Consumer.TickManually = false;
            system.TickMode = mode;
        }
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(InputPlayer.MaxStepsPerTick + 10, false)]
    public void AProbeBehindABurst_IsReadableInTheSameFrame_UpToTheStepLimit(int burst, bool sameFrame)
    {
        using var probe = new Probe(fixture);
        probe.Reset();
        int frame = probe.Consumer.Frame + 1;
        for (int i = 0; i < burst; i++) Probe.Key((i & 1) == 0 ? Key.F9 : Key.F10, (i & 2) == 0);
        Probe.Key(Key.F9, false);
        Probe.Key(Key.F10, false);
        Probe.Key(Key.F12, true);
        probe.Frame();
        probe.Frame();
        // Past the limit the rest of the queue waits for the next tick (documented overflow): one frame late, never lost.
        Assert.Equal(sameFrame ? frame : frame + 1, probe.Consumer.SeenInProcess);
    }

    // ------------------------------------------------------------------
    //  Intra-tick order and timers, on a virtual clock
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EdgesInsideALongFrame_AreSeenInOrder_WithTheTimeBetweenThem(bool eventTimes)
    {
        ulong now = 1_000_000;
        var hold = Make.Action("hold");
        var press = Make.Action("press");
        var log = new List<(string Action, ActionEvents Event, double Elapsed, double At)>();
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(hold, Key.H, new HoldTrigger { HoldSeconds = 0.1f }),
            Make.Bind(press, Key.P)));
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = eventTimes;
        rig.Player.ActionEventRaised += e => log.Add((e.Action.Name, e.Event, e.ElapsedSeconds, rig.Player.InputTime));
        rig.Tick(1, 0.0);

        // One 250 ms frame: H down at 20 ms, P down and up together at 50 ms, H up at 180 ms.
        now += 20_000; rig.Press(Key.H);
        now += 30_000; rig.Press(Key.P).Release(Key.P);
        now += 130_000; rig.Release(Key.H);
        now += 70_000;
        rig.Tick(1, 0.25);

        var holdEvents = log.Where(l => l.Action == "hold").ToList();
        var pressEvents = log.Where(l => l.Action == "press").ToList();
        if (eventTimes)
        {
            // The press and release at equal times are two steps at 50 ms, in arrival order.
            Assert.Equal(new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed }, pressEvents.Select(p => p.Event));
            Assert.All(pressEvents, p => Assert.Equal(0.05, p.At, 6));
            // The hold went down at 20 ms, triggered once 100 ms had passed (by the release step at 180 ms) and completed there.
            Assert.Equal(ActionEvents.Started, holdEvents[0].Event);
            Assert.Equal(0.02, holdEvents[0].At, 6);
            var completed = holdEvents.Single(h => h.Event == ActionEvents.Completed);
            Assert.Equal(0.18, completed.At, 6);
            Assert.Equal(0.16, completed.Elapsed, 6);
            // Not before 100 ms had passed since the press at 20 ms, and not after the release at 180 ms.
            var triggered = holdEvents.Single(h => h.Event == ActionEvents.Triggered);
            Assert.InRange(triggered.At, 0.12 - 1e-9, 0.18 + 1e-9);
            Assert.True(triggered.Elapsed >= 0.1 - 1e-9, $"triggered after {triggered.Elapsed} s held");
        }
        else
        {
            // Without event times every change counts as arriving at the frame's start: still one step each, in order.
            Assert.Equal(new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed }, pressEvents.Select(p => p.Event));
            Assert.All(log, l => Assert.Equal(0.0, l.At, 6));
            Assert.DoesNotContain(holdEvents, h => h.Event == ActionEvents.Triggered);   // no time passed while H was down
            Assert.Equal(ActionEvents.Canceled, holdEvents.Last().Event);
        }
    }

    [Fact]
    public void EventsOfAStep_AreDispatchedBeforeTheNextStep()
    {
        var first = Make.Action("first");
        var second = Make.Action("second");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(first, Key.A), Make.Bind(second, Key.B)));
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => order.Add($"{e.Action.Name} {e.Event} B:{rig.Player.Raw.Read(SourceKey.ForKey(Key.B)).X}");
        rig.Press(Key.A).Press(Key.B).Tick();
        // A's events are raised while B is still up: B's change has not been applied yet.
        Assert.Equal("first Started B:0", order[0]);
        Assert.Contains("second Started B:1", order);
    }

    // ------------------------------------------------------------------
    //  Wall-clock latency and cost (opt-in)
    // ------------------------------------------------------------------

    /// <summary>
    /// Times intake (<see cref="EnhancedInput.FeedEvent(InputEvent, IntakeStage)"/>), evaluation with dispatch
    /// (<see cref="EnhancedInput.Tick"/>, up to the probe's Started callback and to the end of the tick) and frame
    /// publication apart, on the same monotonic clock, over 620 bindings: idle, steady motion, a 32-event burst and a
    /// context switch per tick. Events are reused. Reports median, p95, p99 and worst, missed updates and allocations.
    /// Run with <c>-- --explicit only --filter-method "*Latency_WallClock"</c>.
    /// </summary>
    [Fact(Explicit = true)]
    public void Latency_WallClock()
    {
        string selectedWorkload = System.Environment.GetEnvironmentVariable("GEI_LATENCY_WORKLOAD");
        foreach (var workload in new[] { "idle", "steady motion", "burst of 32 key events", "context switch every tick" })
        {
            if (!string.IsNullOrEmpty(selectedWorkload) && workload != selectedWorkload) continue;
            var system = new EnhancedInput { TickMode = TickMode.Manual };
            var window = new Window { Visible = false };
            fixture.Tree.Root.AddChild(window);
            try
            {
                // Through the host's routing, as a window's events come: intake includes finding the user.
                var player = system.CreateUser(InputRoute.ForWindow(window)).State.Runtime;
                void Feed(InputEvent e) => system.FeedEvent(e, IntakeStage.Direct, window, viaRelay: true);
                var contexts = PerformanceTests.NumericContexts(out _);
                for (int c = 0; c < contexts.Length; c++) player.AddContext(contexts[c], c);
                var probe = Make.Action("probe");
                var probeContext = Make.Context("probe", Make.Bind(probe, Key.F12));
                player.AddContext(probeContext, 50);
                var menu = EnhancedInputMappingContext.Create("menu");
                for (int i = 0; i < 20; i++) menu.Add(Make.Action($"menu{i}"), InputSource.ForKey(Key.F1 + i % 8));
                player.EnableFrameViews();
                long dispatchedAt = 0;
                player.Bind(probe, ActionEvents.Started, _ => dispatchedAt = Stopwatch.GetTimestamp());

                var down = Rig.KeyEvent(Key.F12, true);
                var up = Rig.KeyEvent(Key.F12, false);
                var motion = new[] { new InputEventMouseMotion { Relative = new Vector2(1f, 1f) }, new InputEventMouseMotion { Relative = new Vector2(1f, -1f) } };
                var burst = new InputEvent[32];
                for (int k = 0; k < 16; k++) { burst[k] = Rig.KeyEvent(Key.A + k, true); burst[16 + k] = Rig.KeyEvent(Key.A + k, false); }
                for (int t = 0; t < 60; t++) system.Tick(Rig.Dt);
                // Warm up the workload itself (compiled plans, states, JIT), untimed, until the JIT has settled
                // (PerformanceTests.WarmUp: 200 fixed steps left the idle tick measured partly on unoptimized code).
                PerformanceTests.WarmUp($"Latency_WallClock {workload}", w =>
                {
                    if (workload == "context switch every tick")
                    {
                        if ((w & 1) == 0) player.AddContext(menu, 100);
                        else player.ForceRemoveContext(menu);
                    }
                    if (workload == "steady motion") Feed(motion[w & 1]);
                    if (workload == "burst of 32 key events") foreach (var e in burst) Feed(e);
                    Feed((w & 1) == 0 ? down : up);
                    system.Tick(Rig.Dt);
                    system.PublishFrames(InputLoop.Process);
                }, minimum: 200);
                if (player.IsTriggered(probe)) { Feed(up); system.Tick(Rig.Dt); }

                const int samples = 400;
                var intake = new double[samples];
                var dispatch = new double[samples];
                var evaluate = new double[samples];
                var publish = new double[samples];
                int missed = 0;
                long bytes = 0;
                int worstSample = -1;
                int worstGen0 = 0, worstGen1 = 0, worstGen2 = 0;
                long worstBytes = 0;
                double tickToUs = 1_000_000.0 / Stopwatch.Frequency;
                long jit = System.Runtime.JitInfo.GetCompiledMethodCount();
                for (int s = 0; s < samples; s++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                    if (workload == "context switch every tick")
                    {
                        if ((s & 1) == 0) player.AddContext(menu, 100);
                        else player.ForceRemoveContext(menu);
                    }
                    long start = Stopwatch.GetTimestamp();
                    if (workload == "steady motion") Feed(motion[s & 1]);
                    if (workload == "burst of 32 key events") foreach (var e in burst) Feed(e);
                    Feed(down);
                    long fed = Stopwatch.GetTimestamp();
                    dispatchedAt = 0;
                    system.Tick(Rig.Dt);
                    long ticked = Stopwatch.GetTimestamp();
                    system.PublishFrames(InputLoop.Process);
                    long published = Stopwatch.GetTimestamp();
                    if (!player.ProcessFrame.WasPressed(probe) || dispatchedAt == 0) missed++;
                    long sampleBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    bytes = Math.Max(bytes, sampleBytes);
                    intake[s] = (fed - start) * tickToUs;
                    dispatch[s] = ((dispatchedAt == 0 ? ticked : dispatchedAt) - fed) * tickToUs;
                    evaluate[s] = (ticked - fed) * tickToUs;
                    publish[s] = (published - ticked) * tickToUs;
                    if (worstSample < 0 || evaluate[s] > evaluate[worstSample])
                    {
                        worstSample = s;
                        worstBytes = sampleBytes;
                        worstGen0 = GC.CollectionCount(0) - gen0;
                        worstGen1 = GC.CollectionCount(1) - gen1;
                        worstGen2 = GC.CollectionCount(2) - gen2;
                    }
                    Feed(up);
                    system.Tick(Rig.Dt);
                    system.PublishFrames(InputLoop.Process);
                }
                PerformanceTests.LogJit($"Latency_WallClock {workload}", jit);
                Console.WriteLine($"latency [{workload}] worst tick sample {worstSample}: " +
                    $"{evaluate[worstSample]:F2} µs, {worstBytes} bytes, collections by generation {worstGen0}/{worstGen1}/{worstGen2}");
                Report(workload, "intake", intake);
                Report(workload, "event to Started callback", dispatch);
                Report(workload, "tick (evaluation + dispatch)", evaluate);
                Report(workload, "frame publication", publish);
                PerformanceTests.Report($"latency [{workload}]: {missed}/{samples} missed updates, {bytes} bytes per pressed tick at most", (0, bytes));
                Assert.Equal(0, missed);
            }
            finally { window.Free(); system.Free(); }
        }

        static void Report(string workload, string stage, double[] us)
        {
            Array.Sort(us);
            double P(double q) => us[Math.Min(us.Length - 1, (int)Math.Ceiling(q * us.Length) - 1)];
            PerformanceTests.Report($"latency [{workload}] {stage}: median {P(0.5):F2} µs, p95 {P(0.95):F2}, p99 {P(0.99):F2}, worst {us[^1]:F2}", (P(0.5), 0));
        }
    }
}
