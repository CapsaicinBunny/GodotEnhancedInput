# NegateModifier

![Godot Inspector showing the NegateModifier settings](../../assets/editor/NegateModifier.png)

Flips the sign of the chosen components. On a quaternion action, flipping X, Y and Z (the default) inverts the rotation; W is never flipped there (it would describe the same rotation).

[API reference for NegateModifier](xref:GodotEnhancedInput.NegateModifier).

## Inspector settings

- **X**. Flip X.
- **Y**. Flip Y.
- **Z**. Flip Z.
- **W**. Flip W (ignored for rotations).

## Try it

Move along each input axis separately. Only the axes you enabled should reverse.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
