# CalibrationWizard

A guided calibration screen around `CalibrationSession`, for a game's settings and for the editor, in five steps: **select** the device (a controller, or this device's own gyroscope on phones and tablets), what to calibrate (stick, trigger, wheel, pedal, gyroscope, axis) and the control; **rest** (its resting value and noise; moving restarts this, so deliberate motion never counts as drift); **range** (move it to its ends); **validate** (the corrected preview should rest at the centre and reach the edge everywhere); and **save**. The raw reading and the corrected preview are shown side by side, with a table of what was measured and what is proposed, and the inner and outer deadzone to preview. Results that are not trustworthy say so: a stick that did not reach its edge in enough directions gets only its centre corrected, a gyroscope that moved is rejected. `CalibrationWizard.Apply`, `CalibrationWizard.Revert` and `CalibrationWizard.Reset` manage what is applied; with `CalibrationWizard.AutoApply` a finished calibration is applied (and written into `CalibrationWizard.Profile`) at once. It reads the device from `CalibrationWizard.User`'s raw input when assigned, or from Godot's `Input` otherwise. The user's raw channels already include the device profile. To calibrate an uncorrected signal, read directly from Godot.

[API reference for CalibrationWizard](xref:GodotEnhancedInput.CalibrationWizard).

## Inspector settings

- **Target**. What to calibrate.
- **Device**. The joypad index, or `SourceKey.Handheld` for this device's own gyroscope.
- **Axes**. The axis indices to read (empty: the target's defaults).
- **RestSeconds**. How long the control must rest.
- **Profile**. When set, an applied calibration is written into this profile (axes) — save it afterwards.
- **AutoApply**. Apply a finished calibration at once (off: wait for `CalibrationWizard.Apply`, after validating).

## Example

Select a stick, let it rest, and move it around its usable range. Apply the result to the profile and retest the axis center and extremes.

## Related guide

[godot integration](../../godot-integration.md)
