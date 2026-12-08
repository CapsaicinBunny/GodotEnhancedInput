# PointerSpaceModifier

![Godot Inspector showing the PointerSpaceModifier settings](../../assets/editor/PointerSpaceModifier.png)

Converts a pointer position in viewport pixels (from `SourceKind.MousePosition` or a touch position) into another space: normalized or centred viewport coordinates, a rect (a panel, one half of a split screen), or 2D world coordinates. The viewport is the player's `InputPlayer.PointerViewport` (by default its own).

[API reference for PointerSpaceModifier](xref:GodotEnhancedInput.PointerSpaceModifier).

## Inspector settings

- **Space**. The coordinate space to convert to.
- **Rect**. The rect for `PointerSpace.RectNormalized`, in viewport pixels.

## Try it

Move the pointer to the center and edges of the target viewport. For rectangle space, check coordinates relative to the configured rect.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
