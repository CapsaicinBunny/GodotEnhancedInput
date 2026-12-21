using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The claim cache (InputPlayer.CachedClaimingRank) against the same player working every claim out afresh
/// (UseClaimCache off). Random contexts mix keys, chords, pad buttons and axes, mouse buttons and virtual controls, with
/// stateful triggers; callbacks change things in the middle of a tick (enabling actions, removing and re-adding
/// contexts, injecting input, moving virtual controls, flipping ConsumeInput). Both players are fed the same, and every
/// action's state and every event must match tick by tick.
/// </summary>
[Collection("Godot")]
public sealed class ClaimCacheDifferentialTests
{
    private const ActionEvents Phases = ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Ongoing | ActionEvents.Completed | ActionEvents.Canceled;

    private enum Kind { Key, Chord, PadButton, PadAxis, Mouse, Virtual }

    private static readonly Key[] Keys = { Key.A, Key.S, Key.D, Key.Ctrl, Key.Shift };
    private static readonly JoyButton[] Buttons = { JoyButton.A, JoyButton.B };
    private static readonly MouseButton[] Mice = { MouseButton.Left, MouseButton.Right };
    private static readonly string[] Virtuals = { "v0", "v1" };

    private sealed record Planned(int Context, Kind Kind, int Input, int With, int Device, int Trigger, bool Consumes);

    // What a callback does when its action triggers (the same on both players).
    private sealed record Reaction(int Action, int What, int Target);

