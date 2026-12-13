# TriggerGroup

A set of triggers inside a binding's set. Its triggers combine as a binding's do (a triggered blocker makes it idle, every implicit trigger must be triggered), except that with `Mode` **All** every explicit trigger must fire: a Hold and a Direction in an All group need a long hold *and* pointing up, where in a binding's own set either one fires. With **Any**, one explicit trigger is enough. The group then counts in the set it is in as its `GroupRole`.

A group with no enabled trigger acts as an empty set. Groups nest, and each trigger in them keeps its own memory. A group met again inside itself is idle there, and the validator reports it. See [combining triggers](../../triggers.md#combining-triggers).

[API reference for TriggerGroup](xref:GodotEnhancedInput.TriggerGroup).

## Inspector settings

- **Triggers**. The triggers combined, each with its own memory.
- **Mode**. **All**: every explicit trigger in the group is needed. **Any**: one is enough.
- **GroupRole**. How the group counts in its own set: Explicit (default), Implicit (required beside the other triggers) or Blocker.

## Try it

Put a Hold and a Direction in a group with **All** on one stick. Hold the stick in another direction, then point up quickly without holding: neither fires. Then hold it pointing up past the hold time.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
