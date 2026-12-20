# ActionEventEffect

![Godot Inspector showing the ActionEventEffect settings](../../assets/editor/ActionEventEffect.png)

An event of an action, shared by all its bindings: it runs at a moment of the action (started, triggered, completed, canceled), of one of its macros (a step done, performed to the end, broken), or when a macro step raises it by name. It raises a named event the game listens to (`InputUser.SequenceEventRaised`, with why and where), fires another action, plays a haptic effect, or sets a variable (a player setting).

[API reference for ActionEventEffect](xref:GodotEnhancedInput.ActionEventEffect).

## Inspector settings

- **Name**. The event's name: what the game receives, and what macro steps raise it by.
- **When**. When it runs.
- **Kind**. What it does.
- **Action**. The action to fire.
- **Haptic**. The effect to play.
- **Strength**. How strongly to play it (0…1).
- **Variable**. The variable to set (a player setting).
- **Value**. The value to set it to.

## Try it

Add the event to the action in the Graph tab. Choose its When and Kind, then trigger it from two different bindings to check that both share the event.

See [individual event moments](index.md#event-moments) for the timing and feedback of each event.

## Related guide

[concepts](../../concepts.md) · [graph workspace](../editor/graph.md)
