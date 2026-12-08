# SequenceTrigger

![Godot Inspector showing the SequenceTrigger settings](../../assets/editor/SequenceTrigger.png)

Fires when a player performs an `InputSequence`: ongoing while partway, triggered on the step the sequence completes. Put it on a mapping with no input (a macro) or on any mapping. Its action is evaluated at every step, so presses within one frame are seen in order.

[API reference for SequenceTrigger](xref:GodotEnhancedInput.SequenceTrigger).

## Inspector settings

- **Sequence**. The sequence.

## Try it

Perform the complete macro, then test a partial run with a timeout or cancel condition. Check the **Graph** tab's Test status for the reason.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
