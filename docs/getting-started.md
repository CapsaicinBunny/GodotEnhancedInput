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

    private InputUser _user;

    public override void _Ready()
    {
        // A user for the game window's keyboard, mouse and touch.
        _user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));
        // Everything added to the scope is released when this node leaves the tree.
        var input = _user.CreateScope(this);
        input.PushContext(Gameplay);
        input.OnTriggered(Jump, DoJump);
    }

    public override void _ExitTree() => _user.Close();

    public override void _PhysicsProcess(double delta)
    {
        Vector2 move = _user.Physics.Read<Vector2>(Move);   // up is −Y, like Input.GetVector
        Vector2 look = _user.Physics.Read<Vector2>(Look);
        if (_user.Physics.WasPressed(Jump)) { /* … polling works too */ }
    }

```gdscript
extends Node2D

Every read goes through a user; for local multiplayer, make one per player with its own route
([users](players-and-touch.md#users)). The autoload ticks once per frame before physics and process, so
both see the same input; `user.Physics` is the physics loop's view of it (a press is seen once per step).

func _physics_process(delta: float) -> void:
    var direction: Vector2 = EnhancedInput.get_vector(move)
    position += direction * 200.0 * delta

```csharp
var jump = EnhancedInputAction.Button("jump");
var move = EnhancedInputAction.Axis2D("move");
var fire = EnhancedInputAction.Button("fire");

var gameplay = EnhancedInputMappingContext.Create("gameplay")
    .Bind(move, "wasd", "pad:left_stick")
    .Bind(jump, "key:space", "pad:a");
gameplay.Add(fire, "mouse:left").Pressed();
gameplay.Add(fire, "pad:rt").Hold(0.4f);

user.PushContext(gameplay);
```

Source paths are listed in [sources and devices](sources-and-devices.md).

### Or one configuration for the whole game

*New Resource…* → `EnhancedInputConfig` (`game_input.tres`): list the actions, the contexts, the
contexts active from the start, the control schemes (`InputMode`s), default settings, haptic effects
and touch layouts. Set it on the autoload's *Configuration* and every user it makes is set up with it; switch
contexts by id or name:

```csharp
var vehicle = user.PushContext("vehicle");   // a hold: vehicle.Release() ends it
```

## 5. Add a menu on top

public partial class Player : Node2D
{
    [Export] public EnhancedInputAction Move { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

```csharp
_menuInput = _user.PushContext(Menu, priority: 100,
    new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
// …
_menuInput.Release();   // back to gameplay
```

---

```csharp
_hint.Text = $"Press {_user.Prompts.Text(Jump)} to jump";   // "Space", or "A" once a pad is used
_user.Prompts.InputDeviceChanged += (kind, pad) => _hint.Text = $"Press {_user.Prompts.Text(Jump)} to jump";
```

> [!IMPORTANT]
> If input stays idle, check these settings:
>
> - Enable **Godot Enhanced Input** in the project’s **Plugins** tab.
> - Add `gameplay.tres` to `Startup Contexts` in your input configuration.
> - Assign the **Move** and **Jump** action resources on the Player node.

## Next

- [Concepts](concepts.md) — how contexts, the tick, phases and events fit together; ids,
  configurations, evaluation policies, where events came from, scopes
- [Triggers](triggers.md) and [modifiers](modifiers.md) — the full sets
- [Rebinding](rebinding.md), [users and touch](players-and-touch.md),
  [prompts and debugging](prompts-and-debugging.md)
- [Godot integration](godot-integration.md) — InputMap, `InputEventAction`, GUI focus, headless tests
- The demo: `addons/godot_enhanced_input_demo/demo.tscn`
