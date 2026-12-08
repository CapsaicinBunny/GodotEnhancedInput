# InputScope

Subscriptions and context holds of one owner, released together (api-proposal.md §2.3), made by `InputUser.CreateScope`. With an owner node, it is released when the node leaves the tree, so a character or a screen never leaves callbacks or contexts behind. `InputScope.Release` releases it, once; disposing it in C# releases it too. Closing its user releases it.

[API reference for InputScope](xref:GodotEnhancedInput.InputScope).

## Related guide

[godot integration](../../godot-integration.md)
