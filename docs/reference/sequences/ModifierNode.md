# ModifierNode

![Godot Inspector showing the ModifierNode settings](../../assets/editor/ModifierNode.png)

A modifier in a sequence's graph: wired into a step's value (`InputSequence.ValueLinks`), it changes what that step reads — a deadzone on a stick before a rotation, an inverted axis, a scale. Several chain: the one furthest from the step runs first. It is not a step: the sequence never waits on it.

[API reference for ModifierNode](xref:GodotEnhancedInput.ModifierNode).

## Inspector settings

- **Modifier**. The modifier (any; ones that cannot apply to the step's value are skipped).

## Try it

Place it on the value path for a step whose input needs shaping before its trigger evaluates.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
