using System;
using System.Collections.Generic;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>One dispatched event of an action, as an <see cref="ActionSnapshot.EventLog"/> keeps it.</summary>
public readonly struct ActionEventRecord
{
    internal ActionEventRecord(ActionEvents @event, double time, InputEndReason? endReason, InputProvenance provenance)
    {
        Event = @event;
        Time = time;
        EndReason = endReason;
        Provenance = provenance;
    }

    /// <summary>Exactly one event flag.</summary>
    public ActionEvents Event { get; }

    /// <summary>When it happened, in seconds on the user's clock (within its tick, by arrival time).</summary>
    public double Time { get; }

    /// <summary>For <see cref="ActionEvents.Completed"/> and <see cref="ActionEvents.Canceled"/>: why the action ended.</summary>
    public InputEndReason? EndReason { get; }

    /// <summary>Where the input came from.</summary>
    public InputProvenance Provenance { get; }

    public override string ToString() => EndReason is { } reason ? string.Create(CultureInfo.InvariantCulture, $"{Event} ({reason}) @ {Time:0.####}s") : string.Create(CultureInfo.InvariantCulture, $"{Event} @ {Time:0.####}s");
}

/// <summary>
/// An immutable copy of one action's state, made by <see cref="InputUser.GetState"/> or a
/// frame's <see cref="InputFrame.GetState"/>. It owns its data: a retained snapshot never changes. Counts and the event
/// log cover the latest tick for the user's own snapshot, and the frame for a frame's.
/// </summary>
public sealed class ActionSnapshot
{
    private static readonly ActionEventRecord[] NoEvents = Array.Empty<ActionEventRecord>();

    internal ActionSnapshot(EnhancedInputAction action, in ActionFacts facts, ActionEvents events, InputEdges edges,
                            int presses, int releases, IReadOnlyList<ActionEventRecord> log, InputProvenance provenance)
        : this(action, facts, events, edges, presses, releases, log, provenance, null) { }

    /// <summary>
    /// A snapshot whose event counts are given (a frame's, which may have kept only its latest events): the counts stay
    /// exact whatever the log kept. Without them, the log is counted.
    /// </summary>
    internal ActionSnapshot(EnhancedInputAction action, in ActionFacts facts, ActionEvents events, InputEdges edges,
                            int presses, int releases, IReadOnlyList<ActionEventRecord> log, InputProvenance provenance,
                            EventCounts? counts)
    {
        Action = action;
        Phase = facts.Phase;
        PreviousPhase = facts.PreviousPhase;
        Value = facts.Value;
        IsInputDown = facts.IsInputDown;
        InputEdges = edges;
        Events = events;
        PressCount = presses;
        ReleaseCount = releases;
        var copy = log == null || log.Count == 0 ? NoEvents : new ActionEventRecord[log.Count];
        var counted = new EventCounts();
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = log[i];
            counted.Add(copy[i].Event);
        }
        EventLog = Array.AsReadOnly(copy);
        var exact = counts ?? counted;
        StartedCount = exact.Started;
        TriggeredCount = exact.Triggered;
        CompletedCount = exact.Completed;
        CanceledCount = exact.Canceled;
        DroppedEventCount = exact.Dropped;
        EndReason = facts.EndReason;
        ElapsedSeconds = facts.ElapsedSeconds;
        TriggeredSeconds = facts.TriggeredSeconds;
        LastTriggeredTime = facts.LastTriggeredTime;
        ActivationCount = facts.ActivationCount;
        Provenance = provenance;
        IsTracked = facts.IsTracked;
        ExplicitOwner = facts.ExplicitOwner;
    }

    /// <summary>The action.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>Its phase.</summary>
    public TriggerPhase Phase { get; }

    /// <summary>Its phase before its last evaluation.</summary>
    public TriggerPhase PreviousPhase { get; }

    /// <summary>Its value. Structured payloads (a skeleton, a custom record) are immutable and kept as they were.</summary>
    public ActionValue Value { get; }

    /// <summary>Whether its input is down (see <see cref="InputUser.IsInputDown"/>).</summary>
    public bool IsInputDown { get; }

    /// <summary>Its input edges, together.</summary>
    public InputEdges InputEdges { get; }

    /// <summary>Its dispatched events, as flags.</summary>
    public ActionEvents Events { get; }

    /// <summary>Its dispatched events in order, with their times, end reasons and provenance.</summary>
    public IReadOnlyList<ActionEventRecord> EventLog { get; }

    /// <summary>How many times its input went down.</summary>
    public int PressCount { get; }

    /// <summary>How many times its input was let go (taken away is not let go).</summary>
    public int ReleaseCount { get; }

    /// <summary>How many times it started.</summary>
    public int StartedCount { get; }

    /// <summary>How many Triggered events it raised.</summary>
    public int TriggeredCount { get; }

    /// <summary>How many times it completed.</summary>
    public int CompletedCount { get; }

    /// <summary>How many times it was canceled or cut off.</summary>
    public int CanceledCount { get; }

    /// <summary>
    /// How many of its events <see cref="EventLog"/> left out: a frame keeps an action's latest 256 events between two
    /// publications (a host nobody publishes can collect many). The event and press counts above stay exact; 0 when
    /// the log is whole.
    /// </summary>
    public int DroppedEventCount { get; }

    /// <summary>Whether <see cref="EventLog"/> lost its oldest events (<see cref="DroppedEventCount"/> is not 0).</summary>
    public bool EventLogTruncated => DroppedEventCount > 0;

    /// <summary>Why its last activation ended.</summary>
    public InputEndReason EndReason { get; }

    /// <summary>Seconds since it started (0 while idle).</summary>
    public double ElapsedSeconds { get; }

    /// <summary>Seconds it has been triggered in this activation.</summary>
    public double TriggeredSeconds { get; }

    /// <summary>When its last activation came, on the user's input clock (negative infinity: never).</summary>
    public double LastTriggeredTime { get; }

    /// <summary>
    /// How many times it has become triggered since the user was created (a press a <see cref="BufferTrigger"/> takes
    /// while the action stays triggered counts too): its activations, each consumable once.
    /// </summary>
    public ulong ActivationCount { get; }

    /// <summary>Where its input came from: the binding (with its context), the channel and the device.</summary>
    public InputProvenance Provenance { get; }

    /// <summary>True while a tracked quantity it reads has a value.</summary>
    public bool IsTracked { get; }

    /// <summary>The user's selection for an explicitly owned action (<see cref="InputUserOwnership"/>); none otherwise.</summary>
    public ExplicitOwner ExplicitOwner { get; }

    public override string ToString() => $"{Action} {Phase} {Value}{(Events != ActionEvents.None ? $" [{Events}]" : "")}";
}

