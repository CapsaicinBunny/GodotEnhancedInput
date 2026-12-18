using System.Text;
using System.Text.Json;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>An action's state after a step, as compared across runs and runtimes.</summary>
public sealed class ActionSample
{
    public string Action { get; set; }
    public TriggerPhase Phase { get; set; }
    public float[] Value { get; set; } = new float[4];
    public float[] Pose { get; set; }
    public ActionValueFlags Flags { get; set; }
    public InputEdges Edges { get; set; }
    public bool Down { get; set; }

    /// <summary>Why the input was taken away in the step (null: it was not).</summary>
    public InputEndReason? Cut { get; set; }

    public bool SameAs(ActionSample other, float tolerance)
    {
        if (other == null || Phase != other.Phase || Edges != other.Edges || Down != other.Down || Cut != other.Cut || Flags != other.Flags) return false;
        for (int i = 0; i < 4; i++)
            if (!(Math.Abs(Value[i] - other.Value[i]) <= tolerance)) return false;
        if (Pose == null || other.Pose == null) return Pose == other.Pose;
        return Pose.Length == other.Pose.Length && Pose.Zip(other.Pose).All(pair => Math.Abs(pair.First - pair.Second) <= tolerance);
    }

    public override string ToString()
        => $"{Action}: {Phase} ({string.Join(", ", Value.Select(v => v.ToString("0.#####")))}){(Pose != null ? $" pose ({string.Join(", ", Pose)}) flags {Flags}" : "")} edges {Edges}{(Down ? " down" : "")}{(Cut is { } c ? $" cut {c}" : "")}";
}

/// <summary>An event a step dispatched, in dispatch order.</summary>
public sealed class TraceEvent
{
    public string Action { get; set; }
    public ActionEvents Event { get; set; }

    /// <summary>How a Completed or Canceled event ended (its end reason).</summary>
    public InputEndReason? Reason { get; set; }

    /// <summary>The id of the binding the event came from (provenance; null when none).</summary>
    public string Binding { get; set; }

    public bool SameAs(TraceEvent other)
        => other != null && Action == other.Action && Event == other.Event && Reason == other.Reason && Binding == other.Binding;

    public override string ToString() => $"{Action} {Event}{(Reason is { } r ? $" ({r})" : "")}{(Binding != null ? $" from {Binding}" : "")}";
}

/// <summary>
/// One evaluation step of one user: which tick, which step of the tick, its kind and its time into the tick; the actions
/// whose state changed in it (the log is delta-encoded: an action not listed kept its previous state); and the events it
/// dispatched, in order.
/// </summary>
public sealed class TraceStep
{
    public int User { get; set; }
    public int Tick { get; set; }
    public int Step { get; set; }
    public string Kind { get; set; }
    public double Time { get; set; }
    public List<ActionSample> Changed { get; set; } = new();
    public List<TraceEvent> Events { get; set; } = new();

    public string Where => $"user {User}, tick {Tick}, step {Step} ({Kind} at {Time * 1000:0.###} ms)";

    public override string ToString()
    {
        var text = new StringBuilder(Where);
        foreach (var sample in Changed) text.Append("\n    ").Append(sample);
        foreach (var e in Events) text.Append("\n    event ").Append(e);
        return text.ToString();
    }
}

/// <summary>Every evaluation step of a run, in the order they happened.</summary>
public sealed class TraceLog
{
    public List<TraceStep> Steps { get; set; } = new();

    /// <summary>
    /// The answers to the trace's ConsumeBuffered operations, in order (null when it has none, so logs of traces
    /// without them, goldens included, are written as before).
    /// </summary>
    public List<bool> Consumed { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, InputTrace.Json);

    public static TraceLog FromJson(string json) => JsonSerializer.Deserialize<TraceLog>(json, InputTrace.Json);

    /// <summary>Only the steps of one user.</summary>
    public TraceLog OfUser(int user) => new() { Steps = Steps.Where(s => s.User == user).ToList() };

    /// <summary>
    /// Walks the log keeping every action's full state: <paramref name="visit"/> gets each step and the state of every
    /// action of that step's user after it (actions never seen yet are absent: idle, zero).
    /// </summary>
    public void Replay(Action<TraceStep, IReadOnlyDictionary<string, ActionSample>> visit)
    {
        var states = new Dictionary<int, Dictionary<string, ActionSample>>();
        foreach (var step in Steps)
        {
            if (!states.TryGetValue(step.User, out var user)) states[step.User] = user = new Dictionary<string, ActionSample>();
            foreach (var sample in step.Changed) user[sample.Action] = sample;
            visit(step, user);
        }
    }
}

