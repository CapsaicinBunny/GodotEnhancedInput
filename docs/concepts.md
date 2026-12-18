# Concepts

```
 InputSource ──► ActionBinding ──► EnhancedInputAction ──► action state (per player)
 (what to read)  (+ modifiers,     (value kind,    value · phase · events · timings
                   triggers)        modifiers,
                                    triggers)
        grouped in BindingContexts, pushed on an InputUser with a priority
```

## Game actions and values

An `EnhancedInputAction` is a resource describing something the player wants to do. Its **value kind** is
`Digital`, `Axis1D`, `Axis2D`, `Axis3D`, `Axis4D`, `Quaternion` or `Euler` — or one of the
[structured kinds](structured-values.md): `Integer`, `Enum`, `Pose2D`, `Pose3D`, `Ray3D`, `TouchContact`,
`PenSample`, `Skeleton` and `Custom`. Values are `ActionValue`s: a kind plus a `Vector4` (structured kinds add
more fields, and all but `Integer` carry flags, a contact phase and sample information kept apart from the
numbers).

- `AsBool()`, `AsFloat()`, `AsVector2()`, `AsVector3()`, `AsVector4()`, `AsQuaternion()`,
  `AsEuler()` and `AsBasis()` read it; there are no implicit conversions. Each reader follows the value's kind
  and throws `InvalidOperationException` for a kind that does not fit (a 3D value read as a `Vector2`, a rotation
  read as a float); `Raw` is the four components unchecked. The rotation readers read only the
  kinds that hold a rotation (`Quaternion`, `Euler`, `Pose3D`) and throw for the others — a 3D vector is not
  Euler angles; `TryAsQuaternion` and `TryAsEuler` check instead
  ([reading a value as what it holds](structured-values.md#reading-a-value-as-what-it-holds)).
- The number readers follow the kind too. `AsFloat()` reads `Digital` (its strength), `Axis1D` and `Integer`
  values. `AsInt()` reads an `Integer` value or an `Enum` value's option index, rounded half away from zero, and
  throws for the other kinds, as `Read<int>` refuses them. Integers are exact within ±16,777,216 (2^24).
- **Rotations.** A `Quaternion` value holds (x, y, z, w), reads normalized, and the identity (no
  rotation) counts as no input; its `Magnitude` is the angle as a fraction of half a turn, so
  thresholds and deadzones work on it. An `Euler` value holds angles in radians (Godot's YXZ order).
  Use them for XR controllers, headsets, phone orientation and gyro aiming; the
  [rotation modifiers](modifiers.md#rotations) convert between forms.
- The untouched input before any modifier is kept next to the processed value; the profiler shows both (`ProfiledAction.InputValue` and `Value`).
- A source's value is **shaped** to the action's kind before anything else: extra components are
  dropped. A digital action keeps the source's strength in X (so an analog trigger at 0.3 gives
  0.3), and reads as `true` whenever it is non-zero.
- When several bindings drive one action in the same tick, their values combine by the action's
  **accumulation**: `Strongest` (per component, the largest magnitude wins — the default) or `Sum`
  (opposite keys cancel).
- Actions are compared by resource identity. The `Name` is used to match `InputEventAction` events
  and for logs; `DisplayName` is for menus.

Other action settings: **Consume input** (see contexts below), **Trigger when paused**, and
action-level **modifiers** and **triggers**, which apply to the combined value.

## Ids and configurations

Actions, contexts, bindings, control schemes and configurations have a stable **`Id`** (empty: the name). Saved
settings, recordings and tools refer to ids, so renaming or moving a resource breaks nothing;
`FormerIds` on actions and contexts keeps old ids working. `user.FindAction(idOrName)` and `FindContext(idOrName)` look them up.

An **`EnhancedInputConfig`** groups a game's input in one resource: actions, contexts, the contexts
active from the start, control schemes (`InputControlScheme`s) with the default one, default settings, haptic
effects, touch layouts, prompt icons and profile presets. `user.LoadConfiguration(config)` (or the
host's `Configuration`, when it creates a user) sets up a user. Use `PushContext("vehicle")` by ID or name, or pass the context resource directly. `SwitchContext(handle, to)` replaces the hold a handle has. Omitting a priority uses the context default. A configuration is optional.

## Sources

An `InputSource` says what to read. Kinds: `Key`, `KeyAxis1D` (two keys), `KeyAxis2D` (four keys),
`MouseButton` (wheel directions included), `MouseMotion` (pixels summed over the tick),
`MousePosition`, `JoyButton`, `JoyAxis`, `JoyStick` (both axes of a stick), `InputMapAction`,
`Virtual` (a named control set from code) and `None`.

- Keys match **physical** positions by default, so WASD stays WASD on any layout. `KeyMatch` can
  switch to the logical key code or the printed label.
- 2D sources follow Godot's screen convention: **up is −Y**, like `Input.GetVector` and sticks.
- Joypad sources read one device or any device the player listens to.
- Sources hold no runtime state; share them freely.

## Binding contexts

An `EnhancedInputMappingContext` is a list of `ActionBinding`s that are switched on and off together. Add it to a
player with a priority:

The following example uses an explicit input user. The menu activates at priority 100, ignores already held input, and releases its context when it closes.

# [C#](#tab/csharp)

```csharp
user.PushContext(gameplay, priority: 0);
var menuHandle = user.PushContext(menu, priority: 100,
    options: new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
// When the menu closes:
menuHandle.Release();
```

# [GDScript](#tab/gdscript)

```gdscript
user.push_context_at(gameplay, 0, null)
var menu_handle: ContextHandle = user.push_context_at(menu, 100, {
    "ignore_held_sources_until_released": true,
})
# When the menu closes:
menu_handle.release()
```

---

- Higher priority is evaluated first; equal priorities go to the most recently added. Pushing an
  active context again shares it and keeps its priority and options (the handle's `Conflict` says
  what it asked for differently); `user.SetContextPriority` changes the priority on purpose (see
  [scopes and lifetimes](#scopes-and-lifetimes)).
- **Consumption.** When an action has *Consume input* on (the default), a binding of it takes the input it is
  actually using, only while it uses it, from every *lower-priority* context. A key is taken while it is pressed; a
  key with modifiers (Ctrl + S) only while every one of its keys is held; a key axis or a composite part by part,
  each part while it gives input (opposing keys held together are both taken, whatever their sum); a stick, a pose
  or a pen as a whole, while any of its channels is in use; a finger's channels while that finger is down. Input no
  binding above is using reaches the contexts below: a Ctrl + S above leaves Ctrl alone and S alone to them, and
  takes both only while both are held, so an action below bound to Ctrl + Q works while Ctrl + S is only partly
  held. A hold or a tap in progress takes its key from its press: consumption follows the input, not the trigger. A
  binding that cannot run takes nothing: its action disabled, left out by the control scheme or the layout, not
  running while paused, or its context blocked. Bindings in the same context never take input from each other.
  On any device or finger, a binding takes only the device or finger its reading takes, as the reading itself
  chooses it (see the table below); another pad's press still reaches the contexts below, and a mapping limited to
  some controllers (*Controllers*: PlayStation only…) takes nothing from the others. A macro's steps read their keys and sticks
  through their mapping's context too: a key taken above, or held when the context opened, is not seen by them. A
  key no binding reads does nothing and is taken by nobody. See [handing input over](#handing-input-over) for
  what an action sees when input moves between contexts.
- **Blocking.** A context with *Block lower priority* hides *all* sources from lower contexts.
- **Ignore held sources until released.** Sources that are down when the context is added read as
  zero in it until released once — the key that opened a menu does not also act inside it.
- When an action loses its input without being released (context removed, blocked, paused, its
  pad disconnected or given to another player, the window losing focus, its binding changed), it
  ends as **canceled**, never completed, and the action's state says why (`user.GetState(action).EndReason`). Release-based
  triggers (released, tap, hold-release) do not fire for it, so alt-tab never throws the grenade.

### Handing input over

When input moves from one context to another while it is held, nothing is pressed and nothing is released:

- **Physical input** (keys, buttons, axes, sticks, fingers). The action below that was using it is **canceled** with
  `Blocked` at the event that makes the binding above use it (the chord's last key, the context added, the claim's
  action enabled), never completed, and release triggers do not fire. When the binding above stops using it and it
  is still held, the action below gets it back as held all along: a held action simply continues (`Started` again),
  a one-shot does not fire again, and its `InputEdges` show no press. What the action below was not using (input that was taken from its press)
  never was its own: letting go of the part it had is an ordinary release.
- **On any device.** A binding above that follows another device (its first pad let go, the other still held) takes
  that device's input from then on: the action below that had it is canceled with `Blocked`, and the action above
  continues without a new press, because its reading was held throughout. Unplugging a pad ends only what that pad
  was giving, as `DeviceDisconnected`; the same button on another pad goes on.
- **Virtual controls** (`SetVirtualControl`, on-screen sticks) are channels like any other: taken while non-zero.
- **Injected values** (`BeginInjection`, `Inject`) are no input channel: they give an action its value past every
  binding, so nothing above takes them, and they take nothing from anyone.
- **Structured input** (poses, rays, contacts, pens) is one sample of one device or finger: the binding above
  takes every channel of the device or finger it follows, never part of a sample. A contact below that loses its
  finger ends as canceled; it does not follow another finger in the middle of a contact.

Which device or finger a source on any device reads, and so takes, is decided once, by the source's reading; what it
takes from the contexts below is never chosen separately:

| Source on any device or finger | Reads (and takes) | Keeps it? |
|---|---|---|
| Joypad button, axis, half axis, sensor, touchpad, device control (read as numbers) | the device whose value is strongest (an axis by its magnitude, either side); of equals, the lowest-numbered | no: each step, the strongest now |
| Joypad stick | the pad whose stick is pushed furthest; of equals, the lowest-numbered | no |
| Touch position, pressure, velocity | the lowest-numbered finger down (position), else the strongest finger | no |
| Touch drag | every finger, summed | — |
| Touch contact (a contact action) | the finger it follows until lifted; else the first finger down (`ContactSelection.Latest`: the newest, handed over at the next frame) | yes, until lifted |
| Pose, 2D pose, ray (a pose or ray action), skeleton or custom record | the device it follows while that has the first part (a pose's position); else the first device that has it | yes, while tracked |
| Pose or ray bound to a number action (read as its position, or a ray's direction) | the device whose position (direction) is strongest | no |

A stick, a pose, a ray and a contact are taken whole from that device or finger, every channel of it, however the
binding reads them.

A half axis reads the strongest pad whichever way it points, so a pad pushed further the other way gives zero and
takes nothing, and a weaker pad pointing the claimed way is not taken either. Because buttons and sticks keep no
device, a pad that becomes the strongest (or, pressed equally, is lower-numbered) takes over: the action below that
had it is canceled with `Blocked`, and when the reading moves away again, the input still held below resumes as
held all along.

## The tick

Events only record raw input. Once per frame, right after Godot delivers the frame's input (see
[ticking](godot-integration.md#the-autoload-and-ticking)), each player orders its contexts and works
out which contexts are blocked and which bindings consume, then evaluates (what a binding above uses is worked out
from the input at each step, so the context below loses it at the very event it is taken):

1. **each input event since the last tick, one at a time, in the order they arrived.** First time
   passes up to the moment the event arrived for the actions it touches, under the input as it was;
   then the event is applied and those actions are evaluated again — read their bindings' sources,
   apply **binding modifiers** then **binding triggers**, combine the bindings, apply the action's
   **modifiers** then its **triggers**, move the phase. Phase changes (started, triggered, completed,
   canceled) are raised at once, in order. Actions whose triggers read other actions (chords, macros,
   blockers, code) are evaluated at every event, so they see the others' changes in order. An action whose input
   a consuming binding above can take is evaluated at an event that changes what is taken from it (a key with
   modifiers completed or let go above, the device an input on any device reads moving), and not at an event that
   changes nothing it sees: a one-shot below a half-pressed chord still ends at the next frame.
2. **the frame:** every action once more, with the frame's per-frame amounts (mouse motion,
   scrolling, drags, gestures, injections). Held actions raise their steady events here — `Triggered`
   again, still `Ongoing` — **at most once per frame**, however many other events arrived.

**Below the [input limits](limits.md#input), no press is lost or delayed, and time is real.** Each action's time advances by exactly the frame's
delta over the tick, split at the moments its input changed: a key pressed 50 ms into a slow frame
and released 400 ms later was held 0.4 s, so it is not a tap and a 0.3 s hold completes. Changes are
placed by when they reached the player (see [event times](godot-integration.md#event-times)). A press
and release within one frame are both seen in that frame — a tap fires `Started`, `Triggered` and
`Completed` on the same tick, in that order — and a chord or macro pressed in order works at any
frame rate. A one-shot that fired at an event (pressed, released, tap, a macro's last step) stays
triggered until the frame ends, so `IsTriggered` sees it; it ends on the next frame. Fired again
in the same frame (a macro performed twice), that is a second activation: `Triggered` is raised again and the
activation count goes up, while the action stays triggered in between. Polling
(`WasTriggered`, `WasCompleted`, `GetEvents`) sees every event of the frame and the frame's final
value and phase.

**How an action reports while held** is its `Evaluation`:

| `ActionEvaluation` | Reports |
|---|---|
| `Continuous` (default) | `Triggered` every frame while held — movement, looking, steering |
| `OnChange` | `Triggered` only on frames where the value changed |
| `EventDriven` | only presses, releases and phase changes — buttons |
| `PassThrough` | every input event on any of its bindings on its own, with that binding's value and source — drawing, multi-touch, rhythm |
| `Tracked` | triggered exactly while tracked, whatever the value — poses |

**Where an event came from.** Callbacks get `e.Binding` (the binding the input came from: the
strongest that fired), `e.Source` (the exact channel, with its device or finger), `e.Device` (the pad,
keyboard and mouse, touchscreen or backend device), `e.Timestamp` and, for completed and canceled
events, `e.EndReason` — for prompts that follow the device in use, haptics on the pad that pressed,
analytics and debugging. Read them during the callback.

Bindings are **suppressed** — not evaluated at all — while their context is blocked, all of their input
in use is taken by a context above or ignored, or the tree is paused (for actions that do not run while paused).
A suppressed binding's triggers and modifiers start over, so a menu opening never looks like a
release. When it comes back with its key still held, the key counts as held all along: held actions
simply continue, and one-shots do not fire — closing a menu with Esc does not also press "pause". Held all along
means down before the step that shows the binding again: a key that goes down in that very step (a press right
after the menu closes, in the same frame) is an ordinary press.

## Scopes and lifetimes

`user.PushContext(context, priority)` activates a context and returns a handle; disposing it releases
the context (a vehicle, a menu, a cutscene). Handles are counted: if two scopes push the same context, it
stays active until both handles are disposed. Pushing a context that is already active shares it and keeps its
priority and options; when the push asked for others, the handle's `Conflict` says which, and
`user.SetContextPriority(context, priority)` changes the shared priority on purpose. A priority or options left out
(`null`) ask for nothing; options given ask for exactly those, so `new ContextOptions()` (in GDScript `{}`) asks for
the defaults and conflicts with an activation that ignores held sources. `Conflict` is the push's result and stays as
it was: settling the priority later does not clear it.
`SwitchContext(handle, to)` releases one hold and takes another in one change. The operations that end an
activation for every holder carry it in their names: `ForceRemoveContext(context)`,
`ForceSwitchContext(from, to)` and `ClearAllContexts()`; the handles they end become inactive.
`ForceSwitchContext(context, context)` restarts a context: every hold on it ends (its actions are cut off) and the
handle returned holds a new activation, at the priority and with the options given. Context changes
take effect together at the next tick (or the next step, when made from a callback), so there is never
a frame with a half-switched set.

`user.CreateScope(node)` collects subscriptions and contexts — `scope.OnTriggered(jump, Jump)`,
`scope.PushContext(onFoot)` — and releases them all when the node leaves the tree, so changing scenes
or characters leaves nothing behind. `user.SetActionEnabled(action, false)` turns one action off
without touching contexts (held input ends canceled with `Blocked`).

## Phases and events

Triggers report a **phase** each tick: `Idle`, `Ongoing` (partway: a hold that has not finished, a
tap still within its time) or `Triggered`. The action's binding-level phase is the strongest of
its bindings. A binding *fires* when it has no triggers or its triggers are triggered, and only firing
bindings add to the action's value (the profiler's `ProfiledAction.RawValue` shows the value of all evaluated bindings).
If the action has its own triggers, they decide on that combined value — release, tap and
hold-release work at action level too — and the action shows ongoing while a binding is partway.

Changes of phase raise events:

| from \ to | Idle | Ongoing | Triggered |
|---|---|---|---|
| **Idle** | — | Started, Ongoing | Started, Triggered |
| **Ongoing** | Canceled | Ongoing | Triggered |
| **Triggered** | Completed | Ongoing | Triggered |

`ActionSnapshot.ElapsedSeconds` counts from the start (including the starting tick);
`TriggeredSeconds` counts the time spent triggered. Both are still reported on the completing or
canceling tick and reset afterwards.

## Reading actions

With an explicit `InputUser`, both examples subscribe to Jump and read the same four action facts.

# [C#](#tab/csharp)

```csharp
user.ActionTriggered += action =>
{
    if (action == jump)
        DoJump();
};
Vector2 direction = user.Read<Vector2>(move);
bool sprinting = user.IsTriggered(sprint);
bool charging = user.WasStarted(charge);
bool finished = user.WasCompleted(fire);
```

# [GDScript](#tab/gdscript)

```gdscript
user.ActionTriggered.connect(func(action):
    if action == jump:
        do_jump()
)
var direction: Vector2 = user.get_vector2(move)
var sprinting: bool = user.is_triggered(sprint)
var charging: bool = user.was_started(charge)
var finished: bool = user.was_completed(fire)
```

---

Typical mappings: a "pressed" flag is `WasTriggered` on an action with a `PressedTrigger`; a "held"
flag is `IsTriggered` on an action with no trigger (or a `DownTrigger`); a release is `WasCompleted`.

To tell the player which input to use, ask for the action's prompts (`user.Prompts.Text(jump)`);
see [prompts and debugging](prompts-and-debugging.md). `user.Diagnostics.DescribeState()` prints everything
above for every action.

## Injected input

`Inject(action, value)` feeds a value for the next tick; `BeginInjection(action, value)` feeds it every
tick until the handle it returns is released. Injected values skip binding modifiers and triggers but go through the action's
own. They work whether or not the action is in an active context — useful for AI, replays, tutorials
and tests. Injected while a tick runs — from an event callback, a fire-action event — the value is for the
tick after, whichever step of the frame raised it. When injected input that was an action's only input ends,
that is a release: Released, Tap and charge (hold on release) triggers fire for it; input cut off with
`ClearInput` is not.

## Rebinding

Bindings with a rebind id can be changed per player through an input profile, by code or by
capturing the next press, and saved as JSON. See [rebinding](rebinding.md).

## Users

`EnhancedInput` (the autoload, or a host of your own) makes `InputUser`s; none exists until the game creates one
(`CreateUser(route)`). Each user has its own contexts, raw input, action states and profile, and receives what its
route gives it: a window's keyboard, mouse and touch, named pads and backend devices, the devices a filter selects,
or only what it is fed. See [users and touch](players-and-touch.md).
