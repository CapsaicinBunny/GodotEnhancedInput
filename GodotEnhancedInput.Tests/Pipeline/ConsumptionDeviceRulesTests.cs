using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Consumption on several devices, against the rules written out (Expected) rather than against the player: pad
/// buttons on a given pad and keys, in three contexts, with and without the claim cache. A binding sees what is held
/// and not used by a consuming binding in a context above; a pad button is used per pad, so a claim on pad 0 never
/// hides the same button on pad 1. Two users on one host each claim only within their own contexts.
/// </summary>
[Collection("Godot")]
public sealed class ConsumptionDeviceRulesTests
{
    private static readonly JoyButton[] Buttons = { JoyButton.A, JoyButton.B, JoyButton.X };
    private static readonly Key[] Keys = { Key.A, Key.S };

    // Input: a key (Pad -1) or a button on pad 0 or 1.
    private readonly record struct Control(int Pad, int Code);

    private sealed record Planned(int Context, Control Control, bool Consumes);

    [Theory]
    [MemberData(nameof(Cases))]
    public void RandomPadsAndKeys_MatchTheRules(int seed, bool cache)
    {
        var random = new Random(seed);
        var planned = new List<Planned>();
        for (int context = 0; context < 3; context++)
            for (int n = random.Next(1, 5); n > 0; n--)
                planned.Add(new Planned(context, RandomControl(random), random.Next(4) != 0));

        using var rig = new Rig();
        rig.Player.UseClaimCache = cache;
        var actions = new List<EnhancedInputAction>();
        var contexts = new[] { Make.Context("C0"), Make.Context("C1"), Make.Context("C2") };
        foreach (var p in planned)
        {
            var action = Make.Action($"a{actions.Count}");
            action.ConsumeInput = p.Consumes;
            contexts[p.Context].Add(action, Source(p.Control));
            actions.Add(action);
        }
        for (int c = 0; c < 3; c++) rig.Add(contexts[c], c * 5);   // C2 has the highest priority

        var held = new HashSet<Control>();
        for (int tick = 0; tick < 80; tick++)
        {
            for (int n = random.Next(0, 4); n > 0; n--)
            {
                var control = RandomControl(random);
                bool press = held.Add(control);
                if (!press) held.Remove(control);
                rig.Player.FeedEvent(Event(control, press));
            }
            rig.Tick();

            var expected = Expected(planned, held);
            for (int i = 0; i < planned.Count; i++)
                rig.Player.GetState(actions[i]).IsInputDown.Should().Be(expected[i],
                    $"seed {seed}, cache {cache}, tick {tick}, C{planned[i].Context} {Describe(planned[i].Control)}{(planned[i].Consumes ? "" : " (not consuming)")}, held {string.Join(" ", held.Select(Describe))}");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TwoUsers_ClaimOnlyWithinTheirOwnContexts(int seed, bool cache)
    {
        var random = new Random(seed);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var players = new[] { Hosted.Runtime(host), Hosted.Runtime(host) };
            var planned = new List<Planned>[2];
            var actions = new List<EnhancedInputAction>[2];
            for (int u = 0; u < 2; u++)
            {
                players[u].UseClaimCache = cache;
                planned[u] = new List<Planned>();
                actions[u] = new List<EnhancedInputAction>();
                var contexts = new[] { Make.Context($"U{u}C0"), Make.Context($"U{u}C1"), Make.Context($"U{u}C2") };
                for (int context = 0; context < 3; context++)
                    for (int n = random.Next(1, 4); n > 0; n--)
                    {
                        var p = new Planned(context, new Control(-1, random.Next(Keys.Length)), random.Next(4) != 0);
                        planned[u].Add(p);
                        var action = Make.Action($"u{u}a{actions[u].Count}");
                        action.ConsumeInput = p.Consumes;
                        contexts[context].Add(action, Source(p.Control));
                        actions[u].Add(action);
                    }
                for (int c = 0; c < 3; c++) players[u].AddContext(contexts[c], c * 5);
            }

            var held = new HashSet<Control>();
            for (int tick = 0; tick < 60; tick++)
            {
                for (int n = random.Next(0, 3); n > 0; n--)
                {
                    var control = new Control(-1, random.Next(Keys.Length));
                    bool press = held.Add(control);
                    if (!press) held.Remove(control);
                    foreach (var player in players) player.FeedEvent(Event(control, press));
                }
                host.Tick(Rig.Dt);
                for (int u = 0; u < 2; u++)
                {
                    var expected = Expected(planned[u], held);
                    for (int i = 0; i < planned[u].Count; i++)
                        players[u].GetState(actions[u][i]).IsInputDown.Should().Be(expected[i],
                            $"seed {seed}, cache {cache}, user {u}, tick {tick}, C{planned[u][i].Context} {Describe(planned[u][i].Control)}, held {string.Join(" ", held.Select(Describe))}");
                }
            }
        }
        finally
        {
            host.Free();
        }
    }

    // The same rules at every input event of a tick, not only at its end: several events per tick, each stamped with its
    // own time (UseEventTimes), a control often pressed and let go within one tick. Each action starts at the event that
    // makes it see its control and completes at the one that takes it away, with that event's time, in that order.
    [Theory]
    [MemberData(nameof(Cases))]
    public void TimestampedEvents_MatchTheRulesAtEveryEvent(int seed, bool cache)
    {
        var random = new Random(seed);
        var planned = new List<Planned>();
        for (int context = 0; context < 3; context++)
            for (int n = random.Next(1, 5); n > 0; n--)
                planned.Add(new Planned(context, RandomControl(random), random.Next(4) != 0));

        ulong now = 1_000_000;
        using var rig = new Rig();
        rig.Player.UseClaimCache = cache;
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        var actions = new List<EnhancedInputAction>();
        var contexts = new[] { Make.Context("C0"), Make.Context("C1"), Make.Context("C2") };
        var seen = new List<List<(ActionEvents Event, double At)>>();
        foreach (var p in planned)
        {
            var action = Make.Action($"a{actions.Count}");
            action.ConsumeInput = p.Consumes;
            contexts[p.Context].Add(action, Source(p.Control));
            var log = new List<(ActionEvents, double)>();
            rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e => log.Add((e.Event, e.Timestamp)));
            actions.Add(action);
            seen.Add(log);
        }
        for (int c = 0; c < 3; c++) rig.Add(contexts[c], c * 5);
        rig.Tick();
        now += 16_667;

        var expected = planned.Select(_ => new List<(ActionEvents Event, double At)>()).ToList();
        var held = new HashSet<Control>();
        var down = Expected(planned, held);
        for (int tick = 0; tick < 80; tick++)
        {
            ulong start = now;
            int events = random.Next(0, 6);
            for (int n = 0; n < events; n++)
            {
                // Mostly a control already touched this tick: pressed and let go within one tick.
                var control = RandomControl(random);
                bool press = held.Add(control);
                if (!press) held.Remove(control);
                now = start + (ulong)(n + 1) * 2_000;
                rig.Player.FeedEvent(Event(control, press));
                var after = Expected(planned, held);
                double at = now / 1_000_000.0;
                for (int i = 0; i < planned.Count; i++)
                {
                    if (after[i] && !down[i]) expected[i].Add((ActionEvents.Started, at));
                    else if (!after[i] && down[i]) expected[i].Add((ActionEvents.Completed, at));
                }
                down = after;
            }
            now = start + 16_667;
            rig.Tick();
        }
        for (int i = 0; i < planned.Count; i++)
        {
            var got = seen[i].Select(e => (e.Event, Math.Round(e.At, 6))).ToList();
            var want = expected[i].Select(e => (e.Event, Math.Round(e.At, 6))).ToList();
            got.Should().Equal(want, $"seed {seed}, cache {cache}, C{planned[i].Context} {Describe(planned[i].Control)}{(planned[i].Consumes ? "" : " (not consuming)")}");
        }
        expected.Sum(e => e.Count).Should().BeGreaterThan(0, "the script presses something");
    }

