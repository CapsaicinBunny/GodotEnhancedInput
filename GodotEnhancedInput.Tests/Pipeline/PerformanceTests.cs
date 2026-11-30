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
    private const int Runs = 7;
    private const int Ticks = 400;

    private static readonly Key[] Keys =
        { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M, Key.N, Key.O, Key.P };

    /// <summary>200 actions (digital and 2D) over 8 contexts, 600 bindings with a mix of triggers and modifiers.</summary>
    internal static Rig NumericRig(out EnhancedInputAction[] actions)
    {
        actions = new EnhancedInputAction[200];
        for (int i = 0; i < actions.Length; i++)
            actions[i] = Make.Action($"n{i}", i % 4 == 0 ? ActionValueKind.Axis2D : ActionValueKind.Digital);
        var rig = new Rig();
        for (int c = 0; c < 8; c++)
        {
            var context = EnhancedInputMappingContext.Create($"nc{c}");
            for (int b = 0; b < 75; b++)
            {
                var action = actions[(c * 75 + b) % actions.Length];
                InputSource source = action.ValueKind == ActionValueKind.Axis2D
                    ? (b % 2 == 0 ? InputSource.ForMouseMotion() : InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))
                    : InputSource.ForKey(Keys[(c + b) % Keys.Length]);
                var binding = context.Add(action, source);
                if (b % 3 == 0) binding.Triggers.Add(new PressedTrigger());
                if (b % 5 == 0) binding.Triggers.Add(new HoldTrigger { HoldSeconds = 0.2f });
                if (action.ValueKind == ActionValueKind.Axis2D) binding.Modifiers.Add(new DeadzoneModifier());
                if (b % 7 == 0) binding.Modifiers.Add(new ScaleModifier { Scale = new Vector3(2f, 2f, 1f) });
            }
            rig.Add(context, c);
        }
        rig.Press(Key.A).Press(Key.E).Tick(30);   // warm up and compile
        return rig;
    }

    internal static (double Us, long Bytes) Measure(Rig rig, Action<int> beforeTick = null)
    {
        var times = new double[Runs];
        long worstBytes = 0;
        for (int run = 0; run < Runs; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (int t = 0; t < Ticks; t++)
            {
                beforeTick?.Invoke(t);
                rig.Player.Tick(Rig.Dt);
            }
            watch.Stop();
            long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / Ticks;
            worstBytes = Math.Max(worstBytes, bytes);
            times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
        }
        Array.Sort(times);
        return (times[Runs / 2], worstBytes);
    }

    internal static void Report(string name, (double Us, long Bytes) result)
    {
        string line = $"{name}: {result.Us:F2} µs per tick (median of {Runs}×{Ticks}), {result.Bytes} bytes per tick";
        Console.WriteLine(line);
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        var file = System.Environment.GetEnvironmentVariable("GEI_BENCH_OUT");
        if (!string.IsNullOrEmpty(file)) File.AppendAllText(file, line + System.Environment.NewLine);
    }

    [Fact(Explicit = true)]
    public void Numeric_Steady()
    {
        using var rig = NumericRig(out _);
        var result = Measure(rig, t => rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1f, (t & 1) == 0 ? 1f : -1f) }));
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
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(Rig.KeyEvent(Keys[k], true));
            for (int k = 0; k < Keys.Length; k++) rig.Player.FeedEvent(Rig.KeyEvent(Keys[k], false));
        });
        Report("numeric event bursts", result);
    }

    [Fact(Explicit = true)]
    public void Numeric_Profiling()
    {
        using var rig = NumericRig(out _);
        rig.Player.StartProfiling(60);
        var result = Measure(rig, t => rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1f, 0f) }));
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
            rig.Player.FeedEvent(Rig.KeyEvent(Keys[t % Keys.Length], (t & 1) == 0));
            rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1f, 0f) });
        });
        var recording = rig.Player.StopRecording();
        Report("numeric recording", recordResult);

        rig.Player.StartReplay(recording);
        var watch = Stopwatch.StartNew();
        int ticks = 0;
        while (rig.Player.IsReplaying && ticks < 10_000) { rig.Player.Tick(Rig.Dt); ticks++; }
        watch.Stop();
        Report("numeric replay", (watch.Elapsed.TotalMilliseconds * 1000.0 / Math.Max(1, ticks), 0));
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
        var result = Measure(rig, t => rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1f, (t & 1) == 0 ? 1f : -1f) }));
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
            var player = system.GetPlayer(0);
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
            for (int t = 0; t < 30; t++) { Feed(t); system.Tick(Rig.Dt); }

            var times = new double[Runs];
            for (int run = 0; run < Runs; run++)
            {
                var watch = Stopwatch.StartNew();
                for (int t = 0; t < Ticks; t++) { Feed(t); system.Tick(Rig.Dt); }
                watch.Stop();
                times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / Ticks;
            }
            Array.Sort(times);
            Report("XR: 8 poses committed at 1 kHz (feed + tick)", (times[Runs / 2], 0));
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
            var player = system.GetPlayer(0);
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
            for (int t = 0; t < 30; t++) { Feed(t); system.Tick(Rig.Dt); }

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
