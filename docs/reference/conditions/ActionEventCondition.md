# ActionEventCondition

![Godot Inspector showing the ActionEventCondition settings](../../assets/editor/ActionEventCondition.png)

True at the step another action raises one of the chosen events: it starts, is ongoing, triggers, completes or is canceled there ("the moment Block triggers"). It holds only at the steps the events are raised in, so as a macro's `InputSequence.CancelWhen` it cancels at the step the other action triggers. An action that stays triggered (no triggers, or Down, held) raises Triggered at every step, so there it holds as an `ActionTriggeredCondition` does; they differ for a one-shot trigger, whose action still reads as triggered in the later steps of the frame it fired in, with no new event there.

[API reference for ActionEventCondition](xref:GodotEnhancedInput.ActionEventCondition).

## Inspector settings

- **Action**. The action whose events are watched.
- **Events**. The events that make it hold, any one of them.

## Example

Set the action to Block and choose Triggered. Use the condition in a macro's Cancel When field. Confirm the run cancels on the same evaluation step that Block fires.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
