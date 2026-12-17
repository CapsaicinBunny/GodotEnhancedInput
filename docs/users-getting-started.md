# Getting started with InputUser

## Set up a scene

1. Install and enable the addon in a Godot .NET project, then create the Move and Jump
   resources and Gameplay mapping context as described in
   [Install and create actions](getting-started.md#1-install-the-add-on).
2. Add an `InputUserNode` to your scene. Leave its **Route** on **Single Player** to
   receive keyboard, mouse and touch from the main window, and any gamepad. Assign Gameplay under
   **Contexts**, or assign a configuration that already lists it as a startup context.
3. Attach the gameplay script to a Node2D with a visible child so you can see its position
   change. Assign the user node and both actions to the exported fields.

[!include[Read Move and Jump in C# and GDScript](includes/read-move-and-jump.md)]
The node creates the user as it enters the tree and closes it on exit. A window route
alone covers keyboard, mouse and touch. To include a gamepad, add it to the user's route
or give the pad its own user. See [device routing](users-routing.md).

## Tie input to a node

Subscribe and hold contexts through a scope owned by the node that needs them. The scope releases everything it holds
when the node leaves the tree, so a freed character never leaves callbacks or contexts behind:

# [C#](#tab/csharp)

```csharp
public override void _Ready()
{
    var scope = user.CreateScope(this);
    scope.OnTriggered(jump, Jump);
    scope.PushContext(onFoot);
}
```

# [GDScript](#tab/gdscript)

```gdscript
func _ready() -> void:
    var scope: InputScope = user.create_scope(self)
    scope.on_triggered(jump, _jump)
    scope.push_context(on_foot)
```

---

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
var menu: ContextHandle = user.push_context_at(menu_context, 100, {
    "ignore_held_sources_until_released": true,
})
# When the menu closes:
menu.release()
```

---

Set the menu context to block lower contexts when it should cut off gameplay input.
Read more about [binding contexts](concepts.md#binding-contexts) and
[action phases and events](users-actions.md).
