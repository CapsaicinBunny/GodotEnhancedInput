# InputRouteConflict

When routes overlap, show the conflict in the controller or window picker and
keep the current assignment. Route changes are transactional. In C#,
`TrySetRoute(route, out var conflicts)` reports why a route change was refused.
`SetRoute` and `CreateUser` expose the details through
[`InputRouteConflictException`](xref:GodotEnhancedInput.InputRouteConflictException).
In GDScript, `try_set_route(route)` returns the conflict array, which is empty
on success.

| Reason | How to resolve it |
|---|---|
| `ClaimedExclusively` | Assign a different device or transfer the claim to its intended user. |
| `NotShared` | Use a shared route on every user that should receive the same window or device. |
| `FiltersOverlap` | Choose narrower filters or assign specific devices. |
| `InputMapPolled` | Designate one route to poll the Godot InputMap. |

The conflict gives the holder and the affected device, window, or filter.
A picker can call `ToString()` in C# or `get_message()` in GDScript for a
displayable description.

[Generated API reference](xref:GodotEnhancedInput.InputRouteConflict) ·
[Reason enum](xref:GodotEnhancedInput.InputRouteConflictReason)
