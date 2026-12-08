# ActionValueCondition

![Godot Inspector showing the ActionValueCondition settings](../../assets/editor/ActionValueCondition.png)

Compares another action's value with a level: "Brake above 50 %", "stick tilted less than a third". Reads the magnitude of a field (for numeric actions: of the whole value), or one component of it.

[API reference for ActionValueCondition](xref:GodotEnhancedInput.ActionValueCondition).

## Inspector settings

- **Action**. The action whose value is compared.
- **Comparison**. How the value is compared.
- **Level**. The level (the lower one for `ValueComparison.Between` and `ValueComparison.Outside`).
- **UpperLevel**. The upper level, for `ValueComparison.Between` and `ValueComparison.Outside`.
- **Field**. The field of a structured value to read (numeric actions: the whole value).
- **Component**. Which component to read (0 X … 3 W); −1: the magnitude.

## Example

Set Brake as the tested action and compare its strength against 0.5. Press the pedal just below and above the threshold and verify the condition changes.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
