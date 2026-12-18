using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// Seeded random traces for the rich scenario (<see cref="TraceScenarios.Rich"/>), Step 8 R3. Unlike
/// <see cref="TraceGenerator"/> (left as it was, so every existing seed still gives its trace) it also writes modelled
/// callbacks, pad transfers between users, explicit binding selections, mouse buttons, reconnections, per-user stage
/// faults and buffered-press consumption.
/// </summary>
public static class RichTraceGenerator
{
    private static readonly double[] Cadences = { 1.0 / 60, 1.0 / 30, 1.0 / 144, 0.1, 0.25, 0.0 };

    /// <summary>
    /// A trace of <paramref name="ticks"/> ticks for <paramref name="users"/> users. Pads move between users only when
    /// <paramref name="transfers"/> is set (TraceProperties.Isolated assumes no pad changes hands).
    /// </summary>
    public static InputTrace Generate(int seed, int users, int ticks = 40, bool transfers = false)
    {
        var random = new Random(seed);
        var b = new TraceBuilder("rich", users, $"rich seed {seed}");
        b.Trace.Seed = seed;
        var keysDown = new HashSet<Key>();
        bool mouseDown = false;
        var buttonsDown = new HashSet<(int Device, JoyButton Button)>();
        var axesMoved = new HashSet<(int Device, JoyAxis Axis)>();
        var owner = Enumerable.Range(0, users).ToDictionary(d => d, d => d);
        var disconnected = new HashSet<int>();
        var menuOpen = new HashSet<int>();
        var vehicleOn = new HashSet<int>();
        var faulted = new HashSet<int>();
        var virtuals = new HashSet<(int User, string Name)>();
        var injecting = new HashSet<int>();

        // Modelled callbacks, as game code would subscribe at startup: crouching gets into the vehicle and standing up gets
        // out of it (a context change inside dispatch); a pulse injects a jump.
        for (int u = 0; u < users; u++)
        {
            if (random.Next(2) == 0)
            {
                b.OnEvent("crouch", ActionEvents.Started, new TraceOp { Kind = TraceOpKind.AddContext, Name = "vehicle", Priority = 5, User = u }, u);
                b.OnEvent("crouch", ActionEvents.Completed, new TraceOp { Kind = TraceOpKind.RemoveContext, Name = "vehicle", User = u }, u);
            }
            if (random.Next(2) == 0)
                b.OnEvent("pulse", ActionEvents.Triggered, new TraceOp { Kind = TraceOpKind.Inject, Name = "jump", X = 1f, User = u }, u);
        }

        for (int t = 0; t < ticks; t++)
        {
            double dt = Cadences[random.Next(Cadences.Length)];
            int events = random.Next(12) == 0 ? random.Next(100, 160) : random.Next(0, 6);
            var offsets = new double[events];
            for (int e = 0; e < events; e++)
                offsets[e] = random.Next(4) == 0 && e > 0 ? offsets[e - 1] : random.NextDouble() * dt * 1000.0;
            Array.Sort(offsets);
            for (int e = 0; e < events; e++)
            {
                b.At(offsets[e]);
                int user = random.Next(users);
                int roll = random.Next(100);
                if (roll < 22)
                {
                    var key = TraceScenarios.RichKeys[random.Next(TraceScenarios.RichKeys.Length)];
                    if (keysDown.Remove(key)) b.Release(key);
                    else { keysDown.Add(key); b.Press(key); }
                }
                else if (roll < 28)
                {
                    mouseDown = !mouseDown;
                    b.MouseButton(MouseButton.Left, mouseDown);
                }
                else if (roll < 33) b.MouseMotion(random.Next(-20, 21), random.Next(-20, 21));
                else if (roll < 48)
                {
                    int device = random.Next(users);
                    if (disconnected.Contains(device)) continue;
                    int to = owner[device];
                    if (random.Next(2) == 0)
                    {
                        var button = TraceScenarios.RichButtons[random.Next(TraceScenarios.RichButtons.Length)];
                        bool down = buttonsDown.Add((device, button));
                        if (!down) buttonsDown.Remove((device, button));
                        b.Add(new TraceOp { Kind = TraceOpKind.JoyButton, Code = (int)button, Pressed = down, Device = device, User = to });
                    }
                    else
                    {
                        var axis = random.Next(2) == 0 ? JoyAxis.LeftX : JoyAxis.RightY;
                        float value = random.Next(3) == 0 ? 0f : (float)Math.Round(random.NextDouble() * 2.0 - 1.0, 2);
                        if (value == 0f) axesMoved.Remove((device, axis)); else axesMoved.Add((device, axis));
                        b.Add(new TraceOp { Kind = TraceOpKind.JoyAxis, Code = (int)axis, X = value, Device = device, User = to });
                    }
                }
                else if (roll < 53)
                {
                    string name = random.Next(2) == 0 ? "take_left" : "take_right";
                    float value = (float)Math.Round(random.NextDouble(), 2);
                    if (value == 0f) virtuals.Remove((user, name)); else virtuals.Add((user, name));
                    b.Virtual(name, value, user);
                }
                else if (roll < 55) b.Inject("jump", 1f, user);
                else if (roll < 56)
                {
                    if (injecting.Remove(user)) b.StopInjecting("pulse", user);
                    else { injecting.Add(user); b.StartInjecting("pulse", 1f, user); }
                }
                else if (roll < 60)
                {
                    if (menuOpen.Remove(user)) b.RemoveContext("menu", user);
                    else { menuOpen.Add(user); b.AddContext("menu", 10, user); }
                }
                else if (roll < 64)
                {
                    if (vehicleOn.Remove(user)) b.RemoveContext("vehicle", user);
                    else { vehicleOn.Add(user); b.AddContext("vehicle", 5, user); }
                }
                else if (roll < 66) b.SetLayout(random.Next(2) == 0 ? "alt" : string.Empty, user);
                else if (roll < 68) b.Rebind("jump", random.Next(2) == 0 ? "key:G" : string.Empty, user);
                else if (roll < 70) b.ClearInput(random.Next(2) == 0 ? InputEndReason.Cleared : InputEndReason.FocusLost, user);
                else if (roll < 74)
                {
                    bool on = faulted.Add(user);
                    if (!on) faulted.Remove(user);
                    b.Fault("aim", on, user);
                }
                else if (roll < 78) b.ConsumeBuffered("dodge", user);
                else if (roll < 81) b.SelectBinding("owned", random.Next(2) == 0 ? "left" : "right", user);
                else if (roll < 84)
                {
                    int device = random.Next(users);
                    if (disconnected.Remove(device)) b.Connect(device);
                    else if (device > 0)   // pad 0 stays: user 0's route claims it with the window
                    {
                        disconnected.Add(device);
                        b.Disconnect(device);
                        buttonsDown.RemoveWhere(d => d.Device == device);
                        axesMoved.RemoveWhere(d => d.Device == device);
                    }
                }
                else if (roll < 88 && virtuals.FirstOrDefault(v => v.User == user) is { Name: { } held })
                {
                    virtuals.Remove((user, held));
                    b.CancelVirtual(held, InputEndReason.Cleared, user);
                }
                else if (roll < 90 && transfers && users > 1)
                {
                    int device = random.Next(users);
                    if (disconnected.Contains(device)) continue;
                    int to = random.Next(users);
                    if (to == owner[device]) continue;
                    owner[device] = to;
                    b.TransferDevice(device, to);
                }
            }
            b.Tick(dt);
        }

        // Let go of everything (a pad's events go to the user who has it now), then wait past every window.
        b.At(0);
        foreach (var key in keysDown) b.Release(key);
        if (mouseDown) b.MouseButton(MouseButton.Left, false);
        foreach (var (device, button) in buttonsDown)
            b.Add(new TraceOp { Kind = TraceOpKind.JoyButton, Code = (int)button, Pressed = false, Device = device, User = owner[device] });
        foreach (var (device, axis) in axesMoved)
            b.Add(new TraceOp { Kind = TraceOpKind.JoyAxis, Code = (int)axis, X = 0f, Device = device, User = owner[device] });
        foreach (var (user, name) in virtuals) b.Virtual(name, 0f, user);
        foreach (int user in injecting) b.StopInjecting("pulse", user);
        b.Tick(Rig.Dt, 60);
        return b.Trace;
    }
}

