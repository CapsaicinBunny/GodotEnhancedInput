---
uid: GodotEnhancedInput.EnhancedInput
summary: The Godot autoload that routes input and advances the addon runtime.
---

**EnhancedInput** is the project-level host. The editor plugin registers the
`EnhancedInput` autoload. The host receives Godot input, tracks devices, routes
events to users and publishes their frame views. Game code reads actions from an
`InputUser` or its process and physics frames.

An open user belongs to one host. It loads the configuration supplied in its
options, or the host's current configuration. It activates startup contexts by
default. Changing the host configuration later leaves existing users on their
own configuration. A route conflict fails before the host creates a user, and
only users on the main host can opt into mirroring actions to Godot's InputMap.

## Create a user

Use `InputUserNode` for a scene-owned user. For a session-owned user, create it
on the host, push its mapping context and close it when the session ends. The
window route covers keyboard, mouse and touch. See
[device routing](users-routing.md) for gamepads and device handoffs.

# [C#](#tab/csharp)

```csharp
var user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));
var gameplayContext = user.PushContext(gameplay);
// Keep both handles for the session. At teardown:
gameplayContext.Release();
user.Close();
```

# [GDScript](#tab/gdscript)

```gdscript
var user: InputUser = EnhancedInput.create_user(EnhancedInput.window_route(get_window()), null)
if user != null:
    var gameplay_context: ContextHandle = user.push_context(gameplay)
    # Keep both handles for the session. At teardown:
    gameplay_context.release()
    user.close()
```

***

## Ticking and device lifetime

The autoload ordinarily ticks the runtime for the scene. Configure the host's
tick mode when controlling evaluation yourself. A manual
C# host ticks all its users together, and `PublishFrames` publishes the chosen
loop view. A direct user read and a loop view can therefore observe different
points in a manually driven test. See [headless input](users-routing.md#editor-and-headless-input).

The host emits `UserCreated` after the configuration is loaded and `UserClosed`
after the user's own `Closed` signal. These signal names are the same in C# and GDScript. Use the
user's availability signals to refresh controls during device reassignment.
Create a fresh user when a closed session resumes.

## Where to put input code

| Task | Where to start |
|---|---|
| Set up actions, bindings and startup contexts | [Getting started](getting-started.md) |
| Read action values, edges and trigger events | [Action reads and signals](users-actions.md) |
| Choose a tick mode or integrate with Godot's InputMap | [Godot integration](godot-integration.md) |
| Assign devices, handle joins and follow reconnects | [User routing](users-routing.md) |
| Update callers for the user API | [Migration guide](users-migration.md) |

The reference below is generated from the assembly used to build the site. It
lists members available in that build.
