# ThresholdTrigger

![Godot Inspector showing the ThresholdTrigger settings](../../assets/editor/ThresholdTrigger.png)

Triggered for one tick when the value's magnitude crosses `ThresholdTrigger.Threshold` — e.g. "the throttle passed 80 %" or "the trigger was let go below 20 %" — or, with `CrossingDirection.WhileAbove`, for as long as it stays above. A `ThresholdTrigger.Band` around the threshold keeps a noisy value from crossing back and forth: it turns on at `Threshold + Band / 2` and off at `Threshold - Band / 2`.

[API reference for ThresholdTrigger](xref:GodotEnhancedInput.ThresholdTrigger).

## Inspector settings

- **Threshold**. The magnitude to cross.
- **Band**. Width of the dead band around the threshold.
- **Direction**. Which way the crossing counts.

## Try it

Move slowly across the threshold in each direction. With a band enabled, move inside it and confirm that crossing does not chatter.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
