# ActionSnapshot

An immutable copy of one action's state (api-proposal.md §2.5, §2.9), made by `InputUser.GetState` or a frame's `InputFrame.GetState`. It owns its data: a retained snapshot never changes. Counts and the event log cover the latest tick for the user's own snapshot, and the frame for a frame's.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[structured values](../../structured-values.md)
