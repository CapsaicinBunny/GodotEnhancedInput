using System.Globalization;
using System.Text;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>Which paired-run invariants <see cref="WorldChecks.CheckAll"/> runs (each costs one or more extra runs).</summary>
[Flags]
public enum PairedChecks
{
    None = 0,
    /// <summary>INV-ORD-4 (determinism): the same trace twice, and after a JSON round trip, gives the same log.</summary>
    Determinism = 1,
    /// <summary>INV-IND-6: adding unrelated actions changes no original action's record.</summary>
    ActionIndependence = 2,
    /// <summary>INV-IND-1 (source independence): removing one device's input changes no action that cannot read that device.</summary>
    SourceIndependence = 4,
    /// <summary>INV-ISO-9: removing one user's input changes nothing for the other users.</summary>
    UserIsolation = 8,
    All = Determinism | ActionIndependence | SourceIndependence | UserIsolation,
}

/// <summary>
/// The paired-run invariants, the failure report and the shrinker for world traces. A test calls
/// <see cref="Assert(InputTrace, string, PairedChecks, Func{IWorldInvariant[]})"/>: it runs the trace with the online
/// invariants (and an oracle of its own), then the paired runs; on a failure it shrinks the trace to the operations
/// the failure needs, saves it to <c>GEI_TRACE_OUT</c> and fails with the seed, the initial configuration, the minimal
/// operations, expected, actual and the first divergent step.
/// </summary>
public static class WorldChecks
{
    // Contracts.md ids. Determinism has no id of its own there: INV-ORD-4 ("evaluated in arrival order,
    // deterministically") is the nearest, and a run must repeat exactly for any of the others to be checkable.
    public const string Determinism = "INV-ORD-4";
    public const string ActionIndependence = "INV-IND-6";
    public const string SourceIndependence = "INV-IND-1";
    public const string UserIsolation = "INV-ISO-9";

    /// <summary>How many filler actions the action-independence run adds.</summary>
    public static int IndependenceFillers { get; set; } = 64;

    /// <summary>Runs the trace and the paired checks; null when every invariant holds.</summary>
    public static WorldFailure CheckAll(InputTrace trace, PairedChecks paired = PairedChecks.All, Func<IWorldInvariant[]> oracle = null)
        => CheckEvery(trace, paired, oracle).FirstOrDefault();

    /// <summary>
    /// Every failure of the online invariants, in the order found; when there is none, the first failure of the paired
    /// checks (each costs whole runs, so they stop at the first). Empty when everything holds.
    /// </summary>
    public static List<WorldFailure> CheckEvery(InputTrace trace, PairedChecks paired = PairedChecks.All, Func<IWorldInvariant[]> oracle = null)
    {
        var run = WorldRunner.Run(trace, WorldInvariants.With(oracle?.Invoke() ?? Array.Empty<IWorldInvariant>()));
        if (run.Failures.Count > 0) return run.Failures;
        return PairedFailure(trace, run, paired) is { } f ? new List<WorldFailure> { f } : new List<WorldFailure>();
    }

    private static WorldFailure PairedFailure(InputTrace trace, WorldRun run, PairedChecks paired)
    {
        if (paired.HasFlag(PairedChecks.Determinism) && CheckDeterminism(trace, run.Log) is { } d) return d;
        // Actions with a known deviation (a suspected bug with its own test) are left out of the paired comparisons:
        // the deviation would show again as a difference. Once it is fixed they are compared again.
        var excused = run.Excused;
        if (paired.HasFlag(PairedChecks.ActionIndependence) && CheckActionIndependence(trace, run.Log, IndependenceFillers, excused) is { } a) return a;
        if (paired.HasFlag(PairedChecks.UserIsolation) && CheckUserIsolation(trace, run.Log) is { } u) return u;
        if (paired.HasFlag(PairedChecks.SourceIndependence) && CheckSourceIndependence(trace, run.Log, excused) is { } s) return s;
        return null;
    }

    /// <summary>The first record where two logs differ (all fields but none left out), as a failure of <paramref name="id"/>.</summary>
    public static WorldFailure Compare(string id, string title, WorldLog expected, WorldLog actual, string what)
    {
        int count = Math.Max(expected.Records.Count, actual.Records.Count);
        for (int i = 0; i < count; i++)
        {
            var e = i < expected.Records.Count ? expected.Records[i] : null;
            var a = i < actual.Records.Count ? actual.Records[i] : null;
            string es = e == null ? "(no record)" : Line(e), aS = a == null ? "(no record)" : Line(a);
            if (es != aS)
                return new WorldFailure { Id = id, Title = title, Detail = $"{what}: record #{i} differs", Expected = es, Actual = aS, At = a ?? e, Identity = $"{what}/{e?.Kind}/{a?.Kind}" };
        }
        return null;
    }