/// <summary>
/// Properties with expectations independent of the runtime's own bookkeeping (Step 8 R3), for traces of the rich
/// scenario. Each states its precondition, and each is shown to fail on a hand-made violation
/// (RichTraceTests.EachRichProperty_CatchesAHandMadeViolation). With the four of <see cref="TraceProperties"/> they make
/// <see cref="CheckAll"/>.
/// </summary>
public static class RichTraceProperties
{
    public static PropertyFailure CheckAll(InputTrace trace)
    {
        var log = TraceRunner.Run(trace, out var scenario);
        return TraceProperties.LegalTransitions(log)
            ?? TraceProperties.NothingStuck(log)
            ?? TraceProperties.Deterministic(trace, log)
            // Isolation assumes no pad changes hands: once one does, the users' input is coupled by design.
            ?? (trace.Ops.Any(op => op.Kind == TraceOpKind.TransferDevice) ? null : TraceProperties.Isolated(trace, log))
            ?? IndependentOfConsumingContexts(trace, log, scenario)
            ?? PlainInputStartsItsAction_OncePerPress(trace, log, scenario)
            ?? APadsButtonReachesOnlyThePadsUser(trace, log, scenario)
            ?? ContextPriorityTakesSpaceFromJump(trace, log)
            ?? AFaultedBindingGivesNothing(trace, log, scenario)
            ?? ABufferedPressIsConsumedOnce(trace, log);
    }