/// <summary>
/// What an action's state says at one moment, copied by value: the user's live state, or a frame's at its publication.
/// One copy serves snapshots, frame reads and the typed reads, so they cannot disagree.
/// </summary>
internal readonly struct ActionFacts
{
    internal readonly ActionStateFacts Status;
    public readonly ActionValue Value;
    /// <summary>The binding address, exact channel and device when the facts were taken.</summary>
    public readonly InputProvenance Provenance;

    public bool Exists => Status.Exists;
    public TriggerPhase Phase => Status.Phase;
    public TriggerPhase PreviousPhase => Status.PreviousPhase;
    public bool IsInputDown => Status.IsInputDown;
    public bool IsTracked => Status.IsTracked;
    public InputEndReason EndReason => Status.EndReason;
    public double ElapsedSeconds => Status.ElapsedSeconds;
    public double TriggeredSeconds => Status.TriggeredSeconds;
    public double LastTriggeredTime => Status.LastTriggeredTime;
    public double LastChangeTime => Status.LastChangeTime;
    public ulong ActivationCount => Status.ActivationCount;
    public ExplicitOwner ExplicitOwner => Status.ExplicitOwner;

    public ActionFacts(ActionState state, SourceKey? source, InputDeviceInfo device = null)
        : this(state.FrameFacts, state.Value, new InputProvenance(state.SourceBinding, state.SourceContext, source, device, false)) { }

    internal ActionFacts(in ActionStateFacts status, in ActionValue value, in InputProvenance provenance)
    {
        Status = status;
        Value = value;
        Provenance = provenance;
    }

    /// <summary>An action with no state: idle, with the zero value of its kind.</summary>
    public static ActionFacts None(EnhancedInputAction action) => new(action);

    private ActionFacts(EnhancedInputAction action)
    {
        this = default;
        Value = ActionValue.Zero(action?.ValueKind ?? ActionValueKind.Digital);
        Status = new ActionStateFacts { LastTriggeredTime = double.NegativeInfinity };
    }

    /// <summary>The value with its tracking, validity and change time.</summary>
    public InputSample Sample => Exists ? new InputSample(Value, IsTracked, IsTracked || Value.IsNonZero, LastChangeTime) : new InputSample(Value, false, false, 0);
}

/// <summary>The small, value-independent part of an action read or frame publication.</summary>
internal struct ActionStateFacts
{
    public bool Exists, IsInputDown, IsTracked, ExplicitOwnerIsInjection;
    public TriggerPhase Phase, PreviousPhase;
    public InputEndReason EndReason;
    public double ElapsedSeconds, TriggeredSeconds, LastTriggeredTime, LastChangeTime;
    public ulong ActivationCount;
    public ActionValueKind Kind;
    public Godot.Vector4 NumericValue;
    public BindingAddress ExplicitOwnerAddress;

    public readonly ExplicitOwner ExplicitOwner => ExplicitOwnerIsInjection ? ExplicitOwner.Injection
        : ExplicitOwnerAddress.IsValid ? ExplicitOwner.Of(ExplicitOwnerAddress) : default;
}

/// <summary>Event counts: those of a whole log, or exact ones kept beside a bounded log (<see cref="FrameData"/>).</summary>
internal struct EventCounts
{
    public int Started, Triggered, Completed, Canceled, Dropped;

    /// <summary>Counts one dispatched event (an ongoing one is not counted).</summary>
    public void Add(ActionEvents @event)
    {
        switch (@event)
        {
            case ActionEvents.Started: Started++; break;
            case ActionEvents.Triggered: Triggered++; break;
            case ActionEvents.Completed: Completed++; break;
            case ActionEvents.Canceled: Canceled++; break;
        }
    }
}
