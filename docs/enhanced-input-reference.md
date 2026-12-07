---
uid: GodotEnhancedInput.EnhancedInput
summary: The Godot autoload that routes input and advances the addon runtime.
---

**EnhancedInput** is the project-level host. Enabling the addon registers the
autoload. It receives Godot input, tracks devices and ticks the runtime. Keep
actions and mappings in resources, and read input from the consumer that owns
them.

## Read input on main

Assign a configuration with a Gameplay startup context. The example reads the
Move and Jump actions during a physics callback. Both snippets assume the
script has references to the Move and Jump action resources. See
[Getting started](getting-started.md#4-read-input) for the full scripts.

# [C#](#tab/csharp)

```csharp
public override void _PhysicsProcess(double delta)
{
    var player = EnhancedInput.DefaultPlayer;
    Vector2 direction = player.ReadVector2(Move);
    bool jumpPressed = player.PhysicsFrame.WasPressed(Jump);
}
```

# [GDScript](#tab/gdscript)

```gdscript
func _physics_process(_delta: float) -> void:
    var direction := EnhancedInput.get_vector(move)
    var jump_pressed := EnhancedInput.was_pressed_in_physics(jump)
```

***

## Create a user in the PR #23 preview

Use `InputUserNode` for a scene-owned user. For a session-owned user, create it
on the host, push its mapping context and close it when the session ends. The
window route covers keyboard, mouse and touch. See
[device routing](users-routing.md) for gamepads and device handoffs.

# [C#](#tab/csharp)

```csharp
var user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));
user.PushContext(gameplay);
// At session teardown:
user.Close();
```

# [GDScript](#tab/gdscript)

```gdscript
var user := EnhancedInput.create_user(EnhancedInput.window_route(get_window()), null)
user.push_context(gameplay)
# At session teardown:
user.close()
```

***

## Ticking and device lifetime

The autoload ordinarily ticks the runtime for the scene. Configure the host's
tick mode when controlling evaluation yourself. On the user API, a manual
C# host ticks all its users together, and `PublishFrames` publishes the chosen
loop view. A direct user read and a loop view can therefore observe different
points in a manually driven test. See [headless input](users-routing.md#editor-and-headless-input).

Handle device reassignment on the host and update the controls screen using the
user's availability signals. When the user closes, release gameplay references
to it and create a new user when the session resumes.

## Where to put input code

| Task | Where to start |
|---|---|
| Set up actions, bindings and startup contexts | [Getting started](getting-started.md) |
| Read action values, edges and trigger events | [Action reads and signals](users-actions.md) for the preview, or [the GDScript facade](gdscript.md) on main |
| Choose a tick mode or integrate with Godot's InputMap | [Godot integration](godot-integration.md) |
| Assign devices, handle joins and follow reconnects | [User routing](users-routing.md) for the preview, or [local players](players-and-touch.md) on main |
| Update callers for the user API | [Migration guide](users-migration.md) |

The reference below is generated from the assembly used to build the site. It
lists members available in that build.
