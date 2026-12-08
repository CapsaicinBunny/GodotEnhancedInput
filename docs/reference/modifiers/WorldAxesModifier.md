# WorldAxesModifier

![Godot Inspector showing the WorldAxesModifier settings](../../assets/editor/WorldAxesModifier.png)

Turns a 2D input (in Godot's screen convention, up = −Y) into a 3D world direction. Use it on an `ActionValueKind.Axis3D` action driven by sticks or key composites.

[API reference for WorldAxesModifier](xref:GodotEnhancedInput.WorldAxesModifier).

## Inspector settings

- **Plane**. Which 3D plane the 2D input is laid on.

## Try it

Send a screen-up vector (0, −1). In GroundXZ it should become forward along −Z.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
