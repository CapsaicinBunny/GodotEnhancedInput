using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// Seeded random traces for the standard scenario (architecture.md §7.2): key, button, stick and mouse input at random
/// offsets in ticks of varying cadence (zero-length ticks, long frames, equal timestamps, bursts past the step limit),
/// several users, context and layout changes, rebinds, injections, virtual controls, cleared input and disconnects.
/// Every trace ends by letting go of everything and waiting, so no input may stay down.
/// </summary>
public static class TraceGenerator
{
    private static readonly double[] Cadences = { Rig.Dt, Rig.Dt, Rig.Dt, 1.0 / 240.0, 1.0 / 30.0, 0.0, 0.25 };

    public static InputTrace Generate(int seed, int users = 2, int ticks = 40)
    {
        var random = new Random(seed);
        var b = new TraceBuilder("standard", users, $"generated: seed {seed}, {users} users, {ticks} ticks");
        b.Trace.Seed = seed;
        var keysDown = new HashSet<Key>();
        var buttonsDown = new HashSet<(int Device, JoyButton Button)>();
        var axesMoved = new HashSet<(int Device, JoyAxis Axis)>();
        var injecting = new HashSet<(int User, string Action)>();
        var virtuals = new HashSet<int>();
        var disconnected = new HashSet<int>();
        var menuOpen = new HashSet<int>();

        for (int t = 0; t < ticks; t++)
        {
            double dt = Cadences[random.Next(Cadences.Length)];
            int events = random.Next(10) == 0 ? random.Next(100, 160) : random.Next(0, 5);   // now and then, more than a tick's step limit
            var offsets = new double[events];
            for (int e = 0; e < events; e++)
                offsets[e] = random.Next(4) == 0 && e > 0 ? offsets[e - 1] : random.NextDouble() * dt * 1000.0;   // some at equal times
            Array.Sort(offsets);
            for (int e = 0; e < events; e++)
            {
                b.At(offsets[e]);
                int user = random.Next(users);
                int roll = random.Next(100);
                if (roll < 30 && user == 0)
                {
                    var key = TraceScenarios.StandardKeys[random.Next(TraceScenarios.StandardKeys.Length)];
                    if (keysDown.Remove(key)) b.Release(key);
                    else { keysDown.Add(key); b.Press(key); }
                }
                else if (roll < 50)
                {
                    int device = user;
                    if (disconnected.Contains(device)) continue;
                    if (random.Next(2) == 0)
                    {
                        var button = TraceScenarios.StandardButtons[random.Next(TraceScenarios.StandardButtons.Length)];
                        bool down = buttonsDown.Add((device, button));
                        if (!down) buttonsDown.Remove((device, button));
                        b.JoyButton(button, down, device);
                    }
                    else
                    {
                        var axis = TraceScenarios.StandardAxes[random.Next(TraceScenarios.StandardAxes.Length)];
                        float value = random.Next(3) == 0 ? 0f : (float)Math.Round(random.NextDouble() * 2.0 - 1.0, 2);
                        if (value == 0f) axesMoved.Remove((device, axis));
                        else axesMoved.Add((device, axis));
                        b.JoyAxis(axis, value, device);
                    }
                }
                else if (roll < 60 && user == 0) b.MouseMotion(random.Next(-20, 21), random.Next(-20, 21));
                else if (roll < 66)
                {
                    float value = (float)Math.Round(random.NextDouble(), 2);
                    if (value == 0f) virtuals.Remove(user); else virtuals.Add(user);
                    b.Virtual("throttle", value, user);
                }
                else if (roll < 70) b.Inject(random.Next(2) == 0 ? "jump" : "throttle", 1f, user);
                else if (roll < 74)
                {
                    string action = random.Next(2) == 0 ? "fire" : "throttle";
                    if (injecting.Remove((user, action))) b.StopInjecting(action, user);
                    else { injecting.Add((user, action)); b.StartInjecting(action, 1f, user); }
                }
                else if (roll < 80)
                {
                    if (menuOpen.Remove(user)) b.RemoveContext("menu", user);
                    else { menuOpen.Add(user); b.AddContext("menu", 10, user); }
                }
                else if (roll < 84) b.SetLayout(random.Next(2) == 0 ? "alt" : string.Empty, user);
                else if (roll < 88) b.Rebind("jump", random.Next(2) == 0 ? "key:G" : string.Empty, user);
                else if (roll < 91) b.ClearInput(random.Next(2) == 0 ? InputEndReason.Cleared : InputEndReason.FocusLost, user);
                else if (roll < 93 && user > 0 && !disconnected.Contains(user))
                {
                    disconnected.Add(user);
                    b.Disconnect(user);
                    buttonsDown.RemoveWhere(d => d.Device == user);
                    axesMoved.RemoveWhere(d => d.Device == user);
                }
                else if (roll < 96 && virtuals.Contains(user))
                {
                    virtuals.Remove(user);
                    b.CancelVirtual("throttle", InputEndReason.Cleared, user);
                }
            }
            b.Tick(dt);
        }

        // Let go of everything, then wait well past every hold, tap and macro window.
        b.At(0);
        foreach (var key in keysDown) b.Release(key);
        foreach (var (device, button) in buttonsDown) b.JoyButton(button, false, device);
        foreach (var (device, axis) in axesMoved) b.JoyAxis(axis, 0f, device);
        foreach (var (user, action) in injecting) b.StopInjecting(action, user);
        foreach (int user in virtuals) b.Virtual("throttle", 0f, user);
        b.Tick(Rig.Dt, 60);
        return b.Trace;
    }
}

