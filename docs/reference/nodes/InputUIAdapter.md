# InputUIAdapter

An optional adapter (api-proposal.md §6): one user's actions drive one menu. Put it under the `Control` that holds the menu (its focus root). While it is active, `Navigate` moves focus between the root's visible, focusable controls (skipping disabled buttons), `Submit` presses the focused control as a click does, `Cancel` raises `Canceled`, and `Scroll` scrolls the nearest `ScrollContainer` once a frame while it is triggered. Only its user's actions count, so split-screen menus never move each other's focus. Its `Context` is held on the user while the menu is open; `InputUIAdapter.CreateContext` makes one that blocks gameplay, with navigation repeat. With `GrabGuiFocus` off it keeps a focus of its own and moves a `Highlight`, for two users' menus in one viewport.

[Generated API reference](xref:GodotEnhancedInput.InputUIAdapter).

## Inspector settings

- **Navigate, Submit, Cancel, Scroll**. The user's actions that drive the menu; Navigate is 2D, Scroll an axis or 2D. They can change while the menu is open.
- **ScrollSpeed**. Pixels a second at a full Scroll.
- **Context, ContextPriority**. A context held while the menu is open, and its priority (100).
- **FocusRootPath**. The control focus moves within (empty: the parent).
- **GrabGuiFocus**. Give the focused control Godot's GUI focus (default); off for menus sharing a viewport.
- **RememberFocus**. Keep the focus while the menu is closed and give it back when it reopens (default).
- **Highlight**. A control moved over the focused one.
- **UserNode**. The `InputUserNode` whose user drives the menu, when `User` is not set in code.
- **Active**. Turns the adapter off without removing it.

## Example

In split screen, give each player's pause menu an adapter with the same UI actions, each with its own `User`, and a context from `CreateContext`. Pressing Down on the first player's pad moves only that menu's focus, and the player's gameplay stays quiet until the menu closes.

## Related guide

[godot integration](../../godot-integration.md#menus-driven-by-one-user)
