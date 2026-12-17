# VirtualControlHandle

Use `InputUser.HoldVirtualControl` / `user.hold_virtual_control` to hold a named
virtual control for one user. For example, bind a Digital Jump action to
`virtual:touch_jump` and have each on-screen button hold that name independently.

| Task | C# | GDScript |
|---|---|---|
| Change this hold's value | `SetValue(value)` | `set_value(value)` |
| Let go | `Release()` | `release()` |
| Cut off this hold | `Cancel(reason)` | `cancel()` or `cancel_with_reason(reason)` |
| Check that the hold still contributes | `IsActive` | `is_active()` |

When several holds share a name, the user sees the value with the greatest length.
Releasing one button leaves the other holds active. Canceling the entire control
from the user, clearing input, or closing the user ends every hold on that control.

See [on-screen controls](../../players-and-touch.md#on-screen-controls) and the
[API reference for VirtualControlHandle](xref:GodotEnhancedInput.VirtualControlHandle).
