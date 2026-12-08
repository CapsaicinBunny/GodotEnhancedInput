# IntegrateModifier

![Godot Inspector showing the IntegrateModifier settings](../../assets/editor/IntegrateModifier.png)

Relative to absolute: adds the value up over time into a position — mouse motion into a cursor or aim offset, a stick into a throttle that stays where it was pushed. With `IntegrateModifier.PerSecond`, state values count as rates (×delta time); delta values are always added as they are. The total is clamped to `IntegrateModifier.Min`…`IntegrateModifier.Max` and can drift back to zero at `IntegrateModifier.ReturnRate` per second while there is no input.

[API reference for IntegrateModifier](xref:GodotEnhancedInput.IntegrateModifier).

## Inspector settings

- **Min**. Lowest accumulated value per component.
- **Max**. Highest accumulated value per component.
- **PerSecond**. Treat the input as a rate per second (multiply by delta).
- **ReturnRate**. How fast the value drifts back to zero, per second (0: it stays).

## Try it

Apply several small inputs, then stop. Check the accumulated value, the clamp limits, and the return toward zero if configured.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
