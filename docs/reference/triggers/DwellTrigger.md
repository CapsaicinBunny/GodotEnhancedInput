# DwellTrigger

![Godot Inspector showing the DwellTrigger settings](../../assets/editor/DwellTrigger.png)

Look (or point) and hold still to select: ongoing while a position stays within `DwellTrigger.Radius` of where it settled, triggered once it has stayed there for `DwellTrigger.DwellSeconds` (once, until it moves away). Made for eye-gaze control and head pointers; also works with any pointer or stick. The value is a position (e.g. "gaze" from `EyeTrackerBackend`). When the gaze is lost (blinking, looking away) the tracker clears it and the dwell starts over. A structured value (a touch contact, a pose, a ray…) says itself whether it is there: a finger down or a tracked pose dwells anywhere, the origin included, and lifting it or losing tracking starts over. A plain number has no such flag, so there an all-zero position counts as no position. Dwell time scales with the player's "hold_time_scale" setting.

[API reference for DwellTrigger](xref:GodotEnhancedInput.DwellTrigger).

## Inspector settings

- **Radius**. How far the position may wander while dwelling (in the value's units: 0…1 screen, pixels…).
- **DwellSeconds**. How long to dwell before triggering.
- **Repeat**. Trigger again after another full dwell while still looking at the same spot.

## Try it

Hold the target still until selection, then move outside the radius. Verify the timer resets and test Repeat separately.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
