using System.Diagnostics;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Opt-in benchmarks of game-shaped workloads (Beta 1, T0): several users with one receiving input, keyboard, mouse and
/// controllers together, eight pads on any-device bindings, large and consumption-heavy configurations, context and
/// priority changes, nested macros and shared trigger graphs, large profiles and live edits, recording, replay and
/// profiling together, C# and GDScript subscribers, and idle, burst and sustained input. Run one with
/// <c>-- --explicit only --filter-method "*Workload_Users_OneReceivingInput"</c>; results go to the console and to
/// <c>GEI_BENCH_OUT</c> in the shape <see cref="PerformanceTests.Report"/> writes.
/// <para>
/// This file is copied into older checkouts with the other fixtures (benchmark-fixtures.sh), so it uses only API that
/// alpha 4 already had: every workload here measures the same work on every revision. Each test is one process in the
/// benchmark workflows. <c>GEI_BENCH_NOCONSUME=1</c> runs the consumption-heavy workloads with consumption off, the
/// baseline that consumption's own cost is measured against in the same build.
/// </para>
/// </summary>
[Collection("Godot")]
public class WorkloadBenchmarks
{
    private static readonly Key[] Keys =
        { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H, Key.I, Key.J, Key.K, Key.L, Key.M, Key.N, Key.O, Key.P };

    private static bool NoConsume => System.Environment.GetEnvironmentVariable("GEI_BENCH_NOCONSUME") == "1";

    /// <summary>An action, with consumption off under <c>GEI_BENCH_NOCONSUME=1</c>.</summary>
    private static EnhancedInputAction Act(string name, ActionValueKind kind = ActionValueKind.Digital)
    {
        var action = Make.Action(name, kind);
        if (NoConsume) action.ConsumeInput = false;
        return action;
    }

    /// <summary>16 keys down and up: 32 evaluation steps.</summary>
    private static void Burst(InputPlayer player)
    {
        for (int k = 0; k < Keys.Length; k++) player.FeedEvent(PerformanceTests.KeyEvent(Keys[k], true));
        for (int k = 0; k < Keys.Length; k++) player.FeedEvent(PerformanceTests.KeyEvent(Keys[k], false));
    }

    /// <summary>The median µs per call of <paramref name="call"/> over <see cref="PerformanceTests.Runs"/> runs of
    /// <paramref name="calls"/>, after a JIT-settled warm-up; and the most bytes a call allocated.</summary>
    private static (double Us, long Bytes) MeasureCalls(string label, Action call, int calls)
    {
        PerformanceTests.WarmUp(label, _ => call(), minimum: calls);
        long jit = System.Runtime.JitInfo.GetCompiledMethodCount();
        var times = new double[PerformanceTests.Runs];
        long worst = 0;
        for (int run = 0; run < times.Length; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            for (int c = 0; c < calls; c++) call();
            watch.Stop();
            worst = Math.Max(worst, (GC.GetAllocatedBytesForCurrentThread() - before) / calls);
            times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / calls;
        }
        PerformanceTests.LogJit(label, jit);
        Array.Sort(times);
        return (times[times.Length / 2], worst);
    }

    // ------------------------------------------------------------------
    //  Users
    // ------------------------------------------------------------------

    /// <summary>
    /// 2, 4 and 8 users of one host, each with the 600-binding numeric configuration, where only the first receives
    /// input (mouse motion every tick and a 16-key burst every fourth): what the users with nothing to do cost.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_Users_OneReceivingInput()
    {
        foreach (int count in new[] { 2, 4, 8 })
        {
            var system = new EnhancedInput { TickMode = TickMode.Manual };
            try
            {
                var players = new List<InputPlayer>();
                while (players.Count < count) players.Add(Hosted.Runtime(system));
                foreach (var player in players)
                {
                    var contexts = PerformanceTests.NumericContexts(out _);
                    for (int c = 0; c < contexts.Length; c++) player.AddContext(contexts[c], c);
                }
                var active = players[0];
                var result = PerformanceTests.MeasureSteps(t =>
                {
                    active.FeedEvent(PerformanceTests.Motion[t & 1]);
                    if ((t & 3) == 0) Burst(active);
                    system.Tick(Rig.Dt);
                }, $"Workload_Users_OneReceivingInput {count}");
                PerformanceTests.Report($"users: {count} × 600 bindings, only one receiving input (motion, a 16-key burst every 4th tick)", result);
            }
            finally { system.Free(); }
        }
    }

    // ------------------------------------------------------------------
    //  A game: movement, camera and actions on keyboard, mouse and controller
    // ------------------------------------------------------------------

