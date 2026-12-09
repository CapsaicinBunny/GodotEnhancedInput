# InputChannelMonitor

Hardware diagnostics: watches every value a player's devices write (attach with `user.Diagnostics.StartHardwareMonitor`, or feed it yourself with `InputChannelMonitor.Observe`) and keeps per-control statistics — range reached, resting offset (drift), noise and jitter at rest, and the measured rate new values arrived at — plus a list of `InputChannelMonitor.Findings` (a drifting stick, a noisy axis, a pedal that never reached its end).

[API reference for InputChannelMonitor](xref:GodotEnhancedInput.InputChannelMonitor).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
