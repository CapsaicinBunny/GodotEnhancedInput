using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>An event ran: a macro's event step, or an action's event (<see cref="InputUser.SequenceEventRaised"/>).</summary>
public readonly struct SequenceEventArgs
{
    internal SequenceEventArgs(InputPlayer player, EnhancedInputAction action, EventNode node, IEventEffect effect = null,
        ActionEventMoment moment = ActionEventMoment.Raised, SequenceBreak reason = SequenceBreak.None, int step = -1)
    {
        _runtime = player;
        Action = action;
        Node = node;
        Effect = effect ?? node;
        Moment = moment;
        Reason = reason;
        Step = step;
    }

    private readonly InputPlayer _runtime;

    internal InputPlayer Player => _runtime?.OwningUser == null ? _runtime : null;

    /// <summary>The user, or null for a player's event.</summary>
    public InputUser User => _runtime?.OwningUser?.View();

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

    /// <summary>The macro step it is about (its <see cref="SequenceNode.Id"/>), or −1.</summary>
    public int Step { get; }

    /// <summary>The event's name ("play_flares").</summary>
    public StringName Name => Effect?.EventName;
}

internal partial class InputPlayer
{
    /// <summary>An event named <paramref name="name"/> ran for <paramref name="action"/> (a macro step, or the action's event at a moment).</summary>
    [Signal] public delegate void SequenceEventEventHandler(EnhancedInputAction action, StringName name);

    /// <summary>A named event ran, with when and why (fire-action, haptic and variable events act by themselves).</summary>
    public event Action<SequenceEventArgs> SequenceEventRaised;

    private readonly List<SequenceEventArgs> _sequenceMarkers = new();

    /// <summary>
    /// Whether an input was cut off in this step (its device lost, focus lost, input cleared…) rather than let go: a
    /// sequence's release step does not count it. Only asked when the input just went up and something was canceled.
    /// </summary>
    [IgnoreMember]
    internal bool WasCut(InputSource source)
    {
        if (source == null || !Raw.AnyCanceled) return false;
        var keys = new System.Collections.Generic.List<SourceKey>();
        source.CollectKeys(keys);
        return AnyCanceled(keys.ToArray(), out _);
    }

    /// <summary>Queues a macro's event step reached during a step; it runs once the step's events have been dispatched.</summary>
    [IgnoreMember]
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
    [IgnoreMember]
    internal void QueueActionMoment(EnhancedInputAction action, ActionEventMoment moment, SequenceBreak reason = SequenceBreak.None, int step = -1)
    {
        var events = action == null ? null : ActionEventsOf(action);   // as the layout has them
        if (events == null || events.Count == 0) return;
        for (int i = 0; i < events.Count; i++)
            if (events[i] is { } shared && shared.When == moment)
                _sequenceMarkers.Add(new SequenceEventArgs(this, action, null, shared, moment, reason, step));
    }

    // Per action, its fire-action events (as the layout has them) that would fire it again, directly or through others:
    // found once per plan, skipped with a warning (the validator reports them as errors).
    private readonly Dictionary<EnhancedInputAction, HashSet<ActionEventEffect>> _eventLoops = new();
    private readonly HashSet<ActionEventEffect> _warnedEventLoops = new();

    /// <summary>
    /// Whether a fire-action event of <paramref name="owner"/> closes a loop: the action it fires leads back to
    /// <paramref name="owner"/> through fire-action events at their actions' start, trigger, completion or cancellation (a
    /// hold the injection does not finish cancels), so it would fire on every frame without end. Such an event is skipped.
    /// Macro steps never close one (they need the macro again).
    /// </summary>
    private bool IsLoopingFire(EnhancedInputAction owner, IEventEffect effect)
    {
        if (owner == null || effect is not ActionEventEffect e || !BindingValidator.IsPhaseMoment(e.When)) return false;
        if (!_eventLoops.TryGetValue(owner, out var looping))
        {
            _eventLoops[owner] = looping = new HashSet<ActionEventEffect>();
            foreach (var (loop, path) in BindingValidator.EventLoopsOf(owner, a => ActionEventsOf(a)))
            {
                looping.Add(loop);
                if (_warnedEventLoops.Add(loop))
                    GD.PushWarning($"[GodotEnhancedInput] {owner}'s event \"{loop.Name}\" fires it again ({path}): it would fire on every frame, so it is skipped.");
            }
        }
        return looping.Contains(e);
    }

    private static ActionEventMoment? MomentOf(ActionEvents flag) => flag switch
    {
        ActionEvents.Started => ActionEventMoment.Started,
        ActionEvents.Triggered => ActionEventMoment.Triggered,
        ActionEvents.Completed => ActionEventMoment.Completed,
        ActionEvents.Canceled => ActionEventMoment.Canceled,
        _ => null,
    };

    [IgnoreMember]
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
                        // Injected while the tick runs: seen on the next tick (see InjectInput), unless it would fire a loop.
                        if (effect.Action != null && !IsLoopingFire(args.Action, effect)) InjectInput(effect.Action, true);
                        break;
                    case SequenceEventKind.SetVariable:
                        if (string.IsNullOrEmpty(effect.Variable)) break;
                        // A setting holds only finite numbers (SetSetting throws): said plainly, and the others still run.
                        if (float.IsFinite(effect.Value)) Profile.SetSetting(effect.Variable, effect.Value);
                        else GD.PushError($"[GodotEnhancedInput] {args.Action?.Name}: an event sets \"{effect.Variable}\" to {effect.Value}, which a setting cannot hold; it was not set.");
                        break;
                    case SequenceEventKind.Haptic:
                        if (effect.Haptic != null) PlayHaptic(effect.Haptic, effect.Strength);
                        break;
                    default:
                        GuardedEvents.Raise(SequenceEventRaised, args, nameof(SequenceEventRaised), this, args.Action);
                        if (OwningUser == null) EmitSignal(SignalName.SequenceEvent, args.Action, effect.EventName ?? new StringName());
                        else OwningUser.ExistingView?.EmitSignal(InputUser.SignalName.SequenceEvent, args.Action, effect.EventName ?? new StringName());
                        break;
                }
            }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.EventEffect, effect, "event", e, this); }
        }
        _sequenceMarkers.Clear();
    }
}