    public static IEnumerable<object[]> Cases()
        => from seed in Enumerable.Range(1, 30) from cache in new[] { true, false } select new object[] { seed, cache };

    private static Control RandomControl(Random random)
        => random.Next(3) == 0 ? new Control(-1, random.Next(Keys.Length)) : new Control(random.Next(2), random.Next(Buttons.Length));

    private static InputSource Source(Control c) => c.Pad < 0 ? InputSource.ForKey(Keys[c.Code]) : InputSource.ForJoyButton(Buttons[c.Code], c.Pad);

    private static InputEvent Event(Control c, bool pressed)
        => c.Pad < 0 ? Rig.KeyEvent(Keys[c.Code], pressed) : new InputEventJoypadButton { Device = c.Pad, ButtonIndex = Buttons[c.Code], Pressed = pressed };

    private static string Describe(Control c) => c.Pad < 0 ? Keys[c.Code].ToString() : $"pad{c.Pad}:{Buttons[c.Code]}";

    // The rules: contexts from the highest priority down; a binding sees a held control no context above uses; a
    // consuming binding that sees its control uses it, hidden from every context below, never from its own.
    private static bool[] Expected(List<Planned> planned, HashSet<Control> held)
    {
        var down = new bool[planned.Count];
        var used = new HashSet<Control>();
        for (int context = 2; context >= 0; context--)
        {
            var usedHere = new List<Control>();
            for (int i = 0; i < planned.Count; i++)
            {
                var p = planned[i];
                if (p.Context != context) continue;
                down[i] = held.Contains(p.Control) && !used.Contains(p.Control);
                if (p.Consumes && down[i]) usedHere.Add(p.Control);
            }
            used.UnionWith(usedHere);
        }
        return down;
    }
}
