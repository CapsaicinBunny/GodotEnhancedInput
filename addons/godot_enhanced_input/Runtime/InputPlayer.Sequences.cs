using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>A sequence's event marker was reached (<see cref="InputPlayer.SequenceEventRaised"/>).</summary>
public readonly struct SequenceEventArgs
{
    /// <summary>An event.</summary>
    public SequenceEventArgs(InputPlayer player, EnhancedInputAction action, EventNode node)
    {
        Player = player;
        Action = action;
        Node = node;
    }

    /// <summary>The player who performed the sequence.</summary>
    public InputPlayer Player { get; }

    /// <summary>The action the sequence belongs to.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>The marker.</summary>
    public EventNode Node { get; }

    /// <summary>The event's name ("play_flares").</summary>
    public StringName Name => Node?.EventName;
}

public partial class InputPlayer
{
    /// <summary>A sequence on <paramref name="action"/> reached an event marker named <paramref name="name"/> ("play_flares").</summary>
    [Signal] public delegate void SequenceEventEventHandler(EnhancedInputAction action, StringName name);

    /// <summary>A sequence reached an event marker (named events only; fire-action and haptic markers act by themselves).</summary>
    public event Action<SequenceEventArgs> SequenceEventRaised;

    private readonly List<(EnhancedInputAction Action, EventNode Node)> _sequenceMarkers = new();

    /// <summary>Queues a marker reached during a step; it runs once the step's events have been dispatched.</summary>
    internal void QueueSequenceMarker(EnhancedInputAction action, EventNode node)
    {
        if (node != null) _sequenceMarkers.Add((action, node));
    }

    private readonly List<EnhancedInputAction> _sequenceInjections = new();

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
            var (action, node) = _sequenceMarkers[i];
            try
            {
                switch (node.Kind)
                {
                    case SequenceEventKind.FireAction:
                        if (node.Action != null) _sequenceInjections.Add(node.Action);
                        break;
                    case SequenceEventKind.SetVariable:
                        if (!string.IsNullOrEmpty(node.Variable)) Profile.SetSetting(node.Variable, node.Value);
                        break;
                    case SequenceEventKind.Haptic:
                        if (node.Haptic != null) PlayHaptic(node.Haptic, node.Strength);
                        break;
                    default:
                        SequenceEventRaised?.Invoke(new SequenceEventArgs(this, action, node));
                        EmitSignal(SignalName.SequenceEvent, action, node.EventName ?? new StringName());
                        break;
                }
            }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] Sequence marker {node.Describe()} threw: {e}"); }
        }
        _sequenceMarkers.Clear();
    }
}
