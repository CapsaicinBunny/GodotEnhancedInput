# Released input edge

The action's combined input returns to inactive because the last contributing
input was let go. Releasing one of two held bindings need not produce an edge.
A device or context loss can end input with a cancellation instead.

Poll `WasReleased` on the same update loop you used to observe the press.
Exercise the edge with a normal release, then compare a device disconnect
using the action's cancellation reason.

[InputEdges API](xref:GodotEnhancedInput.InputEdges) · [Completed](completed.md) · [Canceled](canceled.md)
