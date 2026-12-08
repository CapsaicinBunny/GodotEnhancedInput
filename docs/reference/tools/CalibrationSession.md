# CalibrationSession

A guided calibration of one control, usable in the editor and in a game's settings screen: first the control rests (its resting value — stick drift, a pedal's released value, a wheel's centre, a gyroscope's bias — and its noise are measured; any movement restarts this step), then it is moved to its ends (the range is measured until it is covered, or until `CalibrationSession.Finish`). Feed it a reading every frame with `CalibrationSession.Update` (or `CalibrationSession.UpdateFromJoypad` / `CalibrationSession.UpdateFromPlayer`); the `CalibrationSession.Result` is applied to a `DeviceProfile`, a `CalibrationModifier`, a deadzone, an adaptive `DeadzoneModifier` or a `GyroCalibrationModifier`. `CalibrationWizard` is a ready-made screen around it.

[API reference for CalibrationSession](xref:GodotEnhancedInput.CalibrationSession).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
