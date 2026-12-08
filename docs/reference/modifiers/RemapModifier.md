# RemapModifier

![Godot Inspector showing the RemapModifier settings](../../assets/editor/RemapModifier.png)

Maps each component linearly from an input range to an output range — e.g. a pedal axis that rests at −1 and reads +1 pressed onto 0…1, or a throttle to 0…100. Optionally clamps to the output range.

[API reference for RemapModifier](xref:GodotEnhancedInput.RemapModifier).

## Inspector settings

- **InputMin**. Input that maps to `RemapModifier.OutputMin`.
- **InputMax**. Input that maps to `RemapModifier.OutputMax`.
- **OutputMin**. Output at `RemapModifier.InputMin`.
- **OutputMax**. Output at `RemapModifier.InputMax`.
- **Clamp**. Keep the output within the output range.

## Try it

Use a pedal that rests at −1 and travels to 1. Verify an output range of 0 to 1, then test what happens beyond the measured input range.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