/// <summary>What a property check found wrong (null: nothing).</summary>
public sealed record PropertyFailure(string Property, string Detail, string Identity = null)
{
    public bool Matches(PropertyFailure candidate) => candidate != null && Property == candidate.Property
        && (Identity ?? Detail) == (candidate.Identity ?? candidate.Detail);

    public override string ToString() => $"{Property}: {Detail}";
}

/// <summary>
/// The invariants every trace must keep (architecture.md §7.2): legal phase transitions with matching events, no input
/// left down at the end (after release, cancel or disconnect), deterministic replay (twice, and after a JSON round trip),
/// and isolation between users (removing one user's input changes nothing for the others).
/// </summary>
public static class TraceProperties
{
    public static PropertyFailure CheckAll(InputTrace trace)
    {
        var log = TraceRunner.Run(trace);
        return LegalTransitions(log) ?? NothingStuck(log) ?? Deterministic(trace, log) ?? Isolated(trace, log);
    }

    /// <summary>
    /// Each action's events follow its phase: Started only from idle, Completed only from triggered to idle, Canceled only
    /// to idle from a phase that was not idle, Triggered only while triggered, Ongoing only while ongoing; after every
    /// step an action's lifecycle is open (Started without its end yet) exactly while its phase is not idle. Ends carry
    /// the right reason: Completed is a release, and Canceled from triggered is never a release (taken away is not let
    /// go). Edges are not checked against cuts: one step can hold a real release of one input and a cut of another.
    /// </summary>
    public static PropertyFailure LegalTransitions(TraceLog log)
    {
        var phases = new Dictionary<(int, string), TriggerPhase>();
        var open = new HashSet<(int, string)>();
        PropertyFailure failure = null;
        log.Replay((step, states) =>
        {
            if (failure != null) return;
            foreach (var e in step.Events)
            {
                var key = (step.User, e.Action);
                phases.TryGetValue(key, out var before);
                var after = states.TryGetValue(e.Action, out var s) ? s.Phase : TriggerPhase.Idle;
                string wrong = e.Event switch
                {
                    ActionEvents.Started when before != TriggerPhase.Idle || after == TriggerPhase.Idle || !open.Add(key) => "Started while not idle",
                    ActionEvents.Completed when before != TriggerPhase.Triggered || after != TriggerPhase.Idle || !open.Remove(key) => $"Completed from {before} to {after}",
                    ActionEvents.Completed when e.Reason != InputEndReason.Released => $"Completed as {e.Reason?.ToString() ?? "(no reason)"}",
                    ActionEvents.Canceled when before == TriggerPhase.Idle || after != TriggerPhase.Idle || !open.Remove(key) => $"Canceled from {before} to {after}",
                    ActionEvents.Canceled when e.Reason == null || (before == TriggerPhase.Triggered && e.Reason == InputEndReason.Released) => $"Canceled from {before} as {e.Reason?.ToString() ?? "(no reason)"}",
                    ActionEvents.Triggered when after != TriggerPhase.Triggered || !open.Contains(key) => $"Triggered while {after}",
                    ActionEvents.Ongoing when after != TriggerPhase.Ongoing || !open.Contains(key) => $"Ongoing while {after}",
                    _ => null,
                };
                if (wrong != null)
                {
                    failure = new PropertyFailure("legal transitions", $"{e.Action} at {step.Where}: {wrong}", $"{step.User}/{e.Action}/{wrong}");
                    return;
                }
            }
            foreach (var (name, sample) in states)
            {
                var key = (step.User, name);
                phases[key] = sample.Phase;
                if ((sample.Phase != TriggerPhase.Idle) != open.Contains(key))
                {
                    failure = new PropertyFailure("legal transitions", $"{name} at {step.Where}: phase {sample.Phase} but its lifecycle is {(open.Contains(key) ? "open" : "closed")}",
                        $"{step.User}/{name}/phase {sample.Phase}, open {open.Contains(key)}");
                    return;
                }
            }
        });
        return failure;
    }

