# InputUserPrompts

A user's prompts (api-proposal.md §2.3, module "Prompts"): what to show for an action on the device the user is using, read through the one effective-binding resolver (§2.7). A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer empty and changes throw `System.ObjectDisposedException`; a disposed handle throws on every member.

[Generated API reference](xref:GodotEnhancedInput.InputUserPrompts).

## Refreshing

Connect `Changed` (GDScript `user.prompts.Changed`) to redraw prompts. It is raised once at the end of a tick in which
contexts, bindings, rebinds, layouts, control schemes, the device in use, the joypad style, the icons or the user's devices
changed, or a chord was edited. `Version` (`get_version()`) counts how often it was raised, and `Refresh()`
(`refresh()`) raises it for a change it cannot see (Godot's InputMap, the OS keyboard layout). See
[keeping prompts up to date](../../prompts-and-debugging.md#keeping-prompts-up-to-date).

## Related guide

[rebinding](../../rebinding.md)
