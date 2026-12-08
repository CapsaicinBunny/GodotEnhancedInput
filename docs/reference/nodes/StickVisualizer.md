# StickVisualizer

Draws a `StickAnalyzer`: the unit circle, a fading trail of recent positions, the outline the stick reached in each direction, the resting point and a deadzone ring, the current position, and the measurements under it (axes, circularity error, resolution estimate, drift and noise, measured rate). Optionally a ring of segments around the circle shows which directions were covered, and the outline is traced as one line (as the calibration wizard draws it). Used by `InputScopeView` (the editor dock's Live input tab) and by `CalibrationWizard`; add it to a settings or debug screen and feed its `StickVisualizer.Analyzer`.

[API reference for StickVisualizer](xref:GodotEnhancedInput.StickVisualizer).

## Inspector settings

- **Title**. A heading ("Left Stick").
- **TrailColor**. Colour of the trail.
- **CircleColor**. Colour of the outer circle.
- **CircleWidth**. Width of the outer circle (scaled by `StickVisualizer.LineScale`).
- **OutlineWidth**. Width of the traced outline (scaled by `StickVisualizer.LineScale`; see `StickVisualizer.TraceOutline`).
- **Deadzone**. A deadzone ring to draw (0: none).
- **ShowRate**. Show the measured arrival rate (off when the readings are polled once a frame, which would only show the frame rate).
- **ShowStats**. Show the measurements under the plot.
- **ShowTitle**. Draw `StickVisualizer.Title` above the plot (off when a panel around it carries the heading).
- **ShowTrail**. Draw the fading trail of recent positions.
- **TrailFade**. Fade the trail towards its oldest point (off: every reading kept is drawn at full strength).
- **TrailWidth**. Width of the trail (scaled by `StickVisualizer.LineScale`).
- **ShowPointer**. Draw a line from the centre to the current position.
- **ShowRestMarker**. Mark the measured resting point with a small red ring.
- **TraceOutline**. Trace the outline the stick reached as one line through every direction it went (in `StickVisualizer.OutlineColor`); off, the outline is drawn only where it reached the edge, in a lighter `StickVisualizer.TrailColor`.
- **ShowOutline**. Draw the outline the stick reached at all (off: a clean circle, as for a correction not checked yet).
- **OutlineColor**. Colour of the traced outline (see `StickVisualizer.TraceOutline`).
- **ShowCoverageRing**. Draw a ring of segments around the circle, one per direction, in `StickVisualizer.CoveredColor` where the stick reached its edge and `StickVisualizer.UncoveredColor` elsewhere.
- **CoveredColor**. Colour of a covered direction on the coverage ring.
- **UncoveredColor**. Colour of a direction not covered yet on the coverage ring.
- **DashedDeadzone**. Draw the deadzone dashed, around `StickVisualizer.DeadzoneCenter` (and at least a few pixels wide, as a rest marker).
- **TextColor**. Colour of the text (title and measurements).
- **StatsColor**. Colour of the measurements under the plot.
- **GridColor**. Colour of the cross and the deadzone ring.
- **PlateColor**. Colour behind the circle.
- **DotColor**. Colour of the current position's dot.
- **LineScale**. Scales line widths, dots and the coverage ring (the editor's display scale).

## Related guide

[godot integration](../../godot-integration.md)
