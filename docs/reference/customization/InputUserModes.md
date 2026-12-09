# InputUserModes

A user's input modes and settings (api-proposal.md §2.3, module "Modes"): the active mode (binding groups), switching on device use, devices a mode requires, and the user's settings and flags. A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer idle and changes throw `System.ObjectDisposedException`; a disposed handle throws on every member.

[Generated API reference](xref:GodotEnhancedInput.InputUserModes).

## Related guide

[rebinding](../../rebinding.md)
