# InputEdges

An action's input going down or coming back up, whatever its triggers do (see `ActionSnapshot.InputEdges`). The input is the action's bindings combined after their own modifiers (a deadzone decides where an analog input counts as down), with injected input; it is down while that is non-zero. Letting go of one of two held bindings is no edge, and input taken away (a context removed, a device lost) is not a release.

[API reference for InputEdges](xref:GodotEnhancedInput.InputEdges).

## Related guide

[concepts](../../concepts.md) · [graph workspace](../editor/graph.md)
