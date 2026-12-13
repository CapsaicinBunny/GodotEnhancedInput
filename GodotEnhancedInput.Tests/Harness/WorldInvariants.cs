using System.Globalization;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// What an invariant found wrong: its id, where (the first record that broke it: the first divergent step), what was
/// expected and what happened. <see cref="Identity"/> is what the shrinker keeps while it removes operations.
/// </summary>
public sealed class WorldFailure
{
    public string Id { get; init; }
    public string Title { get; init; }
    public string Detail { get; init; }
    public string Expected { get; init; }
    public string Actual { get; init; }
    public WorldRecord At { get; init; }
    public string Identity { get; init; }
    /// <summary>The action the failure is about, when it is about one (paired checks leave out actions with a known deviation).</summary>
    public string Action { get; init; }

    public PropertyFailure AsProperty() => new(Id, Detail, Id + "/" + (Identity ?? Detail));

    public override string ToString()
        => $"[{Id}] {Title}: {Detail}\n  at {At?.Where ?? "(end of run)"}\n  expected: {Expected}\n  actual:   {Actual}";
}

/// <summary>
/// An invariant checked after every record of a world run (every input event dispatch, evaluation step, publication,
/// mutation boundary and haptic output). An instance lives for one run: it may keep state between records.
/// </summary>
public interface IWorldInvariant
{
    /// <summary>The id it is reported under (Strategy/Contracts.md when that names it; see Strategy/Harness.md).</summary>
    string Id { get; }

    string Title { get; }

    void OnRecord(WorldRecord record, WorldCheckContext context);

    /// <summary>After teardown.</summary>
    void OnEnd(WorldCheckContext context) { }
}

/// <summary>What invariants share: the world, the log so far, the state every action reached, and the way to report.</summary>
public sealed class WorldCheckContext
{
    internal WorldCheckContext(WorldSpec spec) => Spec = spec;

    public WorldSpec Spec { get; }

    public WorldLog Log { get; internal set; }

    /// <summary>Each (user, action)'s state after the latest step it was evaluated in (absent: idle, zero).</summary>
    public Dictionary<(int User, string Action), ActionStepRecord> StepState { get; } = new();

    /// <summary>Each (user, action)'s state before the record being checked was applied (for steps).</summary>
    public Dictionary<(int User, string Action), ActionStepRecord> PreviousStepState { get; } = new();

    /// <summary>Each (user, action)'s latest published snapshot.</summary>
    public Dictionary<(int User, string Action), SnapshotRecord> Published { get; } = new();

    public List<WorldFailure> Failures { get; } = new();

    private readonly HashSet<string> _reported = new();

    public TriggerPhase PhaseOf(int user, string action) => StepState.TryGetValue((user, action), out var s) ? s.Phase : TriggerPhase.Idle;

    /// <summary>Reports a failure (each invariant's first failure for one identity only).</summary>
    public void Fail(IWorldInvariant invariant, WorldRecord at, string detail, string expected, string actual, string identity = null, string action = null)
    {
        if (!_reported.Add(invariant.Id + "/" + (identity ?? detail))) return;
        Failures.Add(new WorldFailure { Id = invariant.Id, Title = invariant.Title, Detail = detail, Expected = expected, Actual = actual, At = at, Identity = identity ?? detail, Action = action });
    }
}

/// <summary>Runs every invariant after every record, keeping the shared state current.</summary>
public sealed class WorldChecker
{
    private readonly List<IWorldInvariant> _invariants;
    private readonly WorldCheckContext _context;

    public WorldChecker(WorldSpec spec, IEnumerable<IWorldInvariant> invariants)
    {
        _invariants = invariants.ToList();
        _context = new WorldCheckContext(spec);
    }

    public IReadOnlyList<WorldFailure> Failures => _context.Failures;

    public void OnRecord(WorldRecord record, WorldLog log)
    {
        _context.Log = log;
        if (record.Kind == WorldRecordKind.Step)
        {
            foreach (var a in record.Actions)
            {
                var key = (record.User, a.Action);
                _context.PreviousStepState[key] = _context.StepState.TryGetValue(key, out var before) ? before : null;
                _context.StepState[key] = a;
            }
        }
        foreach (var invariant in _invariants)
        {
            try { invariant.OnRecord(record, _context); }
            catch (Exception e) { _context.Fail(invariant, record, $"the invariant threw {e.GetType().Name}: {e.Message}", "no exception", e.ToString(), "threw"); }
        }
        if (record.Kind == WorldRecordKind.Publication)
            foreach (var s in record.Snapshots) _context.Published[(record.User, s.Action)] = s;
    }

    public void Teardown(WorldLog log)
    {
        _context.Log = log;
        foreach (var invariant in _invariants) invariant.OnEnd(_context);
    }
}

/// <summary>
/// The generic invariants every world run checks after every record. Ids are listed in Strategy/Harness.md (and
/// mapped to Strategy/Contracts.md when it names them). Paired-run invariants (determinism, action and source
/// independence, user isolation) are in <see cref="WorldChecks"/>.
/// </summary>
public static class WorldInvariants
{
    // Ids are those of GodotEnhancedInput.Tests/Strategy/Contracts.md. A suffix after '/' names one part of an
    // invariant (so a known deviation in one part does not hide failures of the rest).