    private sealed class Built : IDisposable
    {
        public Rig Rig = new();
        public readonly List<EnhancedInputAction> Actions = new();
        public readonly List<EnhancedInputMappingContext> Contexts = new();
        public readonly List<string> Log = new();
        public void Dispose() => Rig.Dispose();
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheCachedClaims_MatchClaimsWorkedOutAfresh_ThroughMidTickChanges(int seed)
    {
        var random = new Random(seed);
        int contextCount = random.Next(2, 5);
        var priorities = Enumerable.Range(0, contextCount).Select(_ => random.Next(0, 4) * 5).ToArray();
        var planned = new List<Planned>();
        for (int context = 0; context < contextCount; context++)
            for (int n = random.Next(1, 5); n > 0; n--)
            {
                var kind = (Kind)random.Next(6);
                planned.Add(new Planned(context, kind, random.Next(5), random.Next(5), random.Next(3) - 1, random.Next(5), random.Next(4) != 0));
            }
        planned.RemoveAll(p => p.Kind == Kind.Chord && Keys[p.Input] == Keys[p.With]);
        var reactions = new List<Reaction>();
        for (int n = random.Next(0, 5); n > 0; n--) reactions.Add(new Reaction(random.Next(planned.Count), random.Next(6), random.Next(Math.Max(1, planned.Count))));

        Built Build(bool cached)
        {
            var b = new Built();
            b.Rig.Player.UseClaimCache = cached;
            b.Rig.Player.VerifyClaimCache = false;   // differences must show as different input, not as the self-check
            for (int c = 0; c < contextCount; c++) b.Contexts.Add(Make.Context($"C{c}"));
            foreach (var p in planned)
            {
                var action = Make.Action($"a{b.Actions.Count}", p.Kind is Kind.PadAxis or Kind.Virtual ? ActionValueKind.Axis1D : ActionValueKind.Digital);
                action.ConsumeInput = p.Consumes;
                var source = p.Kind switch
                {
                    Kind.Key => InputSource.ForKey(Keys[p.Input]),
                    Kind.Chord => InputSource.WithModifiers(Keys[p.Input], Keys[p.With]),
                    Kind.PadButton => InputSource.ForJoyButton(Buttons[p.Input % 2], p.Device),
                    Kind.PadAxis => InputSource.ForJoyAxis(JoyAxis.LeftX, p.Device),
                    Kind.Mouse => InputSource.ForMouseButton(Mice[p.Input % 2]),
                    _ => InputSource.ForVirtual(Virtuals[p.Input % 2]),
                };
                Resource trigger = p.Trigger switch
                {
                    1 => new HoldTrigger { HoldSeconds = 0.05f },
                    2 => new PulseTrigger { IntervalSeconds = 0.05f },
                    3 => new PressedTrigger(),
                    _ => null,
                };
                if (trigger != null) b.Contexts[p.Context].Add(action, source, trigger);
                else b.Contexts[p.Context].Add(action, source);
                b.Actions.Add(action);
            }
            for (int c = 0; c < contextCount; c++) b.Rig.Add(b.Contexts[c], priorities[c]);
            var player = b.Rig.Player;
            for (int i = 0; i < b.Actions.Count; i++)
            {
                string name = b.Actions[i].Name;
                player.Bind(b.Actions[i], Phases, e => b.Log.Add($"{player.TickCount} {name} {e.Event} {e.EndReason}"));
            }
            foreach (var r in reactions)
            {
                var target = b.Actions[r.Target];
                var context = b.Contexts[planned[r.Target].Context];
                int priority = priorities[planned[r.Target].Context];
                player.Bind(b.Actions[r.Action], ActionEvents.Triggered, _ =>
                {
                    switch (r.What)
                    {
                        case 0: player.SetActionEnabled(target, !player.IsActionEnabled(target)); break;
                        case 1: if (!player.ForceRemoveContext(context)) player.AddContext(context, priority); break;
                        case 2: player.InjectInput(target, 1f); break;
                        case 3: player.SetVirtualControl(Virtuals[r.Target % 2], player.TickCount % 2 == 0 ? 1f : 0f); break;
                        case 4: target.ConsumeInput = !target.ConsumeInput; break;
                        default: player.AddContext(context, priority == 0 ? 15 : 0); break;
                    }
                });
            }
            return b;
        }

        using var cached = Build(true);
        using var fresh = Build(false);
        var held = new HashSet<(int, int)>();
        void Feed(InputEvent e) { cached.Rig.Player.FeedEvent(e); fresh.Rig.Player.FeedEvent(e); }

        for (int tick = 0; tick < 90; tick++)
        {
            for (int n = random.Next(0, 4); n > 0; n--)
            {
                int what = random.Next(5);
                int which = random.Next(5);
                int device = random.Next(2);
                switch (what)
                {
                    case 0:
                    case 1:
                    {
                        bool press = held.Add((0, which));
                        if (!press) held.Remove((0, which));
                        Feed(Rig.KeyEvent(Keys[which], press));
                        break;
                    }
                    case 2:
                    {
                        bool press = held.Add((1 + device, which % 2));
                        if (!press) held.Remove((1 + device, which % 2));
                        Feed(new InputEventJoypadButton { Device = device, ButtonIndex = Buttons[which % 2], Pressed = press });
                        break;
                    }
                    case 3:
                        Feed(new InputEventJoypadMotion { Device = device, Axis = JoyAxis.LeftX, AxisValue = (float)(random.NextDouble() * 2 - 1) });
                        break;
                    default:
                    {
                        bool press = held.Add((3, which % 2));
                        if (!press) held.Remove((3, which % 2));
                        Feed(new InputEventMouseButton { ButtonIndex = Mice[which % 2], Pressed = press });
                        break;
                    }
                }
            }
            if (random.Next(6) == 0)
            {
                float value = (float)random.NextDouble();
                string name = Virtuals[random.Next(2)];
                cached.Rig.Player.SetVirtualControl(name, value);
                fresh.Rig.Player.SetVirtualControl(name, value);
            }
            cached.Rig.Tick();
            fresh.Rig.Tick();

            for (int i = 0; i < planned.Count; i++)
            {
                var a = cached.Rig.Player.GetState(cached.Actions[i]);
                var b = fresh.Rig.Player.GetState(fresh.Actions[i]);
                (a.Phase, a.IsInputDown, a.Value.Raw).Should().Be((b.Phase, b.IsInputDown, b.Value.Raw),
                    $"seed {seed}, tick {tick}, action a{i} ({planned[i]})");
            }
        }
        cached.Log.Should().Equal(fresh.Log, $"seed {seed}: the same events in the same order");
    }

