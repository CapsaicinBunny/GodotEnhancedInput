# InputRebindSession

A transaction around a user's rebinds, for a settings screen: begun with `InputUserRebinding.BeginSession(screen)`, ended with `Commit()` or `Cancel()`. Rebinds made while it is open apply at once, so slots, conflicts and prompts preview them, and each is a step `Undo()` takes back. `Cancel()`, the screen leaving the tree, or disposing it puts back the rebinds the user had when it began; `Commit()` keeps them. It ends by itself, keeping what was done, when the user closes or another profile replaces the user's. However it ends, a capture still waiting for a key is canceled first. One session per user, and one per profile when users share one.

[Generated API reference](xref:GodotEnhancedInput.InputRebindSession).

## Example

Open a settings screen with `BeginSession(this)`, rebind Jump and Fire, press Undo once to take Fire back, then close the screen without applying: Jump is back to its old key. Open it again, rebind, and press Apply (`Commit()` and `user.Profiles.Save()`): the rebind stays.

## Related guide

[rebinding](../../rebinding.md#settings-screens-apply-undo-cancel)
