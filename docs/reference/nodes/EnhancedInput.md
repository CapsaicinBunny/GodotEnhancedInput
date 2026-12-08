# EnhancedInput

The addon registers EnhancedInput as the Godot autoload. It routes incoming events, monitors device availability, and advances the input runtime. On main, the host exposes the default player and player management. In PR #23, the host also creates explicit users and owns their routes.

[API reference for EnhancedInput](xref:GodotEnhancedInput.EnhancedInput).

## Inspector settings

- **IsMainHost**. Whether this is the game's main host (default): it becomes `EnhancedInput.Instance` when it enters the tree, takes the project settings, answers the debugger and is the one host whose routes can poll Godot's InputMap (`InputRoute.WithInputMap`). Off for an editor plugin's, a tool's or a test's own host. Turned off while it is `EnhancedInput.Instance`, it stops being it, and a route of its that polls the InputMap loses it (cut off, `InputEndReason.DeviceReassigned`; turned on again, it polls again); turned on, it becomes `EnhancedInput.Instance` the next time it enters the tree. With two main hosts in the tree, the one that entered last is `EnhancedInput.Instance`, and none is once it leaves.
- **TickMode**. When players are ticked.
- **Configuration**. The game's input configuration, loaded into every player (also players added later): control schemes, contexts by id, startup contexts, default settings. Optional.
- **ReleaseStuckInput**. Release keys and buttons that Godot's `Input` no longer reports as held — when game code marked their release as handled before it reached this node, they would otherwise stay held. Only ever releases; checked once per tick for held channels only. On by default.
- **DeviceCheckSeconds**. How often the device registry is checked against Godot's list of connected pads (seconds).
- **GuiPolicy**. How event intake shares input with the GUI.
- **JoinMode**. How unowned joypads become a player's.
- **MaxPlayers**. Most players joining may create.
- **ConsumeJoinPress**. When on, the press that joins a joypad does not also reach the player's actions.
- **ResetInputOnFocusLoss**. When on (default), losing window or application focus releases all held input of every player.
- **StopHapticsWhenInactive**. When on (default), losing focus or being suspended stops every player's vibration, trigger resistance and force feedback, so nothing keeps buzzing or pushing while the game is in the background.

## Related guide

[godot integration](../../godot-integration.md)
