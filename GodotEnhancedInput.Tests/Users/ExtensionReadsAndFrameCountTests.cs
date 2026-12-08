using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4e (second part). Extensions read users, never the internal runtime: a trigger, condition, modifier
/// or sequence node reads another action as of the step being evaluated through its context, mid-tick, in step order
/// and whatever order the bindings are listed in. A frame's event counts stay exact past the bounded event log.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionReadsAndFrameCountTests
{
    private static InputEventKey Key(Key key, bool pressed) => Rig.KeyEvent(key, pressed);

    [Fact]
    public void ACustomTrigger_ReadsAnotherAction_AsOfEachStep()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var shift = Make.Action("ext_shift");
            var dash = Make.Action("ext_dash");
            var seen = new List<(bool Read, TriggerPhase Phase, bool Down, InputUser User)>();
            var trigger = new CodeTrigger
            {
                Rule = ctx =>
                {
                    seen.Add((ctx.Read<bool>(shift), ctx.GetPhase(shift), ctx.IsInputDown(shift), ctx.User));
                    return ctx.Read<bool>(shift) && ctx.Magnitude > 0 ? TriggerPhase.Triggered : TriggerPhase.Idle;
                },
            };
            var user = host.CreateUser(InputRoute.Manual());
            // The dash binding is listed first: shift is evaluated first when the trigger asks, whatever the order.
            user.PushContext(Make.Context("c", Make.Bind(dash, global::Godot.Key.D, trigger), Make.Bind(shift, global::Godot.Key.Shift)));

            // One tick, three steps: D down, Shift down, Shift up.
            user.Feed(Key(global::Godot.Key.D, true));
            user.Feed(Key(global::Godot.Key.Shift, true));
            user.Feed(Key(global::Godot.Key.Shift, false));
            host.Tick(Rig.Dt);

            Assert.All(seen, s => Assert.Same(user, s.User));
            var reads = seen.Select(s => s.Read).ToList();
            int on = reads.IndexOf(true);
            Assert.True(on > 0, "before Shift went down, the trigger read it up");
            Assert.False(reads[0]);
            Assert.Contains(false, reads.Skip(on));               // and after it went up again, within the same tick
            Assert.Equal(TriggerPhase.Triggered, seen[on].Phase);
            Assert.True(seen[on].Down);
            Assert.True(user.WasTriggered(dash), "the dash fired in the step Shift was held");
            Assert.False(user.IsTriggered(shift));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnActionListedLater_IsEvaluatedFirst_WhenAnExtensionReadsIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var modifierKey = Make.Action("ext_later");
            var combo = Make.Action("ext_combo");
            var reads = new List<bool>();
            var trigger = new CodeTrigger
            {
                Rule = ctx =>
                {
                    reads.Add(ctx.Read<bool>(modifierKey));
                    return reads[^1] && ctx.Magnitude > 0 ? TriggerPhase.Triggered : TriggerPhase.Idle;
                },
            };
            var user = host.CreateUser(InputRoute.Manual());
            // Both on the same key, the reader listed first: in the step of the press, the other action has not been
            // evaluated yet when the trigger asks, so the read evaluates it first.
            user.PushContext(Make.Context("c", Make.Bind(combo, global::Godot.Key.C, trigger), Make.Bind(modifierKey, global::Godot.Key.C)));
            user.Feed(Key(global::Godot.Key.C, true));
            host.Tick(Rig.Dt);
            Assert.True(reads[0], "the read sees the other action as of this step, not the step before");
            Assert.True(user.WasStarted(combo));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AReadOutsideATick_CreatesNoState()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var never = Make.Action("ext_never_held");
            var user = host.CreateUser(InputRoute.Manual());
            var condition = PredicateCondition.Of(ctx => ctx.Read<bool>(never) || ctx.IsInputDown(never) || ctx.GetPhase(never) != TriggerPhase.Idle);
            Assert.False(condition.Evaluate(user));
            Assert.False(user.State.Runtime.TryPeekState(never, out _), "a look from game code makes no state for an unknown action");
        }
        finally { host.Free(); }
    }

    private const string GatedSource = """
        extends RefCounted
        var reads := []
        func check(scope) -> bool:
            var held: bool = scope.held("ext_gd_gate")
            reads.append(held)
            return held
        """;

    [Fact]
    public void AGDScriptPredicate_ReadsAnotherAction_AsOfEachStep()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var gate = Make.Action("ext_gd_gate");
            var fire = Make.Action("ext_gd_fire");
            var script = new GDScript { SourceCode = GatedSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            var condition = new PredicateCondition { Callable = new Callable(runner, "check") };
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("c",
                Make.Bind(fire, global::Godot.Key.F, new ConditionTrigger { Condition = condition }),
                Make.Bind(gate, global::Godot.Key.G)));
            user.Feed(Key(global::Godot.Key.F, true));
            user.Feed(Key(global::Godot.Key.G, true));
            host.Tick(Rig.Dt);
            var reads = runner.Get("reads").AsGodotArray().Select(v => v.AsBool()).ToList();
            Assert.True(reads.IndexOf(false) >= 0 && reads.IndexOf(true) > reads.IndexOf(false), "up in the first step, down in the next");
            Assert.True(user.IsTriggered(fire));
            condition.Callable = default;
            runner.Dispose();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheRuntime_IsNoChildOfTheHostForTheGame()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            Assert.DoesNotContain(host.GetChildren(), c => c is InputPlayer);
            Assert.Contains(host.GetChildren(includeInternal: true), c => c == user.State.Runtime);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ACustomCondition_ReadsAnotherAction_AsOfEachStep()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var gate = Make.Action("ext_gate");
            var fire = Make.Action("ext_fire");
            var reads = new List<bool>();
            var condition = PredicateCondition.Of(ctx =>
            {
                bool held = ctx.TryRead<bool>(gate, out var value) && value;
                reads.Add(held);
                return held;
            }, "gate held");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("c",
                Make.Bind(fire, global::Godot.Key.F, new ConditionTrigger { Condition = condition }),
                Make.Bind(gate, global::Godot.Key.G)));

            user.Feed(Key(global::Godot.Key.F, true));     // gate up: blocked
            user.Feed(Key(global::Godot.Key.G, true));     // gate down: fires
            host.Tick(Rig.Dt);
            Assert.Contains(false, reads);
            Assert.Contains(true, reads);
            Assert.True(reads.IndexOf(false) < reads.IndexOf(true));
            Assert.True(user.IsTriggered(fire));

            reads.Clear();
            user.Feed(Key(global::Godot.Key.G, false));    // gate up again, in the next tick
            host.Tick(Rig.Dt);
            Assert.False(reads[^1]);
            Assert.False(user.IsTriggered(fire));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ExtensionsThatReadEachOther_DoNotLoop()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var a = Make.Action("ext_cycle_a");
            var b = Make.Action("ext_cycle_b");
            int calls = 0;
            var readsB = new CodeTrigger { Rule = ctx => { calls++; return ctx.GetPhase(b) == TriggerPhase.Triggered || ctx.Magnitude > 0 ? TriggerPhase.Triggered : TriggerPhase.Idle; } };
            var readsA = new CodeTrigger { Rule = ctx => { calls++; return ctx.GetPhase(a) == TriggerPhase.Triggered && ctx.Magnitude > 0 ? TriggerPhase.Triggered : TriggerPhase.Idle; } };
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("c", Make.Bind(a, global::Godot.Key.A, readsB), Make.Bind(b, global::Godot.Key.B, readsA)));
            user.Feed(Key(global::Godot.Key.A, true));
            user.Feed(Key(global::Godot.Key.B, true));
            host.Tick(Rig.Dt);
            Assert.InRange(calls, 1, 64);   // each asks the other once per step; a cycle answers from the last evaluation
            Assert.True(user.IsTriggered(a));
            Assert.True(user.IsTriggered(b));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ContextsMadeWithoutAUser_ReadNeutral()
    {
        var other = Make.Action("ext_other");
        var axis = Make.Action("ext_axis", ActionValueKind.Axis1D);
        var trigger = new TriggerContext(Vector4.One, ActionValueKind.Digital, 0.1, memory: null);
        Assert.Null(trigger.User);
        Assert.False(trigger.Read<bool>(other));
        Assert.Equal(TriggerPhase.Idle, trigger.GetPhase(other));
        Assert.Equal(ActionEvents.None, trigger.GetEvents(other));
        Assert.False(trigger.IsInputDown(other));
        Assert.Equal(2.5, trigger.GetSetting("anything", 2.5));
        Assert.Throws<ArgumentNullException>(() => trigger.Read(null));

        var modifier = new ModifierContext(ActionValueKind.Axis1D, 0.1, memory: null);
        Assert.Null(modifier.User);
        Assert.Equal(0f, modifier.Read<float>(axis));
        Assert.False(modifier.TryRead<float>(axis, out float none));
        Assert.Equal(0f, none);

        var condition = new ConditionContext(other);
        Assert.Null(condition.User);
        Assert.Equal(0.0, condition.InputTime);
        Assert.False(condition.Read<bool>(other));

        var sequence = new SequenceContext(other, 0.1);
        Assert.Null(sequence.User);
        Assert.Equal(ActionValue.Zero(ActionValueKind.Axis1D), sequence.Read(axis));
        Assert.Throws<InvalidCastException>(() => sequence.Read<Vector2>(other));
    }

    [Fact]
    public void AFramePastItsLogCap_KeepsExactCounts_AndTheNewestEventsInOrder()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };   // out of the tree: nobody publishes until asked
        try
        {
            var tap = Make.Action("ext_tap");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("c", Make.Bind(tap, global::Godot.Key.T)));
            const int taps = 300;   // each: Started, Triggered, Completed in its own tick
            for (int i = 0; i < taps; i++)
            {
                user.Feed(Key(global::Godot.Key.T, true));
                user.Feed(Key(global::Godot.Key.T, false));
                host.Tick(Rig.Dt);
            }
            host.PublishFrames(InputLoop.Process);
            var frame = user.Process.GetState(tap);

            Assert.Equal(taps, frame.PressCount);
            Assert.Equal(taps, frame.ReleaseCount);
            Assert.Equal(taps, frame.StartedCount);
            Assert.Equal(taps, frame.CompletedCount);
            Assert.True(frame.TriggeredCount >= taps);
            int total = frame.StartedCount + frame.TriggeredCount + frame.CompletedCount + frame.CanceledCount;
            Assert.Equal(FrameData.MaxPendingEvents, frame.EventLog.Count);            // the log is bounded
            Assert.Equal(total - FrameData.MaxPendingEvents, frame.DroppedEventCount);   // and says what it left out
            Assert.True(frame.EventLogTruncated);
            // The newest is kept, last, and the ring unwinds in order: from the end, Completed, Triggered, Started, …
            var cycle = new[] { ActionEvents.Completed, ActionEvents.Triggered, ActionEvents.Started };
            for (int i = 0; i < frame.EventLog.Count; i++)
                Assert.Equal(cycle[i % 3], frame.EventLog[frame.EventLog.Count - 1 - i].Event);
            for (int i = 1; i < frame.EventLog.Count; i++)
                Assert.True(frame.EventLog[i].Time >= frame.EventLog[i - 1].Time, "the kept events are in order");

            // The GDScript form carries the same numbers.
            var data = ScriptValues.SnapshotData(frame);
            Assert.Equal(taps, data["started_count"].AsInt32());
            Assert.Equal(frame.DroppedEventCount, data["dropped_event_count"].AsInt32());
            Assert.True(data["event_log_truncated"].AsBool());

            // The next publication starts again, whole.
            user.Feed(Key(global::Godot.Key.T, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Process);
            var next = user.Process.GetState(tap);
            Assert.Equal(1, next.StartedCount);
            Assert.Equal(0, next.DroppedEventCount);
            Assert.False(next.EventLogTruncated);
        }
        finally { host.Free(); }
    }
}
