using System.Diagnostics;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Opt-in benchmarks of the tick (run with <c>-- --explicit only --filter-class "*PerformanceTests"</c>).
/// Each case reports the median time per tick over several runs and the bytes allocated per tick; set
/// <c>GEI_BENCH_OUT</c> to a file path to append the results there as well. The numeric cases use only APIs
/// that existed before structured values, so they can be run on older code for a baseline (STV-16).
/// </summary>
[Collection("Godot")]
public class PerformanceTests
{
    internal const int Runs = 7;
    internal const int Ticks = 400;

    private static readonly Key[] Keys =
        { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M, Key.N, Key.O, Key.P };

    /// <summary>200 actions (digital and 2D) over 8 contexts, 600 bindings with a mix of triggers and modifiers.</summary>
    internal static Rig NumericRig(out EnhancedInputAction[] actions, bool handListsOut = true)
    {
        var contexts = NumericContexts(out actions, handListsOut);
        var rig = new Rig();
        for (int c = 0; c < contexts.Length; c++) rig.Add(contexts[c], c);
        rig.Press(Key.A).Press(Key.E).Tick(30);   // warm up and compile
        return rig;
    }

    /// <summary>The <see cref="NumericRig"/> configuration on its own: 8 contexts (add each at its index as priority).</summary>
    /// <param name="handListsOut">
    /// Whether the bindings' modifier and trigger lists are read through their getters (code that builds bindings and
    /// then adds to <c>binding.Triggers</c>), which hands them out: a player then compares them with what it compiled
    /// once a tick. False builds the same bindings with their modifiers and triggers passed to
    /// <see cref="EnhancedInputMappingContext.Add(EnhancedInputAction, InputSource, Resource[])"/>, so no list is
    /// handed out.
    /// </param>
    internal static EnhancedInputMappingContext[] NumericContexts(out EnhancedInputAction[] actions, bool handListsOut = true)
    {
        actions = new EnhancedInputAction[200];
        for (int i = 0; i < actions.Length; i++)
            actions[i] = Make.Action($"n{i}", i % 4 == 0 ? ActionValueKind.Axis2D : ActionValueKind.Digital);
        // GEI_BENCH_NOCONSUME=1: the same work with consumption off (every action ConsumeInput = false), the baseline that
        // consumption's own cost is measured against.
        if (System.Environment.GetEnvironmentVariable("GEI_BENCH_NOCONSUME") == "1")
            foreach (var action in actions) action.ConsumeInput = false;
        var contexts = new EnhancedInputMappingContext[8];
        var extras = new List<Resource>();
        for (int c = 0; c < 8; c++)
        {
            var context = EnhancedInputMappingContext.Create($"nc{c}");
            for (int b = 0; b < 75; b++)
            {
                var action = actions[(c * 75 + b) % actions.Length];
                InputSource source = action.ValueKind == ActionValueKind.Axis2D
                    ? (b % 2 == 0 ? InputSource.ForMouseMotion() : InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))
                    : InputSource.ForKey(Keys[(c + b) % Keys.Length]);
                extras.Clear();
                if (b % 3 == 0) extras.Add(new PressedTrigger());
                if (b % 5 == 0) extras.Add(new HoldTrigger { HoldSeconds = 0.2f });
                if (action.ValueKind == ActionValueKind.Axis2D) extras.Add(new DeadzoneModifier());
                if (b % 7 == 0) extras.Add(new ScaleModifier { Scale = new Vector3(2f, 2f, 1f) });
                if (!handListsOut)
                {
                    context.Add(action, source, extras.ToArray());
                    continue;
                }
                var binding = context.Add(action, source);
                foreach (var extra in extras)
                {
                    if (extra is InputTrigger trigger) binding.Triggers.Add(trigger);
                    else binding.Modifiers.Add((InputModifier)extra);
                }
            }
            contexts[c] = context;
        }
        return contexts;
    }

    // Input events are made once and fed again, so a run measures the plugin's own work and allocations, not the
    // benchmark's (architecture.md §9: the original baseline allocated a new event per feed).
    private static readonly Dictionary<(Key, bool), InputEventKey> ReusedKeys = new();

    /// <summary>A key event made once per key and state and reused.</summary>
    internal static InputEventKey KeyEvent(Key key, bool pressed)
    {
        if (!ReusedKeys.TryGetValue((key, pressed), out var e)) ReusedKeys[(key, pressed)] = e = Rig.KeyEvent(key, pressed);
        return e;
    }

    /// <summary>Two reused mouse motions, one per direction: <c>Motion[t &amp; 1]</c> alternates up and down.</summary>
    internal static readonly InputEventMouseMotion[] Motion =
        { new() { Relative = new Vector2(1f, 1f) }, new() { Relative = new Vector2(1f, -1f) } };

    /// <summary>A reused mouse motion to the right.</summary>
    internal static readonly InputEventMouseMotion MotionRight = new() { Relative = new Vector2(1f, 0f) };

    /// <summary>
    /// Runs one step of a workload untimed until the JIT has settled: at least <paramref name="minimum"/> steps, then
    /// until no method has been compiled for <see cref="JitQuietMs"/> ms of running it (at most <see cref="WarmUpLimitMs"/>).
    /// A fixed count was not enough: tiered compilation promotes a method only after it has been called for a while
    /// (a 100 ms delay that restarts while new methods are still being compiled), so 200 ticks of a 150 µs workload
    /// were measured partly on unoptimized code, the isolated idle latency tick read 430 to 1000 µs instead of
    /// 140 to 180 µs. What the warm-up ran, allocated and compiled goes to the log, so a one-time cost stays visible.
    /// </summary>
    internal static void WarmUp(string label, Action<int> step, int minimum = Ticks)
    {
        var clock = Stopwatch.StartNew();
        var quiet = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long compiled = System.Runtime.JitInfo.GetCompiledMethodCount();
        long startCompiled = compiled;
        int i = 0;
        while (true)
        {
            for (int k = 0; k < 50; k++) step(i++);
            long now = System.Runtime.JitInfo.GetCompiledMethodCount();
            if (now != compiled) { compiled = now; quiet.Restart(); }
            if (i >= minimum && quiet.ElapsedMilliseconds >= JitQuietMs) break;
            if (clock.ElapsedMilliseconds >= WarmUpLimitMs) break;
        }
        Log($"warm-up [{label}]: {i} steps in {clock.ElapsedMilliseconds} ms, {GC.GetAllocatedBytesForCurrentThread() - bytes} bytes, " +
            $"{compiled - startCompiled} methods compiled, JIT quiet for {quiet.ElapsedMilliseconds} ms{(quiet.ElapsedMilliseconds < JitQuietMs ? " (NOT SETTLED: limit reached)" : "")}");
    }

    internal const int JitQuietMs = 250;
    internal const int WarmUpLimitMs = 20_000;

    /// <summary>Methods the JIT compiled since <paramref name="since"/> (a <see cref="System.Runtime.JitInfo.GetCompiledMethodCount"/> value), logged for a timed block.</summary>
    internal static void LogJit(string label, long since) =>
        Log($"jit [{label}]: {System.Runtime.JitInfo.GetCompiledMethodCount() - since} methods compiled during the timed runs");

    /// <summary>A diagnostic line for the log only (not a result).</summary>
    internal static void Log(string line)
    {
        Console.WriteLine(line);
        TestContext.Current.TestOutputHelper?.WriteLine(line);
    }

    internal static (double Us, long Bytes) Measure(Rig rig, Action<int> beforeTick = null, [System.Runtime.CompilerServices.CallerMemberName] string label = "")
        => MeasureSteps(t =>
        {
            beforeTick?.Invoke(t);
            rig.Player.Tick(Rig.Dt);
        }, label);

    /// <summary>
    /// The median µs per call of <paramref name="step"/> (one tick and what goes with it) over <see cref="Runs"/> timed
    /// runs of <see cref="Ticks"/> calls, after <see cref="WarmUp"/>; and the most bytes a call allocated in any run.
    /// </summary>
    internal static (double Us, long Bytes) MeasureSteps(Action<int> step, string label)
    {
        // Untimed first, until the JIT has settled: the first case of a process otherwise pays for JIT and caches (seen
        // up to 7× slower).
        WarmUp(label, step);
        long jit = System.Runtime.JitInfo.GetCompiledMethodCount();
        var times = new double[Runs];
        long worstBytes = 0;
        for (int run = 0; run < Runs; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (int t = 0; t < Ticks; t++) step(t);
            watch.Stop();
            long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / Ticks;
            worstBytes = Math.Max(worstBytes, bytes);
            times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
        }
        LogJit(label, jit);
        Array.Sort(times);
        return (times[Runs / 2], worstBytes);
    }

    /// <param name="how">What the time is, in the parentheses; by default the median of the timed runs.</param>
    internal static void Report(string name, (double Us, long Bytes) result, string how = null)
    {
        string line = $"{name}: {result.Us:F2} µs per tick ({how ?? $"median of {Runs}×{Ticks}"}), {result.Bytes} bytes per tick";
        Console.WriteLine(line);
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        var file = System.Environment.GetEnvironmentVariable("GEI_BENCH_OUT");
        if (!string.IsNullOrEmpty(file)) File.AppendAllText(file, line + System.Environment.NewLine);
    }

    [Fact]
    public void IdleTicks_DoNotAllocateForHaptics()
    {
        using var rig = new Rig();
        rig.Tick(100);
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Tick(400);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void HeldVirtualInput_DoesNotAllocateWithRecordingOff()
    {
        var action = Make.Action("navigation", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("Navigation", Make.Bind(action, InputSource.ForVirtual("horizontal"))));
        Sample(100);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Sample(400);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(0.25f, rig.Player.GetValue(action).AsFloat());

        void Sample(int count)
        {
            for (int i = 0; i < count; i++)
            {
                rig.Player.SetVirtualControl("horizontal", 0.25f);
                rig.Tick();
            }
        }
    }

    [Fact(Explicit = true)]
    public void Numeric_Steady()
    {
        using var rig = NumericRig(out _);
        var result = Measure(rig, t => rig.Player.FeedEvent(Motion[t & 1]));
        Report("numeric steady", result);
        result.Bytes.Should().BeLessThan(256);
    }

    [Fact(Explicit = true)]
    public void Numeric_EventBursts()
    {
        using var rig = NumericRig(out _);
        var result = Measure(rig, t =>
        {
            // 16 keys down and up within every frame: 32 evaluation steps per tick.
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(KeyEvent(Keys[k], true));
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(KeyEvent(Keys[k], false));
        });
        Report("numeric event bursts", result);
    }

    /// <summary>
    /// A context switch every tick (a ninth context, highest priority, with 75 bindings of the same keys, added on even
    /// ticks and removed on odd ones) with a key pressed and released in each: the plan, and what consumption makes of
    /// it, is worked out again at every tick.
    /// </summary>
    [Fact(Explicit = true)]
    public void Numeric_ContextSwitch()
    {
        using var rig = NumericRig(out var actions);
        var extra = EnhancedInputMappingContext.Create("switched");
        for (int b = 0; b < 75; b++) extra.Add(actions[(b * 7) % actions.Length], InputSource.ForKey(Keys[b % Keys.Length]));
        var result = Measure(rig, t =>
        {
            if ((t & 1) == 0) rig.Player.AddContext(extra, 20);
            else rig.Player.ForceRemoveContext(extra);
            rig.Player.FeedEvent(KeyEvent(Keys[t % Keys.Length], (t & 2) == 0));
        });
        Report("numeric context switch", result);
    }

    /// <summary>
    /// AUD (scheduling): an input-heavy frame (16 keys down and up: 32 steps) with and without 100 macros that read none
    /// of those keys. Every step evaluates every action that reads other actions or its own inputs, so the macros cost
    /// at each step; this measures how much before scheduling them by what they read.
    /// </summary>
    [Fact(Explicit = true)]
    public void Macros_BesideAnEventBurst()
    {
        static Rig Burst(int macros)
        {
            var rig = new Rig();
            var plain = EnhancedInputMappingContext.Create("plain");
            foreach (var key in Keys) plain.Add(Make.Action($"k{key}"), InputSource.ForKey(key));
            rig.Add(plain);
            var unrelated = new[] { Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12 };
            var special = EnhancedInputMappingContext.Create("macros");
            for (int m = 0; m < macros; m++)
            {
                var sequence = InputSequence.Chain(
                    PressNode.Of(InputSource.ForKey(unrelated[m % unrelated.Length])),
                    new PressNode { Input = InputSource.ForKey(unrelated[(m + 1) % unrelated.Length]), MaxSeconds = 0.3f },
                    new PressNode { Input = InputSource.ForKey(unrelated[(m + 2) % unrelated.Length]), MaxSeconds = 0.3f });
                special.Add(Make.Action($"macro{m}"), InputSource.Nothing(), new SequenceTrigger { Sequence = sequence });
            }
            rig.Add(special);
            rig.Tick(30);
            return rig;
        }
        void Feed(Rig rig)
        {
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(KeyEvent(Keys[k], true));
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(KeyEvent(Keys[k], false));
        }
        using (var without = Burst(0)) Report("event burst, no macros", Measure(without, _ => Feed(without)));
        using (var with = Burst(100)) Report("event burst, 100 unrelated macros", Measure(with, _ => Feed(with)));
    }

    [Fact(Explicit = true)]
    public void Numeric_Profiling()
    {
        using var rig = NumericRig(out _);
        rig.Player.StartProfiling(60);
        var result = Measure(rig, t => rig.Player.FeedEvent(MotionRight));
        rig.Player.StopProfiling();
        Report("numeric profiling on", result);
    }

    [Fact(Explicit = true)]
    public void Numeric_RecordingAndReplay()
    {
        using var rig = NumericRig(out _);
        rig.Player.StartRecording();
        var recordResult = Measure(rig, t =>
        {
            rig.Player.FeedEvent(KeyEvent(Keys[t % Keys.Length], (t & 1) == 0));
            rig.Player.FeedEvent(MotionRight);
        });
        var recording = rig.Player.StopRecording();
        Report("numeric recording", recordResult);

        // A first replay of the same recording, untimed: the replay path is otherwise measured on its first, unoptimized
        // run (the recording above warmed only recording).
        WarmUp("replay", _ =>
        {
            if (!rig.Player.IsReplaying) rig.Player.StartReplay(recording);
            rig.Player.Tick(Rig.Dt);
        });
        while (rig.Player.IsReplaying) rig.Player.Tick(Rig.Dt);
        rig.Player.StartReplay(recording);
        // The allocation used to be reported as 0 without being measured.
        long replayBefore = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        int ticks = 0;
        while (rig.Player.IsReplaying && ticks < 10_000) { rig.Player.Tick(Rig.Dt); ticks++; }
        watch.Stop();
        long replayBytes = (GC.GetAllocatedBytesForCurrentThread() - replayBefore) / Math.Max(1, ticks);
        Report("numeric replay", (watch.Elapsed.TotalMilliseconds * 1000.0 / Math.Max(1, ticks), replayBytes),
            $"mean of one replay of {ticks} ticks");
    }

    // ------------------------------------------------------------------
    //  Structured values (STV-16)
    // ------------------------------------------------------------------

    /// <summary>Adds 100 pose, 50 option and 50 contact actions to a context of the rig (each pose reads two virtual parts).</summary>
    private static void AddStructured(Rig rig, int priority)
    {
        var context = EnhancedInputMappingContext.Create($"sc{priority}");
        for (int i = 0; i < 100; i++)
        {
            var pose = EnhancedInputAction.Pose($"pose{i}");
            var binding = context.Add(pose, InputSource.Pose(InputSource.ForVirtual($"p{i % 8}"), InputSource.ForVirtual($"q{i % 8}")));
            if (i % 3 == 0) binding.Modifiers.Add(new ScaleModifier { Scale = new Vector3(2f, 2f, 2f) });
            if (i % 4 == 0) binding.Triggers.Add(new ChangedTrigger());
        }
        for (int i = 0; i < 50; i++)
        {
            var gear = EnhancedInputAction.Enum($"gear{i}", "a", "b", "c");
            context.Add(gear, InputSource.ForKey(Keys[i % Keys.Length])).Selects(i % 2 == 0 ? "b" : "c");
        }
        for (int i = 0; i < 50; i++)
            context.Add(EnhancedInputAction.Contact($"finger{i}"), InputSource.ForTouch(TouchChannel.Contact, i % 4));
        rig.Add(context, priority);
        for (int i = 0; i < 8; i++)
        {
            rig.Player.SetVirtualControl($"p{i}", new Vector3(i, 1f, 0f));
            rig.Player.SetVirtualControl($"q{i}", Quaternion.Identity);
        }
        for (int f = 0; f < 4; f++) rig.Player.FeedEvent(new InputEventScreenTouch { Index = f, Pressed = true, Position = new Vector2(f * 10, 0) });
        rig.Tick(30);
    }

    [Fact(Explicit = true)]
    public void Structured_Steady()
    {
        using var rig = new Rig();
        AddStructured(rig, 0);
        var result = Measure(rig, t => rig.Player.SetVirtualControl("p0", new Vector3(t & 7, 1f, 0f)));
        Report("structured steady (200 actions)", result);
        result.Bytes.Should().BeLessThan(256);
    }

    [Fact(Explicit = true)]
    public void Mixed_NumericAndStructured()
    {
        using var rig = NumericRig(out _);
        AddStructured(rig, 9);
        var result = Measure(rig, t => rig.Player.FeedEvent(Motion[t & 1]));
        Report("mixed numeric + structured (400 actions)", result);
    }

    [Fact(Explicit = true)]
    public void Touch_HighFrequency()
    {
        using var rig = new Rig();
        AddStructured(rig, 0);
        var drags = new InputEventScreenDrag[16];
        for (int i = 0; i < drags.Length; i++) drags[i] = new InputEventScreenDrag { Index = i % 4, Relative = Vector2.One, Velocity = new Vector2(60f, 60f), Pressure = 0.5f };
        var result = Measure(rig, t =>
        {
            // 16 drags per frame over four fingers (about 1 kHz at 60 frames per second).
            for (int i = 0; i < drags.Length; i++) rig.Player.FeedEvent(drags[i]);
        });
        Report("touch contacts, 16 drags per frame", result);
    }

    private sealed class XRRig : InputBackend
    {
        public override string Name => "xr-bench";
        public override void Attached()
        {
            AddDevice("bench", 0, "Left", "bench-left");
            AddDevice("bench", 1, "Right", "bench-right");
        }
        public void Pose(int device, string name, in InputPose pose) => SetPose("bench", device, name, pose);
    }

    [Fact(Explicit = true)]
    public void XR_PosesAt1kHz()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new XRRig();
        try
        {
            var player = Hosted.Backends(system);
            var context = EnhancedInputMappingContext.Create("xr");
            string[] poses = { "aim", "grip", "palm", "default" };
            for (int d = 0; d < 2; d++)
                foreach (var name in poses)
                    context.Add(EnhancedInputAction.Pose($"{name}{d}"), InputSource.Pose("bench", name, d));
            player.AddContext(context);
            system.AddBackend(backend);
            var pose = new InputPose { Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity };
            void Feed(int t)
            {
                // 16 committed samples per pose per frame: about 1 kHz at 60 frames per second.
                for (int s = 0; s < 16; s++)
                    for (int d = 0; d < 2; d++)
                        foreach (var name in poses)
                            backend.Pose(d, name, pose with { Position = new Vector3(t, s, d) });
            }
            WarmUp("XR_PosesAt1kHz", t => { Feed(t); system.Tick(Rig.Dt); });

            var times = new double[Runs];
            long bytes = 0;
            for (int run = 0; run < Runs; run++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                for (int t = 0; t < Ticks; t++) { Feed(t); system.Tick(Rig.Dt); }
                watch.Stop();
                bytes = Math.Max(bytes, (GC.GetAllocatedBytesForCurrentThread() - before) / Ticks);
                times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
            }
            Array.Sort(times);
            // The allocation used to be reported as 0 without being measured.
            Report("XR: 8 poses committed at 1 kHz (feed + tick)", (times[Runs / 2], bytes));
        }
        finally { system.Free(); }
    }

    private sealed class SkeletonBench : InputBackend
    {
        public override string Name => "skeleton-bench";
        public override void Attached()
        {
            AddDevice("bench", 0, "Left hand", "bench-hand-left");
            AddDevice("bench", 1, "Right hand", "bench-hand-right");
            AddDevice("bench", 2, "Body", "bench-body");
        }
        public void Commit(int device, string name, InputSkeleton skeleton) => SetSkeleton("bench", device, name, skeleton);
    }

    [Fact(Explicit = true)]
    public void Skeletons_TwoHandsAndABodyAt90Hz()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new SkeletonBench();
        try
        {
            var player = Hosted.Backends(system);
            var context = EnhancedInputMappingContext.Create("skeletons");
            context.Add(EnhancedInputAction.Skeleton("left"), InputSource.ForDeviceControl("bench", "hand", 0));
            context.Add(EnhancedInputAction.Skeleton("right"), InputSource.ForDeviceControl("bench", "hand", 1));
            context.Add(EnhancedInputAction.Skeleton("body"), InputSource.ForDeviceControl("bench", "body", 2));
            player.AddContext(context);
            system.AddBackend(backend);
            var hand = new InputSkeleton.Builder(SkeletonLayout.XRHand);
            var body = new InputSkeleton.Builder(SkeletonLayout.XRBody);
            const TrackingFlags all = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity;
            int commits = 0;
            void Feed(int t)
            {
                // 90 Hz samples at 60 frames per second: three frames carry 2, 1, 2… commits per skeleton.
                int samples = (t % 2 == 0) ? 2 : 1;
                for (int s = 0; s < samples; s++)
                {
                    for (int j = 0; j < hand.Layout.JointCount; j++) hand.SetJoint(j, new Vector3(j, t, s), Quaternion.Identity, all, 0.01f);
                    backend.Commit(0, "hand", hand.Build());
                    backend.Commit(1, "hand", hand.Build());
                    for (int j = 0; j < body.Layout.JointCount; j++) body.SetJoint(j, new Vector3(j, t, s), Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation);
                    backend.Commit(2, "body", body.Build());
                    commits += 3;
                }
            }
            WarmUp("Skeletons_TwoHandsAndABodyAt90Hz", t => { Feed(t); system.Tick(Rig.Dt); });

            var times = new double[Runs];
            long bytes = 0;
            int measuredCommits = 0;
            for (int run = 0; run < Runs; run++)
            {
                commits = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                for (int t = 0; t < Ticks; t++) { Feed(t); system.Tick(Rig.Dt); }
                watch.Stop();
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                measuredCommits = commits;
                times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
            }
            Array.Sort(times);
            Report($"skeletons: 2 hands + body at 90 Hz (build + commit + tick), {bytes / Math.Max(1, measuredCommits)} bytes per committed snapshot", (times[Runs / 2], bytes / Ticks));

            // Held: no new commits, only ticks.
            long heldBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int t = 0; t < Ticks; t++) system.Tick(Rig.Dt);
            Report("skeletons held (tick only)", (0, (GC.GetAllocatedBytesForCurrentThread() - heldBefore) / Ticks));
        }
        finally { system.Free(); }
    }

    [Fact(Explicit = true)]
    public void ActionValue_Size()
    {
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<ActionValue>();
        Report($"ActionValue is {size} bytes", (0, 0));
    }
}
