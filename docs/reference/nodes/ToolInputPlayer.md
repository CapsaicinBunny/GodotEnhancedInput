# ToolInputPlayer

![Godot Inspector showing the ToolInputPlayer settings](../../assets/editor/ToolInputPlayer.png)

Use this scene node for player-based editor and tool input on main. Set its contexts and ticking and input listening behavior in the Inspector. The explicit-user replacement in PR #23 is InputUserNode with OwnHost.

[API reference for ToolInputPlayer](xref:GodotEnhancedInput.ToolInputPlayer).

## Inspector settings

- **Contexts**. Mapping contexts activated when the node is ready.
- **TickInProcess**. Tick in `_Process` (default). Off: call `InputPlayer.Tick` yourself.
- **ListenToInput**. Take the input events this node receives (`_Input`). Editor plugins feed events instead.

## Related guide

[godot integration](../../godot-integration.md)
