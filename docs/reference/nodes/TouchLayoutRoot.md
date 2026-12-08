# TouchLayoutRoot

![Godot Inspector showing the TouchLayoutRoot settings](../../assets/editor/TouchLayoutRoot.png)

Holds on-screen controls and lets players arrange them. `TouchLayoutRoot.Apply` places every child `TouchControl` named in the `TouchLayoutRoot.Layout`; `TouchLayoutRoot.Capture` records the current arrangement. In `TouchLayoutRoot.EditMode`, controls stop acting and can be dragged with a finger or the mouse; `TouchLayoutRoot.Capture` then stores where they ended up. Save the layout per player with `TouchLayout.SaveJson`.

[API reference for TouchLayoutRoot](xref:GodotEnhancedInput.TouchLayoutRoot).

## Inspector settings

- **Layout**. The layout applied on ready and by `TouchLayoutRoot.Apply`.
- **EditMode**. While on, controls can be moved instead of used.

## Example

Assign a layout, enable Edit Mode, move a touch button, and capture the new arrangement. Reapply the saved layout and confirm the button stays where you moved it.

## Related guide

[godot integration](../../godot-integration.md)
