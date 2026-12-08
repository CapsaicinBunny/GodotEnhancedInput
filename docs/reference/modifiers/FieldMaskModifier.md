# FieldMaskModifier

![Godot Inspector showing the FieldMaskModifier settings](../../assets/editor/FieldMaskModifier.png)

Drops fields of a structured value (a pose's rotation, a contact's pressure, a ray's origin): they read as zero, and their tracking flag is cleared (a pose without its rotation reads as position-only). For structured actions only; it works on the whole value, so its `InputModifier.Field` does not matter.

[API reference for FieldMaskModifier](xref:GodotEnhancedInput.FieldMaskModifier).

## Inspector settings

- **Fields**. The fields dropped.

## Try it

Mask Rotation on a tracked pose. In the output, verify that rotation is cleared while position and its tracking flag remain intact.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
