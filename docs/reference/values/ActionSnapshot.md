# ActionSnapshot

An immutable copy of one action's state (api-proposal.md §2.5, §2.9), made by `InputUser.GetState` or a frame's `InputFrame.GetState`. It owns its data: a retained snapshot never changes. Counts and the event log cover the latest tick for the user's own snapshot, and the frame for a frame's.

[Generated API reference](xref:GodotEnhancedInput.ActionSnapshot).

## Related guide

[structured values](../../structured-values.md)
