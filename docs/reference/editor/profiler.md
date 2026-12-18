# Profiler

The dock profiles input delivered to the editor. See the
[Debugger workspace](debugger.md) for profiling a running game.

1. Select **Mapping contexts** and a **Layout**. The layout can follow the one
   you are editing, use base bindings, or use a specific configuration layout.
2. Press **Profile live input** and reproduce the input. **Follow** keeps the
   timeline cursor on the latest tick. Turn it off to inspect an earlier tick.
3. Select the action and evaluation step to inspect its pipeline. Use **Copy
   trace** to copy that action's ticks as text or **Clear** to discard the trace.

Read the pipeline from raw input to modifiers, trigger roles, binding contribution, action value, phase and events. For suppressed actions, inspect the decision and cutoff reason before adjusting thresholds. The recorded path distinguishes disabled bindings, ignored held input, higher contexts, pause state and consumption.

Profiling is opt-in. See [the profiler guide](../../recording-and-tools.md#input-profiler) and [measurement details](../../recording-and-tools.md#what-is-measured-and-what-is-not).

![Profiler workspace showing the action capture controls](../../assets/editor/workspace-profiler.png)

## API reference

- [InputProfiler](xref:GodotEnhancedInput.InputProfiler)
- [InputProfilerView](xref:GodotEnhancedInput.InputProfilerView)
- [InputProfilerTimeline](xref:GodotEnhancedInput.InputProfilerTimeline)
- [InputPipelineView](xref:GodotEnhancedInput.InputPipelineView)