/// <summary>The first place two logs disagree.</summary>
public sealed record TraceDivergence(int StepIndex, string What, TraceStep Expected, TraceStep Actual, string Identity)
{
    public override string ToString()
        => $"logs diverge at step #{StepIndex}: {What}\n  expected: {Expected?.ToString() ?? "(no step)"}\n  actual:   {Actual?.ToString() ?? "(no step)"}";
}

/// <summary>
/// Compares two logs step by step (architecture.md §7.1): the same steps in the same order (user, tick, step, kind, time),
/// every action's state after each step (exact phases, edges, cut reasons; values within a tolerance) and the dispatched
/// events in order. Reports the first divergence.
/// </summary>
public static class TraceComparer
{
    public const float DefaultTolerance = 1e-5f;

    public static TraceDivergence Compare(TraceLog expected, TraceLog actual, float tolerance = DefaultTolerance)
    {
        var expectedStates = new Dictionary<(int, string), ActionSample>();
        var actualStates = new Dictionary<(int, string), ActionSample>();
        int count = Math.Max(expected.Steps.Count, actual.Steps.Count);
        for (int i = 0; i < count; i++)
        {
            var e = i < expected.Steps.Count ? expected.Steps[i] : null;
            var a = i < actual.Steps.Count ? actual.Steps[i] : null;
            if (e == null || a == null) return new TraceDivergence(i, e == null ? "an extra step" : "a missing step", e, a, e == null ? $"extra step/{a.User}/{a.Kind}" : $"missing step/{e.User}/{e.Kind}");
            if (e.User != a.User || e.Tick != a.Tick || e.Step != a.Step || e.Kind != a.Kind || Math.Abs(e.Time - a.Time) > 1e-9)
                return new TraceDivergence(i, $"a different step ({e.Where} vs {a.Where})", e, a, $"step/{e.User}/{e.Kind}/{a.User}/{a.Kind}");

            foreach (var sample in e.Changed) expectedStates[(e.User, sample.Action)] = sample;
            foreach (var sample in a.Changed) actualStates[(a.User, sample.Action)] = sample;
            foreach (var name in e.Changed.Select(s => s.Action).Union(a.Changed.Select(s => s.Action)))
            {
                expectedStates.TryGetValue((e.User, name), out var es);
                actualStates.TryGetValue((a.User, name), out var aS);
                es ??= Idle(name);
                aS ??= Idle(name);
                if (!es.SameAs(aS, tolerance)) return new TraceDivergence(i, $"{name}: expected {es}, got {aS}", e, a, $"sample/{e.User}/{name}");
            }

            if (e.Events.Count != a.Events.Count)
                return new TraceDivergence(i, $"{e.Events.Count} events expected, {a.Events.Count} dispatched", e, a, $"event count/{e.User}/{EventsOf(e)}/{EventsOf(a)}");
            for (int k = 0; k < e.Events.Count; k++)
                if (!e.Events[k].SameAs(a.Events[k]))
                    return new TraceDivergence(i, $"event {k}: expected {e.Events[k]}, got {a.Events[k]}", e, a, $"event/{e.User}/{e.Events[k]}/{a.Events[k]}");
        }
        return null;
    }

    private static string EventsOf(TraceStep step) => string.Join(",", step.Events);

    private static ActionSample Idle(string action) => new() { Action = action };

    /// <summary>
    /// A message for a failed comparison: the divergence, where both logs and the trace were saved, and the command that
    /// replays the trace (<see cref="TraceReplayTests"/>).
    /// </summary>
    public static string Report(TraceDivergence divergence, InputTrace trace, TraceLog expected, TraceLog actual, string name)
    {
        string dir = TraceFiles.SaveFailure(name, trace, expected, actual);
        return $"{divergence}\n\nSaved to {dir} (trace.json, expected.json, actual.json).\n"
            + $"Replay: $env:GEI_TRACE = \"{Path.Combine(dir, "trace.json")}\"; "
            + "dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --explicit only --filter-method \"*TraceReplayTests.ReplayTraceFile\"";
    }
}
