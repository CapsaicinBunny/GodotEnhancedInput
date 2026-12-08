# LatchModifier

![Godot Inspector showing the LatchModifier settings](../../assets/editor/LatchModifier.png)

Keeps a value: the last one that was not zero, the strongest recent one (held, then decaying), or the one the input had when another action began (held while it is triggered). Memory is kept per binding and player.

[API reference for LatchModifier](xref:GodotEnhancedInput.LatchModifier).

## Inspector settings

- **Mode**. What is kept.
- **ForgetAfter**. Forget the kept value after this long at zero (LastNonZero); 0 keeps it until the input moves again.
- **HoldSeconds**. How long a peak is held before it falls (Peak).
- **DecayRate**. How fast a held peak falls towards the input after the hold, per second (Peak).
- **Action**. While this action is triggered, the value it began with is kept (Sample).

## Try it

Try LastNonZero on a facing direction. Release the stick and verify the last direction persists as configured.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