    // ---- where each operation falls ----------------------------------------------------------------------------------

    /// <summary>The tick index (as <see cref="TraceStep.Tick"/> counts) each operation of the trace falls in.</summary>
    internal static int[] TickOf(InputTrace trace)
    {
        var ticks = new int[trace.Ops.Count];
        int tick = 0;
        for (int i = 0; i < trace.Ops.Count; i++)
        {
            ticks[i] = tick;
            if (trace.Ops[i].Kind == TraceOpKind.Tick) tick++;
        }
        return ticks;
    }

    private static IEnumerable<TraceEvent> EventsOf(TraceLog log, int user, int tick, string action)
        => log.Steps.Where(s => s.User == user && s.Tick == tick).SelectMany(s => s.Events).Where(e => e.Action == action);

    private static bool IsContextOp(TraceOp op, ISet<string> contexts)
        => op.Kind is TraceOpKind.AddContext or TraceOpKind.RemoveContext && contexts.Contains(op.Name)
           || op.Kind == TraceOpKind.OnEvent && op.Then != null && IsContextOp(op.Then, contexts);

    // Operations that change what a user's actions read other than input itself: a tick holding one is left out of the
    // per-press expectations below.
    private static bool ChangesUser(TraceOp op)
        => op.Kind is TraceOpKind.ClearInput or TraceOpKind.SetLayout or TraceOpKind.Rebind or TraceOpKind.TransferDevice
            or TraceOpKind.Disconnect or TraceOpKind.Connect;

    // ---- the properties ------------------------------------------------------------------------------------------------

