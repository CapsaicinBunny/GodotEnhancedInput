# DirectionTrigger

![Godot Inspector showing the DirectionTrigger settings](../../assets/editor/DirectionTrigger.png)

Triggered while a 2D value (a stick, a swipe, movement) points into a sector: within `DirectionTrigger.SectorDegrees` of `DirectionTrigger.Direction` and at least `InputTrigger.ActuationThreshold` long — up-attacks, down-throws, a radial menu slice, 8-way gestures. With `DirectionTrigger.OneShot`, it fires for one tick when the value enters the sector. Directions follow Godot's screen convention: up is (0, −1), right is (1, 0).

[API reference for DirectionTrigger](xref:GodotEnhancedInput.DirectionTrigger).

## Inspector settings

- **Direction**. The sector's centre direction (need not be normalized).
- **SectorDegrees**. The sector's full width in degrees (90 for 4-way, 45 for 8-way).
- **One Shot**. Fire for one tick on entering the sector, instead of every tick inside it.

## Try it

Move around a sector boundary with the input actuated. With One Shot, verify it fires on entry and again only after leaving and reentering.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
