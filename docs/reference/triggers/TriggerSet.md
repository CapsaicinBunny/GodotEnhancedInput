# TriggerSet

Combines the phases of a set of triggers (a binding's or an action's) into one phase: A triggered `TriggerRole.Blocker` makes the set `TriggerPhase.Idle`.The explicit side is satisfied when any explicit trigger is triggered, or — when the set has no explicit triggers — when the value is non-zero.The set is `TriggerPhase.Triggered` when the explicit side is satisfied and every `TriggerRole.Implicit` trigger is triggered.Otherwise it is `TriggerPhase.Ongoing` when the explicit side shows progress (an explicit trigger ongoing or triggered, or a non-zero value when there are no explicit triggers) or an implicit trigger is ongoing; else `TriggerPhase.Idle`. An empty set is triggered while the value is non-zero.

[API reference for TriggerSet](xref:GodotEnhancedInput.TriggerSet).

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
