using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The claim cache (InputPlayer.CachedClaimingRank) against the same player working every claim out afresh
/// (UseClaimCache off), where what a kept claim depends on changes in the middle of a step: after a context above the
/// change has already asked about the same channel. A kept claim can only go stale when it is asked twice in one step
/// with a change in between, so each case puts a reader between the claimant and the stage that makes the change.
/// </summary>
[Collection("Godot")]
public sealed class ClaimCacheChurnTests
{
    private const ActionEvents Phases = ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Ongoing | ActionEvents.Completed | ActionEvents.Canceled;

    private sealed class Built : IDisposable
    {
        public readonly Rig Rig = new();
        public readonly List<EnhancedInputAction> Actions = new();
        public readonly List<string> Log = new();
        public InputPlayer Player => Rig.Player;
        public void Dispose() => Rig.Dispose();

        public void Record()
        {
            foreach (var action in Actions)
            {
                string name = action.Name;
                Player.Bind(action, Phases, e => Log.Add($"{Player.TickCount} {name} {e.Event} {e.EndReason}"));
            }
        }
    }

    private static void SameStates(Built cached, Built fresh, string because)
    {
        for (int i = 0; i < cached.Actions.Count; i++)
        {
            var a = cached.Player.GetState(cached.Actions[i]);
            var b = fresh.Player.GetState(fresh.Actions[i]);
            (a.Phase, a.IsInputDown, a.Value.Raw).Should().Be((b.Phase, b.IsInputDown, b.Value.Raw), $"{because}, {cached.Actions[i].Name}");
        }
    }

