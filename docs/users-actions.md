# Reading actions in C# and GDScript

## Values, edges and events

An action resource describes an input. Read it through the user who owns the
gameplay session. In frame callbacks, use `user.Process` or `user.Physics` to match
the loop that is consuming the input.

| Question | C# | GDScript |
|---|---|---|
| What is the current Move vector? | `user.Physics.Read<Vector2>(move)` | `user.physics.get_vector2(move)` |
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
Buffered queries such as `user.HasBufferedTrigger` and `user.TryConsumeBufferedTrigger`
operate on the user's activation state shared by both loops. A frame has them too, as of its publication:
`user.Physics.TryConsumeBufferedTrigger(jump, 0.15)` in `_PhysicsProcess` uses only an activation that frame has published,
measured from the publication's input time, so a press made after it is left for the next step. Consuming through
either loop's frame or through the user uses the activation up for all of them.

C# uses `Read<T>(action)` with the action's value type. Use `TryRead<T>(action, out var value)`
when a sample may be absent. Use untyped `Read(action)` for an `ActionValue`. GDScript
has typed methods such as `get_bool`, `get_float`, `get_vector3`, `get_rotation` and
`get_pose`. Use `has_value` for presence and `get_sample` for structured sample information.
The GDScript API also accepts an action ID or name resolved through the user's configuration
and contexts.

### When a read has no usable value

A read always returns something; these are the cases, and what `TryRead(action, out value, out status)` (on a user or a
frame) says for each:

| Case | Value read | `TryRead` | `ReadStatus` |
|---|---|---|---|
| A value, including a neutral one (an idle stick reads zero, a released button `false`) | the value | true | `Value` |
| A closed user, or an action the user has no state for (not in its contexts) | the kind's neutral value | false | `NoState` |
| A structured, option or custom value that is not there (no pose tracked, no contact, no option chosen, no payload) | the absent value | false | `Absent` |
| A structured value that is there but not usable (present, with nothing readable in it) | the absent value | false | `Invalid` |
| A type the action's kind does not read as (a button as a `Vector2`) | default (`Read<T>` throws) | false | `Incompatible` |
| A type actions are not read as at all | default (`Read<T>` throws) | false | `NotSupported` |

`TryRead<T>(action, out value)` is the same without the status. Neither allocates for value types. In GDScript, the
typed getters report a wrong type as an error and return the neutral value; `has_value` and `get_sample` (with its
`present` and `valid` flags) tell the other cases apart.

## Subscribe for the life of a scene

In C#, use a scope to tie subscriptions and temporary contexts to a scene node:

# [C#](#tab/csharp)

```csharp
var scope = user.CreateScope(this);
scope.OnTriggered(jump, OnJump);
```

# [GDScript](#tab/gdscript)

```gdscript
var scope: InputScope = user.create_scope(self)
scope.on_triggered(jump, _on_jump)
```

---

C# event-specific helpers on the user and scope accept either a parameterless callback or a callback receiving `ActionEventArgs`. Use `OnOngoing` during triggers such as a hold in progress. In GDScript, `on_ongoing` takes a parameterless callable, and `on(action, "ongoing", callable)` passes the event dictionary.

For an individual callback, store the subscription returned by `user.OnTriggered(jump, OnJump)`
and dispose it when the listener leaves. In GDScript, connect the `ActionTriggered` signal
forwarded by `InputUserNode` and filter on the action resource. If connecting to `InputUser`
directly, call `set_emit_action_signals(true)` to enable its action signals.

Release a subscription to end that callback. `user.ForceUnbindAll(action)` ends all
subscriptions for that action on the user, including subscriptions held by other scopes.
Release a context handle to end its individual hold. `user.ForceRemoveContext(context)`
ends every hold for that context, and `user.ClearAllContexts()` ends every active context
on the user. Use the handle or scope when cleanup should affect only your own work.

## Lifetimes

- **A node's input with the node:** `user.CreateScope(this)` (GDScript `user.create_scope(self)`) returns a scope that
  is released when the node leaves the tree. Push contexts, subscribe and begin injections through the scope, and none
  outlives the node, whatever else holds the same context or action.
- **A user with a node:** `InputUserNode` creates its user when it enters the tree and closes it when it leaves. Use it
  when a node should own a user's whole life (a local player's character, a split-screen viewport); no separate lease
  is needed.
