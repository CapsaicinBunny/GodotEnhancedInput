# Reading actions in C# and GDScript

This guide targets [the InputUser preview](users-getting-started.md).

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

Frame views follow the latest publication for their loop. Read `GetState(action)`
to keep the action snapshot from one publication. Edges are accumulated between
publications, so a press between physics steps can still be read at the next step.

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
scope.On(jump, ActionEvents.Triggered, args => OnJump());
```

# [GDScript](#tab/gdscript)

```gdscript
var scope := user.create_scope(self)
scope.on_triggered(jump, _on_jump)
```

---

For an individual callback, store the subscription returned by `user.OnTriggered(jump, OnJump)`
and dispose it when the listener leaves. In GDScript, connect the `ActionTriggered` signal
forwarded by `InputUserNode` and filter on the action resource. If connecting to `InputUser`
directly, call `set_emit_action_signals(true)` to enable its action signals.

## Feed input and inject values

Use `user.Feed(event)` to exercise device events and bindings. Use `user.Inject(action, value)`
to supply an action value for one tick. For a continuous synthetic action, pair
`StartInjecting(action, value)` with `StopInjecting(action)`. Keep test ticking on the host
when you need to control which publication observes an event.
