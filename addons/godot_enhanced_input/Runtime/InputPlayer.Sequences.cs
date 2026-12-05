using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>An event ran: a macro's event step, or an action's event (<see cref="InputPlayer.SequenceEventRaised"/>).</summary>
public readonly struct SequenceEventArgs
{
    /// <summary>An event.</summary>
    public SequenceEventArgs(InputPlayer player, EnhancedInputAction action, EventNode node, IEventEffect effect = null,
        ActionEventMoment moment = ActionEventMoment.Raised, SequenceBreak reason = SequenceBreak.None, int step = -1)
    {
        Player = player;
        Action = action;
        Node = node;
        Effect = effect ?? node;
        Moment = moment;
        Reason = reason;
        Step = step;
    }

    /// <summary>The player.</summary>
    public InputPlayer Player { get; }

    /// <summary>The action the event belongs to.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>The macro step that raised it, or null (an action's event at one of its moments).</summary>
    public EventNode Node { get; }

    /// <summary>The event that ran: the action's event, or the step itself.</summary>
    public IEventEffect Effect { get; }

    /// <summary>When it ran.</summary>
    public ActionEventMoment Moment { get; }

    /// <summary>Why a macro broke (<see cref="ActionEventMoment.MacroFailed"/>), else <see cref="SequenceBreak.None"/>.</summary>
    public SequenceBreak Reason { get; }

    /// <summary>The macro step it is about (its index among the macro's nodes), or −1.</summary>
    public int Step { get; }

    /// <summary>The event's name ("play_flares").</summary>
    public StringName Name => Effect?.EventName;
}

public partial class InputPlayer
{
    /// <summary>An event named <paramref name="name"/> ran for <paramref name="action"/> (a macro step, or the action's event at a moment).</summary>
    [Signal] public delegate void SequenceEventEventHandler(EnhancedInputAction action, StringName name);

    /// <summary>A named event ran, with when and why (fire-action, haptic and variable events act by themselves).</summary>
    public event Action<SequenceEventArgs> SequenceEventRaised;

    private readonly List<SequenceEventArgs> _sequenceMarkers = new();
    private readonly List<EnhancedInputAction> _sequenceInjections = new();

    /// <summary>Queues a macro's event step reached during a step; it runs once the step's events have been dispatched.</summary>
    /// <summary>
    /// Whether an input was cut off in this step (its device lost, focus lost, input cleared…) rather than let go: a
    /// sequence's release step does not count it. Only asked when the input just went up, so it rarely allocates.
    /// </summary>
    internal bool WasCut(InputSource source)
    {
        if (source == null || !Raw.AnyCanceled) return false;
        var keys = new System.Collections.Generic.List<SourceKey>();
        source.CollectKeys(keys);
        return AnyCanceled(keys.ToArray(), out _);
    }

    internal void QueueSequenceMarker(EnhancedInputAction action, EventNode node)
    {
        if (node == null) return;
        // A step naming one of the action's events raises that event (shared by every binding).
        IEventEffect effect = node;
        var actionEvents = action == null ? null : ActionEventsOf(action);
        if (node.Kind == SequenceEventKind.Event && actionEvents != null)
            for (int i = 0; i < actionEvents.Count; i++)
                if (actionEvents[i] is { } shared && shared.Name == node.EventName) { effect = shared; break; }
        _sequenceMarkers.Add(new SequenceEventArgs(this, action, node, effect));
    }

    /// <summary>Queues the action's events for a moment (its own, or one of its macros').</summary>
    internal void QueueActionMoment(EnhancedInputAction action, ActionEventMoment moment, SequenceBreak reason = SequenceBreak.None, int step = -1)
    {
        var events = action == null ? null : ActionEventsOf(action);   // as the layout has them
        if (events == null || events.Count == 0) return;
        for (int i = 0; i < events.Count; i++)
            if (events[i] is { } shared && shared.When == moment)
                _sequenceMarkers.Add(new SequenceEventArgs(this, action, null, shared, moment, reason, step));
    }

    private static ActionEventMoment? MomentOf(ActionEvents flag) => flag switch
    {
        ActionEvents.Started => ActionEventMoment.Started,
        ActionEvents.Triggered => ActionEventMoment.Triggered,
        ActionEvents.Completed => ActionEventMoment.Completed,
        ActionEvents.Canceled => ActionEventMoment.Canceled,
        _ => null,
    };

    private void ApplySequenceInjections()
    {
        if (_sequenceInjections.Count == 0) return;
        foreach (var action in _sequenceInjections) InjectInput(action, true);
        _sequenceInjections.Clear();
    }

    private void FlushSequenceMarkers()
    {
        if (_sequenceMarkers.Count == 0) return;
        for (int i = 0; i < _sequenceMarkers.Count; i++)
        {
            var args = _sequenceMarkers[i];
            var effect = args.Effect;
            if (effect == null) continue;
            try
            {
                switch (effect.Kind)
                {
                    case SequenceEventKind.FireAction:
                        if (effect.Action != null) _sequenceInjections.Add(effect.Action);
                        break;
                    case SequenceEventKind.SetVariable:
                        if (!string.IsNullOrEmpty(effect.Variable)) Profile.SetSetting(effect.Variable, effect.Value);
                        break;
                    case SequenceEventKind.Haptic:
                        if (effect.Haptic != null) PlayHaptic(effect.Haptic, effect.Strength);
                        break;
                    default:
                        SequenceEventRaised?.Invoke(args);
                        EmitSignal(SignalName.SequenceEvent, args.Action, effect.EventName ?? new StringName());
                        break;
                }
            }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] Event {effect.EventName} threw: {e}"); }
        }
        _sequenceMarkers.Clear();
    }
}
