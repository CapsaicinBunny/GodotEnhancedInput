# GDScript

The plugin is written in C#, and GDScript can use it through snake_case methods on the `EnhancedInput`
autoload. Actions are given by id or name (or as the resource); they are looked up among the player's
active mapping contexts and its config. Each method reads player 0 and has a `_for` variant taking the player
index (GDScript cannot use C# overloads or default arguments).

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

Every method that reads a player has a `_for` variant taking the player index as its last argument
(`was_pressed_for("jump", 1)`, `get_prompt_for("jump", 1)`). The players' signals
(`ActionTriggered` and the others) can be connected from GDScript as usual, and every other public member is
callable on the player nodes under its C# name.

## Users (phase 3, in progress)

The user API that replaces player indices is landing step by step (docs/api-proposal.md §5). So far a host makes
users with a route, and a user can be fed, named, re-routed and closed. A route takes a window's keyboard, mouse,
touch, pen and action events, joypads and backend devices named explicitly, or the devices a filter selects:

```gdscript
var pad: InputDeviceInfo = EnhancedInput.get_devices().filter(func(d): return d.is_joypad())[0]
var user: InputUser = EnhancedInput.create_user(EnhancedInput.device_route([pad]), null)   # null when the route conflicts
var window_user: InputUser = EnhancedInput.create_user(EnhancedInput.window_route(get_window()), null)
var bot: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route(), null)      # receives only what it is fed
user.Closed.connect(_on_user_closed)
user.RouteChanged.connect(_on_route_changed)
if not user.set_route(user.get_route().with_devices([other_pad])):   # false, with an error, on a conflict
    pass
EnhancedInput.transfer_device(other_pad, bot)   # false: a manual route takes no devices
user.close()                # idempotent; the handle stays readable: is_open() is false, get_id() is kept
```

Read and change these objects through the methods below. Godot also lets a script write a C# property or field
by name (`device.Index = 7`); that is not supported and can break the host's bookkeeping.

A pad or backend device that no route claims or selects raises the host's `UnclaimedDeviceUsed(device, event)`
when it is used (the event is null for a backend device); that event reaches no user, and a handler that creates a
user for the device may `feed` it to that user once. Split screen: two users share one window
(`window_route(w).shared().with_pointer_region(left)` and `…(right)`), and a press stays with the user whose region
it started in.

Claims are exclusive unless every route claiming the same window or device is `shared()`. A conflict creates no
user and changes no route; `try_set_route(route)` returns the conflicts instead (empty on success). A user that
loses a window or a device has what it held there end as cut off, never released. Until the player API is retired,
the host's players keep receiving as before: routes exclude other users, not players.

| Method | Returns |
|---|---|
| `create_user(route, options)`, `get_users()`, `get_device_users(device)`, `transfer_device(device, user)` | on the host: a new user (null on a conflict), the open users, the users a device reaches, whether the device moved |
| `manual_route()`, `window_route(window)`, `device_route(devices_or_filter)` | on the host: routes. `device_route` takes an array of devices or a filter name: `"any_joypad"`, `"unclaimed_joypads"`, `"any_xr"`, `"any_backend_device"` |
| `get_devices()`, `get_device(id)` | on the host: the known devices, one by its id |
| `is_open()`, `get_id()`, `get_name()`, `set_name(name)`, `get_host()`, `get_route()`, `set_route(route)`, `try_set_route(route)`, `has_devices()`, `feed(event)`, `close()` | on a user; signals `Closed`, `RouteChanged`, `DeviceLost`, `DeviceRegained`, `DevicesAvailableChanged` |
| `with_devices(devices)`, `without_devices(devices)`, `replace(from, to)`, `shared()`, `with_pointer_region(control)`, `with_input_map()`, `is_manual()`, `is_shared()`, `get_window()`, `get_devices()`, `get_filter()`, `get_pointer_region()`, `polls_input_map()` | on a route (each change returns a new route) |
| `get_id()`, `get_kind()`, `is_joypad()`, `get_index()`, `get_name()`, `get_display_name()`, `get_guid()`, `get_serial()`, `get_device_type()`, `get_role()`, `is_device_connected()` | on a device (`is_connected` is Godot's signal query, hence `is_device_connected`) |
| `get_reason()`, `get_holder()`, `get_device()`, `get_window()`, `get_filter()`, `get_message()` | on a route conflict |

GDScript gets no default arguments from C#, so `create_user` takes both, `null` for no options.
