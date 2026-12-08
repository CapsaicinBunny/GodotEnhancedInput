# ContextHandle

One hold on an active context (api-proposal.md §2.3), made by `InputUser.PushContext`. The context stays active until every hold on it is released. `ContextHandle.Release` releases this hold, once; releasing it again, or after the context was removed another way, does nothing. Disposing it in C# releases it too, so `using` works. Dropping it does not release it: a context pushed for the user's whole life can ignore its handle. It keeps no state the user needs.

[API reference for ContextHandle](xref:GodotEnhancedInput.ContextHandle).

## Related guide

[godot integration](../../godot-integration.md)
