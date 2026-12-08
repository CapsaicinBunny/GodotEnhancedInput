# InputDebugOverlay

A debug overlay: shows `InputUserDiagnostics.DescribeState` for one user (`InputDebugOverlay.User` set in code, else the `InputUserNode` at `InputDebugOverlay.UserNode`) or, with neither set, for every user of its host, refreshed every frame, with the most recent action events underneath. Toggle it with `InputDebugOverlay.ToggleKey` (F3 by default); the key is not consumed. Drop it into any scene. An adapter (api-proposal.md §6) built on the public user API only.

[API reference for InputDebugOverlay](xref:GodotEnhancedInput.InputDebugOverlay).

## Inspector settings

- **UserNode**. The `InputUserNode` whose user to show (when `InputDebugOverlay.User` is not set); empty: every user of the host.
- **ToggleKey**. Physical key that shows and hides the overlay. `Key.None` disables it.
- **StartVisible**. Whether the overlay starts visible.
- **OnlyActiveActions**. List only actions that are not idle.
- **HistoryLength**. How many recent events to keep.
- **FontSize**. Font size of the overlay text.

## Example

Add the overlay to a test scene, make it visible, and trigger a movement action. Compare the overlay's current value with the same action in the profiler.

## Related guide

[godot integration](../../godot-integration.md)
