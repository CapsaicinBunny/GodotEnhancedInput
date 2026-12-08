# AllOfCondition

![Godot Inspector showing the AllOfCondition settings](../../assets/editor/AllOfCondition.png)

True when every condition is (an empty list is never true): "Aim held and a gamepad in use".

[API reference for AllOfCondition](xref:GodotEnhancedInput.AllOfCondition).

## Inspector settings

- **Conditions**. The conditions, asked in order until one is false.

## Example

Require both Gamepad and Aim Held. Operate Aim with two input devices and verify only the gamepad case satisfies both checks.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
