# NormalizeModifier

![Godot Inspector showing the NormalizeModifier settings](../../assets/editor/NormalizeModifier.png)

Scales the value to unit length, so diagonals are not faster than straight lines. Vectors shorter than `NormalizeModifier.MinLength` become zero. With `NormalizeModifier.OnlyIfLonger`, vectors up to length 1 are kept as they are and only longer ones are shortened. Or it changes a stick's gate shape (X and Y): a round gate to a square, or a square one to a circle.

[API reference for NormalizeModifier](xref:GodotEnhancedInput.NormalizeModifier).

## Inspector settings

- **Mode**. Unit length, or a stick's gate shape.
- **MinLength**. Shorter vectors become zero.
- **OnlyIfLonger**. Only shorten vectors longer than 1; keep shorter ones (Unit).

## Try it

Compare diagonal keyboard movement with a single direction. With OnlyIfLonger, also confirm a partly tilted analog stick keeps its magnitude.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
