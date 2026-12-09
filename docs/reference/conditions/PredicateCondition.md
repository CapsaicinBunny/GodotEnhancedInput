# PredicateCondition

![Godot Inspector showing the PredicateCondition settings](../../assets/editor/PredicateCondition.png)

A condition the game decides: a C# function (`PredicateCondition.Evaluator`) or, from GDScript, a `PredicateCondition.Callable` that takes a `RuleScope` and returns a bool. Keep it cheap and free of side effects: it is asked every step.

[API reference for PredicateCondition](xref:GodotEnhancedInput.PredicateCondition).

## Inspector settings

- **MayReadActions**. Whether the predicate may read other actions (their order within a tick is then kept). On by default.
- **Label**. A name for lists and logs.

## Example

Use the grounded predicate from the conditions guide for Jump. Try the same binding on the floor and in the air.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