    /// <summary>After the trace lets go of everything and waits, every action of every user is idle, zero and not down.</summary>
    public static PropertyFailure NothingStuck(TraceLog log)
    {
        var last = new Dictionary<int, IReadOnlyDictionary<string, ActionSample>>();
        log.Replay((step, states) => last[step.User] = new Dictionary<string, ActionSample>(states));
        foreach (var (user, states) in last)
            foreach (var (name, sample) in states)
                if (sample.Phase != TriggerPhase.Idle || sample.Down || sample.Value.Any(v => v != 0f))
                    return new PropertyFailure("nothing stuck", $"user {user}: {sample} after everything was let go", $"{user}/{name}/{sample.Phase}/{sample.Down}");
        return null;
    }

    /// <summary>The same trace gives the same log when played again, and after its JSON round trip.</summary>
    public static PropertyFailure Deterministic(InputTrace trace, TraceLog log)
    {
        var again = TraceComparer.Compare(log, TraceRunner.Run(trace), 0f);
        if (again != null) return new PropertyFailure("deterministic replay", $"second run: {again}", $"repeat/{again.Identity}");
        var reloaded = TraceComparer.Compare(log, TraceRunner.Run(InputTrace.FromJson(trace.ToJson())), 0f);
        return reloaded == null ? null : new PropertyFailure("deterministic replay", $"after a JSON round trip: {reloaded}", $"JSON/{reloaded.Identity}");
    }

    /// <summary>Without one user's input, every other user's log is unchanged.</summary>
    public static PropertyFailure Isolated(InputTrace trace, TraceLog log)
    {
        if (trace.Users < 2) return null;
        for (int removed = 0; removed < trace.Users; removed++)
        {
            int gone = removed;
            var without = TraceRunner.Run(trace.Where((op, _) => InputTrace.OwnerOf(op) != gone));
            for (int user = 0; user < trace.Users; user++)
            {
                if (user == gone) continue;
                var divergence = TraceComparer.Compare(log.OfUser(user), without.OfUser(user), 0f);
                if (divergence != null) return new PropertyFailure("isolation", $"without user {gone}'s input, user {user} changed: {divergence}",
                    $"{gone}/{user}/{divergence.Identity}");
            }
        }
        return null;
    }
}

/// <summary>
/// Shrinks a failing trace by removing chunks while retaining the same failure identity. Surviving operations
/// keep their absolute timestamps, and elapsed time from removed ticks is added to the next retained tick.
/// </summary>
public static class TraceShrinker
{
    public static InputTrace Shrink(InputTrace trace, Func<InputTrace, PropertyFailure> check, PropertyFailure failure, int maxRuns = 2000)
    {
        int runs = 0;
        bool Fails(InputTrace candidate)
        {
            runs++;
            try { return failure.Matches(check(candidate)); }
            catch { return false; }   // a candidate that cannot even run is not the same failure
        }

        var current = trace;
        int chunk = Math.Max(1, current.Ops.Count / 2);
        while (chunk >= 1 && runs < maxRuns)
        {
            bool removed = false;
            for (int start = 0; start < current.Ops.Count && runs < maxRuns;)
            {
                int from = start, to = Math.Min(current.Ops.Count, start + chunk);
                var candidate = WithoutRange(current, from, to);
                if (candidate.Ops.Count < current.Ops.Count && Fails(candidate))
                {
                    current = candidate;
                    removed = true;
                }
                else start += chunk;
            }
            if (!removed) chunk /= 2;
        }
        if (ReferenceEquals(current, trace)) return trace;   // nothing could go: the trace stays as it was
        current.Note = $"shrunk from {trace.Ops.Count} to {current.Ops.Count} operations ({failure.Property}); {trace.Note}";
        return current;
    }

