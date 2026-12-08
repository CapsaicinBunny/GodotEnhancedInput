# ViewRelativeModifier

![Godot Inspector showing the ViewRelativeModifier settings](../../assets/editor/ViewRelativeModifier.png)

Rotates a world direction by the player's view (its camera, or `InputPlayer.ViewBasisOverride`), or by a node's orientation, so "forward" means "away from the camera" (or "where the ship points"). With `ViewRelativeModifier.YawOnly`, only the heading is used and the result stays on the ground plane. Usually placed after `WorldAxesModifier`. A Node2D turns a 2D value by its rotation.

[API reference for ViewRelativeModifier](xref:GodotEnhancedInput.ViewRelativeModifier).

## Inspector settings

- **RelativeTo**. What directions are turned with: the view, or a node.
- **Group**. The group whose first node gives the orientation (NodeInGroup): "player", "vehicle"…
- **YawOnly**. Use only the heading (movement stays on the ground).

## Try it

Hold forward while turning the camera. With YawOnly, look up or down and verify the movement stays on the ground plane.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