    /// <summary>
    /// No unrelated action is suppressed. Precondition: the action is one of the scenario's <see cref="TraceScenario.Independent"/>
    /// actions (no other context binds its inputs, and it reads no other action). Then the consuming contexts above it
    /// being added and removed, directly or from callbacks, changes nothing it does: its events and samples, tick by tick,
    /// are the same as in the trace without those operations.
    /// </summary>
    public static PropertyFailure IndependentOfConsumingContexts(InputTrace trace, TraceLog log, TraceScenario scenario)
    {
        if (scenario.Independent.Count == 0 || !trace.Ops.Any(op => IsContextOp(op, scenario.Consuming))) return null;
        var without = TraceRunner.Run(trace.Where((op, _) => !IsContextOp(op, scenario.Consuming)));
        for (int user = 0; user < trace.Users; user++)
            foreach (var action in scenario.Independent)
            {
                string a = Project(log, user, action), b = Project(without, user, action);
                if (a == b) continue;
                return new PropertyFailure("independent of consuming contexts",
                    $"user {user}'s {action} changed when the consuming contexts were left out:\n  with:    {Cut(a)}\n  without: {Cut(b)}",
                    $"{user}/{action}");
            }
        return null;
    }

    // An action's story, tick by tick: its events and its sample at the end of the tick.
    private static string Project(TraceLog log, int user, string action)
    {
        var text = new System.Text.StringBuilder();
        ActionSample last = null;
        foreach (var group in log.Steps.Where(s => s.User == user).GroupBy(s => s.Tick))
        {
            var events = group.SelectMany(s => s.Events).Where(e => e.Action == action).Select(e => e.ToString()).ToList();
            foreach (var step in group)
                foreach (var sample in step.Changed)
                    if (sample.Action == action) last = sample;
            if (events.Count > 0) text.Append($"[t{group.Key}: {string.Join(", ", events)}] ");
            if (last != null) text.Append($"t{group.Key}={last} ");
        }
        return text.ToString();
    }

    private static string Cut(string s) => s.Length > 400 ? s[..400] + "…" : s;

    /// <summary>
    /// Actions activate when a valid cause occurs, and never twice for one press. Precondition: the action is one of the
    /// scenario's <see cref="TraceScenario.Plain"/> actions (one key or mouse button, read by no other context, no
    /// trigger), and its input is user 0's. Then every tick with a fresh press of the input (released before), and no
    /// operation that changes what the user reads, starts the action; and the action starts no more often, in all, than
    /// its input was freshly pressed.
    /// </summary>
    public static PropertyFailure PlainInputStartsItsAction_OncePerPress(InputTrace trace, TraceLog log, TraceScenario scenario)
    {
        var ticks = TickOf(trace);
        foreach (var (action, input) in scenario.Plain)
        {
            bool down = false;
            int presses = 0;
            var pressTicks = new HashSet<int>();
            var spoiled = new HashSet<int>();
            for (int i = 0; i < trace.Ops.Count; i++)
            {
                var op = trace.Ops[i];
                if (op.Kind == input.Kind && (op.Kind == TraceOpKind.Key ? op.Name == input.Name : op.Code == input.Code))
                {
                    if (op.Pressed && !down) { presses++; pressTicks.Add(ticks[i]); }
                    down = op.Pressed;
                }
                else if (InputTrace.OwnerOf(op) == 0 && ChangesUser(op)) { spoiled.Add(ticks[i]); down = false; }
            }
            foreach (int tick in pressTicks.Where(t => !spoiled.Contains(t)))
                if (!EventsOf(log, 0, tick, action).Any(e => e.Event == ActionEvents.Started))
                    return new PropertyFailure("activates on a valid cause", $"{action}: a fresh press in tick {tick} did not start it", $"0/{action}/missed");
            int started = log.Steps.Where(s => s.User == 0).SelectMany(s => s.Events).Count(e => e.Action == action && e.Event == ActionEvents.Started);
            if (started > presses)
                return new PropertyFailure("no duplicate press", $"{action} started {started} times for {presses} fresh presses", $"0/{action}/duplicate");
        }
        return null;
    }

