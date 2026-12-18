# TriggerGroup

Combine triggers in one stage. A group can sit on a binding, on an action, or inside another group.
Each child keeps its own state. An active blocker suppresses the group, and every implicit child must
fire before the group can trigger.

[API reference for TriggerGroup](xref:GodotEnhancedInput.TriggerGroup).

## Inspector settings

![Trigger Group settings in the Godot Inspector](../../assets/editor/TriggerGroup.png)

- **Triggers** holds the child triggers and their thresholds.
- **Mode** controls explicit children. **All** requires every explicit child, and **Any** requires one.
- **Group Role** controls how the result counts in the parent set. **Explicit** contributes one explicit
  result, **Implicit** is required, and **Blocker** can suppress the parent.

A group with no enabled children uses the empty-set behavior for its current value. A cyclic group is
reported by validation and evaluates as idle at the point where it repeats. The profiler shows the
group's phase.

## Try it

Add a Hold and a Direction trigger to an **All** group on a stick binding. Point the stick in the
configured direction and hold it until the timer expires. Switch to **Any** and repeat with the stick
pointed elsewhere, then try a quick tilt in the configured direction.

See [Combining triggers](../../triggers.md#combining-triggers).