    // The claimant's context was added while S was held, so it ignores S. A stage re-adds it in the middle of a step (what
    // it ignored is let go: its claim on S starts at once), after a reader above the stage asked who claims S. Readers
    // below the stage must see S claimed from then on. Only the mask stamp (InputPlayer._maskVersion) tells a kept claim
    // about that: raw input and its view do not change.
    [Theory]
    [InlineData(8)]
    [InlineData(5)]
    [InlineData(-5)]
    public void AClaimantsIgnoredKeyLetGoMidStep_IsClaimedFromReadersAfterTheStage(int writerPriority)
    {
        Built Build(bool cached)
        {
            var b = new Built();
            var player = b.Player;
            player.UseClaimCache = cached;
            player.VerifyClaimCache = false;   // differences must show as different input, not as the self-check
            var upper = Make.Action("upper");
            var reader = Make.Action("reader");
            var writer = Make.Action("writer");
            var middle = Make.Action("middle");
            var lower = Make.Action("lower");
            upper.ConsumeInput = true;
            reader.ConsumeInput = middle.ConsumeInput = lower.ConsumeInput = false;   // only Upper claims S
            var upperContext = Make.Context("Upper");
            upperContext.Add(upper, InputSource.ForKey(Key.S));
            var write = new CodeTrigger
            {
                Rule = _ =>
                {
                    if (player.TickCount % 2 == 0) player.AddContext(upperContext, 10);   // added again: what it ignored is let go
                    return TriggerPhase.Triggered;
                },
            };
            b.Rig.Add(Make.Context("Reader", Make.Bind(reader, Key.S)), 9)
                .Add(Make.Context("Writer", Make.Bind(writer, Key.A, write)), writerPriority)
                .Add(Make.Context("Middle", Make.Bind(middle, Key.S)), 7)
                .Add(Make.Context("Lower", Make.Bind(lower, Key.S)), 0);
            b.Actions.AddRange(new[] { upper, reader, writer, middle, lower });
            b.Record();
            b.Rig.Press(Key.A).Press(Key.S).Tick();
            // S is held: Upper ignores it until it is let go or Upper is added again (without the option)
            player.AddContext(upperContext, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
            return b;
        }

        using var cached = Build(true);
        using var fresh = Build(false);
        for (int tick = 0; tick < 14; tick++)
        {
            if (tick == 5) { cached.Rig.Release(Key.S); fresh.Rig.Release(Key.S); }
            if (tick == 7) { cached.Rig.Press(Key.S); fresh.Rig.Press(Key.S); }
            cached.Rig.Tick();
            fresh.Rig.Tick();
            SameStates(cached, fresh, $"writer at {writerPriority}, tick {tick}");
        }
        cached.Log.Should().Equal(fresh.Log);
        fresh.Log.Should().Contain(l => l.Contains("upper Started"), "the re-added claimant reads S");
        if (writerPriority > 7) fresh.Log.Should().Contain(l => l.Contains("middle Canceled"), "the claim reaches the readers below the stage");
    }

    // A stage writes a virtual control in the middle of a step, flipping it between 0 and 1 (a change that crosses zero).
    // At the frame's last step every queued change is visible at once, so readers after the stage see the new value in
    // the same step, with no change of view; a reader above the stage asked who claims the control first. Only the raw
    // version (RawInputState.Version, counted by Set) tells a kept claim about that.
    [Theory]
    [InlineData(8)]
    [InlineData(5)]
    [InlineData(-5)]
    public void AVirtualControlWrittenMidStep_IsClaimedFromReadersAfterTheStage(int writerPriority)
    {
        Built Build(bool cached)
        {
            var b = new Built();
            var player = b.Player;
            player.UseClaimCache = cached;
            player.VerifyClaimCache = false;
            var upper = Make.Action("upper", ActionValueKind.Axis1D);
            var reader = Make.Action("reader", ActionValueKind.Axis1D);
            var writer = Make.Action("writer");
            var middle = Make.Action("middle", ActionValueKind.Axis1D);
            var lower = Make.Action("lower", ActionValueKind.Axis1D);
            upper.ConsumeInput = true;
            reader.ConsumeInput = middle.ConsumeInput = lower.ConsumeInput = false;   // only Upper claims the control
            var write = new CodeTrigger { Rule = _ => { player.SetVirtualControl("v0", player.TickCount % 2 == 0 ? 1f : 0f); return TriggerPhase.Triggered; } };
            var upperContext = Make.Context("Upper");
            upperContext.Add(upper, InputSource.ForVirtual("v0"));
            var readerContext = Make.Context("Reader");
            readerContext.Add(reader, InputSource.ForVirtual("v0"));
            var middleContext = Make.Context("Middle");
            middleContext.Add(middle, InputSource.ForVirtual("v0"));
            var lowerContext = Make.Context("Lower");
            lowerContext.Add(lower, InputSource.ForVirtual("v0"));
            b.Rig.Add(upperContext, 10).Add(readerContext, 9)
                .Add(Make.Context("Writer", Make.Bind(writer, Key.A, write)), writerPriority)
                .Add(middleContext, 7).Add(lowerContext, 0);
            b.Actions.AddRange(new[] { upper, reader, writer, middle, lower });
            b.Record();
            b.Rig.Press(Key.A);
            return b;
        }

        using var cached = Build(true);
        using var fresh = Build(false);
        for (int tick = 0; tick < 12; tick++)
        {
            cached.Rig.Tick();
            fresh.Rig.Tick();
            SameStates(cached, fresh, $"writer at {writerPriority}, tick {tick}");
        }
        cached.Log.Should().Equal(fresh.Log);
        fresh.Log.Should().Contain(l => l.Contains("upper Started"), "the written control reaches the claimant");
    }

    // PollInputMap turned on in the middle of a step: an InputMap action Godot's Input holds is read live from then on, so
    // a claimant above starts claiming it. A reader above the stage asked first, with polling off. Only the build stamp
    // (InputPlayer.ClaimBuildStamp, which counts PollInputMap) tells a kept claim about that.
    [Theory]
    [InlineData(8)]
    [InlineData(5)]
    [InlineData(-5)]
    public void PollInputMapTurnedOnMidStep_IsClaimedFromReadersAfterTheStage(int writerPriority)
    {
        const string map = "gei_claim_cache_poll";
        if (!InputMap.HasAction(map)) InputMap.AddAction(map);
        try
        {
            Built Build(bool cached)
            {
                var b = new Built();
                var player = b.Player;
                player.UseClaimCache = cached;
                player.VerifyClaimCache = false;
                var upper = Make.Action("upper");
                var reader = Make.Action("reader");
                var writer = Make.Action("writer");
                var middle = Make.Action("middle");
                var lower = Make.Action("lower");
                upper.ConsumeInput = true;
                reader.ConsumeInput = middle.ConsumeInput = lower.ConsumeInput = false;   // only Upper claims the action
                var write = new CodeTrigger { Rule = _ => { player.PollInputMap = player.TickCount % 2 == 0; return TriggerPhase.Triggered; } };
                var upperContext = Make.Context("Upper");
                upperContext.Add(upper, InputSource.ForInputMapAction(map));
                var readerContext = Make.Context("Reader");
                readerContext.Add(reader, InputSource.ForInputMapAction(map));
                var middleContext = Make.Context("Middle");
                middleContext.Add(middle, InputSource.ForInputMapAction(map));
                var lowerContext = Make.Context("Lower");
                lowerContext.Add(lower, InputSource.ForInputMapAction(map));
                b.Rig.Add(upperContext, 10).Add(readerContext, 9)
                    .Add(Make.Context("Writer", Make.Bind(writer, Key.A, write)), writerPriority)
                    .Add(middleContext, 7).Add(lowerContext, 0);
                b.Actions.AddRange(new[] { upper, reader, writer, middle, lower });
                b.Record();
                player.PollInputMap = false;
                b.Rig.Press(Key.A);
                return b;
            }

            using var cached = Build(true);
            using var fresh = Build(false);
            Input.ActionPress(map);
            for (int tick = 0; tick < 12; tick++)
            {
                // Godot's Input is shared: each player starts its tick with the action held and polling off.
                cached.Player.PollInputMap = false;
                cached.Rig.Tick();
                fresh.Player.PollInputMap = false;
                fresh.Rig.Tick();
                SameStates(cached, fresh, $"writer at {writerPriority}, tick {tick}");
            }
            cached.Log.Should().Equal(fresh.Log);
        }
        finally
        {
            Input.ActionRelease(map);
            InputMap.EraseAction(map);
        }
    }

    // ---- random churn: callbacks, contexts, devices, faults, InputMap polling, recording and replay ----------------

    private static readonly Key[] ChurnKeys = { Key.A, Key.S, Key.D, Key.Ctrl };
    private static readonly JoyButton[] ChurnButtons = { JoyButton.A, JoyButton.B };
    private const string ChurnMap = "gei_claim_cache_churn";

    private enum Kind { Key, Chord, PadButton, Mouse, Virtual, InputMap }

    private sealed record Planned(int Context, Kind Kind, int Input, int Device, int Trigger, bool Consumes);

    private sealed record Reaction(int Action, int What, int Target);

    /// <summary>
    /// Random contexts over keys, chords, pad buttons (one pad or any), a mouse button, a virtual control and a polled
    /// InputMap action, some with a trigger that fails for a while and recovers. Callbacks change things while the tick
    /// runs (enable, remove and add contexts, add one again ignoring what is held, flip ConsumeInput, write a virtual
    /// control, turn InputMap polling on or off, read every action's state, inject input, feed an event); between ticks
    /// pads disconnect and the keyboard and mouse are reassigned. A cached and an uncached player live, and a cached and
    /// an uncached player replaying the cached one's recording, must each match tick by tick and event by event; and the
    /// two live players must record the same input.
    /// </summary>
    [Theory]
    [MemberData(nameof(ChurnSeeds))]
    public void RandomChurn_CachedMatchesFresh_LiveAndInReplay(int seed)
    {
        var random = new Random(seed);
        int contextCount = random.Next(2, 5);
        var priorities = Enumerable.Range(0, contextCount).Select(_ => random.Next(0, 4) * 5).ToArray();
        var planned = new List<Planned>();
        for (int context = 0; context < contextCount; context++)
            for (int n = random.Next(2, 6); n > 0; n--)
                planned.Add(new Planned(context, (Kind)random.Next(6), random.Next(3), random.Next(3) - 1, random.Next(5), random.Next(4) != 0));
        var reactions = new List<Reaction>();
        for (int n = random.Next(1, 6); n > 0; n--) reactions.Add(new Reaction(random.Next(planned.Count), random.Next(9), random.Next(planned.Count)));
        int faultFrom = random.Next(10, 40), faultTo = faultFrom + random.Next(5, 20);

        (Built Built, List<EnhancedInputMappingContext> Contexts) Build(bool cached)
        {
            var b = new Built();
            var player = b.Player;
            player.UseClaimCache = cached;
            player.VerifyClaimCache = false;
            player.PollInputMap = true;
            var contexts = Enumerable.Range(0, contextCount).Select(c => Make.Context($"C{c}")).ToList();
            foreach (var p in planned)
            {
                var action = Make.Action($"a{b.Actions.Count}", p.Kind == Kind.Virtual ? ActionValueKind.Axis1D : ActionValueKind.Digital);
                action.ConsumeInput = p.Consumes;
                var source = p.Kind switch
                {
                    Kind.Key => InputSource.ForKey(ChurnKeys[p.Input]),
                    Kind.Chord => InputSource.WithModifiers(ChurnKeys[p.Input], Key.Ctrl),
                    Kind.PadButton => InputSource.ForJoyButton(ChurnButtons[p.Input % 2], p.Device),
                    Kind.Mouse => InputSource.ForMouseButton(MouseButton.Left),
                    Kind.Virtual => InputSource.ForVirtual("v0"),
                    _ => InputSource.ForInputMapAction(ChurnMap),
                };
                Resource trigger = p.Trigger switch
                {
                    1 => new HoldTrigger { HoldSeconds = 0.05f },
                    2 => new PressedTrigger(),
                    3 => new CodeTrigger { Rule = c => player.TickCount >= (ulong)faultFrom && player.TickCount < (ulong)faultTo ? throw new InvalidOperationException("churn fault") : c.Magnitude > 0f ? TriggerPhase.Triggered : TriggerPhase.Idle },
                    _ => null,
                };
                if (p.Kind == Kind.Chord && ChurnKeys[p.Input] == Key.Ctrl) source = InputSource.ForKey(Key.Ctrl);
                if (trigger != null) contexts[p.Context].Add(action, source, trigger);
                else contexts[p.Context].Add(action, source);
                b.Actions.Add(action);
            }
            for (int c = 0; c < contextCount; c++) b.Rig.Add(contexts[c], priorities[c]);
            b.Record();
            foreach (var r in reactions)
            {
                var target = b.Actions[r.Target];
                var context = contexts[planned[r.Target].Context];
                int priority = priorities[planned[r.Target].Context];
                player.Bind(b.Actions[r.Action], ActionEvents.Triggered, _ =>
                {
                    switch (r.What)
                    {
                        case 0: player.SetActionEnabled(target, !player.IsActionEnabled(target)); break;
                        case 1: if (!player.ForceRemoveContext(context)) player.AddContext(context, priority); break;
                        case 2: player.AddContext(context, priority, new ContextOptions { IgnoreHeldSourcesUntilReleased = player.TickCount % 2 == 0 }); break;
                        case 3: target.ConsumeInput = !target.ConsumeInput; break;
                        case 4: player.SetVirtualControl("v0", player.TickCount % 3 == 0 ? 0f : 1f); break;
                        case 5: player.PollInputMap = !player.PollInputMap; break;
                        case 6: foreach (var a in b.Actions) { bool seen = player.GetState(a).IsInputDown; } break;   // reentrant reads
                        case 7: player.InjectInput(target, 1f); break;
                        default: player.FeedEvent(Rig.KeyEvent(Key.D, player.TickCount % 2 == 0)); break;   // reentrant feed
                    }
                });
            }
            return (b, contexts);
        }

        // The same input script for every player: events per tick, disconnects, reassignments and Godot's Input state.
        var script = new List<List<Action<InputPlayer>>>();
        var mapDown = new List<bool>();
        var held = new HashSet<(int, int)>();
        bool down = false;
        for (int tick = 0; tick < 90; tick++)
        {
            var steps = new List<Action<InputPlayer>>();
            for (int n = random.Next(0, 4); n > 0; n--)
            {
                int what = random.Next(6), which = random.Next(4), device = random.Next(2);
                switch (what)
                {
                    case 0:
                    case 1:
                    {
                        bool press = held.Add((0, which));
                        if (!press) held.Remove((0, which));
                        var e = Rig.KeyEvent(ChurnKeys[which], press);
                        steps.Add(p => p.FeedEvent(e));
                        break;
                    }
                    case 2:
                    {
                        bool press = held.Add((1 + device, which % 2));
                        if (!press) held.Remove((1 + device, which % 2));
                        var e = new InputEventJoypadButton { Device = device, ButtonIndex = ChurnButtons[which % 2], Pressed = press };
                        steps.Add(p => p.FeedEvent(e));
                        break;
                    }
                    case 3:
                    {
                        bool press = held.Add((3, 0));
                        if (!press) held.Remove((3, 0));
                        var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = press };
                        steps.Add(p => p.FeedEvent(e));
                        break;
                    }
                    case 4:
                        held.RemoveWhere(h => h.Item1 == 1 + device);
                        steps.Add(p => p.Raw.ClearDevice(device));   // the pad disconnects: what it held is cut off
                        break;
                    default:
                        if (random.Next(3) != 0) break;
                        held.RemoveWhere(h => h.Item1 is 0 or 3);
                        steps.Add(p => p.Raw.ClearKeyboardMouse());   // the keyboard and mouse go to another user
                        break;
                }
            }
            if (random.Next(5) == 0) down = !down;
            script.Add(steps);
            mapDown.Add(down);
        }

        void Run(Built b, int tick)
        {
            if (mapDown[tick]) Input.ActionPress(ChurnMap); else Input.ActionRelease(ChurnMap);
            foreach (var step in script[tick]) step(b.Player);
            b.Rig.Tick();
        }

        if (!InputMap.HasAction(ChurnMap)) InputMap.AddAction(ChurnMap);
        try
        {
            var (cached, _) = Build(true);
            var (fresh, _) = Build(false);
            InputRecording recordedCached, recordedFresh;
            using (cached)
            using (fresh)
            {
                cached.Player.StartRecording("churn");
                fresh.Player.StartRecording("churn");
                for (int tick = 0; tick < script.Count; tick++)
                {
                    Run(cached, tick);
                    Run(fresh, tick);
                    SameStates(cached, fresh, $"seed {seed}, live, tick {tick}");
                }
                recordedCached = cached.Player.StopRecording();
                recordedFresh = fresh.Player.StopRecording();
                cached.Log.Should().Equal(fresh.Log, $"seed {seed}: live, the same events in the same order");
            }
            Strip(recordedCached.ToJson()).Should().Be(Strip(recordedFresh.ToJson()), $"seed {seed}: both live players recorded the same input");

            var (replayCached, _) = Build(true);
            var (replayFresh, _) = Build(false);
            using (replayCached)
            using (replayFresh)
            {
                var copy = InputRecording.FromJson(recordedCached.ToJson());
                replayCached.Player.StartReplay(recordedCached);
                replayFresh.Player.StartReplay(copy);
                int ticks = 0;
                while (replayCached.Player.IsReplaying || replayFresh.Player.IsReplaying)
                {
                    replayCached.Player.Tick(Rig.Dt);
                    replayFresh.Player.Tick(Rig.Dt);
                    SameStates(replayCached, replayFresh, $"seed {seed}, replay, tick {ticks}");
                    (++ticks).Should().BeLessThan(script.Count + 10);
                }
                replayCached.Log.Should().Equal(replayFresh.Log, $"seed {seed}: replayed, the same events in the same order");
            }
        }
        finally
        {
            Input.ActionRelease(ChurnMap);
            InputMap.EraseAction(ChurnMap);
        }
    }