    /// <summary>
    /// For a world trace (<see cref="InputTrace.World"/>): shrinks the operations as <see cref="Shrink"/> does, then the
    /// world itself: each binding, then each action no binding, stage or operation needs any more, then each context
    /// left empty, as long as the same failure remains. The report's initial configuration is then the minimal one too.
    /// </summary>
    public static InputTrace ShrinkWorld(InputTrace trace, Func<InputTrace, PropertyFailure> check, PropertyFailure failure, int maxRuns = 2000)
    {
        int runs = 0;
        bool Fails(InputTrace candidate)
        {
            runs++;
            try { return failure.Matches(check(candidate)); }
            catch { return false; }
        }

        var current = Shrink(trace, check, failure, maxRuns / 2);
        if (current.World == null) return current;
        bool shrunk = !ReferenceEquals(current, trace);

        InputTrace With(Action<WorldSpec> edit)
        {
            var candidate = current.Where((_, _) => true);
            edit(candidate.World);
            return candidate;
        }

        // Bindings, one at a time.
        for (int c = 0; c < current.World.Contexts.Count && runs < maxRuns; c++)
            for (int b = current.World.Contexts[c].Bindings.Count - 1; b >= 0 && runs < maxRuns; b--)
            {
                int ci = c, bi = b;
                var candidate = With(w => w.Contexts[ci].Bindings.RemoveAt(bi));
                if (Fails(candidate)) { current = candidate; shrunk = true; }
            }
        // Actions nothing refers to any more.
        for (int a = current.World.Actions.Count - 1; a >= 0 && runs < maxRuns; a--)
        {
            string name = current.World.Actions[a].Name;
            bool used = current.World.Bindings().Any(x => x.Binding.Action == name
                    || (x.Binding.Conditions ?? new()).Concat(x.Binding.Triggers ?? new()).Any(st => st.Action == name))
                || current.World.Actions.Any(o => (o.Triggers ?? new()).Any(st => st.Action == name))
                || current.Ops.Any(o => o.Name == name || o.Then?.Name == name);
            if (used) continue;
            int ai = a;
            var candidate = With(w => w.Actions.RemoveAt(ai));
            if (Fails(candidate)) { current = candidate; shrunk = true; }
        }
        // Empty contexts.
        for (int c = current.World.Contexts.Count - 1; c >= 0 && runs < maxRuns; c--)
        {
            if (current.World.Contexts[c].Bindings.Count > 0) continue;
            string name = current.World.Contexts[c].Name;
            if (current.Ops.Any(o => o.Name == name || o.Then?.Name == name)) continue;
            int ci = c;
            var candidate = With(w =>
            {
                w.Contexts.RemoveAt(ci);
                foreach (var u in w.Users) u.Startup.RemoveAll(r => r.Context == name);
            });
            if (Fails(candidate)) { current = candidate; shrunk = true; }
        }
        if (shrunk && !current.Note.StartsWith("shrunk", StringComparison.Ordinal))
            current.Note = $"shrunk ({failure.Property}); {trace.Note}";
        return shrunk ? current : trace;
    }

    private static InputTrace WithoutRange(InputTrace trace, int from, int to)
    {
        var retained = trace.Where((_, i) => i < from || i >= to);
        double elapsed = 0;
        for (int i = from; i < to; i++)
            if (trace.Ops[i].Kind == TraceOpKind.Tick) elapsed += trace.Ops[i].Delta;
        if (elapsed != 0)
        {
            for (int i = from; i < retained.Ops.Count; i++)
            {
                if (retained.Ops[i].Kind != TraceOpKind.Tick) continue;
                retained.Ops[i].Delta += elapsed;
                break;
            }
        }
        return retained;
    }
}
