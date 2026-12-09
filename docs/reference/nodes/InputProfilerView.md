# InputProfilerView

Shows what an `InputProfiler` recorded: pick an action, scrub its timeline (raw input, modified value, phase), and see the pipeline at the chosen moment — each binding's raw value and its value after every modifier as numbered stages (`InputPipelineView`) and bars, each trigger's phase, bindings left out and why, the context and its priority, whether the action consumes its input, and the events raised. Works in a game (add it to a debug screen and set `InputProfilerView.Profiler`, or `InputProfilerView.User` to profile a player) and in the editor (the Enhanced Input debugger tab and the Recordings tab use it).

[API reference for InputProfilerView](xref:GodotEnhancedInput.InputProfilerView).

## Inspector settings

- **User**. An input user to profile: when set, a profiler is attached to it (see `user.Diagnostics.StartProfiling`) and shown.
- **RefreshSeconds**. How often the view refreshes while new ticks arrive (seconds).

## Related guide

[godot integration](../../godot-integration.md)
