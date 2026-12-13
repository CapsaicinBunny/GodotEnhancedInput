# SequenceNode

A node of an `InputSequence`: an input to wait for, a motion, a wait, a condition, an event, or the start or end. Each node is reached when one before it is done, and is done itself within its window (`SequenceNode.MinSeconds` to `SequenceNode.MaxSeconds` after it was reached) while `SequenceNode.Only` holds. Nodes keep no state: a player's progress is kept per run (`NodeRun`, with `GetCustom<T>()` for a custom node's own state).

[API reference for SequenceNode](xref:GodotEnhancedInput.SequenceNode).

## Inspector settings

- **Id**. The node's id in its sequence (links refer to it).
- **GraphPosition**. Where the node sits in the graph editor.
- **MinSeconds**. The earliest it counts after it was reached, in seconds (an earlier input is ignored).
- **MaxSeconds**. The latest it counts after it was reached, in seconds (0: no limit). Later, the run breaks.
- **Only**. A condition that must hold for the node to count (empty: always).

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
