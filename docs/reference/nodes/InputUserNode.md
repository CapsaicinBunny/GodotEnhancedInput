# InputUserNode

![Godot Inspector showing the InputUserNode settings](../../assets/editor/InputUserNode.png)

An optional adapter (api-proposal.md §6): a node that creates an `InputUser` when it enters the tree and closes it when it leaves. A single-player game puts one in its main scene and reads `InputUserNode.User`; the action signals of the user are forwarded by the node. It does what `EnhancedInput.Instance.CreateUser(route)` and `InputUser.Close` do; only the **Single Player** route's pads, which yield to every other route, have no public `InputRoute` builder.

Enable **Own Host** to run an editor or tool input host. For a plugin that forwards viewport input, see [Editor and headless input](../../users-routing.md#editor-and-headless-input).

[Generated API reference](xref:GodotEnhancedInput.InputUserNode).

## Inspector settings

- **Route**. Where the user's events come from (read when the node enters the tree). Each value is a setup preset:
  - **Single Player** (default): the game window's keyboard, mouse, touch and pen, plus every pad that no other route claims or selects (the **Devices** filter, Any Joypad by default). Its pads yield to every other route, Unclaimed Joypads and Any Joypad nodes included, so it never conflicts with a player node or takes its pads. A node saved before this preset existed with the old default (Main Window) stored no route and loads as Single Player: set **Main Window** on it to keep a window-only user.
  - **Main Window**: the game window only, no pads.
  - **Parent Window**: the window the node is in, for a tool or a window of its own.
  - **Devices**: only the devices **Devices** selects. For local multiplayer, one node per player with Unclaimed Joypads, or assign each player's devices in code (`user.SetRoute`).
  - **Manual**: nothing from Godot, for AI, tests and replays (`user.Feed`, `user.Inject`, recordings).
- **Devices**. The devices of a **Devices** route, and the pads a **Single Player** route adds to its window.
- **Shared**. Whether the route is shared with other shared routes (`InputRoute.Shared`).
- **Configuration**. The configuration the user loads (null: its host's). Its startup contexts are pushed.
- **Contexts**. Contexts pushed on the user when it is created, after the configuration's startup contexts.
- **ProfileId**. The profile the user's rebinds are saved under (empty: one made from its id, which does not last).
- **OwnHost**. Run a host of its own instead of using `EnhancedInput.Instance` (read when the node enters the tree).
- **TickInProcess**. With `InputUserNode.OwnHost`: tick the host in `_Process` (default). Off: call `EnhancedInput.Tick` yourself.
- **ListenToInput**. With `InputUserNode.OwnHost`: give the host the events this node receives. Editor plugins feed events instead.

## Example

Add an **InputUserNode** named **LocalInput** under your gameplay
node. Leave **Route** as **Single Player** and add the Gameplay context under
**Contexts**. Assign **LocalInput** and the Jump action resource to the exported
fields in either script. Both scripts print once for a Jump press in the
physics loop. Removing **LocalInput** closes its user.

# [C#](#tab/csharp)

```csharp
using Godot;
using GodotEnhancedInput;

public partial class GameplayInput : Node
{
    [Export] public InputUserNode LocalInput { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

    public override void _PhysicsProcess(double delta)
    {
        var user = LocalInput.User;
        if (user != null && user.Physics.WasTriggered(Jump))
            GD.Print("Jump triggered");
    }
}
```

# [GDScript](#tab/gdscript)

```gdscript
extends Node

@export var local_input: InputUserNode
@export var jump: EnhancedInputAction

func _physics_process(_delta: float) -> void:
    var user: InputUser = local_input.get_user()
    if user != null and user.physics.was_triggered(jump):
        print("Jump triggered")
```

---

## Related guide

[godot integration](../../godot-integration.md)