    /// <summary>
    /// A pad's button reaches only the user the pad belongs to at that moment (device reassignment leaves no stale
    /// ownership), and it starts that user's action. Precondition: the action is one of the scenario's
    /// <see cref="TraceScenario.PadOnly"/> actions. In a tick where the only fresh presses of its button come from pads a
    /// user does not have, that user's action does not start; in a tick where the user's own connected pad gives a fresh
    /// press while none of the user's pads already holds the button (and nothing else changes for that user), it starts.
    /// </summary>
    public static PropertyFailure APadsButtonReachesOnlyThePadsUser(InputTrace trace, TraceLog log, TraceScenario scenario)
    {
        var ticks = TickOf(trace);
        foreach (var (action, button) in scenario.PadOnly)
        {
            var owner = Enumerable.Range(0, trace.Users).ToDictionary(d => d, d => d);
            var disconnected = new HashSet<int>();
            var down = new HashSet<int>();
            var pressedBy = new Dictionary<int, HashSet<int>>();   // tick → users whose pad gave a fresh press
            var touched = new Dictionary<int, HashSet<int>>();     // tick → users with any other change
            void Mark(Dictionary<int, HashSet<int>> map, int tick, int user)
            {
                if (!map.TryGetValue(tick, out var set)) map[tick] = set = new HashSet<int>();
                set.Add(user);
            }
            for (int i = 0; i < trace.Ops.Count; i++)
            {
                var op = trace.Ops[i];
                int tick = ticks[i];
                switch (op.Kind)
                {
                    case TraceOpKind.JoyButton when op.Code == (int)button:
                        // A fresh press starts the action only while none of the user's pads already holds the button (the
                        // action is idle); a press on a second pad of an action already held starts nothing.
                        int to = owner[op.Device];
                        bool heldByUser = down.Any(d => owner[d] == to);
                        if (op.Pressed && !down.Contains(op.Device) && !disconnected.Contains(op.Device) && !heldByUser) Mark(pressedBy, tick, to);
                        else Mark(touched, tick, to);
                        if (op.Pressed && !disconnected.Contains(op.Device)) down.Add(op.Device); else down.Remove(op.Device);
                        break;
                    case TraceOpKind.TransferDevice:
                        Mark(touched, tick, owner[op.Device]);
                        Mark(touched, tick, op.User);
                        owner[op.Device] = op.User;
                        down.Remove(op.Device);
                        break;
                    case TraceOpKind.Disconnect:
                        disconnected.Add(op.Device);
                        down.Remove(op.Device);
                        Mark(touched, tick, owner[op.Device]);
                        break;
                    case TraceOpKind.Connect:
                        disconnected.Remove(op.Device);
                        Mark(touched, tick, owner[op.Device]);
                        break;
                    default:
                        if (ChangesUser(op)) Mark(touched, tick, op.User);
                        break;
                }
            }
            int lastTick = ticks.Length == 0 ? 0 : ticks[^1];
            for (int tick = 0; tick <= lastTick; tick++)
                for (int user = 0; user < trace.Users; user++)
                {
                    bool pressed = pressedBy.TryGetValue(tick, out var p) && p.Contains(user);
                    bool changed = touched.TryGetValue(tick, out var t) && t.Contains(user);
                    bool started = EventsOf(log, user, tick, action).Any(e => e.Event == ActionEvents.Started);
                    if (started && !pressed && !changed)
                        return new PropertyFailure("pad ownership", $"user {user}'s {action} started in tick {tick} without a press of a pad it has", $"{user}/{action}/stale");
                    if (pressed && !changed && !started)
                        return new PropertyFailure("pad ownership", $"user {user}'s {action} missed a fresh press of its own pad in tick {tick}", $"{user}/{action}/missed");
                }
        }
        return null;
    }