    // A stage that writes raw input while the tick evaluates (a custom trigger setting a virtual control): bindings
    // evaluated after it in the same step must see the claims as they now are. The writer's context sits above, between
    // or below the two contexts that share the control, and the value flips every tick.
    [Theory]
    [InlineData(20)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(-5)]
    public void AControlWrittenByAStageMidTick_ChangesTheClaimsOfBindingsEvaluatedAfterIt(int writerPriority)
    {
        Built Build(bool cached)
        {
            var b = new Built();
            var player = b.Rig.Player;
            player.UseClaimCache = cached;
            player.VerifyClaimCache = false;
            var writer = Make.Action("writer");
            var upper = Make.Action("upper", ActionValueKind.Axis1D);
            var lower = Make.Action("lower", ActionValueKind.Axis1D);
            upper.ConsumeInput = true;
            var write = new CodeTrigger
            {
                RoleOf = TriggerRole.Explicit,
                Rule = _ => { player.SetVirtualControl("v0", player.TickCount % 2 == 0 ? 1f : 0f); return TriggerPhase.Triggered; },
            };
            b.Contexts.Add(Make.Context("Writer"));
            b.Contexts[0].Add(writer, InputSource.ForKey(Key.A), write);
            b.Contexts.Add(Make.Context("Upper"));
            b.Contexts[1].Add(upper, InputSource.ForVirtual("v0"));
            b.Contexts.Add(Make.Context("Lower"));
            b.Contexts[2].Add(lower, InputSource.ForVirtual("v0"));
            var middle = Make.Action("middle", ActionValueKind.Axis1D);
            b.Contexts.Add(Make.Context("Middle"));
            b.Contexts[3].Add(middle, InputSource.ForVirtual("v0"));
            b.Rig.Add(b.Contexts[0], writerPriority).Add(b.Contexts[1], 10).Add(b.Contexts[2], 0).Add(b.Contexts[3], 7);
            b.Actions.AddRange(new[] { writer, upper, lower, middle });
            foreach (var action in b.Actions)
            {
                string name = action.Name;
                player.Bind(action, Phases, e => b.Log.Add($"{player.TickCount} {name} {e.Event} {e.EndReason}"));
            }
            return b;
        }

        using var cached = Build(true);
        using var fresh = Build(false);
        cached.Rig.Press(Key.A);
        fresh.Rig.Press(Key.A);
        for (int tick = 0; tick < 12; tick++)
        {
            cached.Rig.Tick();
            fresh.Rig.Tick();
            for (int i = 0; i < 4; i++)
            {
                var a = cached.Rig.Player.GetState(cached.Actions[i]);
                var b = fresh.Rig.Player.GetState(fresh.Actions[i]);
                (a.Phase, a.IsInputDown, a.Value.Raw).Should().Be((b.Phase, b.IsInputDown, b.Value.Raw), $"writer at {writerPriority}, tick {tick}, {cached.Actions[i].Name}");
            }
        }
        cached.Log.Should().Equal(fresh.Log);
        fresh.Log.Should().Contain(l => l.Contains("upper"), "the written control reaches the upper binding");
    }

    // The same with an InputMap action, which a player reads live from Godot's Input: a stage pressing or releasing it
    // mid-tick changes what it reads with no input event at all, so its claims must never be kept.
    [Theory]
    [InlineData(20)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(-5)]
    public void AnInputMapActionPressedByAStageMidTick_ChangesTheClaimsOfBindingsEvaluatedAfterIt(int writerPriority)
    {
        const string map = "gei_claim_cache_map";
        static void Put(bool down) { if (down) Input.ActionPress(map); else Input.ActionRelease(map); }
        if (!InputMap.HasAction(map)) InputMap.AddAction(map);
        try
        {
            Built Build(bool cached)
            {
                var b = new Built();
                var player = b.Rig.Player;
                player.UseClaimCache = cached;
                player.VerifyClaimCache = false;
                player.PollInputMap = true;
                var writer = Make.Action("writer");
                var upper = Make.Action("upper");
                var lower = Make.Action("lower");
                upper.ConsumeInput = true;
                var write = new CodeTrigger { Rule = _ => { Put(player.TickCount % 2 == 0); return TriggerPhase.Triggered; } };
                b.Contexts.Add(Make.Context("Writer"));
                b.Contexts[0].Add(writer, InputSource.ForKey(Key.A), write);
                b.Contexts.Add(Make.Context("Upper"));
                b.Contexts[1].Add(upper, InputSource.ForInputMapAction(map));
                b.Contexts.Add(Make.Context("Lower"));
                b.Contexts[2].Add(lower, InputSource.ForInputMapAction(map));
                var middle = Make.Action("middle");
                b.Contexts.Add(Make.Context("Middle"));
                b.Contexts[3].Add(middle, InputSource.ForInputMapAction(map));
                b.Rig.Add(b.Contexts[0], writerPriority).Add(b.Contexts[1], 10).Add(b.Contexts[2], 0).Add(b.Contexts[3], 7);
                b.Actions.AddRange(new[] { writer, upper, lower, middle });
                foreach (var action in b.Actions)
                {
                    string name = action.Name;
                    player.Bind(action, Phases, e => b.Log.Add($"{player.TickCount} {name} {e.Event} {e.EndReason}"));
                }
                return b;
            }

            using var cached = Build(true);
            using var fresh = Build(false);
            cached.Rig.Press(Key.A);
            fresh.Rig.Press(Key.A);
            bool before = false;
            for (int tick = 0; tick < 12; tick++)
            {
                // Each player starts its tick from the same Input state (Input is Godot's, shared by both).
                Put(before);
                cached.Rig.Tick();
                Put(before);
                fresh.Rig.Tick();
                before = Input.IsActionPressed(map);
                for (int i = 0; i < 4; i++)
                {
                    var a = cached.Rig.Player.GetState(cached.Actions[i]);
                    var b = fresh.Rig.Player.GetState(fresh.Actions[i]);
                    (a.Phase, a.IsInputDown, a.Value.Raw).Should().Be((b.Phase, b.IsInputDown, b.Value.Raw), $"writer at {writerPriority}, tick {tick}, {cached.Actions[i].Name}");
                }
            }
            cached.Log.Should().Equal(fresh.Log);
            fresh.Log.Should().Contain(l => l.Contains("upper"), "the pressed action reaches the upper binding");
        }
        finally
        {
            Input.ActionRelease(map);
            InputMap.EraseAction(map);
        }
    }

