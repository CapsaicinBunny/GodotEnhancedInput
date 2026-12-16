# InputRoute

A route tells the preview host which window, devices, or manually fed events belong to a user. Exclusive claims reject conflicts; explicitly shared routes can receive the same supported sources.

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
