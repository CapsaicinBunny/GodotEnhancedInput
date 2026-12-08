# CombineModifier

![Godot Inspector showing the CombineModifier settings](../../assets/editor/CombineModifier.png)

Combines the value with another action's: scaled by its strength, offset by it, blended with it, the stronger of the two, or passed only while it is triggered (or only while it is not). The other action is read as it stands at that moment of the tick (its action is evaluated at every step, as for chords). Rotations: Multiply scales the turn, Add composes the two, Blend turns part of the way.

[API reference for CombineModifier](xref:GodotEnhancedInput.CombineModifier).

## Inspector settings

- **Action**. The other action.
- **Operation**. What is done with it.
- **Weight**. How much of the other action's value (Blend): 0 keeps this value, 1 takes the other's.

## Try it

Bind the driving action separately. For a Gate, hold the source steady while starting and stopping the other action.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
