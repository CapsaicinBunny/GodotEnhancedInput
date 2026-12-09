# Migrating from the player API

Phase 3 replaced the public player API with explicit users. Phase 4 kept that API.

## Move gameplay code to users

| Legacy player code | Current user API |
|---|---|
| Default or indexed player lookup | Keep an explicit `InputUser` from `InputUserNode.User` or `host.CreateUser(route)`. |
| Player creation and removal | `host.CreateUser(route, options)` and `user.Close()`. |
| Player device filters, joypad assignment and window attachment | Set the user's `InputRoute`. Use `host.TransferDevice(device, user)` for a handoff. |
| Host press-to-join settings | Use `InputJoinAdapter`, or handle `UnclaimedDeviceUsed` and create users in your lobby. |
| Action-resource shortcuts and player value reads | Use `user.Read<Vector2>(action)` or the corresponding loop view, with edges such as `user.Physics.WasPressed(action)`. |
| GDScript host queries that took a player index | Give the script a user and call `user.was_pressed(action)` or `user.physics.was_pressed(action)`. |
| Standalone input in editor tools | Use `InputUserNode` with `OwnHost`. |
| Prompts and saving profiles | Use `user.Prompts.Text(action)`, `user.Profiles.Save()`. |
| Standalone player tests | Use a manual host and route, feed the user, then tick the host. |

See [routing and lifetime](users-routing.md), [action reads](users-actions.md), and [user features](users-features.md). Regenerate older C# helpers and pass the user explicitly, for example `GameInput.Shared.Gameplay.ReadMove(user)`.