    /// <summary>
    /// An on-foot game configuration: move (WASD, left stick), look (mouse, right stick), and 14 gameplay actions on
    /// keys, mouse buttons and pad buttons and triggers, with Pressed, Hold and Tap triggers, a deadzone on the sticks
    /// and a scale on the mouse; and a menu context above it that shares Escape and pad Start.
    /// </summary>
    private static Rig GameRig()
    {
        var game = EnhancedInputMappingContext.Create("on_foot");
        var move = Act("move", ActionValueKind.Axis2D);
        game.Add(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        game.Add(move, InputSource.ForJoyStick(JoyStickSide.Left)).Modifiers.Add(new DeadzoneModifier());
        var look = Act("look", ActionValueKind.Axis2D);
        game.Add(look, InputSource.ForMouseMotion()).Modifiers.Add(new ScaleModifier { Scale = new Vector3(0.2f, 0.2f, 1f) });
        game.Add(look, InputSource.ForJoyStick(JoyStickSide.Right)).Modifiers.Add(new DeadzoneModifier());

        void Button(string name, Key key, JoyButton pad, Resource trigger)
        {
            var action = Act(name);
            var k = game.Add(action, InputSource.ForKey(key));
            var p = game.Add(action, InputSource.ForJoyButton(pad));
            if (trigger is InputTrigger t) { k.Triggers.Add((InputTrigger)t.Duplicate()); p.Triggers.Add((InputTrigger)t.Duplicate()); }
        }
        Button("jump", Key.Space, JoyButton.A, new PressedTrigger());
        Button("crouch", Key.C, JoyButton.B, null);
        Button("reload", Key.R, JoyButton.X, new PressedTrigger());
        Button("interact", Key.E, JoyButton.Y, new HoldTrigger { HoldSeconds = 0.5f });
        Button("sprint", Key.Shift, JoyButton.LeftStick, null);
        Button("melee", Key.V, JoyButton.RightStick, new TapTrigger());
        Button("previous", Key.Q, JoyButton.LeftShoulder, new PressedTrigger());
        Button("next", Key.Tab, JoyButton.RightShoulder, new PressedTrigger());
        for (int w = 0; w < 4; w++)
            game.Add(Act($"weapon{w}"), InputSource.ForKey(Key.Key1 + w)).Triggers.Add(new PressedTrigger());
        var fire = Act("fire");
        game.Add(fire, InputSource.ForMouseButton(MouseButton.Left));
        game.Add(fire, InputSource.ForJoyAxis(JoyAxis.TriggerRight));
        var aim = Act("aim");
        game.Add(aim, InputSource.ForMouseButton(MouseButton.Right));
        game.Add(aim, InputSource.ForJoyAxis(JoyAxis.TriggerLeft));

        var menu = EnhancedInputMappingContext.Create("pause");
        menu.Add(Act("pause"), InputSource.ForKey(Key.Escape)).Triggers.Add(new PressedTrigger());
        menu.Add(Act("pause_pad"), InputSource.ForJoyButton(JoyButton.Start)).Triggers.Add(new PressedTrigger());

        var rig = new Rig().Add(game, 0).Add(menu, 10);
        rig.Tick(30);
        return rig;
    }

    private static readonly InputEventMouseButton[] Click =
    {
        new() { ButtonIndex = MouseButton.Left, Pressed = true }, new() { ButtonIndex = MouseButton.Left, Pressed = false },
    };

    private static InputEventJoypadMotion[] StickMotions(int device)
    {
        var motions = new InputEventJoypadMotion[8];
        for (int i = 0; i < 8; i++)
            motions[i] = new InputEventJoypadMotion { Device = device, Axis = (i & 1) == 0 ? JoyAxis.LeftX : JoyAxis.RightY, AxisValue = 0.3f + 0.05f * (i >> 1) };
        return motions;
    }

    private static InputEventJoypadButton PadButton(int device, JoyButton button, bool pressed)
        => new() { Device = device, ButtonIndex = button, Pressed = pressed };

    /// <summary>
    /// The game configuration played on keyboard and mouse, on a controller, and on both at once: W held and D held
    /// every other second, the mouse moving every tick, a click every 8 ticks, Space every 30; the left stick and the
    /// right stick moving every tick, A every 30 ticks, the right trigger every 8.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_Game_MovementCameraActions()
    {
        var pad = StickMotions(0);
        var trigger = new[]
        {
            new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = 1f },
            new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = 0f },
        };
        var padA = new[] { PadButton(0, JoyButton.A, true), PadButton(0, JoyButton.A, false) };

