# Getting started

> [!NOTE]
> This walkthrough uses the player API on main. For the explicit-user API in PR #23, follow
> [Getting started with InputUser](users-getting-started.md).

Set up Move and Jump in the Godot editor, then read them from GDScript or C#.

## 1. Install the add-on

1. Copy `addons/godot_enhanced_input` into your project.
2. Build the project using Godot's **Build** button or `dotnet build`.
3. Open **Project → Project Settings → Plugins** and enable **Godot Enhanced Input**. This
   registers the `EnhancedInput` autoload.

> [!NOTE]
> Use the .NET edition of Godot and an SDK supported by your project. This applies to GDScript
> projects too, because the add-on is compiled from C#.

## 2. Create actions and bindings

![The Enhanced Input Mappings workspace with actions and their sources](assets/editor/workspace-mappings.png)

In the **FileSystem** dock, right-click and choose **New Resource**. Create two
[EnhancedInputAction](xref:GodotEnhancedInput.EnhancedInputAction) resources:

| File | Id | Value Kind |
|---|---|---|
| `move.tres` | `move` | **Axis2D** |
| `jump.tres` | `jump` | **Digital** |

Create an [EnhancedInputMappingContext](xref:GodotEnhancedInput.EnhancedInputMappingContext),
save it as `gameplay.tres`, and set its `Id` to `gameplay`. In the Inspector, use **Add Mapping**
under `Bindings` for each row. Assign the corresponding action resource, then type the input
path in the `Input` box and press Enter.

| Action | Input path |
|---|---|
| Move | `wasd` |
| Move | `pad:left_stick` |
| Jump | `key:space` |
| Jump | `pad:a` |

> [!TIP]
> Add a radial [DeadzoneModifier](xref:GodotEnhancedInput.DeadzoneModifier) to the stick binding if
> the character drifts when the stick is centered. For keyboard diagonals, add a
> [NormalizeModifier](xref:GodotEnhancedInput.NormalizeModifier) to the Move action with
> `Only If Longer` enabled.

## 3. Activate the context at startup

Create an [EnhancedInputConfig](xref:GodotEnhancedInput.EnhancedInputConfig) and save it as
`game_input.tres`. Add Move and Jump to `Actions`, then add `gameplay.tres` to both `Contexts`
and `Startup Contexts`. In **Project Settings**, assign the configuration to
`enhanced_input/general/config` so the autoload loads it when the game starts.

## 4. Read input

Create a scene with a **Node2D** named **Player** and attach the script for your preferred
language. Add a visible child, such as a **Sprite2D** with a texture, so you can see it move.
In either language, assign `move.tres` and `jump.tres` to the exported **Move** and **Jump**
properties in the Inspector.

# [GDScript](#tab/gdscript)

```gdscript
extends Node2D

@export var move: EnhancedInputAction
@export var jump: EnhancedInputAction

func _physics_process(delta: float) -> void:
    var direction: Vector2 = EnhancedInput.get_vector(move)
    position += direction * 200.0 * delta

    if EnhancedInput.was_pressed_in_physics(jump):
        print("Jump pressed")
```

# [C#](#tab/csharp)

```csharp
using Godot;
using GodotEnhancedInput;

public partial class Player : Node2D
{
    [Export] public EnhancedInputAction Move { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

    public override void _PhysicsProcess(double delta)
    {
        var input = EnhancedInput.DefaultPlayer;
        Vector2 direction = input.ReadVector2(Move);
        Position += direction * 200f * (float)delta;

        if (input.PhysicsFrame.WasPressed(Jump))
        {
            GD.Print("Jump pressed");
        }
    }
}
```

---

Run the scene. WASD or the left stick moves the sprite. Space or the gamepad's A button prints
one message per press. The jump check uses the input edge for the current physics step.

> [!IMPORTANT]
> If input stays idle, check these settings:
>
> - Enable **Godot Enhanced Input** in the project’s **Plugins** tab.
> - Add `gameplay.tres` to `Startup Contexts` in your input configuration.
> - Assign the **Move** and **Jump** action resources on the Player node.

## Next

- [Concepts](concepts.md) explains action values, context priorities, scopes, and input events.
- [Triggers](triggers.md) and [Modifiers](modifiers.md) cover when actions fire and how input values
  change.
- [Rebinding](rebinding.md) and [Prompts and debugging](prompts-and-debugging.md) cover settings
  menus, button prompts, and the debug overlay.
- Explore the generated [EnhancedInput](xref:GodotEnhancedInput.EnhancedInput) and
  [InputPlayer](xref:GodotEnhancedInput.InputPlayer) API pages.
