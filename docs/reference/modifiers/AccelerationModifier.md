# AccelerationModifier

![Godot Inspector showing the AccelerationModifier settings](../../assets/editor/AccelerationModifier.png)

Pointer acceleration for movement values: faster movement is amplified more. The gain is `1 + Acceleration · speed^Exponent`, capped at `AccelerationModifier.MaxGain`, where speed is the value's length per second. Slow, precise movement stays close to 1:1. Or, for look sticks, turn acceleration: the gain ramps up while the stick is held at its edge (`AccelerationMode.EdgeRamp`).

[API reference for AccelerationModifier](xref:GodotEnhancedInput.AccelerationModifier).

## Inspector settings

- **Mode**. What makes it amplify: speed, or holding at the edge.
- **Acceleration**. How much faster movement is amplified (Speed).
- **Exponent**. How the gain grows with speed (Speed; 1: linearly).
- **MaxGain**. The largest gain applied.
- **EdgeThreshold**. How far the stick must be pushed to count as at the edge (EdgeRamp).
- **RampDelay**. How long at the edge before the gain starts to rise (EdgeRamp).
- **RampTime**. How long the gain takes to rise from 1 to `AccelerationModifier.MaxGain` (EdgeRamp).

## Try it

For a mouse, compare equal distances moved at different speeds. For a stick, hold past the edge threshold, then return to center and check that the ramp resets.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
