# ActionStatusCondition

![Godot Inspector showing the ActionStatusCondition settings](../../assets/editor/ActionStatusCondition.png)

Asks about another action's reading rather than its strength: "pen hovering", "pose rotation tracked", "left hand's index tip tracked". It reads the flags every structured value carries (`ActionValueFlags`) and, for skeletons, a joint's tracking, so one condition covers every kind. Numbers in a field (touch pressure above 0.75, a pose's height) are `ActionValueCondition` with its Field; a finger count is an Integer action bound to Touchscreen/Fingers, compared the same way.

[API reference for ActionStatusCondition](xref:GodotEnhancedInput.ActionStatusCondition).

## Inspector settings

- **Action**. The action whose reading is asked about.
- **Status**. What is asked.
- **Joint**. The joint, by name, for `ActionStatus.JointTracked`.

## Example

Select a tracked hand action and the tracked status. Use it to enable a control only while tracking is available. Lose and regain tracking to test both results.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
