# InputCapture

Captures raw input from every kind of device — joypad axes (including wheel and pedal axes beyond the six standard ones) and buttons, both sticks as pairs, the motion sensors of pads and of the handheld device, the mouse (movement, velocity, position, scrolling, buttons), keys, touch and pens — into per-channel statistics and a log of samples with their arrival times, for inspecting and exporting (CSV, JSON). Feed it events with `InputCapture.Observe` and poll sensors with `InputCapture.PollMotionSensors`; `InputScopeView` shows it. Rates of event channels are measured arrival rates; sensors are polled once a frame, so theirs is the polling rate.

[API reference for InputCapture](xref:GodotEnhancedInput.InputCapture).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
