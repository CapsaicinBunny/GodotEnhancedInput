# CalibrationModifier

![Godot Inspector showing the CalibrationModifier settings](../../assets/editor/CalibrationModifier.png)

Corrects an axis that does not read −1…1 around a true centre — worn sticks, wheels, pedals, flight throttles. Per component, values between `CalibrationModifier.Min` and `CalibrationModifier.Center` map to −1…0 and between `CalibrationModifier.Center` and `CalibrationModifier.Max` to 0…1 (clamped). Measure the three points once (e.g. in a calibration screen) and store them, or let a `DeviceProfile` provide them.

[API reference for CalibrationModifier](xref:GodotEnhancedInput.CalibrationModifier).

## Inspector settings

- **Min**. Measured reading at full negative travel, per component.
- **Center**. Measured reading at rest, per component.
- **Max**. Measured reading at full positive travel, per component.

## Try it

Sample the real control at rest and both ends of travel. Check that those points map near 0, −1, and 1.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
