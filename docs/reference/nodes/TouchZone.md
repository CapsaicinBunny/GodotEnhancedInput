# TouchZone

![Godot Inspector showing the TouchZone settings](../../assets/editor/TouchZone.png)

An invisible area — say the right half of the screen — that turns a drag starting inside it into per-tick movement on its virtual control (pixels × `TouchZone.Sensitivity`), for camera look. Optionally writes 1 to `TouchZone.PressedControlName` while touched.

[API reference for TouchZone](xref:GodotEnhancedInput.TouchZone).

## Inspector settings

- **Sensitivity**. Multiplier from pixels dragged to the value added.
- **PressedControlName**. Optional virtual control set to 1 while the zone is touched.
- **ShowOutline**. Draw the zone's outline in game (for layout work).

## Example

Bind a Look action to the zone's virtual control. Drag within the zone, release, and check that subsequent frames have no motion when the zone is idle.

## Related guide

[Shared touch control configuration](TouchControl.md) · [On-screen controls](../../players-and-touch.md#on-screen-controls)
