# InputPipelineView

One action evaluation from an `InputProfiler` as numbered stages, in the order the pipeline ran them: the raw source (after the device's `DeviceProfile`, when it has one), each binding modifier with its output, the binding's triggers, context arbitration (the context, its priority, and the bindings left out and why), the action's own modifiers and triggers, and the final action with its phase and events. Tells why the game reacted the way it did; `InputScopeView` tells what the hardware reported.

[API reference for InputPipelineView](xref:GodotEnhancedInput.InputPipelineView).

## Example

Capture a Move action with a Deadzone modifier. Compare its raw source reading with the stage after the deadzone and the action's final contribution.

## Related guide

[godot integration](../../godot-integration.md)
