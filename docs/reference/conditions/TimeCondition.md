# TimeCondition

![Godot Inspector showing the TimeCondition settings](../../assets/editor/TimeCondition.png)

True while an action's time is within a range: "held longer than 500 ms", "started firing less than a second ago". Times come from the action's state (see `ActionSnapshot`), in the player's input time, so they pause with the game and replay exactly.

[API reference for TimeCondition](xref:GodotEnhancedInput.TimeCondition).

## Inspector settings

- **Action**. The action whose time is measured (empty: the action asking).
- **Measure**. Which time is measured.
- **MinSeconds**. The shortest time that counts, in seconds.
- **MaxSeconds**. The longest time that counts, in seconds (0: no limit).

## Example

Compare the duration of a charge action with the desired threshold. Verify the condition before the threshold, after it, and after the charge ends.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
