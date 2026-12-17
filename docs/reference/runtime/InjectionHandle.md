# InjectionHandle

Use `InputUser.BeginInjection` / `user.begin_injection` to give an action a value
on every tick. Keep the returned handle for as long as the system supplying
the value is active. [Continuous injection](../../users-actions.md#continuous-injection)
shows an example in both languages.

| Task | C# | GDScript |
|---|---|---|
| Change the value for a later tick | `Update(value)` | `update(value)` |
| Let the action release | `Release()` | `release()` |
| Cut off the contribution | `Cancel(reason)` | `cancel()` or `cancel_with_reason(reason)` |
| Check that the handle still contributes | `IsActive` | `is_active()` |

When more than one system injects into the same action, the strongest numeric value
or most recently updated actuated structured sample wins. Ending one handle removes
its contribution. Clearing input or closing the user ends every handle. Disposing
the C# handle releases it. Keep a handle and release it explicitly in GDScript, or
make it through an input scope that releases it with its owner.

[API reference for InjectionHandle](xref:GodotEnhancedInput.InjectionHandle).
