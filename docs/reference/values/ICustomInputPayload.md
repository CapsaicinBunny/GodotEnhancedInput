# ICustomInputPayload

The device-specific record of a `ActionValueKind.Custom` value: whatever a third-party device reports (a glove's finger bends, a treadmill's state, a sensor array). Make it immutable: a value refers to it, nothing copies it. To be recorded and replayed it must write itself as JSON, and its reader must be registered with `CustomPayloads.Register`.

[API reference for ICustomInputPayload](xref:GodotEnhancedInput.ICustomInputPayload).

## Related guide

[structured values](../../structured-values.md)
