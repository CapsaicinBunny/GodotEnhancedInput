# Calibration

Use the wizard to turn measured movement into reusable device correction.

1. Select a device, target and control. The target controls whether the wizard asks for stick, pedal, trigger, wheel, axis or sensor measurements.
2. Keep the device at rest until the center and noise measurement finishes.
3. Move through the available range as instructed. A sensor calibration may ask you to rotate the device.
4. Review range, center, noise, suggested deadzone, and inversion in the preview. If part of the range was missed, repeat the capture.
5. Apply the result to the device profile and retest the same control in Live Input.

See [calibration](../../recording-and-tools.md#calibration) for which fields each target writes and which modifier consumes them.

![Calibration workspace showing device and target selection](../../assets/editor/workspace-calibration.png)

## API reference

- [CalibrationWizard](xref:GodotEnhancedInput.CalibrationWizard)
- [CalibrationSession](xref:GodotEnhancedInput.CalibrationSession)
- [CalibrationResult](xref:GodotEnhancedInput.CalibrationResult)
- [DeviceProfile](xref:GodotEnhancedInput.DeviceProfile)
