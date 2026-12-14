using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// An action below a conditional claim (a key with modifiers, an input on any device) is evaluated at an event on what
/// that claim reads only when what it claims changes there (InputPlayer.Consumption.cs, ClaimsChange): an evaluation at an
/// event that changes nothing the action sees would end a one-shot at that event instead of at the next frame, or split
/// its time there (owner decision 1, Step 6 follow-ups: an extra internal evaluation must not shorten an edge's
/// observable lifetime). Checked against asking every action at every event whether its input claimed from above
/// changed (CheckEveryActionsClaimsAtEachEvent), with every public query taken after every step: the same edges, phase,
/// value, events, snapshot and callbacks. (Evaluating every action at every event, EvaluateEveryActionAtEachEvent, is
/// not such a reference: it ends one-shots and completes holds at events, which is why it is compared on tick-final
/// state only, in ConsumptionArbitrationTests.)
/// </summary>
[Collection("Godot")]
public class ExtraEvaluationTests(EngineFixture fixture)
{
    private static readonly Key[] Keys = { Key.A, Key.S, Key.D, Key.Shift, Key.Ctrl, Key.Space };
    // Two pad buttons on any pad, pressed on pad 0 or 1: claims on any device take the pad the reading takes.
    private static readonly JoyButton[] Buttons = { JoyButton.A, JoyButton.B };

