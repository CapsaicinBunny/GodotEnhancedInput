# InputScopeView

A live view of every input device, for debug screens and the editor, in three resizable panels and a log: **Channels**: every channel seen — joypad axes (also wheels, pedals and throttles past the standard six) and buttons, both sticks, motion sensors of pads and of the handheld device, the mouse, keys, touch and pens — grouped by device, filterable, with value and arrival rate; check one to graph it, select one to inspect it, pin the ones to keep on top.**Graphs**: a lane per checked channel (a stick plot next to a stick's graph), sharing one clock, time window, cursor and view: hover shows every graph at the same moment, Ctrl + wheel zooms, dragging pans back through the last minute. Presets graph the channels for a controller, the mouse, the keyboard, motion sensors, racing or flight hardware. A triggered capture freezes the graphs when a channel crosses a threshold.**Statistics** of the selected channel: value, range, mean, standard deviation, RMS, measured arrival rate and the gaps between arrivals (minimum, median, P95, P99, maximum).An **event log** of the newest samples (time, gap since the channel's previous sample, channel, value), filterable, collapsible, saved as CSV or JSON. Rates are measured arrival rates — how often values reached Godot — not the device's polling rate; sensors are polled once a frame. Built on `InputCapture`.

[API reference for InputScopeView](xref:GodotEnhancedInput.InputScopeView).

## Inspector settings

- **SaveToUserFolder**. Save logs to `user://input_capture/` (in games). Off: emit `InputScopeView.SaveRequested` instead.
- **AutoPlotLimit**. At most this many lanes are opened on their own as channels appear.
- **LogRows**. How many of the newest samples the log table shows.
- **ShowChannels**. Show the channel list.
- **ShowGraphs**. Show the graphs.
- **ShowStatistics**. Show the statistics of the selected channel.
- **ShowLog**. Show the event log expanded (collapsed: only its header).
- **Values**. Graph raw readings, readings after the device's calibration (its `DeviceProfile` from `InputScopeView.DeviceProfiles`: per-axis calibration and inversion, as the runtime applies them), or both overlaid. Channels without a profile are shown raw.

## Related guide

[godot integration](../../godot-integration.md)