    /// <summary>
    /// Context priority, against an expectation kept apart from the runtime: user 0's menu (priority 10) binds Space to
    /// confirm, gameplay (0) binds it to jump. A fresh press of Space while the menu is active, in a tick where nothing
    /// else changes for user 0, starts confirm, and jump does not start from Space (from its pad binding it still may).
    /// Precondition: the menu is opened and closed by trace operations only, never from a callback.
    /// </summary>
    public static PropertyFailure ContextPriorityTakesSpaceFromJump(InputTrace trace, TraceLog log)
    {
        if (trace.Scenario != "rich") return null;
        var ticks = TickOf(trace);
        bool menu = false, space = false;
        var fresh = new HashSet<int>();
        var spoiled = new HashSet<int>();
        for (int i = 0; i < trace.Ops.Count; i++)
        {
            var op = trace.Ops[i];
            if (op.Kind == TraceOpKind.Key && op.Name == nameof(Key.Space))
            {
                if (op.Pressed && !space && menu) fresh.Add(ticks[i]);
                space = op.Pressed;
            }
            else if (op.User == 0 && op.Kind is TraceOpKind.AddContext or TraceOpKind.RemoveContext && op.Name == "menu")
            {
                menu = op.Kind == TraceOpKind.AddContext;
                spoiled.Add(ticks[i]);
            }
            else if (op.User == 0 && (ChangesUser(op) || op.Kind == TraceOpKind.OnEvent)) { spoiled.Add(ticks[i]); space = space && op.Kind != TraceOpKind.ClearInput; }
        }
        foreach (int tick in fresh.Where(t => !spoiled.Contains(t)))
        {
            if (!EventsOf(log, 0, tick, "confirm").Any(e => e.Event == ActionEvents.Started))
                return new PropertyFailure("context priority", $"a fresh Space under the menu in tick {tick} did not start confirm", "0/confirm");
            if (EventsOf(log, 0, tick, "jump").Any(e => e.Event == ActionEvents.Started && e.Binding == "jump_key"))
                return new PropertyFailure("context priority", $"a fresh Space under the menu in tick {tick} started jump", "0/jump");
        }
        return null;
    }

    /// <summary>
    /// One user's extension failure: a binding whose stage fails for a user gives that user nothing (Step 7: refused,
    /// never started) for every tick after the fault is turned on until the tick it is turned off. Other users are covered
    /// by <see cref="TraceProperties.Isolated"/>, whose removal of a user's input removes its fault operations too.
    /// </summary>
    public static PropertyFailure AFaultedBindingGivesNothing(InputTrace trace, TraceLog log, TraceScenario scenario)
    {
        var ticks = TickOf(trace);
        int lastTick = ticks.Length == 0 ? 0 : ticks[^1];
        foreach (var (fault, actions) in scenario.FaultActions)
            for (int user = 0; user < trace.Users; user++)
            {
                int from = -1;
                for (int i = 0; i <= trace.Ops.Count; i++)
                {
                    var op = i < trace.Ops.Count ? trace.Ops[i] : null;
                    bool end = op == null;
                    if (!end && !(op.Kind == TraceOpKind.Fault && op.User == user && op.Name == fault)) continue;
                    if (!end && op.Pressed) { if (from < 0) from = ticks[i] + 1; continue; }
                    if (from >= 0)
                    {
                        int to = end ? lastTick : ticks[i] - 1;
                        foreach (var action in actions)
                            for (int tick = from; tick <= to; tick++)
                                if (EventsOf(log, user, tick, action).Any(e => e.Event == ActionEvents.Started))
                                    return new PropertyFailure("faulted binding gives nothing", $"user {user}'s {action} started in tick {tick} while its stage failed", $"{user}/{action}");
                    }
                    from = -1;
                }
            }
        return null;
    }