- **Close versus Dispose:** `user.Close()` ends the user: it releases its devices, contexts, scopes and handles, and
  every handle to it reads as closed. Disposing an `InputUser` wrapper in C# only invalidates that wrapper; the user goes
  on, and `host.GetUser(id)` gives a fresh wrapper.
- **Identity:** compare users by `user.Id` (`InputUserId`), not by wrapper. An id names one user for good: a new user
  never reuses it, even in the same slot.
- **Dropped handles:** a context handle, subscription or injection handle that is dropped without being released stays
  in effect until its user closes. Release it, dispose it, or keep it in a scope.


## Feed input and inject values

Use `user.Feed(event)` to exercise device events and bindings. Use `user.Inject(action, value)`
to supply an action value for one tick. For a continuous synthetic action, hold an injection handle:
`BeginInjection(action, value)` (below). Keep test ticking on the host
when you need to control which publication observes an event. In C#, build structured samples with
`ActionValue.FromPose`, `FromPose2D`, `FromRay`, `FromTouch`, `FromPen`, `FromSkeleton` or `FromCustom`. In GDScript,
`inject` and `begin_injection` take a pose, 2D pose, ray, touch contact or pen sample as a Dictionary with the keys its
getter returns (`get_pose`, `get_ray`…), so a value read can be injected back as it is.

Values given from code must be finite numbers. A NaN or an infinity given to `Inject`, `BeginInjection`, a handle's
`Update` or `SetValue`, `SetVirtualControl`, `AddToVirtualControl` or `HoldVirtualControl` is refused with an error
and nothing changes: no exception in C# (a handle comes back inactive, `Update` and `SetValue` return `false`), and in
GDScript an error with `false` or `null`. A device sample that is not finite (a broken axis
reading, a backend's sample, a sensor or touch reading) is dropped where it comes in, without an error: a control or
axis keeps its last valid value, a movement (mouse, wheel, drag) adds nothing, and a control whose first sample is
broken has no input until a valid one arrives. So a broken sample is never a release: a held action stays held and no
release, tap or press fires for it. A real release (a reading of 0), a disconnect and lost tracking end input as
before.

### Continuous injection

Each system that feeds an action holds its own handle. Here, `throttle` is an Axis1D action.
Both examples start at full throttle, reduce it, then release it.

# [C#](#tab/csharp)

```csharp
using var boost = user.BeginInjection(throttle, 1f);
// On a later tick:
boost.Update(0.6f);
// When the boost ends:
boost.Release();
```

# [GDScript](#tab/gdscript)

```gdscript
var boost: InjectionHandle = user.begin_injection(throttle, 1.0)
# On a later tick:
boost.update(0.6)
# When the boost ends:
boost.release()
```

---

Each handle is a contributor of its own: the action gets the strongest numeric value (for a structured kind, the actuated
sample updated most recently, whichever contributor began first), and one handle ending leaves the others' input alone.
The action ends only when the contributors gave input and give none any more: as a release (`Release`), or canceled with
the reason (`Cancel`). Canceling a handle that gave nothing changes nothing. After a handle's cancel, input injected
before the next tick starts a new activation on the tick after the canceled one ends, as with raw input. A handle
begun, changed or ended while a tick runs (from a callback or a trigger) counts from the next tick, even when the
callback also changes contexts; `ClearInput` is the exception and cuts every handle's input at once. `ClearInput` and closing the user end every handle; an
`InputScope` can keep handles so they are released with it, and `scope.BeginInjection` and `scope.HoldVirtualControl`
make one kept in the scope. While a replay plays, live input is ignored and
`BeginInjection` returns an inactive handle. A recording keeps what the contributors gave together, and their cut-offs.

Virtual controls work the same way: `user.HoldVirtualControl(name, value)` returns a handle with `SetValue`, `Release`
and `Cancel`, so two on-screen buttons sharing a name each hold it. The control gives the strongest value (the largest
length); `SetVirtualControl` counts as one more contributor, and `CancelVirtualControl` cuts the control off and ends
every handle on it. In GDScript, use `begin_injection(action, value)` and `hold_virtual_control(name, value)` on a user
or a scope.
