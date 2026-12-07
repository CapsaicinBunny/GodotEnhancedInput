# Getting started with InputUser

These examples target the explicit-user API in PR #23 at `f2985b7`. Use the
[player setup guide](getting-started.md) for main at `afedfe5`. PR #23 includes both APIs
during the transition. The [migration guide](users-migration.md) tracks the remaining 4e work.

## Set up a scene

1. Install and enable the addon in a Godot .NET project, then create the Move and Jump
   resources and Gameplay mapping context as described in
   [Install and create actions](getting-started.md#1-install-the-add-on).
2. Add an `InputUserNode` to your scene. Leave its **Route** on **Main Window** to
   receive keyboard, mouse and touch from the main window. Assign Gameplay under
   **Contexts**, or assign a configuration that already lists it as a startup context.
3. Give your gameplay script a reference to the node. Assign the Move and Jump action
   resources to the exported fields.

# [C#](#tab/csharp)

```csharp
using Godot;
using GodotEnhancedInput;

public partial class CharacterInput : Node
{
    [Export] public InputUserNode Input { get; set; }
    [Export] public EnhancedInputAction Move { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

    public override void _PhysicsProcess(double delta)
    {
        var frame = Input.User.Physics;
        Vector2 direction = frame.Read<Vector2>(Move);
        bool jumpPressed = frame.WasPressed(Jump);
        // Pass direction and jumpPressed to your character controller.
    }
}
```

# [GDScript](#tab/gdscript)

```gdscript
extends Node

@export var input: InputUserNode
@export var move: EnhancedInputAction
@export var jump: EnhancedInputAction

func _physics_process(_delta: float) -> void:
    var user: InputUser = input.get_user()
    var direction := user.physics.get_vector(move)
    var jump_pressed := user.physics.was_pressed(jump)
    # Pass direction and jump_pressed to your character controller.
```

---

The node creates the user as it enters the tree and closes it on exit. A window route
alone covers keyboard, mouse and touch. To include a gamepad, add it to the user's route
or give the pad its own user. See [device routing](users-routing.md).

## Add a menu context

Keep a context handle while a menu is open. This example gives the menu a higher
priority than Gameplay and ignores the press that opened it if the key is still held:

# [C#](#tab/csharp)

```csharp
var menu = user.PushContext(menuContext, priority: 100,
    options: new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
// When the menu closes:
menu.Dispose();
```

# [GDScript](#tab/gdscript)

```gdscript
var menu := user.push_context_at(menu_context, 100, {
    "ignore_held_sources_until_released": true,
})
# When the menu closes:
menu.release()
```

---

Set the menu context to block lower contexts when it should cut off gameplay input.
Read more about [binding contexts](concepts.md#binding-contexts) and
[action phases and events](users-actions.md).