    // A stage changing the claimants mid-tick (the claiming action enabled or not, its context removed and added back,
    // its ConsumeInput flipped) while a key stays held: bindings asked before and after the change in the same step.
    [Theory]
    [MemberData(nameof(ClaimantChanges))]
    public void AClaimantChangedByAStageMidTick_ChangesTheClaimsOfBindingsEvaluatedAfterIt(int writerPriority, int what)
    {
        Built Build(bool cached)
        {
            var b = new Built();
            var player = b.Rig.Player;
            player.UseClaimCache = cached;
            player.VerifyClaimCache = false;
            var writer = Make.Action("writer");
            var upper = Make.Action("upper");
            var middle = Make.Action("middle");
            var lower = Make.Action("lower");
            upper.ConsumeInput = true;
            b.Contexts.Add(Make.Context("Writer"));
            b.Contexts.Add(Make.Context("Upper"));
            b.Contexts.Add(Make.Context("Lower"));
            b.Contexts.Add(Make.Context("Middle"));
            var upperContext = b.Contexts[1];
            var write = new CodeTrigger
            {
                Rule = _ =>
                {
                    bool even = player.TickCount % 2 == 0;
                    switch (what)
                    {
                        case 0: player.SetActionEnabled(upper, even); break;
                        case 1: if (even) { if (!player.HasContext(upperContext)) player.AddContext(upperContext, 10); } else player.ForceRemoveContext(upperContext); break;
                        case 2: upper.ConsumeInput = even; break;
                        default: if (even) player.AddContext(upperContext, 10); break;   // added again: what it ignored is let go

                    }
                    return TriggerPhase.Triggered;
                },
            };
            b.Contexts[0].Add(writer, InputSource.ForKey(Key.A), write);
            b.Contexts[1].Add(upper, InputSource.ForKey(Key.S));
            b.Contexts[2].Add(lower, InputSource.ForKey(Key.S));
            b.Contexts[3].Add(middle, InputSource.ForKey(Key.S));
            b.Rig.Add(b.Contexts[0], writerPriority).Add(b.Contexts[2], 0).Add(b.Contexts[3], 7);
            if (what != 3) b.Rig.Add(upperContext, 10);   // 3: added while S is held, so it ignores S until added again
            b.Actions.AddRange(new[] { writer, upper, lower, middle });
            foreach (var action in b.Actions)
            {
                string name = action.Name;
                player.Bind(action, Phases, e => b.Log.Add($"{player.TickCount} {name} {e.Event} {e.EndReason}"));
            }
            return b;
        }

        using var cached = Build(true);
        using var fresh = Build(false);
        cached.Rig.Press(Key.A).Press(Key.S);
        fresh.Rig.Press(Key.A).Press(Key.S);
        if (what == 3)
        {
            // Added while S is held, with the option, so it ignores S until S is let go or it is added again without it.
            var ignoring = new ContextOptions { IgnoreHeldSourcesUntilReleased = true };
            cached.Rig.Tick().Player.AddContext(cached.Contexts[1], 10, ignoring);
            fresh.Rig.Tick().Player.AddContext(fresh.Contexts[1], 10, ignoring);
        }
        for (int tick = 0; tick < 12; tick++)
        {
            if (tick == 6) { cached.Rig.Release(Key.S); fresh.Rig.Release(Key.S); }
            if (tick == 8) { cached.Rig.Press(Key.S); fresh.Rig.Press(Key.S); }
            cached.Rig.Tick();
            fresh.Rig.Tick();
            for (int i = 0; i < 4; i++)
            {
                var a = cached.Rig.Player.GetState(cached.Actions[i]);
                var b = fresh.Rig.Player.GetState(fresh.Actions[i]);
                (a.Phase, a.IsInputDown).Should().Be((b.Phase, b.IsInputDown), $"writer at {writerPriority}, change {what}, tick {tick}, {cached.Actions[i].Name}");
            }
        }
        cached.Log.Should().Equal(fresh.Log);
    }

    public static IEnumerable<object[]> ClaimantChanges()
        => from priority in new[] { 20, 8, 5, -5 } from what in new[] { 0, 1, 2, 3 } select new object[] { priority, what };

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 60).Select(s => new object[] { s });
}