    // A recording's JSON names when it was made; everything else must be the same.
    private static string Strip(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"(Created|Recorded|Date|Time)[A-Za-z]*\"\\s*:\\s*\"[^\"]*\"", "");

    public static IEnumerable<object[]> ChurnSeeds() => Enumerable.Range(1, 40).Select(s => new object[] { s });

    // ---- what the cache keeps, under churn ---------------------------------------------------------------------

    /// <summary>
    /// What the claim cache keeps (the per-channel claim lists, their pool and the per-device answers) stays bounded
    /// while contexts are removed and added, ConsumeInput flips, and eight pads connect, press, release and disconnect
    /// over and over: it depends on the channels and devices in use, not on how often they come and go.
    /// </summary>
    [Fact]
    public void ContextAndDeviceChurn_KeepsTheClaimCacheBounded()
    {
        var actions = new List<EnhancedInputAction>();
        var contexts = new List<EnhancedInputMappingContext>();
        using var rig = new Rig();
        for (int c = 0; c < 4; c++)
        {
            var context = Make.Context($"C{c}");
            for (int b = 0; b < 6; b++)
            {
                var action = Make.Action($"c{c}b{b}");
                context.Add(action, b % 2 == 0 ? InputSource.ForJoyButton(ChurnButtons[b % 2], b < 4 ? -1 : c) : InputSource.ForKey(ChurnKeys[b % 4]));
                actions.Add(action);
            }
            contexts.Add(context);
            rig.Add(context, c * 5);
        }
        (int Lists, int Pool, int Slots) Kept()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var byChannel = (System.Collections.IDictionary)typeof(InputPlayer).GetField("_claimsByChannel", flags)!.GetValue(rig.Player)!;
            var pool = (System.Collections.ICollection)typeof(InputPlayer).GetField("_claimRefLists", flags)!.GetValue(rig.Player)!;
            int slots = 0;
            foreach (var list in byChannel.Values.Cast<object>().Concat(pool.Cast<object>()))
            {
                var type = list.GetType();
                if (type.GetField("_anyDevice", flags)!.GetValue(list) != null) slots++;
                if (type.GetField("_byDevice", flags)!.GetValue(list) is Array devices) slots += devices.Length;
                if (type.GetField("_farDevices", flags)!.GetValue(list) is System.Collections.ICollection far) slots += far.Count;
            }
            return (byChannel.Count, pool.Count, slots);
        }

