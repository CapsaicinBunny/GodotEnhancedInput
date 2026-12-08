# RotationConvertModifier

![Godot Inspector showing the RotationConvertModifier settings](../../assets/editor/RotationConvertModifier.png)

Converts between rotation forms, so any rotation source can drive any rotation action: an XR controller's quaternion into an Euler action, integrated gyroscope angles into a quaternion action, degrees from a custom device into radians. Uses Godot's YXZ Euler order.

[API reference for RotationConvertModifier](xref:GodotEnhancedInput.RotationConvertModifier).

## Inspector settings

- **Conversion**. What to convert into what.

## Try it

Convert one known quarter-turn and verify both the representation and units before using it on a tracked device.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
