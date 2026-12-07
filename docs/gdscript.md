# GDScript

> [!NOTE]
> This page covers the player facade on main. For PR #23, see
> [Reading actions in C# and GDScript](users-actions.md).

The plugin is written in C#, and GDScript can use it through snake_case methods on the `EnhancedInput`
autoload. Actions are given by id or name (or as the resource); they are looked up among the player's
active mapping contexts and its config. Each method reads player 0 and has a `_for` variant taking the player
index (GDScript cannot use C# overloads or default arguments).

# [C#](#tab/csharp)

```csharp
public override void _PhysicsProcess(double delta)
{
    var player = EnhancedInput.DefaultPlayer;
    Velocity = new Vector3(player.ReadVector2(Move).X * Speed, Velocity.Y, Velocity.Z);
    if (IsOnFloor() && player.ConsumeTriggered(Jump, 0.15))
        Velocity = new Vector3(Velocity.X, JumpSpeed, Velocity.Z);
    if (player.PhysicsFrame.WasPressed(DashAction))
        Dash();
}

public override void _Ready() => EnhancedInput.DefaultPlayer.AddContext(Gameplay);
```

# [GDScript](#tab/gdscript)

```gdscript
func _physics_process(delta):
    var move: Vector2 = EnhancedInput.get_vector("move")
    velocity.x = move.x * speed
    if is_on_floor() and EnhancedInput.consume_triggered("jump", 0.15):   # jump buffering
        velocity.y = jump_speed
    if EnhancedInput.was_pressed_in_physics("dash"):
        dash()

func _ready():
    EnhancedInput.activate_context("gameplay")
```

---

| Method | Returns |
|---|---|
| `is_triggered(action)` | held / triggered now |
| `was_pressed(action)`, `was_released(action)` | the input went down / was let go this frame, whatever the triggers |
| `was_triggered(action)`, `was_started(action)`, `was_completed(action)` | the triggers' lifecycle this frame (a Pressed trigger completes while the key is held) |
| `was_pressed_in_physics(action)`, `was_released_in_physics(action)` | input edges since the previous physics step |
| `get_axis(action)`, `get_vector(action)`, `get_vector3(action)`, `get_rotation(action)` | values |
| `get_int`, `get_option`, `get_option_id`, `get_pose` (Transform3D), `get_pose_data`, `get_pose2d` (Transform2D), `get_pose2d_data`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton`, `get_joint(action, name)`, `get_custom`, `is_present`, `is_value_valid` | [structured values](structured-values.md); the `_data`, ray, touch and pen getters return dictionaries with `present`, `valid`, `actuated`, `flags` and `timestamp`. Asking an action for a kind it does not hold (`get_ray` on a button) logs an error and returns an absent value: `present` and `valid` are false |
| `consume_triggered(action, within_seconds)` | input buffering, once per press |
| `activate_context(context)`, `deactivate_context(context)` | by id, name or resource |
| `get_prompt(action)` | "Space / A" for the current device |
| `find_action(id)`, `get_player(index)` | the resource, the player node |
| `set_layout(id)`, `get_layout()` (each also `_for(…, player)`) | switch to a [binding layout](layouts.md) by id or name (`""`: the base bindings); false when there is none |

Use a `_for` variant where available to pass the player index as its last argument
(`was_pressed_for("jump", 1)`, `get_prompt_for("jump", 1)`). Connect the player nodes'
Godot signals, such as `ActionTriggered`, from GDScript.