        void Cycle(int i)
        {
            int pad = i % 8;
            rig.Player.FeedEvent(new InputEventJoypadButton { Device = pad, ButtonIndex = JoyButton.A, Pressed = true });
            rig.Player.FeedEvent(Rig.KeyEvent(ChurnKeys[i % 4], true));
            rig.Tick();
            if (i % 3 == 0) rig.Player.ForceRemoveContext(contexts[i % 4]);
            if (i % 5 == 0) actions[i % actions.Count].ConsumeInput = !actions[i % actions.Count].ConsumeInput;
            rig.Tick();
            rig.Player.FeedEvent(Rig.KeyEvent(ChurnKeys[i % 4], false));
            rig.Player.Raw.ClearDevice(pad);
            if (i % 3 == 0) rig.Player.AddContext(contexts[i % 4], (i % 4) * 5);
            rig.Tick();
        }

        for (int i = 0; i < 200; i++) Cycle(i);
        var after200 = Kept();
        for (int i = 200; i < 2_000; i++) Cycle(i);
        var after2000 = Kept();
        after2000.Lists.Should().BeLessOrEqualTo(after200.Lists + 0, "the claim lists follow the channels claimed");
        after2000.Pool.Should().BeLessOrEqualTo(Math.Max(after200.Pool, after200.Lists + after200.Pool));
        after2000.Slots.Should().BeLessOrEqualTo(after200.Slots, "per-device answers follow the devices in use, not how often they come and go");
    }
}
