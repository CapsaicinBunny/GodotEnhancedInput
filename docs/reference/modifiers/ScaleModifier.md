# ScaleModifier

![Godot Inspector showing the ScaleModifier settings](../../assets/editor/ScaleModifier.png)

Multiplies each component by `ScaleModifier.Scale` (and W by `ScaleModifier.ScaleW`). On a quaternion action it scales the rotation angle by `Scale.X` instead (2 = twice the turn, 0.5 = half). It can also scale by the screen's density (`ScaleModifier.ByScreenDpi`: the same hand movement turns the camera equally on a 1080p and a 4K screen), by the camera's field of view (`ScaleModifier.ByFieldOfView`: aiming feels the same zoomed in) and by delta time (`ScaleModifier.ByDeltaTime`: a rate into a per-tick amount).

[API reference for ScaleModifier](xref:GodotEnhancedInput.ScaleModifier).

## Inspector settings

- **Scale**. Factor per component (rotations: X scales the angle).
- **ScaleW**. Multiplier for the fourth component of 4D values.
- **ByScreenDpi**. Also multiply by `ScaleModifier.ReferenceDpi` divided by the screen's DPI (`InputPlayer.ScreenDpiOverride` wins when set), so pointer motion does not depend on the screen's density.
- **ReferenceDpi**. The screen density the sensitivity was tuned on.
- **ByFieldOfView**. Also multiply by the view camera's field of view relative to `ScaleModifier.ReferenceFov`: `tan(fov/2) / tan(reference/2)`. Without a camera or `InputPlayer.ViewFovOverride`, no change.
- **ReferenceFov**. The vertical field of view, in degrees, at which the factor is 1.
- **ByDeltaTime**. Also multiply by the tick's delta time, turning a rate (a stick held at 0.5) into a per-tick amount. Values that already are per-tick amounts (mouse motion, drags) are left alone unless `ScaleModifier.ScaleDeltaValues`.
- **ScaleDeltaValues**. Also scale delta values (mouse motion, drags) by delta time.

## Try it

Set X to 0.5 and leave the other factors at 1. Test a held stick and mouse delta separately before combining both sources in one action.

## Example

Add Scale to the Move binding, set X to 0.5 and leave Y at 1. With a rightward input of 1, these two PR #23 readers print `(0.5, 0)`.

# [C#](#tab/csharp)

```csharp
GD.Print(user.Physics.Read<Vector2>(move));
```

# [GDScript](#tab/gdscript)

```gdscript
print(user.physics.get_vector(move))
```

---

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
