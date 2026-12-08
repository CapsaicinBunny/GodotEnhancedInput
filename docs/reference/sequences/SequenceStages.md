# SequenceStages

A sequence read as a list of stages, top to bottom: each stage is the steps that may come next (one step, or alternatives where the first done wins), each linked from every step of the stage before. Most macros have this shape, which a binding's container shows as a vertical stack. Graphs of other shapes (merges, skips, loops) have no stages and are edited as a graph.

[API reference for SequenceStages](xref:GodotEnhancedInput.SequenceStages).

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