    /// <summary>INV-CON-1: every step's phase change raises the events of the phase table (EVT-1).</summary>
    public const string Lifecycle = "INV-CON-1";
    /// <summary>INV-ORD-7: one Started and one terminal event per activation, nothing outside one.</summary>
    public const string Ordering = "INV-ORD-7";
    /// <summary>INV-REC-2: ends carry their reason; a cut-off is Canceled, never released.</summary>
    public const string Reasons = "INV-REC-2";
    /// <summary>INV-ORD-6: no event is lost, duplicated or invented between a step and its dispatch.</summary>
    public const string Conservation = "INV-ORD-6";
    /// <summary>INV-CON-2: a held action raises its steady events at most once per frame.</summary>
    public const string Steady = "INV-CON-2";
    /// <summary>INV-PUB-5: a publication's event counts are exact.</summary>
    public const string Counts = "INV-PUB-5";
    /// <summary>INV-PUB-3: a publication shows the state the tick's last step left.</summary>
    public const string Publication = "INV-PUB-3";
    /// <summary>INV-PUB-1: code in the process and the physics loop sees the same tick.</summary>
    public const string Loops = "INV-PUB-1";
    /// <summary>INV-PUB-2 (flags part): a publication's <c>Events</c> are the events dispatched in the tick.</summary>
    public const string PublishedFlags = "INV-PUB-2/flags";
    /// <summary>
    /// INV-DEV-11 (finite values) and the declared value kind. Contracts.md has no id for "a value has its action's
    /// kind"; it is reported under this one (proposed addition in Strategy/Harness.md).
    /// </summary>
    public const string Values = "INV-DEV-11";
    /// <summary>INV-ISO-1: an event belongs to the user whose route gave the input.</summary>
    public const string Identity = "INV-ISO-1";
    /// <summary>INV-ORD-3: input time never runs backwards (timestamps, steps within a tick).</summary>
    public const string Time = "INV-ORD-3";
    /// <summary>INV-TIME-3: an action's elapsed time is the time its input was held, never negative, never shrinking.</summary>
    public const string Elapsed = "INV-TIME-3";

    /// <summary>
    /// INV-TIME-3 (shared-step part): the elapsed time of an action pressed at the same moment as an earlier change
    /// of another channel. Checked by scenario oracles; a known deviation, see <see cref="KnownDeviations"/>.
    /// </summary>
    public const string SharedStepElapsed = "INV-TIME-3/shared-step";
    /// <summary>INV-CTX-1: a binding is suppressed only by a context ranked above its own (higher priority).</summary>
    public const string ContextOrder = "INV-CTX-1";
    /// <summary>INV-CTX-8: while a blocking context is active, no binding of a lower context fires.</summary>
    public const string Blocking = "INV-CTX-8";
    /// <summary>INV-ORD-6 (input part) and INV-ORD-11: every press and release of an action's input is counted once.</summary>
    public const string Presses = "INV-ORD-6/presses";
    /// <summary>INV-IND-6: unused actions stay inert and change nothing.</summary>
    public const string Inert = "INV-IND-6";
    /// <summary>INV-REC-4: closing users and freeing the host leaves nothing held, open or running.</summary>
    public const string Recovery = "INV-REC-4";

    /// <summary>
    /// Invariants the current runtime is known to break, each with the opt-in test that shows it (a suspected bug).
    /// Their failures are left out of <see cref="WorldRun.Failures"/> unless <see cref="ReportKnownDeviations"/> is on.
    /// </summary>
    public static readonly Dictionary<string, string> KnownDeviations = new()
    {
        [PublishedFlags] = "SuspectedBugs/HarnessSuspectedBugTests.PublishedEvents_AreTheDispatchedEvents",
        [SharedStepElapsed] = "SuspectedBugs/HarnessSuspectedBugTests.APressSharingAStepWithAnEarlierChange_CountsItsTimeFromThePress",
    };

    /// <summary>Report the known deviations too (the suspected-bug tests turn this on).</summary>
    public static bool ReportKnownDeviations { get; set; } = System.Environment.GetEnvironmentVariable("GEI_REPORT_KNOWN") == "1";

    /// <summary>A fresh set of the standard invariants (they keep per-run state).</summary>
    public static List<IWorldInvariant> Standard() => new()
    {
        new StepTransitions(), new EventLifecycle(), new EventConservation(), new PublicationIntegrity(), new ValueIntegrity(),
        new IdentitySafety(), new TemporalOrder(), new FillersStayInert(), new RecoveryAfterTeardown(), new ContextRanking(),
        new InputConservation(),
    };

    /// <summary>The standard set plus scenario-specific ones (an oracle).</summary>
    public static List<IWorldInvariant> With(params IWorldInvariant[] extra)
    {
        var all = Standard();
        all.AddRange(extra);
        return all;
    }

    internal static bool Finite(float[] v) => v == null || v.All(float.IsFinite);

