# Fire an action from an event

Select **Fire Action** and assign the receiving action resource. The effect
queues its activation for a later evaluation instead of dispatching the
receiving action recursively inside the marker. Use it when a sequence or
another action should cause a distinct game action.

Test the sending and receiving actions separately, then confirm their event
order in the profiler timeline.

[Effect kinds API](xref:GodotEnhancedInput.SequenceEventKind) · [ActionEventEffect](ActionEventEffect.md) · [EventNode](../sequences/EventNode.md)
