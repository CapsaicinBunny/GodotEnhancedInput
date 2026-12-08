# TriggerNode

![Godot Inspector showing the TriggerNode settings](../../assets/editor/TriggerNode.png)

Waits until a trigger fires on an input or an action: any of the plugin's triggers (or the project's own) as a step — "hold A for 1 s", "double-tap X", "pulse while held", "the throttle passes 80 %". The trigger keeps its own memory for this step and player; it starts afresh each time the step is reached, so an input already held then does not fire a press.

[API reference for TriggerNode](xref:GodotEnhancedInput.TriggerNode).

## Inspector settings

- **Source**. What is read.
- **Input**. The input (with `StepSource.Input`).
- **Action**. The action (with `StepSource.Action`).
- **Triggers**. The triggers, combined as on a binding: the step is done when the explicit ones are satisfied (any of them; with none, a pushed input), every implicit one is triggered, and no blocker is.

## Try it

Assign one input and a Hold trigger. Reach the step twice and verify each run starts a new hold.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
