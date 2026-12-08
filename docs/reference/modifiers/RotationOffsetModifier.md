# RotationOffsetModifier

![Godot Inspector showing the RotationOffsetModifier settings](../../assets/editor/RotationOffsetModifier.png)

Turns a quaternion by a fixed offset — for a controller's grip angle, a sensor mounted sideways, or a player's "recenter" (store the inverse of the rest pose as the offset, e.g. from a player setting). The offset is given as Euler angles in degrees, or read from three player settings when `RotationOffsetModifier.SettingPrefix` is set ("<prefix>_x", "_y", "_z", in degrees).

[API reference for RotationOffsetModifier](xref:GodotEnhancedInput.RotationOffsetModifier).

## Inspector settings

- **OffsetDegrees**. The offset as Euler angles in degrees (YXZ order).
- **Local**. Apply the offset in the rotation's own frame (after it) instead of before it.
- **SettingPrefix**. Optional player settings prefix for the offset (replaces `RotationOffsetModifier.OffsetDegrees` when set).

## Try it

Apply a known offset on a tilted device. Compare local and nonlocal composition to see which frame the offset acts in.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
