# ChordNode

![Godot Inspector showing the ChordNode settings](../../assets/editor/ChordNode.png)

Waits for several inputs pressed together, in any order, all within `ChordNode.WindowSeconds` of each other: "A + B", "LB + RB + X". Each must be a fresh press after the node is reached.

[API reference for ChordNode](xref:GodotEnhancedInput.ChordNode).

## Inspector settings

- **Inputs**. The inputs (keys, buttons, axes).
- **Actions**. Actions that are part of the chord too (their Triggered event).
- **WindowSeconds**. The longest time between the first and the last press.

## Try it

Press the inputs in either order within the chord window, then repeat with a gap outside the window.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
