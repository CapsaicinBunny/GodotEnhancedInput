# Creating users and routing devices

This guide targets [the InputUser preview](users-getting-started.md).

## Create and close a user

Use `InputUserNode` when the scene should own the user's lifetime. When a lobby or
session owns the lifetime, create the user on the host and close it when the session ends.

# [C#](#tab/csharp)

```csharp
var host = EnhancedInput.Instance;
var user = host.CreateUser(InputRoute.ForWindow(GetWindow()), new InputUserOptions
{
    Name = "Local player",
    ProfileId = "local-1",
    Configuration = config,
});

// When the session ends:
user.Close();
```

# [GDScript](#tab/gdscript)

Use an `InputUserNode` when you want to set **Profile Id** and **Configuration** in the Inspector. For a session-owned user, pass a configured `InputUserOptions` resource as the second argument. With the host defaults, create and close it as follows:

```gdscript
var user := EnhancedInput.create_user(EnhancedInput.window_route(get_window()), null)
# When the session ends:
user.close()
```

---

A user has a host-scoped `Id`, an independent context stack and action state, and an
`IsOpen` property. Keep the user or its ID with the game session. Choose a persistent
`ProfileId` for saved settings. Call `Close()` to end the session. It is safe to call
again. Reads on a closed user give neutral results and mutations are rejected.

In GDScript, use `EnhancedInput.create_user(EnhancedInput.window_route(get_window()), null)`
and `user.close()` for the same lifecycle.

## Routes and ownership

| Route | When to use it |
|---|---|
| `InputRoute.ForWindow(window)` | Keyboard, mouse and touch from a particular window. |
| `InputRoute.ForDevices(device)` | An identified device, such as a gamepad assigned in a lobby. |
| `InputRoute.ForDevices(filter)` | A class of devices, such as `DeviceFilter.AnyJoypad`. |
| `InputRoute.Manual()` | Tests or scenes that feed input explicitly. |

Add a device to a window route with `WithDevices(device)`. Limit pointer input to
a UI region with `WithPointerRegion(control)`. Opt into polling Godot's InputMap
with `WithInputMap()` when it is part of the setup. Route builder methods return a
route to pass to `CreateUser` or `SetRoute`.

Exclusive routes reject overlapping claims. Use `TrySetRoute(route, out var conflicts)`
when a device picker needs to explain a conflict. Use `host.GetDeviceUsers(device)`
to inspect claims and `host.TransferDevice(device, user)` for a handoff. For intentional
sharing, opt in with `Shared()` on each participating route.

## Join, disconnect and reconnect

Add `InputJoinAdapter` for press-to-join on an unclaimed joypad. It raises `UserJoined`
with the user and device. `MaxUsers` limits open users created by the adapter.
`ConsumeJoinPress` defaults to true. Turning it off feeds the joining press to the
new user once. The game closes those users when they leave.

Use the user's `DeviceLost`, `DeviceRegained` and `DevicesAvailableChanged` signals,
and `HasDevices`, to update a controller screen. Use the host's device records for
identity and ownership across reconnects. PR #23 supports reconnecting devices routed
to users. The interactive choice for an ambiguous joypad reconnect still has the
player-shaped API. See [what remains in 4e](users-migration.md#work-remaining-in-4e).

## Editor and headless input

For a tool scene, set `OwnHost` on `InputUserNode`. An editor plugin forwarding viewport
events can choose a manual route, disable `ListenToInput`, and call `User.Feed(event)`.
`TickInProcess` lets the node tick its host automatically.

In C# headless tests, construct an `EnhancedInput` host with `TickMode.Manual`, create a
manual user, push the test mapping context, and feed events via `user.Feed(event)`.
Call `host.Tick(delta)` before reading the current action state. When testing a loop
view such as `user.Physics`, call `host.PublishFrames(InputLoop.Physics)` after the
tick to publish that view. Close the user and release the host at teardown.
