# InputSequence

![Godot Inspector showing the InputSequence settings](../../assets/editor/InputSequence.png)

A macro: a graph of steps a player performs in order — presses, chords, stick motions, waits, conditions — with markers on the way that raise events, fire actions or play haptics. It starts at its `StartNode`; after each node come the nodes it links to, and when several follow one, the first to be done wins (alternatives). Reaching an `EndNode` completes it. A `SequenceTrigger` on a mapping (usually one with no input) fires its action then. Each player's progress is its own; the resource is shared.

[API reference for InputSequence](xref:GodotEnhancedInput.InputSequence).

## Inspector settings

- **Nodes**. The steps. After changing nodes' ids in place, call `InputSequence.Invalidate`.
- **Links**. What follows what. After changing links in place, call `InputSequence.Invalidate`.
- **ValueLinks**. Value wires: from a `ModifierNode` to the step whose value it changes, or to another modifier node (which runs after it). After changing them in place, call `InputSequence.Invalidate`.
- **CancelWhen**. While this holds, the sequence starts over (empty: never).
- **StrictOrder**. When the events one of the sequence's action steps waits for happen out of turn, the run starts over, and if that step begins the sequence, that press begins the new run: in "A, B, C", a C before B breaks the run; in "A, B", a second A before B starts the run again from it. Off: a stray press is ignored and the run goes on. An action that a step waited for now reads (a Press, Trigger, Chord or Motion step on it, or its Only) is never a stray. With `InputSequence.ToleranceSeconds`, steps further on are remembered instead of breaking the run. Only steps waiting for an action's events (Started, Triggered, Completed, Canceled, Any Of) count: the Triggered moment when the action becomes triggered (as the step itself counts it), the others at every step of a frame they happen in.
- **ToleranceSeconds**. A step done up to this long before its turn still counts when its turn comes, so steps close together may come in either order (the button a moment before the last direction). 0: in order. Each done step's action is used once: one press never counts for two steps. Only steps waiting for an action's events (Started, Triggered, Completed, Canceled, Any Of) can come early, and only when there is no minimum time and their Only condition holds. Cancel When discards buffered events. With `InputSequence.StrictOrder`, a step further on (one a step waited for now leads to) is remembered instead of breaking the run; in a macro whose links loop back to an earlier step, every step is further on, so no stray breaks it.
- **RestartWithLatePress**. When a run times out, a step that begins the sequence and whose action's events happen at that same moment starts a new run at once: the press that came too late for the next step is the first of a new try. Off: that press is lost, and the first step waits for a fresh one. Only steps waiting for an action's events count.

## Try it

Use the Graph tab's Test mode and check at least one success, timeout, cancellation, and out-of-order route if enabled.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
