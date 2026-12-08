# EventNode

![Godot Inspector showing the EventNode settings](../../assets/editor/EventNode.png)

An instant marker runs after the step that reaches it and then advances the graph. Use Event to raise a named notification, Fire Action to schedule another action, Haptic to play an authored effect, or Set Variable to update a setting that conditions can read.

[API reference for EventNode](xref:GodotEnhancedInput.EventNode).

## Inspector settings

- **Kind**. What the marker does.
- **EventName**. The event's name (`SequenceEventKind.Event`).
- **Action**. The action to fire (`SequenceEventKind.FireAction`).
- **Haptic**. The effect to play (`SequenceEventKind.Haptic`).
- **Strength**. How strongly to play it (0…1).
- **Variable**. The variable to set (`SequenceEventKind.SetVariable`): a player setting's name.
- **Value**. The value to set it to.

## Try it

Name a marker to match a Raised action event and perform the sequence. Check that the event is delivered after the step that reaches the marker.

See [effect kinds](../events/SequenceEventKind.md) for the four marker effects.

## Example

Give an Event marker the name `play_flares`. In PR #23, both listeners receive that name and run the same game callback. Register the listener once when entering the scene.

# [C#](#tab/csharp)

```csharp
user.EmitActionSignals = true;
user.SequenceEvent += (action, name) =>
{
    if (name == new StringName("play_flares"))
        PlayFlares();
};
```

# [GDScript](#tab/gdscript)

```gdscript
user.set_emit_action_signals(true)
user.SequenceEvent.connect(func(_action, event_name):
    if event_name == &"play_flares":
        play_flares()
)
```

---

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
