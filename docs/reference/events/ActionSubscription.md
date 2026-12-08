# ActionSubscription

A callback for some events of one action (api-proposal.md §2.3), made by `InputUser.On` and the like. `ActionSubscription.Release` ends it, once; releasing it again does nothing. Disposing it in C# releases it too, so `using` works. Dropping every reference to it does not end it: the callback stays until it is released, its scope ends or its user closes. It keeps no state the user needs.

PR #23 exposes this as a top-level API type. In the player API on main, the subscription
type belongs to `InputPlayer`. In either build, see the respective type's event registration method.

## Related guide

[concepts](../../concepts.md) · [graph workspace](../editor/graph.md)
