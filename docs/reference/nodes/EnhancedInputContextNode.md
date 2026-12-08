# EnhancedInputContextNode

This node holds a mapping context while it is in the scene tree. With **Only While Parent Visible**, the hold also follows the parent node's visibility. Use it to give a vehicle, menu or level its own scene-local controls. Several nodes can hold the same context, and each releases its own hold.

- On main, set **Player Index** to choose the autoload player, or assign `Player` in code to override that lookup. The default index is 0.
- In PR #23, point **User Node** at an [InputUserNode](InputUserNode.md) or assign `User` in code, which takes precedence. The context waits for an assigned user.

[API reference for EnhancedInputContextNode](xref:GodotEnhancedInput.EnhancedInputContextNode).

## Inspector settings

- **Context**. The mapping context to activate.
- **UseContextPriority**. Use the context's own `EnhancedInputMappingContext.DefaultPriority` (default), or `EnhancedInputContextNode.Priority`.
- **Priority**. The priority when `EnhancedInputContextNode.UseContextPriority` is off.
- **PlayerIndex** (main) or **UserNode** (preview). The input consumer that holds the context. Changing it moves the context.
- **IgnoreHeldSourcesUntilReleased**. Keys and buttons held when the context comes in read as zero until released (the key that opened a menu does not act in it).
- **OnlyWhileParentVisible**. Active only while the parent (a `CanvasItem` or `Node3D`) is visible — a menu's controls while it shows.
- **Active**. Turns the context off without removing the node.

## Example

Put the node under a pause menu and assign its menu context. Enable Only While Parent Visible, then open and close the menu while observing the context stack.

## Related guide

[godot integration](../../godot-integration.md)
