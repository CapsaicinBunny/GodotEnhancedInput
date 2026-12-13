using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>What a world record is: an event, an evaluation step, a publication, a mutation boundary, a haptic output.</summary>
public enum WorldRecordKind
{
    /// <summary>A device input or virtual control as it is delivered (its source path and value).</summary>
    Input,
    Event,
    Step,
    Publication,
    Mutation,
    Haptic,
}

/// <summary>An action event as the public <c>InputUser.ActionEvent</c> delivered it, in dispatch order.</summary>
public sealed class EventRecord
{
    public string Action { get; set; }
    public ActionEvents Event { get; set; }
    public TriggerPhase Phase { get; set; }
    public ActionValueKind Kind { get; set; }
    public float[] Value { get; set; }
    public double Elapsed { get; set; }
    public double TriggeredSeconds { get; set; }
    /// <summary>Input time of the step that raised it (seconds).</summary>
    public double Timestamp { get; set; }
    public string Device { get; set; }
    public string Source { get; set; }
    public string Binding { get; set; }
    public string Context { get; set; }
    public InputEndReason? Reason { get; set; }
    /// <summary>The name of the user the event says it belongs to (identity check).</summary>
    public string EventUser { get; set; }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Action} {Event} ({Phase}, {WorldFormat.Value(Value)}, elapsed {Elapsed * 1000:0.###} ms, t {Timestamp * 1000:0.###} ms{(Reason is { } r ? ", " + r : "")}{(Device != null ? ", " + Device : "")}{(Binding != null ? " via " + Context + "/" + Binding : "")})");
}

/// <summary>One action's state after an evaluation step, as the Tooling profiler reported it.</summary>
public sealed class ActionStepRecord
{
    public string Action { get; set; }
    public TriggerPhase Phase { get; set; }
    public float[] Value { get; set; }
    public ActionEvents Events { get; set; }
    public InputEndReason? Reason { get; set; }
    /// <summary>The bindings that fired, as context@priority/source.</summary>
    public List<string> Firing { get; set; }
    /// <summary>Bindings suppressed in the step, as context@priority/source: by.</summary>
    public List<string> Suppressed { get; set; }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Action}: {Phase} {WorldFormat.Value(Value)}{(Events != ActionEvents.None ? " [" + Events + "]" : "")}{(Reason is { } r ? " cut " + r : "")}{(Firing?.Count > 0 ? " firing " + string.Join(", ", Firing) : "")}{(Suppressed?.Count > 0 ? " suppressed " + string.Join(", ", Suppressed) : "")}");
}

/// <summary>One action of a published frame (<c>user.Process.GetState</c>).</summary>
public sealed class SnapshotRecord
{
    public string Action { get; set; }
    public TriggerPhase Phase { get; set; }
    public TriggerPhase PreviousPhase { get; set; }
    public ActionValueKind Kind { get; set; }
    public float[] Value { get; set; }
    public bool Down { get; set; }
    public InputEdges Edges { get; set; }
    public ActionEvents Events { get; set; }
    public int Started { get; set; }
    public int Triggered { get; set; }
    public int Completed { get; set; }
    public int Canceled { get; set; }
    public int Presses { get; set; }
    public int Releases { get; set; }
    public int Dropped { get; set; }
    public double Elapsed { get; set; }
    public double TriggeredSeconds { get; set; }
    public InputEndReason EndReason { get; set; }
    public string Device { get; set; }
    public string Context { get; set; }
    public string Binding { get; set; }
    /// <summary>The published event log: event, reason, time.</summary>
    public List<string> Log { get; set; }

    public bool Idle => Phase == TriggerPhase.Idle && !Down && Events == ActionEvents.None && Value.All(v => v == 0f);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Action}: {PreviousPhase}->{Phase} {WorldFormat.Value(Value)}{(Down ? " down" : "")} edges {Edges} events [{Events}] counts S{Started}/T{Triggered}/C{Completed}/X{Canceled} press {Presses} release {Releases} elapsed {Elapsed * 1000:0.###} ms{(Device != null ? " " + Device : "")}{(Binding != null ? " via " + Context + "/" + Binding : "")}");
}

/// <summary>
/// One record of a world run. Every record has a sequence number shared by all kinds, so the order of events, steps,
/// publications, mutations and outputs across users is kept. Only the fields of its kind are set.
/// </summary>
public sealed class WorldRecord
{
    public int Seq { get; set; }
    public WorldRecordKind Kind { get; set; }
    public int User { get; set; }
    /// <summary>The host tick the record belongs to (0: before the first recorded tick).</summary>
    public int Tick { get; set; }
    /// <summary>The virtual clock when it was recorded (µs).</summary>
    public ulong Clock { get; set; }

