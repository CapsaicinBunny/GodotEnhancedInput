# Live Input

Use Live Input to see what enters the plugin before it becomes a gameplay action. Select a device or channel, operate the control, then compare the live reading and its event history.

The scope exposes per-channel values and statistics such as range, sample count
and rate. Event channels report arrivals. Polled sensors report the polling rate.
Use **Capture** to choose what to collect and **Freeze** to hold the graph view
while collection continues. **Trigger…** freezes the graph when the selected
channel crosses the configured threshold. Expand the log to inspect individual events.

Use **Export** to save CSV for one row per sample or JSON for the statistics and samples.

If the raw value moves but the action stays still, check the binding's device filter and the active context, then inspect the action's stages in the [Profiler](profiler.md). See [live input capture](../../recording-and-tools.md#live-input-capture).

![Live Input workspace with channel monitoring controls](../../assets/editor/workspace-live-input.png)

## API reference

- [InputScopeView](xref:GodotEnhancedInput.InputScopeView)
- [InputCapture](xref:GodotEnhancedInput.InputCapture)
- [InputChannelMonitor](xref:GodotEnhancedInput.InputChannelMonitor)
