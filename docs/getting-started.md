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

Attach the script to a **Node2D** with a visible child, such as a Sprite2D with a texture.
Save the C# script as `CharacterInput.cs`. In either language, assign the user
node and the Move and Jump resources in the Inspector.

[!include[Read Move and Jump in C# and GDScript](includes/read-move-and-jump.md)]

Run the scene. WASD or the left stick moves the character. Space or the gamepad
south button prints a message when Jump triggers.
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
> [Track the sample error on GitHub](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/168).

## Next

- [Concepts](concepts.md) — how contexts, the tick, phases and events fit together; ids,
  configurations, evaluation policies, where events came from, scopes
- [Triggers](triggers.md) and [modifiers](modifiers.md) — the full sets
- [Rebinding](rebinding.md), [users and touch](players-and-touch.md),
  [prompts and debugging](prompts-and-debugging.md)
- [Godot integration](godot-integration.md) — InputMap, `InputEventAction`, GUI focus, headless tests