    // Event
    public EventRecord Event { get; set; }

    // Step
    public int Step { get; set; }
    public string StepKind { get; set; }
    public double TimeInTick { get; set; }
    public List<ActionStepRecord> Actions { get; set; }

    // Publication
    public double InputTime { get; set; }
    public List<SnapshotRecord> Snapshots { get; set; }
    /// <summary>Whether the physics view published the same tick's snapshot as the process view.</summary>
    public bool PhysicsAgrees { get; set; } = true;

    // Input
    /// <summary>The source path a button-like input drives (null for motion and sticks), and its value.</summary>
    public string Source { get; set; }
    public float InputValue { get; set; }
    /// <summary>The device it came from (null: a virtual control).</summary>
    public string Device { get; set; }
    /// <summary>For input and mutation records: the operation's kind.</summary>
    public TraceOpKind? OpKind { get; set; }

    // Mutation, haptic and input
    public string What { get; set; }
    public List<string> Contexts { get; set; }

    public string Where => Kind switch
    {
        WorldRecordKind.Step => string.Create(CultureInfo.InvariantCulture, $"#{Seq} user {User} tick {Tick} step {Step} ({StepKind} at {TimeInTick * 1000:0.###} ms into the tick, clock {WorldFormat.Ms(Clock)})"),
        _ => string.Create(CultureInfo.InvariantCulture, $"#{Seq} user {User} tick {Tick} {Kind} (clock {WorldFormat.Ms(Clock)})"),
    };

    public override string ToString()
    {
        var text = new StringBuilder(Where);
        switch (Kind)
        {
            case WorldRecordKind.Event: text.Append(": ").Append(Event); break;
            case WorldRecordKind.Step: foreach (var a in Actions) text.Append("\n    ").Append(a); break;
            case WorldRecordKind.Publication: foreach (var s in Snapshots.Where(s => !s.Idle)) text.Append("\n    ").Append(s); break;
            default: text.Append(": ").Append(What); if (Contexts != null) text.Append(" contexts [").Append(string.Join(", ", Contexts)).Append(']'); break;
        }
        return text.ToString();
    }
}

/// <summary>Every record of a world run, in order.</summary>
public sealed class WorldLog
{
    public List<WorldRecord> Records { get; set; } = new();

    /// <summary>What teardown found (recovery): null when clean.</summary>
    public List<string> TeardownProblems { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this, InputTrace.Json);

    public static WorldLog FromJson(string json) => JsonSerializer.Deserialize<WorldLog>(json, InputTrace.Json);

    public IEnumerable<WorldRecord> OfKind(WorldRecordKind kind) => Records.Where(r => r.Kind == kind);

    public IEnumerable<WorldRecord> EventsOf(int user, string action)
        => Records.Where(r => r.Kind == WorldRecordKind.Event && r.User == user && r.Event.Action == action);

    /// <summary>
    /// The records of one user's action, as comparable lines: its events, its state at each step it was evaluated in,
    /// and its published state (sequence numbers left out: they count other actions' records too).
    /// </summary>
    public List<string> Projection(int user, string action, bool steps = true, bool publications = true)
    {
        var lines = new List<string>();
        foreach (var r in Records)
        {
            if (r.User != user) continue;
            switch (r.Kind)
            {
                case WorldRecordKind.Event when r.Event.Action == action:
                    lines.Add(string.Create(CultureInfo.InvariantCulture, $"tick {r.Tick} event {r.Event}"));
                    break;
                case WorldRecordKind.Step when steps:
                    foreach (var a in r.Actions)
                        if (a.Action == action) lines.Add(string.Create(CultureInfo.InvariantCulture, $"tick {r.Tick} {r.StepKind}@{r.TimeInTick * 1000:0.######} {a}"));
                    break;
                case WorldRecordKind.Publication when publications:
                    foreach (var s in r.Snapshots)
                        if (s.Action == action) lines.Add(string.Create(CultureInfo.InvariantCulture, $"tick {r.Tick} published {s} log [{string.Join(", ", s.Log ?? new())}]"));
                    break;
            }
        }
        return lines;
    }
}

internal static class WorldFormat
{
    public static string Value(float[] v) => v == null ? "()" : "(" + string.Join(", ", v.Select(x => x.ToString("0.#####", CultureInfo.InvariantCulture))) + ")";

    public static string Ms(ulong usec) => string.Create(CultureInfo.InvariantCulture, $"{(usec - TraceRunner.StartUsec) / 1000.0:0.###} ms");
}
