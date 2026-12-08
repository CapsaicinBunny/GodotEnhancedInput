# DiagnosticsReport

A shareable description of the input setup for bug reports: engine, OS and plugin versions, every device (identity, family, features, controls), players and their contexts, and optionally hardware statistics (`InputChannelMonitor`), calibration results and measured event arrival rates. Save it as text or JSON. Serial numbers are left out unless `DiagnosticsReport.IncludeSerials` is set. Rates in the report are measured arrival rates of events at the player; hardware polling rates and end-to-end latency are not measurable from Godot's events and are not reported.

[API reference for DiagnosticsReport](xref:GodotEnhancedInput.DiagnosticsReport).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
