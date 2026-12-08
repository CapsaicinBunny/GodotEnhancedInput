# InputCondition

A question about the player's input that is true or false right now: is Aim held, is a gamepad in use, is the vehicle context active, has Sprint been held for half a second. Conditions are their own resources, separate from modifiers and triggers, so one condition can be shared: by a `ConditionTrigger` (a chord, a blocker), by a `BranchModifier` (a different response while aiming), and later by contexts and layers. Conditions hold no state of their own (times come from the actions' states), and asking one allocates nothing.

[API reference for InputCondition](xref:GodotEnhancedInput.InputCondition).

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
