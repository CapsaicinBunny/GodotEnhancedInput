# InputUser

One independent consumer of input (api-proposal.md §2.3): made by `EnhancedInput.CreateUser`, ended by `InputUser.Close`. This object is a handle: the user's state belongs to its host's world, so disposing the handle ends that handle only (the user stays open, and the host hands out a fresh handle for it); `InputUser.Close` is how a user ends. Three cases: a valid handle of an open user does everything; a valid handle of a closed user is a tombstone (`InputUser.IsOpen` is false, its id, name and route stay readable, every change throws `System.ObjectDisposedException`), and stays valid as long as anything holds it; a disposed handle is no way to the user at all: every member throws `System.ObjectDisposedException`, and the host gives out a fresh handle.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[godot integration](../../godot-integration.md)
