# HysteresisModifier

![Godot Inspector showing the HysteresisModifier settings](../../assets/editor/HysteresisModifier.png)

Holds the output still until the input moves more than `HysteresisModifier.Band` away from it, removing jitter from noisy sensors and worn sticks without the lag of smoothing. Zero always passes through.

[API reference for HysteresisModifier](xref:GodotEnhancedInput.HysteresisModifier).

## Inspector settings

- **Band**. How far the input must move before the output follows.

## Try it

Move the source back and forth inside the band, then exceed the band. The output should hold until the larger change.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
