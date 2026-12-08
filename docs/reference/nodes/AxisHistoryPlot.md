# AxisHistoryPlot

A scrolling graph of one to four values over time — stick axes, triggers, pedals, a wheel, a gyroscope's or accelerometer's three axes, mouse movement — with a value scale, a time axis, and a readout of every channel under the mouse. Optionally, per channel, its current value (`AxisHistoryPlot.ShowValues`) or its full statistics (`AxisHistoryPlot.ShowStats`). Ctrl + mouse wheel zooms the time window; dragging pans back through the history kept (`AxisHistoryPlot.HistorySeconds`) and freezes the graph; double-click returns to live. Graphs that share a `AxisHistoryPlot.Group` share their clock, window, cursor and view. Used by `InputScopeView`, the editor dock and `CalibrationWizard`; feed it with `AxisHistoryPlot.Add`.

[API reference for AxisHistoryPlot](xref:GodotEnhancedInput.AxisHistoryPlot).

## Inspector settings

- **WindowSeconds**. Seconds shown (the group's when in a `AxisHistoryPlot.Group`).
- **HistorySeconds**. Seconds of history kept for zooming out and panning back (0: only the window). The window grows to at most this when zooming out.
- **RangeMin**. The value at the bottom of the graph (unless `AxisHistoryPlot.AutoRange`).
- **RangeMax**. The value at the top of the graph (unless `AxisHistoryPlot.AutoRange`).
- **AutoRange**. Fit the value scale to what is in the window (for pixels, m/s², rad/s), keeping zero in view.
- **Title**. A heading.
- **Unit**. The unit shown with values ("rad/s", "px").
- **ShowStats**. Show the per-channel statistics next to the graph.
- **ShowValues**. When `AxisHistoryPlot.ShowStats` is off: show each channel's name and current value next to the graph.
- **ExpandRange**. Keep the fixed range (`AxisHistoryPlot.RangeMin` … `AxisHistoryPlot.RangeMax`) but grow it to whatever the window holds outside it (a trigger graphed 0…1 whose raw reading rests at −1).
- **TextColor**. Colour of the text: the title, scales and readouts.
- **GridColor**. Colour of the grid lines.
- **PlateColor**. Colour behind the graph.
- **RawColor**. Comparing (see `AxisHistoryPlot.SetComparison`): the raw reading's line.
- **CorrectedColor**. Comparing: the corrected reading's line.
- **OffsetColor**. Comparing: the shading between the two, which shows the correction's offset.

## Related guide

[godot integration](../../godot-integration.md)
