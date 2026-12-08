# InputPlayer

The player API on main makes input state, context stacks and runtime features independent for each player. The autoload exposes a default player, and games can add players and assign devices. PR #23 adds the explicit InputUser API alongside this one.

[API reference for InputPlayer](xref:GodotEnhancedInput.InputPlayer).

## Inspector settings

- **AcceptKeyboardMouse**. Whether keyboard and mouse events reach this player.
- **JoypadDevices**. Joypad device indices this player owns. Empty: the player receives the joypads no other player owns. Change it through `EnhancedInput.AssignJoypad` to keep ownership exclusive.
- **AcceptTouch**. Whether touchscreen events reach this player.
- **ReceivesUnownedJoypads**. When on and `InputPlayer.JoypadDevices` is empty, the player receives joypads nobody owns. On for player 0, off for players added later, so an unowned pad never drives several players.
- **AcceptActionEvents**. Whether `InputEventAction` events reach this player.
- **PollInputMap**. When on, InputMap sources also poll `Input.GetActionRawStrength`, so `Input.ActionPress` and InputMap-bound devices drive them even without events. That is Godot's global input state: it ignores this player's device filter and what the GUI accepted. On for player 0, off for players added later; turn it off to read InputMap actions only from the `InputEventAction` events this player receives.
- **RouteGameActionEvents**. When on, an `InputEventAction` whose action name equals the `EnhancedInputAction.Name` of an action in an active context drives that action directly, as injected input.
- **ViewCamera**. Camera used by view-dependent modifiers. When null, the viewport's current 3D camera is used.

## Related guide

[godot integration](../../godot-integration.md)