    /// <summary>
    /// INV-LIFE-1: every step's phase change raises the events of EVT-1 (docs/design.md; the table in docs/concepts.md):
    /// leaving idle raises Started (and Ongoing or Triggered for the phase it enters), reaching idle from a started
    /// phase raises Completed or Canceled, Ongoing→Triggered raises Triggered and Triggered→Ongoing raises Ongoing;
    /// nothing ends an idle action, nothing starts a started one, and Triggered or Ongoing is never raised for a phase
    /// the action is not in. A step that keeps the phase need not raise the steady event (EVT-9: held actions raise
    /// steady events at most once per frame; one-shots stay triggered to the frame's end).
    /// </summary>
    private sealed class StepTransitions : IWorldInvariant
    {
        public string Id => Lifecycle;
        public string Title => "legal phase transitions with matching events in every step";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind != WorldRecordKind.Step) return;
            foreach (var a in r.Actions)
            {
                var before = c.PreviousStepState.TryGetValue((r.User, a.Action), out var p) && p != null ? p.Phase : TriggerPhase.Idle;
                var now = a.Phase;
                var ev = a.Events;
                bool ended = (ev & (ActionEvents.Completed | ActionEvents.Canceled)) != 0;
                bool started = (ev & ActionEvents.Started) != 0;
                bool triggered = (ev & ActionEvents.Triggered) != 0, ongoing = (ev & ActionEvents.Ongoing) != 0;
                string wrong = null;
                if (before == TriggerPhase.Idle && now != TriggerPhase.Idle && !started) wrong = "left idle without Started";
                else if (before != TriggerPhase.Idle && now == TriggerPhase.Idle && !ended) wrong = "went idle without Completed or Canceled";
                else if (started && before != TriggerPhase.Idle && !ended) wrong = "Started while already started";
                else if (ended && before == TriggerPhase.Idle && !started) wrong = "ended while idle";
                else if ((ev & ActionEvents.Completed) != 0 && (ev & ActionEvents.Canceled) != 0) wrong = "both Completed and Canceled in one step";
                else if ((ev & ActionEvents.Completed) != 0 && before != TriggerPhase.Triggered && !started) wrong = $"Completed from {before}";
                else if (now == TriggerPhase.Triggered && before != TriggerPhase.Triggered && !triggered) wrong = $"{before} -> Triggered without a Triggered event";
                else if (now == TriggerPhase.Ongoing && before != TriggerPhase.Ongoing && !ongoing) wrong = $"{before} -> Ongoing without an Ongoing event";
                else if (triggered && now != TriggerPhase.Triggered && !ended) wrong = $"a Triggered event while {now}";
                else if (ongoing && now != TriggerPhase.Ongoing && !ended) wrong = $"an Ongoing event while {now}";
                if (wrong != null)
                    c.Fail(this, r, $"{a.Action} (user {r.User}): {wrong}", "events matching the phase change (EVT-1, EVT-9)",
                        $"{before} -> {now} with [{ev}]", $"{r.User}/{a.Action}/{wrong}");
            }
        }
    }

    /// <summary>
    /// INV-LIFE-2 and INV-LIFE-3 on the dispatched event stream (<c>InputUser.ActionEvent</c>): an action's lifecycle
    /// opens with exactly one Started, Ongoing and Triggered come only inside it, it closes exactly once (no duplicate or
    /// orphan Completed or Canceled), Completed follows Triggered and is a release, and Canceled carries a reason that is
    /// not a release when it ends a triggered action.
    /// </summary>
    private sealed class EventLifecycle : IWorldInvariant
    {
        private readonly Dictionary<(int, string), TriggerPhase> _open = new();

        public string Id => Ordering;
        public string Title => "one Started, one end, nothing outside a lifecycle, ends with reasons";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind != WorldRecordKind.Event) return;
            var e = r.Event;
            var key = (r.User, e.Action);
            bool open = _open.TryGetValue(key, out var last);
            string wrong = null, id = Ordering;
            switch (e.Event)
            {
                case ActionEvents.Started:
                    if (open) wrong = "Started again before the lifecycle ended";
                    else _open[key] = TriggerPhase.Ongoing;
                    break;
                case ActionEvents.Ongoing:
                    if (!open) wrong = "Ongoing outside a lifecycle";
                    else _open[key] = TriggerPhase.Ongoing;
                    break;
                case ActionEvents.Triggered:
                    if (!open) wrong = "Triggered without Started";
                    else _open[key] = TriggerPhase.Triggered;
                    break;
                case ActionEvents.Completed:
                    if (!open) wrong = "Completed without an open lifecycle (orphan or duplicate end)";
                    else if (last != TriggerPhase.Triggered) wrong = $"Completed from {last}";
                    else if (e.Reason != InputEndReason.Released) { wrong = $"Completed as {e.Reason?.ToString() ?? "(no reason)"}"; id = Reasons; }
                    _open.Remove(key);
                    break;
                case ActionEvents.Canceled:
                    if (!open) wrong = "Canceled without an open lifecycle (orphan or duplicate end)";
                    else if (e.Reason == null) { wrong = "Canceled without a reason"; id = Reasons; }
                    else if (last == TriggerPhase.Triggered && e.Reason == InputEndReason.Released) { wrong = "a triggered action Canceled as Released"; id = Reasons; }
                    _open.Remove(key);
                    break;
            }
            if (wrong != null)
                c.Fail(id == Reasons ? Named(Reasons, "ends carry the right reason") : this, r, $"{e.Action} (user {r.User}): {wrong}",
                    "Started, then Ongoing/Triggered, then exactly one Completed (Released) or Canceled (with a reason)", e.ToString(), $"{r.User}/{e.Action}/{wrong}");
        }
    }

    /// <summary>An invariant id to report a failure under, for a check that belongs to another invariant's code.</summary>
    public static IWorldInvariant Named(string id, string title) => new NamedInvariant(id, title);

    private sealed class NamedInvariant(string id, string title) : IWorldInvariant
    {
        public string Id => id;
        public string Title => title;
        public void OnRecord(WorldRecord record, WorldCheckContext context) { }
    }

    /// <summary>
    /// INV-CONS-1, conservation of events, per tick and action: every Started, Completed and Canceled a step raised is
    /// dispatched exactly once (none lost, duplicated or invented); a steady event (Ongoing, Triggered) is dispatched
    /// at most once per lifecycle per tick (EVT-9) and at least once when the action entered that phase in the tick
    /// (EVT-1); the publication counts exactly the dispatched events (StartedCount … CanceledCount) and logs them in
    /// dispatch order. INV-PUB-3: its Events flags are the dispatched events ("its dispatched events, as flags").
    /// </summary>
    private sealed class EventConservation : IWorldInvariant
    {
        private readonly Dictionary<(int, string), List<(TriggerPhase Before, ActionStepRecord Step)>> _steps = new();
        private readonly Dictionary<(int, string), List<ActionEvents>> _dispatched = new();

        public string Id => Conservation;
        public string Title => "every raised event is dispatched and published, once";

        private static readonly ActionEvents[] Boundaries = { ActionEvents.Started, ActionEvents.Completed, ActionEvents.Canceled };
        private static readonly ActionEvents[] SteadyEvents = { ActionEvents.Ongoing, ActionEvents.Triggered };

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            switch (r.Kind)
            {
                case WorldRecordKind.Step:
                    foreach (var a in r.Actions)
                    {
                        var before = c.PreviousStepState.TryGetValue((r.User, a.Action), out var p) && p != null ? p.Phase : TriggerPhase.Idle;
                        List(_steps, (r.User, a.Action)).Add((before, a));
                    }
                    break;
                case WorldRecordKind.Event:
                    List(_dispatched, (r.User, r.Event.Action)).Add(r.Event.Event);
                    break;
                case WorldRecordKind.Publication:
                    foreach (var s in r.Snapshots)
                    {
                        if (c.Spec.Actions.Find(a => a.Name == s.Action) is { Filler: true }) continue;
                        var key = (r.User, s.Action);
                        var steps = _steps.TryGetValue(key, out var st) ? st : new();
                        var sent = _dispatched.TryGetValue(key, out var d) ? d : new();
                        Check(r, c, s, steps, sent);
                    }
                    foreach (var k in _steps.Keys.Where(k => k.Item1 == r.User).ToList()) _steps.Remove(k);
                    foreach (var k in _dispatched.Keys.Where(k => k.Item1 == r.User).ToList()) _dispatched.Remove(k);
                    break;
            }
        }

        private void Check(WorldRecord r, WorldCheckContext c, SnapshotRecord s, List<(TriggerPhase Before, ActionStepRecord Step)> steps, List<ActionEvents> sent)
        {
            string who = $"{s.Action} (user {r.User})";
            foreach (var flag in Boundaries)
            {
                int raised = steps.Count(x => (x.Step.Events & flag) != 0), dispatched = sent.Count(e => e == flag);
                if (raised != dispatched)
                    c.Fail(this, r, $"{who}: {flag} raised in {raised} steps of the tick but dispatched {dispatched} times", $"{raised}", $"{dispatched}", $"{r.User}/{s.Action}/{flag}/dispatch");
            }
            // Steady events, per lifecycle segment of the tick (segments split where the action started or ended).
            int segments = 1 + steps.Count(x => (x.Step.Events & (ActionEvents.Completed | ActionEvents.Canceled)) != 0);
            foreach (var flag in SteadyEvents)
            {
                var phase = flag == ActionEvents.Triggered ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
                int flagged = 0, entered = 0;
                bool inFlagged = false, inEntered = false;
                foreach (var (before, step) in steps)
                {
                    if ((step.Events & (ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled)) != 0) inFlagged = inEntered = false;
                    if ((step.Events & flag) != 0 && !inFlagged) { flagged++; inFlagged = true; }
                    if (step.Phase == phase && before != phase && !inEntered) { entered++; inEntered = true; }
                }
                int dispatched = sent.Count(e => e == flag);
                if (dispatched > Math.Max(flagged, segments) || dispatched > segments)
                    c.Fail(Named(Steady, "steady events at most once per frame"), r, $"{who}: {flag} dispatched {dispatched} times in a tick with {segments} lifecycle segment(s)", $"at most once per lifecycle per tick (EVT-9)", $"{dispatched}", $"{r.User}/{s.Action}/{flag}/steady");
                if (dispatched < Math.Min(entered, 1))
                    c.Fail(Named(Lifecycle, "legal phase transitions with matching events in every step"), r, $"{who}: entered {phase} in the tick but {flag} was never dispatched", $"{flag} dispatched (EVT-1)", "none", $"{r.User}/{s.Action}/{flag}/entered");
            }
            foreach (var (flag, published) in new[] { (ActionEvents.Started, s.Started), (ActionEvents.Triggered, s.Triggered), (ActionEvents.Completed, s.Completed), (ActionEvents.Canceled, s.Canceled) })
            {
                int dispatched = sent.Count(e => e == flag);
                if (published != dispatched)
                    c.Fail(Named(Counts, "a publication counts exactly the dispatched events"), r, $"{who}: the publication counts {published} {flag} but {dispatched} were dispatched in the tick", $"{flag} count {dispatched}", $"{flag} count {published}", $"{r.User}/{s.Action}/{flag}/count");
            }
            var logged = (s.Log ?? new()).Select(l => l.Split('@')[0].Split('/')[0]).ToList();
            var order = sent.Select(e => e.ToString()).ToList();
            if (s.Dropped == 0 && !logged.SequenceEqual(order))
                c.Fail(Named(Counts, "a publication counts exactly the dispatched events"), r, $"{who}: the published event log differs from the dispatched events", string.Join(", ", order), string.Join(", ", logged), $"{r.User}/{s.Action}/log");
            var union = sent.Aggregate(ActionEvents.None, (acc, e) => acc | e);
            if (s.Events != union)
                c.Fail(Named(PublishedFlags, "published Events are the dispatched events"), r, $"{who}: the published Events [{s.Events}] are not the events dispatched in the tick [{union}]",
                    $"[{union}] (ActionSnapshot.Events: its dispatched events, as flags)", $"[{s.Events}] (TriggeredCount {s.Triggered}, log [{string.Join(", ", logged)}])", $"{r.User}/{s.Action}/flags/{s.Events}/{union}", s.Action);
        }

        private static List<T> List<TKey, T>(Dictionary<TKey, List<T>> d, TKey key) where TKey : notnull
        {
            if (!d.TryGetValue(key, out var list)) d[key] = list = new();
            return list;
        }
    }

    /// <summary>
    /// INV-PUB-1: what a tick publishes (<c>user.Process</c>) is the state its last step left: the same phase and
    /// value, the previous publication's phase as PreviousPhase. INV-PUB-2: the physics view of the same tick agrees.
    /// </summary>
    private sealed class PublicationIntegrity : IWorldInvariant
    {
        public string Id => Publication;
        public string Title => "a publication is the tick's last step";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind != WorldRecordKind.Publication) return;
            if (!r.PhysicsAgrees)
                c.Fail(Named(Loops, "process and physics publish the same tick"), r, $"user {r.User}: the physics view differs from the process view of the same tick", "equal views", "different", $"{r.User}/loops");
            foreach (var s in r.Snapshots)
            {
                if (c.Spec.Actions.Find(a => a.Name == s.Action) is { Filler: true }) continue;
                var step = c.StepState.TryGetValue((r.User, s.Action), out var st) ? st : null;
                var phase = step?.Phase ?? TriggerPhase.Idle;
                var value = step?.Value ?? new float[4];
                if (s.Phase != phase || !s.Value.SequenceEqual(value))
                    c.Fail(this, r, $"{s.Action} (user {r.User}): published {s.Phase} {WorldFormat.Value(s.Value)}, the last step left {phase} {WorldFormat.Value(value)}",
                        $"{phase} {WorldFormat.Value(value)}", $"{s.Phase} {WorldFormat.Value(s.Value)}", $"{r.User}/{s.Action}/state");
                // PreviousPhase: "its phase before its last evaluation" (the last step that evaluated it).
                var previous = c.PreviousStepState.TryGetValue((r.User, s.Action), out var p) && p != null ? p.Phase : TriggerPhase.Idle;
                if (step != null && s.PreviousPhase != previous)
                    c.Fail(this, r, $"{s.Action} (user {r.User}): PreviousPhase {s.PreviousPhase}, but before its last step it was {previous}",
                        previous.ToString(), s.PreviousPhase.ToString(), $"{r.User}/{s.Action}/previous");
            }
        }
    }

    /// <summary>INV-VAL-1: every value read (event, step, publication) has the action's declared kind and only finite components.</summary>
    private sealed class ValueIntegrity : IWorldInvariant
    {
        public string Id => Values;
        public string Title => "values have the declared kind and are finite";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            switch (r.Kind)
            {
                case WorldRecordKind.Event:
                    Check(r, c, r.Event.Action, r.Event.Kind, r.Event.Value);
                    break;
                case WorldRecordKind.Step:
                    foreach (var a in r.Actions) Check(r, c, a.Action, null, a.Value);
                    break;
                case WorldRecordKind.Publication:
                    foreach (var s in r.Snapshots) Check(r, c, s.Action, s.Kind, s.Value);
                    break;
            }
        }

        private void Check(WorldRecord r, WorldCheckContext c, string action, ActionValueKind? kind, float[] value)
        {
            var declared = c.Spec.Actions.Find(a => a.Name == action)?.Kind;
            if (kind != null && declared != null && kind != declared)
                c.Fail(this, r, $"{action}: a {kind} value for a {declared} action", declared.ToString(), kind.ToString(), $"{action}/kind");
            if (!Finite(value))
                c.Fail(this, r, $"{action}: a value that is not finite", "finite components", WorldFormat.Value(value), $"{action}/finite");
        }
    }

    /// <summary>
    /// INV-ID-1: an event is raised for the user whose runtime produced it (its User is that user) and the device it
    /// names is one of that user's devices (the window's keyboard and mouse, or a pad or backend device of its route).
    /// </summary>
    private sealed class IdentitySafety : IWorldInvariant
    {
        public string Id => Identity;
        public string Title => "events belong to their user and their user's devices";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind != WorldRecordKind.Event) return;
            var spec = r.User >= 0 && r.User < c.Spec.Users.Count ? c.Spec.Users[r.User] : null;
            string name = spec?.Name ?? $"U{r.User}";
            if (r.Event.EventUser != name)
                c.Fail(this, r, $"{r.Event.Action}: raised by user {r.User} ({name}) but says it is {r.Event.EventUser ?? "(nobody)"}'s", name, r.Event.EventUser ?? "(null)", $"{r.User}/{r.Event.Action}/user");
        }
    }

    /// <summary>
    /// INV-TIME-1: event timestamps never go back within a user, a step's time within its tick never goes back, and an
    /// action's elapsed time is never negative and never shrinks within one lifecycle.
    /// </summary>
    private sealed class TemporalOrder : IWorldInvariant
    {
        private readonly Dictionary<int, double> _lastStamp = new();
        private readonly Dictionary<(int, int), double> _lastStep = new();
        private readonly Dictionary<(int, string), double> _elapsed = new();

        public string Id => Time;
        public string Title => "time never runs backwards";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind == WorldRecordKind.Step)
            {
                if (_lastStep.TryGetValue((r.User, r.Tick), out double t) && r.TimeInTick < t - 1e-12)
                    c.Fail(this, r, $"user {r.User}: step {r.Step} at {r.TimeInTick * 1000:0.######} ms comes after a step at {t * 1000:0.######} ms", $">= {t}", r.TimeInTick.ToString(CultureInfo.InvariantCulture), $"{r.User}/step");
                _lastStep[(r.User, r.Tick)] = r.TimeInTick;
                return;
            }
            if (r.Kind != WorldRecordKind.Event) return;
            var e = r.Event;
            if (_lastStamp.TryGetValue(r.User, out double last) && e.Timestamp < last - 1e-12)
                c.Fail(this, r, $"{e.Action}: timestamp {e.Timestamp:0.######} s after an event at {last:0.######} s", $">= {last}", e.Timestamp.ToString(CultureInfo.InvariantCulture), $"{r.User}/stamp");
            _lastStamp[r.User] = Math.Max(last, e.Timestamp);
            var key = (r.User, e.Action);
            if (e.Elapsed < 0 || !double.IsFinite(e.Elapsed))
                c.Fail(Named(Elapsed, "elapsed time is never negative and never shrinks"), r, $"{e.Action}: elapsed {e.Elapsed}", ">= 0", e.Elapsed.ToString(CultureInfo.InvariantCulture), $"{r.User}/{e.Action}/negative");
            if (e.Event != ActionEvents.Started && _elapsed.TryGetValue(key, out double before) && e.Elapsed < before - 1e-9)
                c.Fail(Named(Elapsed, "elapsed time is never negative and never shrinks"), r, $"{e.Action}: elapsed went from {before * 1000:0.######} ms to {e.Elapsed * 1000:0.######} ms within one lifecycle", $">= {before}", e.Elapsed.ToString(CultureInfo.InvariantCulture), $"{r.User}/{e.Action}/shrinks");
            _elapsed[key] = e.Elapsed;
            if (e.Event is ActionEvents.Completed or ActionEvents.Canceled) _elapsed.Remove(key);
        }
    }

    /// <summary>
    /// INV-CTX-1 and INV-CTX-8 on what the profiler reports for each step (context, priority, firing or suppressed by
    /// which context): a binding is never suppressed by a context of lower priority than its own, and no binding of a
    /// context below an active blocking context fires. Each user's active contexts and priorities are tracked from the
    /// world's startup contexts and every mutation record. (Equal priorities, where the most recent push wins, are
    /// not judged: the records do not say which push came last.)
    /// </summary>
    private sealed class ContextRanking : IWorldInvariant
    {
        private readonly Dictionary<int, Dictionary<string, int>> _active = new();

        public string Id => ContextOrder;
        public string Title => "contexts rank by priority";

        private Dictionary<string, int> Active(int user, WorldCheckContext c)
        {
            if (_active.TryGetValue(user, out var set)) return set;
            set = new Dictionary<string, int>();
            if (user >= 0 && user < c.Spec.Users.Count)
                foreach (var start in c.Spec.Users[user].Startup) set[start.Context] = start.Priority;
            return _active[user] = set;
        }

        private static (string Context, int Priority) Parse(string entry)
        {
            int at = entry.IndexOf('@', StringComparison.Ordinal), slash = entry.IndexOf('/', at + 1);
            return (entry[..at], int.Parse(entry[(at + 1)..slash], CultureInfo.InvariantCulture));
        }

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind == WorldRecordKind.Mutation && r.Contexts != null)
            {
                var set = Active(r.User, c);
                set.Clear();
                foreach (var entry in r.Contexts)
                {
                    int at = entry.LastIndexOf('@');
                    set[entry[..at]] = int.TryParse(entry[(at + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 0;
                }
                return;
            }
            if (r.Kind != WorldRecordKind.Step) return;
            var active = Active(r.User, c);
            int blockAbove = int.MinValue;
            string blocker = null;
            foreach (var (name, priority) in active)
                if (c.Spec.Contexts.Find(x => x.Name == name) is { Block: true } && priority > blockAbove) { blockAbove = priority; blocker = name; }
            foreach (var a in r.Actions)
            {
                foreach (var entry in a.Suppressed ?? new())
                {
                    var (context, priority) = Parse(entry);
                    string by = entry[(entry.IndexOf(": ", StringComparison.Ordinal) + 2)..];
                    if (active.TryGetValue(by, out int byPriority) && byPriority < priority)
                        c.Fail(this, r, $"{a.Action} (user {r.User}): its binding in {context} (priority {priority}) is suppressed by {by} (priority {byPriority})",
                            "suppressed only by a higher-priority context", entry, $"{r.User}/{a.Action}/{context}/{by}", a.Action);
                }
                if (blocker == null) continue;
                foreach (var entry in a.Firing ?? new())
                {
                    var (context, priority) = Parse(entry);
                    if (priority < blockAbove)
                        c.Fail(Named(Blocking, "a blocking context hides every lower context"), r, $"{a.Action} (user {r.User}): its binding in {context} (priority {priority}) fires below the blocking {blocker} (priority {blockAbove})",
                            "no binding below an active blocking context fires", entry, $"{r.User}/{a.Action}/{context}/blocked", a.Action);
                }
            }
        }
    }

    /// <summary>
    /// INV-ORD-6 (no press lost or duplicated) and INV-ORD-11 (PressCount counts every press), against an independent
    /// model built from the input records alone: for each user and action whose bindings (in the user's startup
    /// contexts) all read button-like sources (keys, mouse buttons, pad buttons, backend controls, virtual controls),
    /// with no modifiers or conditions, the action's input is down while any of those sources is non-zero on a device
    /// the user receives; the publications' PressCount and ReleaseCount add up to the model's down and up transitions,
    /// and IsInputDown is the model's state. Not judged (the model would need the runtime's rules): worlds with
    /// blocking contexts or consuming actions, and a user from the first operation that cuts or rewires input
    /// (context changes, disconnects, transfers, ClearInput, enabling, closing, injections), or the first tick with
    /// more changes than the step budget (128, deferred to later ticks by design).
    /// </summary>
    private sealed class InputConservation : IWorldInvariant
    {
        private static HashSet<string> _buttons;
        private Dictionary<int, Dictionary<string, HashSet<string>>> _sources;   // user -> action -> sources
        private readonly Dictionary<(int User, string Source, string Device), bool> _held = new();
        private readonly Dictionary<(int User, string Action), (bool Down, int Presses, int Releases)> _model = new();
        private readonly Dictionary<(int User, string Action), (int Presses, int Releases)> _published = new();
        private readonly HashSet<int> _off = new();
        private readonly Dictionary<int, int> _changes = new();
        private bool _skipWorld;

        public string Id => Presses;
        public string Title => "every press and release is counted once";

        private static HashSet<string> Buttons()
        {
            if (_buttons != null) return _buttons;
            var set = new HashSet<string>();
            foreach (var k in Enum.GetValues<Godot.Key>()) try { set.Add(InputSourcePath.Format(InputSource.ForKey(k))); } catch (ArgumentException) { }
            foreach (var m in Enum.GetValues<Godot.MouseButton>()) try { set.Add(InputSourcePath.Format(InputSource.ForMouseButton(m))); } catch (ArgumentException) { }
            foreach (var b in Enum.GetValues<Godot.JoyButton>()) try { set.Add(InputSourcePath.Format(InputSource.ForJoyButton(b))); } catch (ArgumentException) { }
            return _buttons = set;
        }

        private static bool ButtonLike(string source) => source.StartsWith('@') || source.StartsWith("virtual:", StringComparison.Ordinal) || Buttons().Contains(source);

        private void Prepare(WorldSpec spec)
        {
            _sources = new();
            _skipWorld = spec.Contexts.Any(c => c.Block) || spec.Actions.Any(a => a.Consume);
            if (_skipWorld) return;
            for (int u = 0; u < spec.Users.Count; u++)
            {
                var startup = spec.Users[u].Startup.Select(c => c.Context).ToHashSet();
                var map = new Dictionary<string, HashSet<string>>();
                foreach (var action in spec.Actions.Where(a => !a.Filler && (a.Modifiers == null || a.Modifiers.Count == 0)))
                {
                    var bindings = spec.Contexts.Where(c => startup.Contains(c.Name)).SelectMany(c => c.Bindings).Where(b => b.Action == action.Name).ToList();
                    if (bindings.Count == 0) continue;
                    if (bindings.Any(b => !ButtonLike(b.Source) || b.Modifiers?.Count > 0 || b.Conditions?.Count > 0)) continue;
                    map[action.Name] = bindings.Select(b => b.Source).ToHashSet();
                }
                _sources[u] = map;
            }
        }

        // The users an input reaches: every window user for the keyboard and mouse, else its device's owner.
        private static IEnumerable<int> Recipients(WorldRecord r, WorldSpec spec)
        {
            if (r.OpKind is TraceOpKind.Key or TraceOpKind.MouseButton)
            {
                for (int u = 0; u < spec.Users.Count; u++) if (spec.Users[u].Window) yield return u;
            }
            else if (r.User >= 0) yield return r.User;
        }

        private static readonly HashSet<TraceOpKind> Cuts = new()
        {
            TraceOpKind.AddContext, TraceOpKind.RemoveContext, TraceOpKind.SetContextPriority, TraceOpKind.ClearInput, TraceOpKind.Disconnect,
            TraceOpKind.Connect, TraceOpKind.TransferDevice, TraceOpKind.SetActionEnabled, TraceOpKind.CloseUser, TraceOpKind.Inject,
            TraceOpKind.CancelVirtual, TraceOpKind.OnEvent,
        };

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (_sources == null) Prepare(c.Spec);
            if (_skipWorld) return;
            switch (r.Kind)
            {
                case WorldRecordKind.Mutation when r.OpKind is { } kind && Cuts.Contains(kind):
                    if (kind is TraceOpKind.Disconnect or TraceOpKind.Connect or TraceOpKind.TransferDevice)
                        for (int u = 0; u < c.Spec.Users.Count; u++) _off.Add(u);
                    else _off.Add(r.User);
                    break;
                case WorldRecordKind.Input when r.Source != null:
                    foreach (int u in Recipients(r, c.Spec))
                    {
                        if (_off.Contains(u) || !_sources.TryGetValue(u, out var map)) continue;
                        _changes[u] = _changes.GetValueOrDefault(u) + 1;
                        _held[(u, r.Source, r.Device)] = r.InputValue != 0f;
                        foreach (var (action, sources) in map)
                        {
                            if (!sources.Contains(r.Source)) continue;
                            bool down = _held.Any(h => h.Key.User == u && h.Value && sources.Contains(h.Key.Source));
                            var m = _model.GetValueOrDefault((u, action));
                            if (down && !m.Down) m = (true, m.Presses + 1, m.Releases);
                            else if (!down && m.Down) m = (false, m.Presses, m.Releases + 1);
                            _model[(u, action)] = m;
                        }
                    }
                    break;
                case WorldRecordKind.Publication:
                    if (_changes.GetValueOrDefault(r.User) > InputPlayer.MaxStepsPerTick) _off.Add(r.User);
                    _changes[r.User] = 0;
                    if (_off.Contains(r.User) || !_sources.TryGetValue(r.User, out var actions)) break;
                    foreach (var s in r.Snapshots)
                    {
                        if (!actions.ContainsKey(s.Action)) continue;
                        var key = (r.User, s.Action);
                        var p = _published.GetValueOrDefault(key);
                        p = (p.Presses + s.Presses, p.Releases + s.Releases);
                        _published[key] = p;
                        var m = _model.GetValueOrDefault(key);
                        if (p.Presses != m.Presses || p.Releases != m.Releases || s.Down != m.Down)
                            c.Fail(this, r, $"{s.Action} (user {r.User}): published {p.Presses} presses, {p.Releases} releases{(s.Down ? ", down" : "")} so far",
                                $"{m.Presses} presses, {m.Releases} releases{(m.Down ? ", down" : ", up")} (its sources {string.Join(", ", actions[s.Action])})",
                                $"{p.Presses} presses, {p.Releases} releases, {(s.Down ? "down" : "up")}", $"{r.User}/{s.Action}/presses", s.Action);
                    }
                    break;
            }
        }
    }

    /// <summary>INV-IND-2: filler actions (bound to controls nobody sets) never raise an event and never publish anything but idle.</summary>
    private sealed class FillersStayInert : IWorldInvariant
    {
        public string Id => Inert;
        public string Title => "unrelated actions stay inert";

        public void OnRecord(WorldRecord r, WorldCheckContext c)
        {
            if (r.Kind == WorldRecordKind.Event && c.Spec.Actions.Find(a => a.Name == r.Event.Action) is { Filler: true })
                c.Fail(this, r, $"filler {r.Event.Action} raised {r.Event.Event}", "no event", r.Event.ToString(), "filler/event");
            if (r.Kind == WorldRecordKind.Publication)
                foreach (var s in r.Snapshots)
                    if (c.Spec.Actions.Find(a => a.Name == s.Action) is { Filler: true } && !s.Idle)
                        c.Fail(this, r, $"filler {s.Action} published {s}", "idle", s.ToString(), "filler/state");
        }
    }

    /// <summary>
    /// INV-REC-1: teardown is clean: every user closes and reads idle, and no haptic output started by the run keeps
    /// running once the users are closed and the host is freed.
    /// </summary>
    private sealed class RecoveryAfterTeardown : IWorldInvariant
    {
        public string Id => Recovery;
        public string Title => "clean after teardown";

        public void OnRecord(WorldRecord record, WorldCheckContext context) { }

        public void OnEnd(WorldCheckContext c)
        {
            foreach (var problem in c.Log.TeardownProblems)
                c.Fail(this, null, problem, "nothing open, held or running", problem, problem);
        }
    }
}
