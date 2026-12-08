# ActionHeldCondition

![Godot Inspector showing the ActionHeldCondition settings](../../assets/editor/ActionHeldCondition.png)

True while another action's input is held — its input is non-zero this step, whatever its own triggers decide (an action that only fires on the press is still held afterwards). "Aim is held", "LB is held".

[API reference for ActionHeldCondition](xref:GodotEnhancedInput.ActionHeldCondition).

## Inspector settings

- **Action**. The action whose input must be held.

## Example

Require Sprint on a Dash binding. Hold Sprint and press Dash, then repeat with Sprint released. This condition follows whether Sprint's input is held.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
