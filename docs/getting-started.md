# Getting started

Set up Move and Jump in the Godot editor, then read them from GDScript or C#.

## 1. Install the add-on

1. Copy `addons/godot_enhanced_input` into your project.
2. Build the project using Godot's **Build** button or `dotnet build`.
3. Open **Project → Project Settings → Plugins** and enable **Godot Enhanced Input**. This
   registers the `EnhancedInput` autoload.

> [!NOTE]
> Alpha 6 requires Godot 4.8 or later (.NET edition) and the .NET 10 SDK. This applies to GDScript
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

Add an [InputUserNode](xref:GodotEnhancedInput.InputUserNode) to the scene. Leave its **Route** on **Single Player**: keyboard, mouse and touch of the game window plus any connected gamepad. Assign `gameplay.tres` under **Contexts**, or supply a configuration with Gameplay in **Startup Contexts**. For several players or windows, see [device routing](users-routing.md).

## 4. Read input

Attach a script to the character and assign the user node and the Move and Jump resources in the Inspector.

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
        bool jump = frame.WasTriggered(Jump);   // honours Jump's triggers (a Hold, a Tap…)
        // Pass direction and jump to your character controller.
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
    var direction := user.physics.get_vector2(move)
    var jump_triggered := user.physics.was_triggered(jump)  # honours Jump's triggers
    # Pass direction and jump_triggered to your character controller.
```

---

See [Getting started with InputUser](users-getting-started.md) for context priorities and menu input.

## Run a sample

Open one of these scenes from the repository and press **F6** in Godot.

| Scene | What to try |
|---|---|
| `samples/platformer_cs/platformer.tscn` or `samples/platformer_gd/platformer.tscn` | Play the same platformer in C# or GDScript. Try a buffered jump, tap and hold actions, and the pause context. |
| `samples/couch_coop/couch_coop.tscn` | Join on a gamepad, ready up in a per-player menu, and disconnect and reconnect a pad. |
| `samples/controls_menu_gd/controls_demo.tscn` | Capture a binding, resolve a conflict, undo or apply the change, and load the profile again. |
| `samples/touch_kart/touch_kart.tscn` | Steer with the virtual joystick, press the virtual button, and try rumble on supported hardware. |
| `samples/brawler_replay/brawler.tscn` | Try a custom mash trigger, then record and replay the input session. |

> [!NOTE]
> Godot 4.8 reports GDScript type-inference errors for `running` and `slot` in
> `samples/controls_menu_gd/controls_menu.gd` on this alpha 6 revision. See
> [Rebinding](rebinding.md) for the controls-screen workflow and API.

## Next

- [Concepts](concepts.md) — how contexts, the tick, phases and events fit together; ids,
  configurations, evaluation policies, where events came from, scopes
- [Triggers](triggers.md) and [modifiers](modifiers.md) — the full sets
- [Rebinding](rebinding.md), [users and touch](players-and-touch.md),
  [prompts and debugging](prompts-and-debugging.md)
- [Godot integration](godot-integration.md) — InputMap, `InputEventAction`, GUI focus, headless tests
