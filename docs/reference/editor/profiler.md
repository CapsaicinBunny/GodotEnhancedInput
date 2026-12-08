# Profiler

Profile an action when a movement or event is missing, late, or unexpectedly canceled. Select the captured action and scrub its timeline to the affected update or event step.

Read the pipeline from raw input to modifiers, trigger roles, binding contribution, action value, phase and events. For suppressed actions, inspect the decision and cutoff reason before adjusting thresholds. The recorded path distinguishes disabled bindings, ignored held input, higher contexts, pause state and consumption. Use a trace export to share the observed sequence when available.

Profiling is opt-in. See [the profiler guide](../../recording-and-tools.md#input-profiler) and [measurement details](../../recording-and-tools.md#what-is-measured-and-what-is-not).

![Profiler workspace showing the action capture controls](../../assets/editor/workspace-profiler.png)

## API reference

- [InputProfiler](xref:GodotEnhancedInput.InputProfiler)
- [InputProfilerView](xref:GodotEnhancedInput.InputProfilerView)
- [InputProfilerTimeline](xref:GodotEnhancedInput.InputProfilerTimeline)
- [InputPipelineView](xref:GodotEnhancedInput.InputPipelineView)