    private static string Line(WorldRecord r) => r + (r.Kind == WorldRecordKind.Publication ? " || " + string.Join(" | ", r.Snapshots.Select(s => s + " log " + string.Join(",", s.Log ?? new()))) : "");

    /// <summary>INV-ORD-4 (determinism): a second run, and a run of the trace read back from its JSON, record exactly the same.</summary>
    public static WorldFailure CheckDeterminism(InputTrace trace, WorldLog log)
    {
        var again = WorldRunner.Run(trace).Log;
        if (Compare(Determinism, "deterministic replay", log, again, "second run") is { } f) return f;
        var reloaded = WorldRunner.Run(InputTrace.FromJson(trace.ToJson())).Log;
        return Compare(Determinism, "deterministic replay", log, reloaded, "after a JSON round trip");
    }

    /// <summary>
    /// INV-IND-6: with <paramref name="fillers"/> more actions (bound, in the first context, to controls nobody sets),
    /// every original action of every user has exactly the same events, step states and publications.
    /// </summary>
    public static WorldFailure CheckActionIndependence(InputTrace trace, WorldLog log, int fillers, HashSet<string> excused = null)
    {
        var spec = trace.World.Clone();
        if (spec.Contexts.Count == 0) return null;
        int existing = spec.Actions.Count(a => a.Filler);
        // Fillers named after the existing ones, of several kinds.
        var context = spec.Contexts[0];
        for (int i = 0; i < fillers; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"extra_{existing + i:D4}");
            spec.Actions.Add(new ActionSpec { Name = name, Kind = (ActionValueKind)(i % 4 == 0 ? 0 : i % 4), Filler = true });
            context.Bindings.Add(new BindingSpec { Id = name, Action = name, Source = "virtual:" + name });
        }
        var wider = trace.Where((_, _) => true);
        wider.World = spec;
        var other = WorldRunner.Run(wider);
        if (other.First != null) return other.First;
        var skip = Union(excused, other.Excused);
        return CompareActions(ActionIndependence, "action independence", trace.World, log, other.Log, $"with {fillers} more actions", trace.World.Actions.Where(a => !a.Filler && !skip.Contains(a.Name)).Select(a => a.Name), steps: true);
    }

    /// <summary>The users an operation is input or a change of (−1: none in particular, such as a tick).</summary>
    public static int OwnerOf(WorldSpec spec, TraceOp op) => op.Kind switch
    {
        TraceOpKind.Tick => -1,
        TraceOpKind.Key or TraceOpKind.MouseButton or TraceOpKind.MouseMotion => spec.Users.FindIndex(u => u.Window),
        TraceOpKind.JoyButton or TraceOpKind.JoyAxis or TraceOpKind.Disconnect or TraceOpKind.Connect
            => spec.OwnerOf(spec.Devices.Find(d => d.Kind == WorldDeviceKind.Pad && d.Index == op.Device)?.Id),
        TraceOpKind.BackendControl => spec.OwnerOf(op.Text),
        _ => op.User,
    };

    /// <summary>The device an input operation comes from (null: not device input).</summary>
    public static string DeviceOf(WorldSpec spec, TraceOp op) => op.Kind switch
    {
        TraceOpKind.Key => spec.Devices.Find(d => d.Kind == WorldDeviceKind.Keyboard)?.Id,
        TraceOpKind.MouseButton or TraceOpKind.MouseMotion => spec.Devices.Find(d => d.Kind == WorldDeviceKind.Mouse)?.Id,
        TraceOpKind.JoyButton or TraceOpKind.JoyAxis => spec.Devices.Find(d => d.Kind == WorldDeviceKind.Pad && d.Index == op.Device)?.Id,
        TraceOpKind.BackendControl => op.Text,
        _ => null,
    };

    /// <summary>
    /// INV-ISO-9: without one user's operations, every other user's records are exactly the same. Skipped for traces
    /// that move devices between users (the devices' input then belongs to both).
    /// </summary>
    public static WorldFailure CheckUserIsolation(InputTrace trace, WorldLog log)
    {
        var spec = trace.World;
        if (spec.Users.Count < 2 || trace.Ops.Any(o => o.Kind == TraceOpKind.TransferDevice)) return null;
        for (int gone = 0; gone < spec.Users.Count; gone++)
        {
            int removed = gone;
            var without = WorldRunner.Run(trace.Where((op, _) => OwnerOf(spec, op) != removed)).Log;
            for (int user = 0; user < spec.Users.Count; user++)
            {
                if (user == removed) continue;
                var mine = new WorldLog { Records = log.Records.Where(r => r.User == user && r.Kind != WorldRecordKind.Mutation).ToList() };
                var theirs = new WorldLog { Records = without.Records.Where(r => r.User == user && r.Kind != WorldRecordKind.Mutation).ToList() };
                if (CompareStripped(mine, theirs) is { } i)
                    return new WorldFailure { Id = UserIsolation, Title = "user isolation", Detail = $"without user {removed}'s input, user {user}'s record #{i.Index} changed", Expected = i.Expected, Actual = i.Actual, At = i.At, Identity = $"{removed}/{user}" };
            }
        }
        return null;
    }

    private static (int Index, string Expected, string Actual, WorldRecord At)? CompareStripped(WorldLog a, WorldLog b)
    {
        int count = Math.Max(a.Records.Count, b.Records.Count);
        for (int i = 0; i < count; i++)
        {
            string x = i < a.Records.Count ? Strip(a.Records[i]) : "(no record)", y = i < b.Records.Count ? Strip(b.Records[i]) : "(no record)";
            if (x != y) return (i, x, y, i < b.Records.Count ? b.Records[i] : a.Records[Math.Min(i, a.Records.Count - 1)]);
        }
        return null;
    }

    // A record without its sequence number (which counts other users' records too).
    private static string Strip(WorldRecord r)
    {
        string line = Line(r);
        int space = line.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? line : line[(space + 1)..];
    }

    /// <summary>
    /// The devices an action of <paramref name="user"/> can read: through its own bindings and, transitively, the
    /// actions its conditions read. A binding's source is matched to devices by its path's family (key, mouse, pad,
    /// or a backend device's type).
    /// </summary>
    public static HashSet<string> DevicesReadBy(WorldSpec spec, int user, string action)
    {
        var devices = new HashSet<string>();
        var userSpec = spec.Users[user];
        foreach (string dependency in spec.DependencyClosure(action))
        {
            foreach (var (_, binding) in spec.Bindings())
            {
                if (binding.Action != dependency) continue;
                var sources = new List<string> { binding.Source };
                foreach (var stage in binding.Triggers ?? new()) sources.AddRange(stage.Sources ?? new());
                foreach (string source in sources)
                    foreach (var d in spec.Devices)
                    {
                        bool mine = d.Kind is WorldDeviceKind.Keyboard or WorldDeviceKind.Mouse ? userSpec.Window : userSpec.Devices.Contains(d.Id);
                        if (!mine) continue;
                        bool reads = d.Kind switch
                        {
                            WorldDeviceKind.Keyboard => source.StartsWith("key", StringComparison.Ordinal),
                            WorldDeviceKind.Mouse => source.StartsWith("mouse", StringComparison.Ordinal),
                            WorldDeviceKind.Pad => source.StartsWith("pad", StringComparison.Ordinal),
                            _ => source.StartsWith("@" + d.Type + ":", StringComparison.Ordinal),
                        };
                        // A composite or unknown family may read anything: count it as reading every device.
                        if (reads || source.Contains('(', StringComparison.Ordinal)) devices.Add(d.Id);
                    }
            }
        }
        return devices;
    }

    /// <summary>
    /// INV-IND-1 (source independence): without one device's input, every action that cannot read that device (and every action of the
    /// other users) has exactly the same events and publications. Steps are left out: a removed event removes its step.
    /// </summary>
    public static WorldFailure CheckSourceIndependence(InputTrace trace, WorldLog log, HashSet<string> excused = null)
    {
        var spec = trace.World;
        foreach (var device in spec.Devices)
        {
            if (!trace.Ops.Any(o => DeviceOf(spec, o) == device.Id)) continue;
            var without = WorldRunner.Run(trace.Where((op, _) => DeviceOf(spec, op) != device.Id));
            var skip = Union(excused, without.Excused);
            for (int user = 0; user < spec.Users.Count; user++)
            {
                var unaffected = spec.Actions.Where(a => !a.Filler && !skip.Contains(a.Name) && !DevicesReadBy(spec, user, a.Name).Contains(device.Id)).Select(a => a.Name);
                if (CompareActions(SourceIndependence, "source independence", spec, log, without.Log, $"without {device.Id}'s input", unaffected, steps: false, onlyUser: user) is { } f)
                    return f;
            }
        }
        return null;
    }

    private static HashSet<string> Union(HashSet<string> a, HashSet<string> b)
    {
        var all = new HashSet<string>(a ?? new());
        all.UnionWith(b ?? new());
        return all;
    }

    private static WorldFailure CompareActions(string id, string title, WorldSpec spec, WorldLog expected, WorldLog actual, string what, IEnumerable<string> actions, bool steps, int onlyUser = -1)
    {
        foreach (string action in actions)
            for (int user = 0; user < spec.Users.Count; user++)
            {
                if (onlyUser >= 0 && user != onlyUser) continue;
                var e = expected.Projection(user, action, steps);
                var a = actual.Projection(user, action, steps);
                int count = Math.Max(e.Count, a.Count);
                for (int i = 0; i < count; i++)
                {
                    string x = i < e.Count ? e[i] : "(nothing)", y = i < a.Count ? a[i] : "(nothing)";
                    if (x != y)
                        return new WorldFailure { Id = id, Title = title, Detail = $"{what}, {action} (user {user}) changed at its record {i}", Expected = x, Actual = y, Identity = $"{what}/{user}/{action}" };
                }
            }
        return null;
    }

    // ------------------------------------------------------------------
    //  Reporting
    // ------------------------------------------------------------------

    /// <summary>
    /// Checks <paramref name="trace"/>; on a failure, shrinks it, saves it and throws an assertion with the full report.
    /// <paramref name="oracle"/> makes the scenario's own invariants (fresh per run).
    /// </summary>
    public static void Assert(InputTrace trace, string name, PairedChecks paired = PairedChecks.All, Func<IWorldInvariant[]> oracle = null, bool shrink = true)
    {
        var failure = CheckAll(trace, paired, oracle);
        if (failure == null) return;
        Xunit.Assert.Fail(Report(trace, name, failure, t => CheckEvery(t, paired, oracle), shrink));
    }

    /// <summary>The report for a failure: seed, schedule, initial configuration, minimal operations, expected, actual, the first divergent record; the trace is saved.</summary>
    public static string Report(InputTrace trace, string name, WorldFailure failure, Func<InputTrace, WorldFailure> check, bool shrink = true)
        => Report(trace, name, failure, t => check(t) is { } f ? new List<WorldFailure> { f } : new List<WorldFailure>(), shrink);

    /// <summary>
    /// The report, shrinking with <paramref name="every"/>: a candidate keeps the failure when the same invariant
    /// fails in the same way (id and identity) anywhere in it, not only first (an oracle may then fail elsewhere too).
    /// </summary>
    public static string Report(InputTrace trace, string name, WorldFailure failure, Func<InputTrace, List<WorldFailure>> every, bool shrink = true)
    {
        WorldFailure Same(InputTrace t) => every(t).FirstOrDefault(f => f.Id == failure.Id && f.Identity == failure.Identity);
        var minimal = trace;
        if (shrink)
            minimal = TraceShrinker.ShrinkWorld(trace, t => Same(t)?.AsProperty(), failure.AsProperty(), maxRuns: 400);
        var final = !ReferenceEquals(minimal, trace) ? Same(minimal) ?? failure : failure;
        var run = WorldRunner.Run(minimal);
        string dir = TraceFiles.SaveFailure(name, minimal, null, null);
        File.WriteAllText(Path.Combine(dir, "world-log.json"), run.Log.ToJson());
        var text = new StringBuilder();
        text.AppendLine(final.ToString());
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"seed: {trace.Seed}   schedule: {trace.Schedule?.ToString() ?? "(as written)"}   note: {trace.Note}");
        text.AppendLine("initial configuration (as shrunk):");
        text.Append(minimal.World.Describe());
        text.AppendLine(CultureInfo.InvariantCulture, $"minimal operation sequence ({minimal.Ops.Count} of {trace.Ops.Count} operations):");
        foreach (var op in minimal.Ops) text.AppendLine("  " + op);
        text.AppendLine(CultureInfo.InvariantCulture, $"first divergent step: {final.At?.ToString() ?? "(end of run)"}");
        text.AppendLine(CultureInfo.InvariantCulture, $"saved in {dir} (trace.json, world-log.json)");
        text.AppendLine($"replay: $env:GEI_TRACE = \"{Path.Combine(dir, "trace.json")}\"; dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --explicit only --filter-method \"*WorldHarnessTests.ReplayWorldTraceFile\"");
        text.AppendLine($"pin it: copy trace.json to {Path.Combine(TraceFiles.RegressionDir, "World", name + ".json")}");
        return text.ToString();
    }
}