        void Keyboard(InputPlayer player, int t)
        {
            if (t % 120 == 0) player.FeedEvent(PerformanceTests.KeyEvent(Key.D, true));
            if (t % 120 == 60) player.FeedEvent(PerformanceTests.KeyEvent(Key.D, false));
            player.FeedEvent(PerformanceTests.Motion[t & 1]);
            if ((t & 7) < 2) player.FeedEvent(Click[t & 1]);
            if (t % 30 < 2) player.FeedEvent(PerformanceTests.KeyEvent(Key.Space, t % 30 == 0));
        }
        void Controller(InputPlayer player, int t)
        {
            player.FeedEvent(pad[t & 7]);
            player.FeedEvent(pad[(t + 3) & 7]);
            if ((t & 7) < 2) player.FeedEvent(trigger[t & 1]);
            if (t % 30 < 2) player.FeedEvent(padA[t % 30]);
        }

        using (var rig = GameRig())
        {
            rig.Press(Key.W);
            PerformanceTests.Report("game: movement + camera + 16 actions, keyboard and mouse",
                PerformanceTests.Measure(rig, t => Keyboard(rig.Player, t), "Workload_Game keyboard"));
        }
        using (var rig = GameRig())
        {
            PerformanceTests.Report("game: movement + camera + 16 actions, controller",
                PerformanceTests.Measure(rig, t => Controller(rig.Player, t), "Workload_Game controller"));
        }
        using (var rig = GameRig())
        {
            rig.Press(Key.W);
            PerformanceTests.Report("game: movement + camera + 16 actions, keyboard, mouse and controller together",
                PerformanceTests.Measure(rig, t => { Keyboard(rig.Player, t); Controller(rig.Player, t); }, "Workload_Game mixed"));
        }
    }

    // ------------------------------------------------------------------
    //  Eight controllers on any-device bindings
    // ------------------------------------------------------------------

    /// <summary>
    /// Eight pads on any-device bindings (issue #130): a menu context with one action on A above a game context of 40
    /// actions on A and B; every tick each pad presses and releases A and B, and then each pad's sticks move.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_Pads8_AnyDevice()
    {
        static Rig PadRig()
        {
            var top = EnhancedInputMappingContext.Create("menu");
            top.Add(Act("ok"), InputSource.ForJoyButton(JoyButton.A));
            var low = EnhancedInputMappingContext.Create("game");
            for (int b = 0; b < 40; b++)
                low.Add(Act($"g{b}"), InputSource.ForJoyButton(b % 2 == 0 ? JoyButton.A : JoyButton.B)).Triggers.Add(new PressedTrigger());
            var move = Act("move", ActionValueKind.Axis2D);
            low.Add(move, InputSource.ForJoyStick(JoyStickSide.Left)).Modifiers.Add(new DeadzoneModifier());
            low.Add(Act("look", ActionValueKind.Axis2D), InputSource.ForJoyStick(JoyStickSide.Right)).Modifiers.Add(new DeadzoneModifier());
            var rig = new Rig().Add(low, 0).Add(top, 10);
            rig.Tick(30);
            return rig;
        }
        var buttons = new List<InputEventJoypadButton>();
        for (int d = 0; d < 8; d++)
            foreach (var button in new[] { JoyButton.A, JoyButton.B })
                foreach (bool down in new[] { true, false })
                    buttons.Add(PadButton(d, button, down));
        var sticks = new InputEventJoypadMotion[8][];
        for (int d = 0; d < 8; d++) sticks[d] = StickMotions(d);

        using (var rig = PadRig())
            PerformanceTests.Report("pads: 8 on any-device bindings, A and B pressed and released on each every tick",
                PerformanceTests.Measure(rig, _ => { foreach (var e in buttons) rig.Player.FeedEvent(e); }, "Workload_Pads8 buttons"));
        using (var rig = PadRig())
            PerformanceTests.Report("pads: 8 on any-device bindings, both sticks moving on each every tick",
                PerformanceTests.Measure(rig, t => { for (int d = 0; d < 8; d++) { rig.Player.FeedEvent(sticks[d][t & 7]); rig.Player.FeedEvent(sticks[d][(t + 3) & 7]); } }, "Workload_Pads8 sticks"));
    }

    // ------------------------------------------------------------------
    //  Large and consumption-heavy configurations
    // ------------------------------------------------------------------

    /// <summary><paramref name="contexts"/> × <paramref name="perContext"/> key bindings over the same 16 keys, a third
    /// with a Pressed trigger: every context reads every key, so consumption decides at every step.</summary>
    private static Rig Overlapping(int contexts, int perContext)
    {
        var rig = new Rig();
        int n = 0;
        for (int c = 0; c < contexts; c++)
        {
            var context = EnhancedInputMappingContext.Create($"c{c}");
            for (int b = 0; b < perContext; b++)
            {
                var binding = context.Add(Act($"a{n++}"), InputSource.ForKey(Keys[(c + b) % Keys.Length]));
                if (b % 3 == 0) binding.Triggers.Add(new PressedTrigger());
            }
            rig.Add(context, c);
        }
        rig.Tick(30);
        return rig;
    }

    /// <summary>Large configurations under a 16-key burst every tick: 8 contexts of 300 bindings, and 32 of 75.</summary>
    [Fact(Explicit = true)]
    public void Workload_LargeConfigurations()
    {
        using (var rig = Overlapping(8, 300))
            PerformanceTests.Report("large: 2,400 bindings in 8 contexts, 16-key burst every tick", PerformanceTests.Measure(rig, _ => Burst(rig.Player), "Workload_Large 8x300"));
        using (var rig = Overlapping(32, 75))
            PerformanceTests.Report("large: 2,400 bindings in 32 contexts, 16-key burst every tick", PerformanceTests.Measure(rig, _ => Burst(rig.Player), "Workload_Large 32x75"));
    }

    /// <summary>
    /// Where consumption has the most to decide: 16 Ctrl chords above 150 plain bindings of the same keys and a plain
    /// Ctrl, with Ctrl held and the keys bursting; and 8 contexts that all read the same 16 keys, against two contexts
    /// that share none (nothing to consume). With <c>GEI_BENCH_NOCONSUME=1</c> the same work runs with consumption off.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_ConsumptionHeavy()
    {
        string mode = NoConsume ? "consumption off" : "consumption on";
        using (var rig = new Rig())
        {
            var top = EnhancedInputMappingContext.Create("chords");
            for (int i = 0; i < Keys.Length; i++) top.Add(Act($"chord{i}"), InputSource.WithModifiers(Keys[i], Key.Ctrl));
            var low = EnhancedInputMappingContext.Create("plain");
            low.Add(Act("ctrl"), InputSource.ForKey(Key.Ctrl)).Triggers.Add(new PressedTrigger());
            for (int b = 0; b < 150; b++) low.Add(Act($"p{b}"), InputSource.ForKey(Keys[b % Keys.Length])).Triggers.Add(new PressedTrigger());
            rig.Add(low, 0).Add(top, 10);
            rig.Press(Key.Ctrl).Tick(30);
            PerformanceTests.Report($"consumption: 16 chords above 151 plain bindings, Ctrl held, 16-key burst every tick ({mode})",
                PerformanceTests.Measure(rig, _ => Burst(rig.Player), "Workload_Consumption chords"));
        }
        using (var rig = Overlapping(8, 75))
            PerformanceTests.Report($"consumption: 8 contexts reading the same 16 keys, 16-key burst every tick ({mode})",
                PerformanceTests.Measure(rig, _ => Burst(rig.Player), "Workload_Consumption overlap"));
        using (var rig = new Rig())
        {
            for (int c = 0; c < 2; c++)
            {
                var context = EnhancedInputMappingContext.Create($"apart{c}");
                for (int b = 0; b < 75; b++)
                    context.Add(Act($"x{c}_{b}"), InputSource.ForKey(Keys[c * 8 + b % 8])).Triggers.Add(new PressedTrigger());
                rig.Add(context, c);
            }
            rig.Tick(30);
            PerformanceTests.Report($"consumption: 2 contexts sharing no key, 16-key burst every tick ({mode})",
                PerformanceTests.Measure(rig, _ => Burst(rig.Player), "Workload_Consumption apart"));
        }
    }

    // ------------------------------------------------------------------
    //  Context activation, deactivation and priority
    // ------------------------------------------------------------------

    /// <summary>
    /// The 600-binding numeric configuration with its contexts changing: a context's priority moved between the bottom
    /// and the top every tick (adding an active context again updates its priority); a 20-binding menu opened and closed
    /// every 30 ticks, as a game does; and four 10-binding contexts activated and deactivated in turn, one every tick.
    /// Mouse motion and a key every 4th tick keep evaluation busy.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_ContextChanges()
    {
        void Input(Rig rig, int t)
        {
            rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
            if ((t & 3) == 0) rig.Player.FeedEvent(PerformanceTests.KeyEvent(Keys[(t >> 2) % Keys.Length], (t & 4) == 0));
        }

        using (var rig = PerformanceTests.NumericRig(out _))
        {
            var moved = PerformanceTests.NumericContexts(out _)[0];
            rig.Add(moved, 0);
            PerformanceTests.Report("contexts: a 75-binding context's priority moved every tick (600 + 75 bindings)",
                PerformanceTests.Measure(rig, t => { rig.Player.AddContext(moved, (t & 1) == 0 ? 50 : -1); Input(rig, t); }, "Workload_Contexts priority"));
        }
        using (var rig = PerformanceTests.NumericRig(out _))
        {
            var menu = EnhancedInputMappingContext.Create("menu");
            for (int i = 0; i < 20; i++) menu.Add(Act($"menu{i}"), InputSource.ForKey(Keys[i % Keys.Length]));
            PerformanceTests.Report("contexts: a 20-binding menu opened and closed every 30 ticks (600 bindings)",
                PerformanceTests.Measure(rig, t =>
                {
                    if (t % 60 == 0) rig.Player.AddContext(menu, 100);
                    if (t % 60 == 30) rig.Player.ForceRemoveContext(menu);
                    Input(rig, t);
                }, "Workload_Contexts menu"));
        }
        using (var rig = PerformanceTests.NumericRig(out _))
        {
            var small = new EnhancedInputMappingContext[4];
            for (int c = 0; c < small.Length; c++)
            {
                small[c] = EnhancedInputMappingContext.Create($"small{c}");
                for (int i = 0; i < 10; i++) small[c].Add(Act($"s{c}_{i}"), InputSource.ForKey(Keys[(c * 4 + i) % Keys.Length]));
            }
            PerformanceTests.Report("contexts: four 10-binding contexts activated and deactivated in turn, one every tick (600 bindings)",
                PerformanceTests.Measure(rig, t =>
                {
                    var context = small[(t >> 1) & 3];
                    if ((t & 1) == 0) rig.Player.AddContext(context, 20 + ((t >> 1) & 3));
                    else rig.Player.ForceRemoveContext(context);
                    Input(rig, t);
                }, "Workload_Contexts toggle"));
        }
    }

    // ------------------------------------------------------------------
    //  Nested macros and shared trigger graphs
    // ------------------------------------------------------------------

    /// <summary>Macros in macros, each a single step on Space holding a Sequence trigger on the macro inside, the
    /// innermost a Down trigger (issue #128).</summary>
    private static EnhancedInputMappingContext MacroChain(int depth)
    {
        var first = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
        first.Triggers.Add(new DownTrigger());
        var inner = InputSequence.Chain(first);
        for (int i = 1; i < depth; i++)
        {
            var step = new TriggerNode { Input = InputSource.ForKey(Key.Space) };
            step.Triggers.Add(new SequenceTrigger { Sequence = inner });
            inner = InputSequence.Chain(step);
        }
        return Make.Context("macros", Make.Bind(Act("jump"), Key.Space, new SequenceTrigger { Sequence = inner }));
    }

    /// <summary>A trigger group holding the next group twice at every level (issue #129): one group reached by
    /// 2^(depth-1) paths.</summary>
    private static EnhancedInputMappingContext GroupDiamond(int depth)
    {
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < depth; i++)
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            outer.Triggers.Add(group);
            group = outer;
        }
        return Make.Context("diamond", Make.Bind(Act("jump"), Key.Space, group));
    }

    /// <summary>
    /// Space held under nested macros (depth 2, 4 and 6) and under shared trigger groups (depth 6 and 10), each on its
    /// own and beside the 600-binding numeric configuration with mouse motion. Depths stay inside every revision's
    /// limits, so each measures the same evaluation.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_NestedMacrosAndSharedGraphs()
    {
        foreach (int depth in new[] { 2, 4, 6 })
            using (var rig = new Rig().Add(MacroChain(depth)))
            {
                rig.Press(Key.Space).Tick(30);
                PerformanceTests.Report($"nesting: macros nested {depth} deep, Space held", PerformanceTests.Measure(rig, null, $"Workload_Nesting macros {depth}"));
            }
        foreach (int depth in new[] { 6, 10 })
            using (var rig = new Rig().Add(GroupDiamond(depth)))
            {
                rig.Press(Key.Space).Tick(30);
                PerformanceTests.Report($"nesting: a trigger group shared by {1 << (depth - 1)} paths ({depth} levels), Space held", PerformanceTests.Measure(rig, null, $"Workload_Nesting diamond {depth}"));
            }
        using (var rig = PerformanceTests.NumericRig(out _))
        {
            rig.Add(MacroChain(4), 50).Add(GroupDiamond(6), 51);
            rig.Press(Key.Space).Tick(30);
            PerformanceTests.Report("nesting: macros 4 deep and a group shared by 32 paths beside 600 bindings, Space held, mouse moving",
                PerformanceTests.Measure(rig, t => rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]), "Workload_Nesting mixed"));
        }
    }

    // ------------------------------------------------------------------
    //  Large profiles and live configuration changes
    // ------------------------------------------------------------------

    /// <summary>The 600-binding numeric configuration with a rebind id on every binding.</summary>
    private static Rig RebindableRig(out List<ActionBinding> bindings)
    {
        var contexts = PerformanceTests.NumericContexts(out _);
        bindings = new List<ActionBinding>();
        var rig = new Rig();
        for (int c = 0; c < contexts.Length; c++)
        {
            foreach (var binding in contexts[c].Bindings)
            {
                binding.RebindId = $"r{bindings.Count}";
                bindings.Add(binding);
            }
            rig.Add(contexts[c], c);
        }
        rig.Press(Key.A).Press(Key.E).Tick(30);
        return rig;
    }

    /// <summary>A profile overriding every digital binding of <see cref="RebindableRig"/> (to the next key along) and
    /// keeping 2,000 ids no binding uses, plus 50 settings.</summary>
    private static InputProfile LargeProfile(List<ActionBinding> bindings, int shift)
    {
        var profile = new InputProfile { Name = $"large{shift}" };
        for (int i = 0; i < bindings.Count; i++)
            if (bindings[i].Action.ValueKind == ActionValueKind.Digital)
                profile.SetOverride(bindings[i].RebindId, InputSource.ForKey(Keys[(i + shift) % Keys.Length]));
        for (int i = 0; i < 2000; i++) profile.SetOverride($"unused{i}", InputSource.ForKey(Keys[i % Keys.Length]));
        for (int i = 0; i < 50; i++) profile.SetSetting($"setting{i}", i * 0.5);
        return profile;
    }

    /// <summary>
    /// A large profile (about 2,450 overrides and 50 settings): reading it from JSON; the tick with it applied; giving
    /// the player another large profile every 30 ticks; changing one override every tick. And live edits of the
    /// configuration while it runs: a modifier's scale changed every tick, and a trigger added to and removed from a
    /// binding every tick.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_ProfilesAndLiveEdits()
    {
        using (var rig = RebindableRig(out var bindings))
        {
            var profiles = new[] { LargeProfile(bindings, 1), LargeProfile(bindings, 2) };
            string json = profiles[0].ToJson();
            PerformanceTests.Report($"profiles: reading a {json.Length / 1024} KiB profile (FromJson), time and bytes per read, not per tick",
                MeasureCalls("Workload_Profiles read", () => InputProfile.FromJson(json), 20), $"median of {PerformanceTests.Runs}×20 reads");

            rig.Player.Profile = profiles[0];
            rig.Tick(30);
            PerformanceTests.Report("profiles: tick with a 2,450-override profile applied, mouse moving",
                PerformanceTests.Measure(rig, t => rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]), "Workload_Profiles applied"));
            PerformanceTests.Report("profiles: another 2,450-override profile given every 30 ticks, mouse moving",
                PerformanceTests.Measure(rig, t =>
                {
                    if (t % 30 == 0) rig.Player.Profile = profiles[(t / 30) & 1];
                    rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
                }, "Workload_Profiles switched"));
            rig.Player.Profile = profiles[0];
            string edited = bindings[3].RebindId;
            PerformanceTests.Report("profiles: one override of the applied profile changed every tick, mouse moving",
                PerformanceTests.Measure(rig, t =>
                {
                    profiles[0].SetOverride(edited, InputSource.ForKey(Keys[t & 15]));
                    rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
                }, "Workload_Profiles override"));
        }

        using (var rig = RebindableRig(out var bindings))
        {
            var scaled = bindings.Find(b => b.Modifiers.Count > 0 && b.Modifiers[^1] is ScaleModifier);
            var scale = (ScaleModifier)scaled.Modifiers[^1];
            PerformanceTests.Report("live edits: a modifier's scale changed every tick (600 bindings), mouse moving",
                PerformanceTests.Measure(rig, t =>
                {
                    scale.Scale = new Vector3(1f + (t & 1), 2f, 1f);
                    rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
                }, "Workload_LiveEdits property"));
            var edited = bindings[10];
            var extra = new PressedTrigger();
            PerformanceTests.Report("live edits: a trigger added to and removed from a binding every tick (600 bindings), mouse moving",
                PerformanceTests.Measure(rig, t =>
                {
                    if ((t & 1) == 0) edited.Triggers.Add(extra);
                    else edited.Triggers.Remove(extra);
                    rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
                }, "Workload_LiveEdits list"));
        }
    }

    // ------------------------------------------------------------------
    //  Bindings whose lists were never handed out, and bindings loaded from saved resources
    // ------------------------------------------------------------------

    /// <summary>
    /// The 600-binding numeric configuration built as most games build it: with its modifiers and triggers passed to
    /// <c>Add</c> (no list read through its getter), and saved to .tres files and loaded back. The other numeric
    /// workloads add to <c>binding.Triggers</c>, which hands every list out. Idle, steady motion and a 16-key burst
    /// every tick.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_ListsNotHandedOut()
    {
        void Run(string how, Rig rig)
        {
            using (rig)
            {
                PerformanceTests.Report($"lists not handed out ({how}): steady motion",
                    PerformanceTests.Measure(rig, t => rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]), $"Workload_Lists {how} steady"));
                PerformanceTests.Report($"lists not handed out ({how}): 16-key burst every tick",
                    PerformanceTests.Measure(rig, _ => Burst(rig.Player), $"Workload_Lists {how} bursts"));
                rig.Release(Key.A).Release(Key.E).Tick(30);
                PerformanceTests.Report($"lists not handed out ({how}): idle, nothing held",
                    PerformanceTests.Measure(rig, null, $"Workload_Lists {how} idle"));
            }
        }

        Run("built with Add", PerformanceTests.NumericRig(out _, handListsOut: false));

        string folder = $"user://gei-bench-{System.Environment.ProcessId}";
        DirAccess.MakeDirRecursiveAbsolute(folder);
        var contexts = PerformanceTests.NumericContexts(out _, handListsOut: false);
        var loaded = new Rig();
        for (int c = 0; c < contexts.Length; c++)
        {
            string path = $"{folder}/nc{c}.tres";
            ResourceSaver.Save(contexts[c], path).Should().Be(Error.Ok);
            var context = ResourceLoader.Load<EnhancedInputMappingContext>(path, null, ResourceLoader.CacheMode.Ignore);
            context.Should().NotBeNull();
            loaded.Add(context, c);
            DirAccess.RemoveAbsolute(path);
        }
        DirAccess.RemoveAbsolute(folder);
        loaded.Press(Key.A).Press(Key.E).Tick(30);
        Run("loaded from .tres", loaded);
    }

    // ------------------------------------------------------------------
    //  Recording, replay and profiling together
    // ------------------------------------------------------------------

    /// <summary>
    /// The 600-binding numeric configuration under keys and motion with recording and profiling on together, and the
    /// recording replayed with profiling on (each on its own is <see cref="PerformanceTests.Numeric_RecordingAndReplay"/>
    /// and <see cref="PerformanceTests.Numeric_Profiling"/>).
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_RecordingReplayAndProfilingTogether()
    {
        using var rig = PerformanceTests.NumericRig(out _);
        rig.Player.StartRecording();
        rig.Player.StartProfiling(60);
        var recording = PerformanceTests.Measure(rig, t =>
        {
            rig.Player.FeedEvent(PerformanceTests.KeyEvent(Keys[t % Keys.Length], (t & 1) == 0));
            rig.Player.FeedEvent(PerformanceTests.MotionRight);
        }, "Workload_Recording+profiling");
        var recorded = rig.Player.StopRecording();
        PerformanceTests.Report("together: recording and profiling on", recording);

        PerformanceTests.WarmUp("Workload_Replay+profiling", _ =>
        {
            if (!rig.Player.IsReplaying) rig.Player.StartReplay(recorded);
            rig.Player.Tick(Rig.Dt);
        });
        while (rig.Player.IsReplaying) rig.Player.Tick(Rig.Dt);
        rig.Player.StartReplay(recorded);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        int ticks = 0;
        while (rig.Player.IsReplaying && ticks < 10_000) { rig.Player.Tick(Rig.Dt); ticks++; }
        watch.Stop();
        rig.Player.StopProfiling();
        PerformanceTests.Report("together: replay with profiling on",
            (watch.Elapsed.TotalMilliseconds * 1000.0 / Math.Max(1, ticks), (GC.GetAllocatedBytesForCurrentThread() - before) / Math.Max(1, ticks)),
            $"mean of one replay of {ticks} ticks");
    }

    // ------------------------------------------------------------------
    //  C# and GDScript subscribers
    // ------------------------------------------------------------------

    private const string Subscriber = """
        extends RefCounted
        var count := 0
        func on_triggered(_action) -> void:
            count += 1
        """;

    /// <summary>
    /// A user of a host with 100 held actions, each triggered every tick, heard by: one C# callback per action; a
    /// GDScript object connected to the user's ActionTriggered signal; and both together with a C# handler on the
    /// same signal.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_Subscribers_CSharpAndGDScript()
    {
        var script = new GDScript { SourceCode = Subscriber };
        script.Reload().Should().Be(Error.Ok);

        void Run(string name, bool csharp, bool gdscript)
        {
            var system = new EnhancedInput { TickMode = TickMode.Manual };
            var listener = new RefCounted();
            var subscriptions = new List<ActionSubscription>();
            try
            {
                var user = system.CreateUser(InputRoute.Manual());
                var player = user.State.Runtime;
                var context = EnhancedInputMappingContext.Create("held");
                var actions = new EnhancedInputAction[100];
                for (int i = 0; i < actions.Length; i++) context.Add(actions[i] = Make.Action($"h{i}"), InputSource.ForKey(Keys[i % Keys.Length]));
                player.AddContext(context, 0);
                foreach (var key in Keys) player.FeedEvent(PerformanceTests.KeyEvent(key, true));
                int calls = 0, signals = 0;
                if (csharp) foreach (var action in actions) subscriptions.Add(user.OnTriggered(action, () => calls++));
                if (gdscript)
                {
                    listener.SetScript(script);
                    user.Connect("ActionTriggered", new Callable(listener, "on_triggered")).Should().Be(Error.Ok);
                    if (csharp) user.ActionTriggered += _ => signals++;
                }
                for (int t = 0; t < 30; t++) system.Tick(Rig.Dt);
                var result = PerformanceTests.MeasureSteps(_ => system.Tick(Rig.Dt), $"Workload_Subscribers {name}");
                if (csharp) calls.Should().BeGreaterThan(0);
                if (gdscript) listener.Get("count").AsInt32().Should().BeGreaterThan(0);
                PerformanceTests.Report($"subscribers: 100 actions triggered every tick, {name}", result);
            }
            finally
            {
                foreach (var subscription in subscriptions) subscription.Dispose();
                system.Free();
            }
        }

        Run("one C# callback each", csharp: true, gdscript: false);
        Run("a GDScript object on the user's signal", csharp: false, gdscript: true);
        Run("C# callbacks, a C# signal handler and a GDScript object together", csharp: true, gdscript: true);
    }

    // ------------------------------------------------------------------
    //  Idle, burst and sustained input
    // ------------------------------------------------------------------

    /// <summary>
    /// The 600-binding numeric configuration idle (nothing held, no events), and under sustained play: keys held and
    /// changed every 4th tick, the mouse moving every tick and a 16-key burst every 60th, for 20 runs of 400 ticks
    /// (8,000 ticks, about 2 minutes of play); the first and last 7 runs are reported apart, so growth over time shows.
    /// The steady and burst workloads are <see cref="PerformanceTests.Numeric_Steady"/> and
    /// <see cref="PerformanceTests.Numeric_EventBursts"/>.
    /// </summary>
    [Fact(Explicit = true)]
    public void Workload_IdleAndSustained()
    {
        using (var rig = PerformanceTests.NumericRig(out _))
        {
            rig.Release(Key.A).Release(Key.E).Tick(30);
            PerformanceTests.Report("idle: 600 bindings, nothing held, no events", PerformanceTests.Measure(rig, null, "Workload_Idle"));
        }
        using (var rig = PerformanceTests.NumericRig(out _))
        {
            void Step(int t)
            {
                if ((t & 3) == 0) rig.Player.FeedEvent(PerformanceTests.KeyEvent(Keys[(t >> 2) % Keys.Length], (t & 4) == 0));
                rig.Player.FeedEvent(PerformanceTests.Motion[t & 1]);
                if (t % 60 == 0) Burst(rig.Player);
                rig.Player.Tick(Rig.Dt);
            }
            PerformanceTests.WarmUp("Workload_Sustained", Step);
            long jit = System.Runtime.JitInfo.GetCompiledMethodCount();
            const int runs = 20;
            var times = new double[runs];
            var bytes = new long[runs];
            int tick = 0;
            for (int run = 0; run < runs; run++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                for (int t = 0; t < PerformanceTests.Ticks; t++) Step(tick++);
                watch.Stop();
                bytes[run] = (GC.GetAllocatedBytesForCurrentThread() - before) / PerformanceTests.Ticks;
                times[run] = watch.Elapsed.TotalMilliseconds * 1000.0 / PerformanceTests.Ticks;
            }
            PerformanceTests.LogJit("Workload_Sustained", jit);
            (double, long) Part(int from)
            {
                var part = times[from..(from + 7)];
                Array.Sort(part);
                return (part[3], bytes[from..(from + 7)].Max());
            }
            PerformanceTests.Report("sustained: 600 bindings, keys, motion and bursts, first 2,800 of 8,000 ticks", Part(0), $"median of 7×{PerformanceTests.Ticks}");
            PerformanceTests.Report("sustained: 600 bindings, keys, motion and bursts, last 2,800 of 8,000 ticks", Part(runs - 7), $"median of 7×{PerformanceTests.Ticks}");
        }
    }
}
