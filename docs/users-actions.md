# Reading actions in C# and GDScript

## Values, edges and events

An action resource describes an input. Read it through the user who owns the
gameplay session. In frame callbacks, use `user.Process` or `user.Physics` to match
the loop that is consuming the input.

| Question | C# | GDScript |
|---|---|---|
| What is the current Move vector? | `user.Physics.Read<Vector2>(move)` | `user.physics.get_vector(move)` |
| Did Jump's input become pressed? | `user.Physics.WasPressed(jump)` | `user.physics.was_pressed(jump)` |
| Is the input still held? | `user.Physics.IsInputDown(jump)` | `user.physics.is_input_down(jump)` |
| Did the configured trigger fire? | `user.Physics.WasTriggered(jump)` | `user.physics.was_triggered(jump)` |
| What is the current phase? | `user.Physics.GetPhase(jump)` | `user.physics.get_phase(jump)` |
| Why did input end? | `user.Physics.GetState(jump)` | `user.physics.get_state(jump)` |

A press is an input edge. A trigger event follows the binding and action's trigger
rules, so a hold can trigger later. A canceled action may have lost its device or
context while held. Use the snapshot and event reason to distinguish cancellation
from normal completion. See [triggers](triggers.md) for the trigger rules.

For gameplay that follows configured triggers, use `WasTriggered`. With a half-second
Hold, `WasPressed` is true on the initial edge and `WasTriggered` becomes true once
the hold requirement is met.

Frame views follow the latest publication for their loop. Read `GetState(action)`
to keep the action snapshot from one publication. Edges are accumulated between
publications, so a press between physics steps can still be read at the next step.
Keeping a reference to an `InputFrame` keeps the live view. Keep the `ActionSnapshot`
returned by `GetState(action)` when you need to retain that publication's data.
Buffered queries such as `user.WasTriggeredWithin` and `user.ConsumeTriggered`
operate on the user's activation state shared by both loops.

C# uses `Read<T>(action)` with the action's value type. Use `TryRead<T>(action, out var value)`
when a sample may be absent. Use untyped `Read(action)` for an `ActionValue`. GDScript
has typed methods such as `get_bool`, `get_axis`, `get_vector3`, `get_rotation` and
`get_pose`. Use `has_value` for presence and `get_sample` for structured sample information.
The GDScript API also accepts an action ID or name resolved through the user's configuration
and contexts.

## Subscribe for the life of a scene

In C#, use a scope to tie subscriptions and temporary contexts to a scene node:

# [C#](#tab/csharp)

```csharp
var scope = user.CreateScope(this);
scope.OnTriggered(jump, OnJump);
```

# [GDScript](#tab/gdscript)

```gdscript
var scope := user.create_scope(self)
scope.on_triggered(jump, _on_jump)
```

---

C# event-specific helpers on the user and scope accept either a parameterless callback or a callback receiving `ActionEventArgs`. Use `OnOngoing` during triggers such as a hold in progress. In GDScript, `on_ongoing` takes a parameterless callable, and `on(action, "ongoing", callable)` passes the event dictionary.

For an individual callback, store the subscription returned by `user.OnTriggered(jump, OnJump)`
and dispose it when the listener leaves. In GDScript, connect the `ActionTriggered` signal
forwarded by `InputUserNode` and filter on the action resource. If connecting to `InputUser`
directly, call `set_emit_action_signals(true)` to enable its action signals.

Release a subscription to end that callback. `user.UnbindAll(action)` ends all
subscriptions for that action on the user, including subscriptions held by other scopes.
Release a context handle to end its individual hold. `user.RemoveContext(context)`
ends every hold for that context, and `user.ClearContexts()` ends every active context
on the user. Use the handle or scope when cleanup should affect only your own work.

## Feed input and inject values

Use `user.Feed(event)` to exercise device events and bindings. Use `user.Inject(action, value)`
to supply an action value for one tick. For a continuous synthetic action, pair
`StartInjecting(action, value)` with `StopInjecting(action)`. Keep test ticking on the host
when you need to control which publication observes an event.
