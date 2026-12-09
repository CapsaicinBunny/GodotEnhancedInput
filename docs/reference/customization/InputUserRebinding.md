# InputUserRebinding

A user's rebinding (api-proposal.md §2.3, module "Rebinding & profiles"): rebind slots, conflicts, rebinding and capturing a press, read and written through the one effective-binding resolver (§2.7). Rebinds are kept in the user's profile (`InputUser.Profiles`). A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer empty and changes throw `System.ObjectDisposedException`.

[Generated API reference](xref:GodotEnhancedInput.InputUserRebinding).

## Related guide

[rebinding](../../rebinding.md)
