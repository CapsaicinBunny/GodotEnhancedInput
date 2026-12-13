# Emit a named event

Select **Event** as the effect kind and set a name such as `play_flares`.
An action event can run at its configured moment, or a macro's Event node
can raise it by name. Handle the name in the `SequenceEvent` signal, or use
the C# event payload for the sender, moment and sequence details.

Use notification effects for game logic that subscribes to a marker.

[Effect kinds API](xref:GodotEnhancedInput.SequenceEventKind) · [ActionEventEffect](ActionEventEffect.md) · [EventNode](../sequences/EventNode.md)
