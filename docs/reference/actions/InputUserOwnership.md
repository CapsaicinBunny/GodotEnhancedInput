# InputUserOwnership

Use explicit ownership to keep one structured input source in control of an
action. For example, a drawing tool can keep the pen binding the player chose
even when another pointing device moves. Set the action's
[`BindingOwnership`](xref:GodotEnhancedInput.BindingOwnership) policy to
**Explicit**.

| Operation | C# | GDScript |
|---|---|---|
| Select a binding | `SelectBinding(action, address)` | `select_binding(action, context, binding_id)` |
| Select script injection | `SelectInjection(action)` | `select_injection(action)` |
| Remove the selection | `Clear(action)` | `clear(action)` |
| Inspect the selection | `Get(action)` | `get_owner(action)` |

A [`BindingAddress`](xref:GodotEnhancedInput.BindingAddress) identifies one
binding by its context and ID. The owner can wait while that binding is
unavailable, leaving the action without a sample until the binding becomes
effective again. Select the owner again when setting up a replay. C# reports
the selection as an [`ExplicitOwner`](xref:GodotEnhancedInput.ExplicitOwner)
with an [`ExplicitOwnerKind`](xref:GodotEnhancedInput.ExplicitOwnerKind).
GDScript reports the kind, context, and binding ID in a dictionary.

[Generated API reference](xref:GodotEnhancedInput.InputUserOwnership) ·
[Structured value ownership](../../structured-values.md)
