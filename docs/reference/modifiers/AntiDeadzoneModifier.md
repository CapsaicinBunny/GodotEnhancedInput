# AntiDeadzoneModifier

![Godot Inspector showing the AntiDeadzoneModifier settings](../../assets/editor/AntiDeadzoneModifier.png)

The opposite of a deadzone: lifts small non-zero values up to `AntiDeadzoneModifier.Minimum` and scales the rest into `Minimum…1`, to cancel a deadzone that a game, driver or accessibility device applies later. Radial keeps the direction; axial works per component.

[API reference for AntiDeadzoneModifier](xref:GodotEnhancedInput.AntiDeadzoneModifier).

## Inspector settings

- **Shape**. Per component (axial) or on the vector's length (radial).
- **Minimum**. The smallest non-zero output.

## Try it

Move an analog control just away from center. Compare the first nonzero output with Minimum, then confirm full travel still reaches 1.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
