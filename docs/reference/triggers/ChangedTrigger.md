# ChangedTrigger

![Godot Inspector showing the ChangedTrigger settings](../../assets/editor/ChangedTrigger.png)

Triggered on every tick the value differs from the previous tick's (by more than `ChangedTrigger.Tolerance` on any component) — including the tick it returns to zero, so a "value changed" callback also hears the stop. The actuation threshold is not used.

[API reference for ChangedTrigger](xref:GodotEnhancedInput.ChangedTrigger).

## Inspector settings

- **Tolerance**. Smallest change per component that counts.

## Try it

Move an analog control, hold it still, and return it to zero. Verify that only the changes fire.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
