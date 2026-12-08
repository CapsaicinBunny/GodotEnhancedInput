# InputTrigger

Decides, every tick, whether an action is idle, ongoing or triggered, from the value it receives and from its own memory. See `TriggerRole` for how several triggers combine.

[API reference for InputTrigger](xref:GodotEnhancedInput.InputTrigger).

## Inspector settings

- **ActuationThreshold**. The magnitude at which a value counts as actuated. Zero is never actuated, whatever the threshold.
- **ReleaseThreshold**. Where a pressed value counts as let go again, below `InputTrigger.ActuationThreshold` (0: at the actuation threshold, the same both ways). Press at 0.55 and release at 0.45, and an analog trigger hovering around 0.5 stays pressed: a Pressed trigger fires once, a Hold keeps its progress, a Tap ends on the lower crossing. Structured values are actuated by their flags and ignore it.
- **Field**. For structured actions: the field this trigger looks at (`ValueField.Primary`: the kind's first field) — a contact's pressure for a threshold, a pose's velocity for a flick. Only triggers that measure a quantity (`InputTrigger.SupportsFieldTargeting`) use it; actuation always comes from the value's flags.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
