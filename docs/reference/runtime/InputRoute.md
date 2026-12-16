# InputRoute

A route tells the host which window and devices supply input to a user, or whether
the user receives input directly from code. Exclusive claims reject conflicts.
Every route claiming a shared window or device must opt in to sharing.

[Generated API reference](xref:GodotEnhancedInput.InputRoute).

## Example

Assign the same window and the selected gamepad record to one user. The window provides keyboard, mouse and touch inputs while the record adds the gamepad.

# [C#](#tab/csharp)

```csharp
var host = EnhancedInput.Instance;
var route = InputRoute.ForWindow(GetWindow()).WithDevices(pad);
var user = host.CreateUser(route);
```

# [GDScript](#tab/gdscript)

```gdscript
var host = EnhancedInput
var route: InputRoute = host.window_route(get_window()).with_devices([pad])
var user: InputUser = host.create_user(route, null)
```

---

## Related guide

[godot integration](../../godot-integration.md)
