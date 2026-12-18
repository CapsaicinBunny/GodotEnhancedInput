# PressNode

![Godot Inspector showing the PressNode settings](../../assets/editor/PressNode.png)

Waits for an input: a key, a button or an axis pushed past half (`StepSource.Input`) — pressed, let go, or held — or another action (`StepSource.Action`): its input pressed, let go or held, or one of its trigger events (started, triggered, completed, canceled). A release counts only when the input is let go: one taken away (its context removed, its device lost, the control scheme changed) is not a release.

[API reference for PressNode](xref:GodotEnhancedInput.PressNode).

## Inspector settings

- **Source**. What is read.
- **Input**. The input (with `StepSource.Input`).
- **Action**. The action (with `StepSource.Action`).
- **Moment**. Which moment of the input counts (`StepSource.Input`).
- **ActionMoment**. Which moment of the action counts (`StepSource.Action`).
- **HoldSeconds**. How long it must be held (`PressMoment.Hold`, `ActionStepMoment.InputHeld`).
- **AnyOfEvents**. The events that complete the step with `ActionStepMoment.AnyOf`: any one of them (none: the step is never done).

## Try it

Test a fresh press and an input already held when the step begins. Use an Action source when the step should wait for an action event.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
