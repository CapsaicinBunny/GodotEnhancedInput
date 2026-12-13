# ControlSchemeCondition

![Godot Inspector showing the ControlSchemeCondition settings](../../assets/editor/ControlSchemeCondition.png)

True while the player's control scheme is a given one — "keyboard and mouse", "gamepad" — that is, while that `InputControlScheme` is active (a configuration's control schemes become the player's modes).

[API reference for ControlSchemeCondition](xref:GodotEnhancedInput.ControlSchemeCondition).

## Inspector settings

- **Scheme**. The control scheme's (input mode's) id or name.

## Example

Select the Gamepad mode. Switch to Keyboard and then back to Gamepad while the binding is available and check the condition at each change.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