    // What public code sees of every action after a step: its input edges this tick, phase, value, the events of the
    // tick and the snapshot a user (and process or physics code) reads.
    private sealed class Probe(List<EnhancedInputAction> actions, List<string> into) : IStepObserver
    {
        public void StepEvaluated(InputPlayer player, ulong tick, ProfiledStepKind kind, double secondsIntoTick)
        {
            foreach (var action in actions)
            {
                var snapshot = player.SnapshotOf(action);
                into.Add($"{tick} {kind} {action.Name}: edges {player.GetInputEdges(action)} pressed {player.WasPressed(action)} released {player.WasReleased(action)} " +
                    $"triggered {player.IsTriggered(action)} value {player.GetValue(action)} snapshot {snapshot.Phase} {snapshot.Value} {snapshot.InputEdges} {snapshot.Events} {snapshot.PressCount}/{snapshot.ReleaseCount} {snapshot.TriggeredCount}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ActionsEvaluatedAtMoreEvents_LookTheSameAtEveryStep(int seed)
    {
        var random = new Random(seed);
        // Three contexts of keys and chords with assorted triggers; a condition on another action and a two-key macro in
        // the lowest one, so cross-action reads and sequences are evaluated at the same steps.
        var plan = new List<(int Context, Key Key, Key? With, JoyButton? Button, int Trigger, bool Consumes)>();
        for (int context = 0; context < 3; context++)
            for (int n = random.Next(2, 6); n > 0; n--)
            {
                var key = Keys[random.Next(Keys.Length)];
                Key? with = random.Next(3) == 0 ? Keys[random.Next(Keys.Length)] : null;
                if (with == key) with = null;
                JoyButton? button = random.Next(4) == 0 ? Buttons[random.Next(Buttons.Length)] : null;
                plan.Add((context, key, with, button, random.Next(5), random.Next(5) != 0));
            }
        Key watchedKey = Keys[random.Next(Keys.Length)], first = Keys[random.Next(Keys.Length)], second = Keys[random.Next(Keys.Length)];
        int watchedIndex = random.Next(plan.Count);

        (Rig Rig, List<string> Seen) Build()
        {
            var rig = new Rig();
            var actions = new List<EnhancedInputAction>();
            var contexts = new[] { Make.Context("C0"), Make.Context("C1"), Make.Context("C2") };
            foreach (var p in plan)
            {
                var action = Make.Action($"a{actions.Count}");
                action.ConsumeInput = p.Consumes;
                var source = p.Button is { } button ? InputSource.ForJoyButton(button)
                    : p.With is { } with ? InputSource.WithModifiers(p.Key, with) : InputSource.ForKey(p.Key);
                var binding = contexts[p.Context].Add(action, source);
                InputTrigger trigger = p.Trigger switch
                {
                    1 => new PressedTrigger(),
                    2 => new HoldTrigger { HoldSeconds = 0.03f },
                    3 => new TapTrigger { TapSeconds = 0.05f },
                    4 => new ReleasedTrigger(),
                    _ => null,
                };
                if (trigger != null) binding.Triggers.Add(trigger);
                actions.Add(action);
            }
            var watcher = Make.Action("watcher");
            contexts[0].Add(watcher, InputSource.ForKey(watchedKey)).Triggers.Add(new ConditionTrigger { Condition = ActionHeldCondition.Of(actions[watchedIndex]) });
            actions.Add(watcher);
            var macro = Make.Action("macro");
            var sequence = InputSequence.Chain(PressNode.Of(InputSource.ForKey(first)), new PressNode { Input = InputSource.ForKey(second), MaxSeconds = 0.05f });
            contexts[0].Add(macro, InputSource.Nothing()).Triggers.Add(new SequenceTrigger { Sequence = sequence });
            actions.Add(macro);
            for (int c = 0; c < 3; c++) rig.Add(contexts[c], c * 5);
            var seen = new List<string>();
            foreach (var action in actions)
            {
                var name = action.Name;
                rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Ongoing | ActionEvents.Completed | ActionEvents.Canceled,
                    e => seen.Add($"callback {name} {e.Event} {e.EndReason}"));
            }
            rig.Player.StepObserver = new Probe(actions, seen);
            return (rig, seen);
        }

        var (rig, seen) = Build();
        var (everything, seenToo) = Build();
        everything.Player.CheckEveryActionsClaimsAtEachEvent = true;
        using (rig)
        using (everything)
        {
            var held = new HashSet<Key>();
            var heldButtons = new HashSet<(int, JoyButton)>();
            for (int tick = 0; tick < 60; tick++)
            {
                for (int n = random.Next(0, 4); n > 0; n--)
                {
                    if (random.Next(4) == 0)
                    {
                        var pad = (random.Next(2), Buttons[random.Next(Buttons.Length)]);
                        bool down = heldButtons.Add(pad);
                        if (!down) heldButtons.Remove(pad);
                        foreach (var r in new[] { rig, everything })
                            r.Player.FeedEvent(new InputEventJoypadButton { Device = pad.Item1, ButtonIndex = pad.Item2, Pressed = down });
                        continue;
                    }
                    var key = Keys[random.Next(Keys.Length)];
                    bool press = held.Add(key);
                    if (!press) held.Remove(key);
                    foreach (var r in new[] { rig, everything })
                        if (press) r.Press(key);
                        else r.Release(key);
                }
                rig.Tick();
                everything.Tick();
            }
        }
        seen.Count.Should().BeGreaterThan(0);
        // Within one step, callbacks of different actions come in the order the actions are evaluated, which follows how
        // they were found (the reference finds them by asking every action): each action's own callbacks keep their order.
        static List<string> ByAction(List<string> lines)
        {
            var result = new List<string>(lines.Count);
            for (int i = 0; i < lines.Count;)
            {
                if (!lines[i].StartsWith("callback ")) { result.Add(lines[i++]); continue; }
                int end = i;
                while (end < lines.Count && lines[end].StartsWith("callback ")) end++;
                result.AddRange(lines.Skip(i).Take(end - i).OrderBy(line => line.Split(' ')[1], StringComparer.Ordinal));
                i = end;
            }
            return result;
        }
        seen = ByAction(seen);
        seenToo = ByAction(seenToo);
        int at = 0;
        while (at < seen.Count && at < seenToo.Count && seen[at] == seenToo[at]) at++;
        string Around(List<string> lines) => string.Join("\n", lines.Skip(Math.Max(0, at - 12)).Take(16));
        at.Should().Be(Math.Max(seen.Count, seenToo.Count), $"seed {seed}: evaluated where its claimed input changes, an action looks the same as when every action is asked; first difference at line {at}:\nNORMAL\n{Around(seen)}\nEVERYTHING\n{Around(seenToo)}\n");
    }

    // What one action looks like to public code after each step: tick, step kind, phase, triggered, edges, events.
    private sealed class Watch(EnhancedInputAction action, List<string> into) : IStepObserver
    {
        public void StepEvaluated(InputPlayer player, ulong tick, ProfiledStepKind kind, double secondsIntoTick)
        {
            var snapshot = player.SnapshotOf(action);
            into.Add($"{tick} {kind}: {snapshot.Phase} triggered {player.IsTriggered(action)} edges {player.GetInputEdges(action)} events {snapshot.Events}");
        }
    }

    [Fact]
    public void AnEventOnAChordAbove_ThatDoesNotChangeWhatItClaims_LeavesAOneShotBelowTriggeredUntilTheNextFrame()
    {
        // Ctrl+Shift+S above, consuming; a one-shot on Ctrl below. Shift alone changes nothing the chord claims (it claims
        // only with every part held), so the one-shot fired by Ctrl stays triggered through the next tick's events and
        // ends at that tick's frame, as it does with no chord above (concepts.md, the tick).
        var save = Make.Action("save");
        var ctrl = Make.Action("ctrl");
        var shift = Make.Action("shift");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl), new PressedTrigger()), Make.Bind(shift, InputSource.ForKey(Key.Shift))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl, Key.Shift))), 10);
        var seen = new List<string>();
        rig.Player.StepObserver = new Watch(ctrl, seen);
        rig.Press(Key.Ctrl).Tick();
        seen.Clear();
        rig.Press(Key.Shift).Tick();
        seen.Should().Equal(new[]
        {
            "2 Event: Triggered triggered True edges None events None",
            "2 Frame: Idle triggered False edges None events Completed",
        }, "the chord's claim did not change at the Shift event, so the one-shot below is not evaluated there");

        // Unless the chord completes: S takes Ctrl and Shift from below at that very event.
        var shiftEvents = new List<string>();
        rig.Player.Bind(shift, ActionEvents.Canceled, e => shiftEvents.Add($"{e.Event} {e.EndReason}"));
        rig.Press(Key.S).Tick();
        rig.Player.GetState(save).Phase.Should().Be(TriggerPhase.Triggered);
        shiftEvents.Should().Equal("Canceled Blocked");
    }

    [Fact]
    public void AChordAboveTakingInputAlreadyTakenFromAnAction_LeavesThatActionUnevaluated()
    {
        // Ctrl+Shift+S on top; a consuming Ctrl in the middle, so Ctrl is already taken from the bottom while held. The
        // bottom action reads Ctrl and D (a one-shot): completing the chord takes Ctrl again, which changes nothing the
        // bottom sees, so its one-shot from D still ends at the frame. The middle one loses Ctrl at that event.
        var save = Make.Action("save");
        var grab = Make.Action("grab");
        var mixed = Make.Action("mixed");
        using var rig = new Rig()
            .Add(Make.Context("Bottom", Make.Bind(mixed, InputSource.ForKey(Key.Ctrl)), Make.Bind(mixed, InputSource.ForKey(Key.D), new PressedTrigger())), 0)
            .Add(Make.Context("Middle", Make.Bind(grab, InputSource.ForKey(Key.Ctrl))), 10)
            .Add(Make.Context("Top", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl, Key.Shift))), 20);
        var grabEvents = new List<string>();
        rig.Player.Bind(grab, ActionEvents.Canceled, e => grabEvents.Add($"{e.Event} {e.EndReason}"));
        var seen = new List<string>();
        rig.Player.StepObserver = new Watch(mixed, seen);
        rig.Press(Key.Ctrl).Press(Key.Shift).Press(Key.D).Tick();
        rig.Player.IsTriggered(mixed).Should().BeTrue();
        seen.Clear();
        rig.Press(Key.S).Tick();
        rig.Player.GetState(save).Phase.Should().Be(TriggerPhase.Triggered);
        grabEvents.Should().Equal("Canceled Blocked");
        seen.Should().Equal(new[]
        {
            "2 Event: Triggered triggered True edges None events None",
            "2 Frame: Idle triggered False edges None events Completed",
        }, "what the chord took was already taken from the bottom action");
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 40).Select(s => new object[] { s });
}
