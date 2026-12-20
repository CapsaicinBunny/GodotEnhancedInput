using System.Diagnostics;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Opt-in baseline for the runtime-core redesign (docs/architecture.md): how the tick scales with bindings and
/// players, what dispatching held actions costs and allocates, what a context switch (recompile) costs, and how
/// soon an event is visible as an action. Run with <c>-- --explicit only --filter-class "*ArchitectureBaselineTests"</c>;
/// results go to the console and to the file in <c>GEI_BENCH_OUT</c> like <see cref="PerformanceTests"/>.
/// The same cases are run on the new core to compare.
/// </summary>
[Collection("Godot")]
public class ArchitectureBaselineTests
{
    private static readonly Key[] Keys =
        { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M, Key.N, Key.O, Key.P };

    /// <summary>One context of <paramref name="bindings"/> digital actions on 16 keys: a third pressed, a fifth hold triggers.</summary>
    private static Rig BindingRig(int bindings)
    {
        var context = EnhancedInputMappingContext.Create($"scale{bindings}");
        for (int b = 0; b < bindings; b++)
        {
            var binding = context.Add(Make.Action($"s{b}"), InputSource.ForKey(Keys[b % Keys.Length]));
            if (b % 3 == 0) binding.Triggers.Add(new PressedTrigger());
            if (b % 5 == 0) binding.Triggers.Add(new HoldTrigger { HoldSeconds = 0.2f });
        }
        var rig = new Rig().Add(context);
        rig.Press(Key.A).Tick(30);
        return rig;
    }

    [Fact(Explicit = true)]
    public void Scaling_WithBindings()
    {
        foreach (int bindings in new[] { 100, 1000, 4000 })
        {
            using var rig = BindingRig(bindings);
            var steady = PerformanceTests.Measure(rig);
            PerformanceTests.Report($"scaling: {bindings} bindings, one key held, no events ({steady.Us * 1000.0 / bindings:F1} ns per binding)", steady);
            var events = PerformanceTests.Measure(rig, t => rig.Player.FeedEvent(PerformanceTests.KeyEvent(Key.B, (t & 1) == 0)));
            PerformanceTests.Report($"scaling: {bindings} bindings, one key event per tick", events);
        }
    }

    [Fact(Explicit = true)]
    public void Scaling_WithUsers()
    {
        foreach (int count in new[] { 1, 2, 4, 8 })
        {
            var system = new EnhancedInput { TickMode = TickMode.Manual };
            try
            {
                var runtimes = new List<InputPlayer>();
                while (runtimes.Count < count) runtimes.Add(Hosted.Runtime(system));
                foreach (var player in runtimes)
                {
                    var contexts = PerformanceTests.NumericContexts(out _);
                    for (int c = 0; c < contexts.Length; c++) player.AddContext(contexts[c], c);
                }
                for (int t = 0; t < 30; t++) system.Tick(Rig.Dt);

                const int ticks = 400;
                // The first ticks with input grow each user's per-action buffers to their bounded size (about 1.5 MB per
                // user, all within the first 128 ticks) and tier up the JIT for the event path, which a warm-up without
                // events does not reach. That run is reported on its own line, so the one-time growth stays visible, and
                // is left out of the steady-state median and allocation below (it used to make the steady line read
                // 3,778 bytes per user per tick, though every later run allocates nothing).
                long firstBefore = GC.GetAllocatedBytesForCurrentThread();
                var first = Stopwatch.StartNew();
                for (int t = 0; t < ticks; t++)
                {
                    foreach (var player in runtimes) player.FeedEvent(PerformanceTests.Motion[t & 1]);
                    system.Tick(Rig.Dt);
                }
                first.Stop();
                PerformanceTests.Report($"users: {count} × 600 bindings, first {ticks} ticks with mouse motion (one-time buffer growth and JIT)",
                    (first.Elapsed.TotalMilliseconds * 1000.0 / ticks, (GC.GetAllocatedBytesForCurrentThread() - firstBefore) / ticks), $"mean of one run of {ticks}");

                PerformanceTests.WarmUp($"Scaling_WithUsers {count}", t =>
                {
                    foreach (var player in runtimes) player.FeedEvent(PerformanceTests.Motion[t & 1]);
                    system.Tick(Rig.Dt);
                });
                long jit = System.Runtime.JitInfo.GetCompiledMethodCount();
                var times = new double[7];
                long bytes = 0;
                for (int run = 0; run < times.Length; run++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    var watch = Stopwatch.StartNew();
                    for (int t = 0; t < ticks; t++)
                    {
                        foreach (var player in runtimes) player.FeedEvent(PerformanceTests.Motion[t & 1]);
                        system.Tick(Rig.Dt);
                    }
                    watch.Stop();
                    bytes = Math.Max(bytes, (GC.GetAllocatedBytesForCurrentThread() - before) / ticks);
                    times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / ticks;
                }
                PerformanceTests.LogJit($"Scaling_WithUsers {count}", jit);
                Array.Sort(times);
                PerformanceTests.Report($"users: {count} × 600 bindings, host tick with mouse motion ({times[3] / count:F2} µs per user)", (times[3], bytes));
            }
            finally { system.Free(); }
        }
    }

