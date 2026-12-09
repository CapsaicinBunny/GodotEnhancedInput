# InputProfiler

An opt-in recorder of a player's whole input pipeline, tick by tick: the input events evaluated on their own (with their arrival times), and for each action every binding's raw source value, its value after each modifier, each trigger's phase, why a binding was left out (blocked, consumed, ignored, paused), the context and its priority, the action's own modifiers and triggers, its final value, phase and events. Attach with `user.Diagnostics.StartProfiling`; while no profiler is attached the pipeline does no tracing work and allocates nothing for it. Keeps the last `InputProfiler.Capacity` ticks.

Times are what the player can know: when events *reached* it on its clock, and the tick deltas. Hardware polling rates and end-to-end latency are not visible to Godot's event delivery; see `EventArrivalStats`.

[API reference for InputProfiler](xref:GodotEnhancedInput.InputProfiler).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
