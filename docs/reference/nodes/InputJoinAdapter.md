# InputJoinAdapter

An optional adapter (api-proposal.md §6): joining as a game policy. While it is in the tree it listens to its host's `EnhancedInput.UnclaimedDeviceUsed`, and a button pressed on a joypad that no route claims or selects creates a user for that joypad (`InputRoute.ForDevices(device)`), up to `InputJoinAdapter.MaxUsers` of its users open at once. The joining press reaches no user (§2.2 rule 6), unless `InputJoinAdapter.ConsumeJoinPress` is off: then the new user is fed it, once. It only handles joining: a reconnecting pad goes back to its user through the host (`EnhancedInput.ReconnectWithoutSerial`), never through the adapter. The users it creates are the game's: leaving the tree does not close them.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Inspector settings

- **JoinMode**. Whether a press joins (`JoinMode.OnButtonPress`, default) or the adapter only listens (`JoinMode.Manual`).
- **MaxUsers**. The most users the adapter keeps open at once; a press past it joins nobody.
- **ConsumeJoinPress**. When on (default), the joining press reaches no user. Off: the new user is fed it, once.

## Example

Put the adapter in a lobby with Max Users set to two. Press on two unclaimed gamepads and handle UserJoined to create each player. Press a third pad and confirm the limit.

## Related guide

[godot integration](../../godot-integration.md)
