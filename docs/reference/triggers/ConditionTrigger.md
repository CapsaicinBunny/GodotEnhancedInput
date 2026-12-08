# ConditionTrigger

![Godot Inspector showing the ConditionTrigger settings](../../assets/editor/ConditionTrigger.png)

A trigger decided by an `InputCondition`: chords ("requires Sprint triggered"), blockers ("not while Aim is held"), and anything the conditions can express ("only with a gamepad", "only in the vehicle context", "only when Brake is above half"). For a rule that needs a phase of its own (ongoing while it charges, say) or the binding's value, write your own `InputTrigger`.

[API reference for ConditionTrigger](xref:GodotEnhancedInput.ConditionTrigger).

## Inspector settings

- **Condition**. The condition (empty: never holds).
- **Mode**. What the trigger does with the condition.
- **CheckAt**. When the condition is asked.

## Try it

For a modifier-first chord, press the modifier before the main button, then reverse the order. An AtPress check should only accept the first order.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