    /// <summary>
    /// 100 digital actions all held: each raises Triggered every tick. Measured with nobody listening, with one C#
    /// callback per action, and with the player's Godot signal connected — the cost and garbage of dispatch alone.
    /// </summary>
    [Fact(Explicit = true)]
    public void HeldActions_Dispatch()
    {
        static Rig HeldRig(out EnhancedInputAction[] actions)
        {
            actions = new EnhancedInputAction[100];
            var context = EnhancedInputMappingContext.Create("held");
            for (int i = 0; i < actions.Length; i++)
                context.Add(actions[i] = Make.Action($"h{i}"), InputSource.ForKey(Keys[i % Keys.Length]));
            var rig = new Rig().Add(context);
            foreach (var key in Keys) rig.Press(key);
            rig.Tick(30);
            return rig;
        }

        using (var rig = HeldRig(out _))
            PerformanceTests.Report("held: 100 actions triggered every tick, no listeners", PerformanceTests.Measure(rig));

        using (var rig = HeldRig(out var actions))
        {
            int calls = 0;
            var subscriptions = new List<ActionSubscription>();
            foreach (var action in actions) subscriptions.Add(rig.Player.Bind(action, ActionEvents.Triggered, _ => calls++));
            var result = PerformanceTests.Measure(rig);
            PerformanceTests.Report("held: 100 actions triggered every tick, one C# callback each", result);
            calls.Should().BeGreaterThan(0);
            foreach (var subscription in subscriptions) subscription.Dispose();
        }

        using (var rig = HeldRig(out _))
        {
            int signals = 0;
            rig.Player.ActionTriggered += _ => signals++;
            var result = PerformanceTests.Measure(rig);
            PerformanceTests.Report("held: 100 actions triggered every tick, Godot signal connected", result);
            signals.Should().BeGreaterThan(0);
        }
    }

    /// <summary>A menu opened and closed every tick over the 600-binding set: the cost of recompiling the plan.</summary>
    [Fact(Explicit = true)]
    public void ContextSwitch_Recompile()
    {
        using var rig = PerformanceTests.NumericRig(out _);
        var menu = EnhancedInputMappingContext.Create("menu");
        for (int i = 0; i < 20; i++) menu.Add(Make.Action($"menu{i}"), InputSource.ForKey(Keys[i % Keys.Length]));
        var result = PerformanceTests.Measure(rig, t =>
        {
            if ((t & 1) == 0) rig.Player.AddContext(menu, 100, new ContextOptions());
            else rig.Player.ForceRemoveContext(menu);
        });
        PerformanceTests.Report("context switch every tick (600 + 20 bindings): add or remove + tick", result);
    }

    /// <summary>
    /// How soon an event is visible: a press fed before a tick must be triggered by that tick (zero ticks of delay),
    /// with and without a Pressed trigger, and the wall time from the event to the visible state is measured.
    /// </summary>
    [Fact(Explicit = true)]
    public void Latency_EventToAction()
    {
        using var rig = PerformanceTests.NumericRig(out _);
        var probe = Make.Action("probe");
        var pressed = Make.Action("probe_pressed");
        var context = EnhancedInputMappingContext.Create("probe");
        context.Add(probe, InputSource.ForKey(Key.F12));
        context.Add(pressed, InputSource.ForKey(Key.F11)).Triggers.Add(new PressedTrigger());
        rig.Add(context, 50);
        rig.Tick(5);

        // The first block shows startup effects. The same workload then has an untimed
        // warm-up before the independently measured steady block.
        Measure("initial", samples: 400);
        Measure(null, samples: 800);
        PerformanceTests.WarmUp("Latency_EventToAction", s =>
        {
            var key = (s & 1) == 0 ? Key.F12 : Key.F11;
            rig.Player.FeedEvent(PerformanceTests.KeyEvent(key, true));
            rig.Player.Tick(Rig.Dt);
            rig.Player.FeedEvent(PerformanceTests.KeyEvent(key, false));
            rig.Player.Tick(Rig.Dt);
        });
        Measure("warmed", samples: 400);

        void Measure(string label, int samples)
        {
            bool timing = label != null;
            var times = timing ? new double[samples] : null;
            int sameTick = 0;
            for (int s = 0; s < samples; s++)
            {
                var key = (s & 1) == 0 ? Key.F12 : Key.F11;
                var action = key == Key.F12 ? probe : pressed;
                var down = PerformanceTests.KeyEvent(key, true);
                long start = timing ? Stopwatch.GetTimestamp() : 0;
                rig.Player.FeedEvent(down);
                rig.Player.Tick(Rig.Dt);
                bool visible = rig.Player.IsTriggered(action);
                if (timing) times[s] = (Stopwatch.GetTimestamp() - start) * 1_000_000.0 / Stopwatch.Frequency;
                if (visible) sameTick++;
                rig.Player.FeedEvent(PerformanceTests.KeyEvent(key, false));
                rig.Player.Tick(Rig.Dt);
            }
            sameTick.Should().Be(samples, "an event fed before a tick is evaluated by that tick");
            if (!timing) return;
            Array.Sort(times);
            PerformanceTests.Report($"latency [{label}]: press to triggered, {sameTick}/{samples} in the same tick; event + tick median {times[samples / 2]:F2} µs, p99 {times[samples * 99 / 100]:F2} µs (620 bindings)", (times[samples / 2], 0));
        }
    }
}