    /// <summary>
    /// A buffered activation is consumed once: <c>TryConsumeBufferedTrigger</c> succeeds at most once per press of the
    /// buffered action's input (dodge: B, user 0's keyboard) that a tick has evaluated, and never for a user who has no
    /// such input. (A consumption between the events of a frame reads the last tick's state, so a press that arrived
    /// since is not yet an activation.)
    /// </summary>
    public static PropertyFailure ABufferedPressIsConsumedOnce(InputTrace trace, TraceLog log)
    {
        if (trace.Scenario != "rich") return null;
        bool down = false;
        int unused = 0, pending = 0, answer = 0;   // presses a tick has evaluated (since the last consumption), and not yet
        for (int i = 0; i < trace.Ops.Count; i++)
        {
            var op = trace.Ops[i];
            if (op.Kind == TraceOpKind.Tick) { unused += pending; pending = 0; }
            else if (op.Kind == TraceOpKind.Key && op.Name == nameof(Key.B))
            {
                if (op.Pressed && !down) pending++;
                down = op.Pressed;
            }
            else if (op.Kind == TraceOpKind.ClearInput && op.User == 0) down = false;
            else if (op.Kind == TraceOpKind.ConsumeBuffered && op.Name == "dodge")
            {
                bool consumed = log.Consumed != null && answer < log.Consumed.Count && log.Consumed[answer];
                answer++;
                if (!consumed) continue;
                if (op.User != 0)
                    return new PropertyFailure("buffered press consumed once", $"user {op.User} consumed a dodge it never pressed", $"{op.User}/dodge/none");
                if (unused == 0)
                    return new PropertyFailure("buffered press consumed once", "a dodge press was consumed twice", "0/dodge/twice");
                unused = 0;   // the latest evaluated press is the one consumed; earlier ones are past their window or merged into it;
                              // a press that arrived after the last tick is not evaluated yet and stays pending
            }
        }
        return null;
    }

    /// <summary>
    /// Recording and replay (docs/recording-and-tools.md): each user records the trace's input, and its recording, replayed
    /// into a fresh user with the same startup contexts, pads and routes, gives the same step log. Precondition (the
    /// recording contract): the trace changes no context, layout, profile, ownership or fault, has no callbacks and consumes
    /// no buffered press, and starts with nothing held; <see cref="RecordableInputOnly"/> makes such a trace from any trace.
    /// </summary>
    /// <remarks>
    /// Compared: every step, its samples, and each action's events in order. Not compared: the order of different actions'
    /// events within one step, which no approved contract fixes (the docs say each action's phase changes are raised in
    /// order; a cut-off ending two actions in one step may list them in another order on replay, seen in Step 8).
    /// </remarks>
    public static PropertyFailure RecordingReplaysTheSame(InputTrace trace)
    {
        var (live, replayed) = TraceRunner.RecordAndReplay(trace);
        for (int user = 0; user < trace.Users; user++)
        {
            var divergence = TraceComparer.Compare(ByAction(live.OfUser(user)), ByAction(replayed.OfUser(user)), TraceComparer.DefaultTolerance);
            if (divergence != null) return new PropertyFailure("record and replay", $"user {user}'s replay differs: {divergence}", $"{user}/{divergence.Identity}");
        }
        return null;
    }

    // Each step's events grouped by action, each action's own order kept (a stable sort).
    private static TraceLog ByAction(TraceLog log)
    {
        var copy = TraceLog.FromJson(log.ToJson());
        foreach (var step in copy.Steps)
            step.Events = step.Events.OrderBy(e => e.Action, StringComparer.Ordinal).ToList();
        return copy;
    }

    /// <summary>The trace's input only: what the recording contract covers (see <see cref="RecordingReplaysTheSame"/>).</summary>
    public static InputTrace RecordableInputOnly(InputTrace trace) => trace.Where((op, _) => op.Kind is TraceOpKind.Tick or TraceOpKind.Key
        or TraceOpKind.MouseButton or TraceOpKind.MouseMotion or TraceOpKind.JoyButton or TraceOpKind.JoyAxis or TraceOpKind.Virtual
        or TraceOpKind.CancelVirtual or TraceOpKind.Inject or TraceOpKind.StartInjecting or TraceOpKind.StopInjecting
        or TraceOpKind.ClearInput or TraceOpKind.Disconnect);
}
