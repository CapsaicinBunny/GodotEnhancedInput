# Triggers

A trigger looks at a value every tick and reports a phase: `Idle`, `Ongoing` or `Triggered`.
Put triggers on an `ActionBinding` (they see that binding's modified value and decide whether the
binding fires — only firing bindings add to the action's value) or on an `EnhancedInputAction` (they see the
combined value of the firing bindings and decide the action's phase). Timers advance with ticks, so a hold
completes and a pulse repeats while no new events arrive.

Every trigger has an **actuation threshold** (default 0.5): the magnitude at which a value counts
as actuated. Zero is never actuated. A **release threshold** below it (`ReleaseThreshold`; 0, the default,
releases where it presses) makes a band: pressed at 0.55, an analog trigger stays pressed until it falls below
0.45, so noise around 0.5 does not press twice. A Pressed trigger fires once, a Hold keeps its progress, a Tap ends
on the lower crossing. Structured values are actuated by their flags and ignore both.

Turn a trigger's **`Enabled`** off to leave it out of its set, as if it were not there: a disabled implicit trigger no
longer holds its action back, and a binding or action whose triggers are all disabled works exactly as one with no
triggers. A disabled trigger's memory is cleared, so a hold starts again when it is enabled. `Enabled` belongs to the
trigger resource: every binding and user sharing it sees the change.

## Built-in triggers

![Hold trigger settings in the Godot Inspector](assets/editor/HoldTrigger.png)

| Trigger | Role | Behaviour | Settings |
|---|---|---|---|
| *(none)* | — | Triggered while the value is non-zero. | — |
| `DownTrigger` | explicit | Triggered every tick the value is actuated. | — |
| `ChangedTrigger` | explicit | Triggered on every tick the value differs from the previous tick's (including returning to zero). Read `RawValue` between changes: the binding only fires on the changes. | `Tolerance` |
| `PressedTrigger` | explicit | Triggered on the tick the value becomes actuated, then idle while held. | — |
| `ReleasedTrigger` | explicit | Ongoing while actuated; triggered on the tick it is released. | — |
| `HoldTrigger` | explicit | Ongoing until held for `HoldSeconds`, then triggered (every tick, or once with `OneShot`). Released early → idle → the action is canceled. With `FireOnRelease` it is a charge: ongoing while held, triggered for one tick on release if held at least `HoldSeconds` — and, with `MaxSeconds`, no longer than that (held too long, the charge fizzles: idle until released). | `HoldSeconds`, `OneShot`, `FireOnRelease`, `MaxSeconds` |
| `TapTrigger` | explicit | Ongoing while held; triggered on release if released within `TapSeconds`; held longer → canceled. With `Taps` above 1, triggered on the release that completes that many taps (2: a double tap); each press must be released within `TapSeconds` and the next must start within `GapSeconds`, otherwise it starts over; with `MaxDistance`, every tap must land within that many pixels of the first (a double-click on one spot), measured at the pointer that made it: a touch binding's finger, the mouse for a mouse button or an input without a pointer. `TapSeconds` 0 accepts presses of any length: with several taps, that counts mashing. With **`Exclusive`** it fires only for exactly `Taps` taps: after the last release it waits `GapSeconds` for another (see [single and double tap](#single-and-double-tap-on-one-key)). | `TapSeconds`, `Taps`, `GapSeconds`, `MaxDistance`, `Exclusive` |
| `PulseTrigger` | explicit | While held: triggered on the first tick (`TriggerOnStart`), then every `IntervalSeconds`, ongoing in between; after `MaxPulses` (0 = unlimited, the start pulse counts) idle until released. With `InitialDelaySeconds` (−1: the interval) the first delayed pulse uses that delay, and later pulses use the interval. With `TriggerOnStart`, the delay follows the immediate pulse. At most one pulse per evaluation: after a long frame, `MissedPulses` **CatchUp** fires the missed ones on the following steps, **Skip** drops them (see [repeats after a long frame](#repeats-after-a-long-frame)). With `MinIntervalSeconds` the repeats speed up the longer it is held: the interval shrinks to it over `SpeedUpSeconds` from the press (scrolling a long list). | `IntervalSeconds`, `TriggerOnStart`, `InitialDelaySeconds`, `MaxPulses`, `MissedPulses`, `MinIntervalSeconds`, `SpeedUpSeconds` |
| `IdleTrigger` | explicit | Triggered once the value has stayed at rest for `IdleSeconds` (scaled by `hold_time_scale`): away from keyboard, an attract mode, recentring a camera after the stick is let go. Bind every input that counts as activity to the action. Idle while counting; any input starts it over. `OneShot` (default) fires once per pause; off, it stays triggered while the pause lasts. Its binding hidden for a while (a menu consuming the input, the action disabled) is no input: a one-shot that fired stays spent until input comes. | `IdleSeconds`, `OneShot` |
| `TriggerGroup` | by `GroupRole` | A set inside a set: its triggers combine as a binding's do (blockers block, implicit triggers are required), except that with `Mode` **All** every explicit trigger must fire (held long enough *and* pointing up); **Any** needs one. The group counts in its own set as `GroupRole`. See [combining triggers](#combining-triggers). | `Triggers`, `Mode`, `GroupRole` |
| `ConditionTrigger` | by `Mode` | Asks an [`InputCondition`](conditions.md): **Require** (implicit) — the binding fires only while it holds (chords: "requires Sprint triggered"); **Block** (blocker) — quiet while it holds ("not while aiming"); **Fire** (explicit) — fires while it holds, whatever its own input. `CheckAt` **AtPress** asks once, when the binding's input goes down, and keeps the answer until release: modifier-first chords. | `Condition`, `Mode`, `CheckAt` |
| `BufferTrigger` | explicit | Input buffering in data: a press stays triggered for `BufferSeconds`, held or not; a new press restarts it and is a new activation, though the action stays triggered. Read it with `TryConsumeBufferedTrigger` so one press is used once (see [buffering](#input-buffering)). | `BufferSeconds` |
| `CooldownTrigger` | blocker | After the action fired, it cannot fire again for `CooldownSeconds`. Shared by all the action's bindings; never cuts an activation short. Read [trigger progress](#trigger-progress) for a cooldown display (its `Remaining` is the time left). | `CooldownSeconds` |
| `DirectionTrigger` | explicit | Triggered while a 2D value points into a sector (`Direction` ± `SectorDegrees`/2) and is actuated — directional attacks, 4/8-way gestures, radial menus. `OneShot` fires on entering the sector. Up is (0, −1). | `Direction`, `SectorDegrees`, `OneShot` |
| `ReleaseVelocityTrigger` | explicit | Ongoing while actuated; on release, triggered for one tick if the value moved at least `MinSpeed` per second during the last `WindowSeconds` — throws, flings, quick swipes. The window is time, whatever the input rate: a fast move inside it counts at 60 and at 240 samples a second. `Measure`: a position (stick, pointer) or per-tick motion (mouse motion, drags). Measuring motion, the release is the motion stopping for longer than `ReleaseGraceSeconds` (a mouse or touch screen reports less often than a fast frame rate, so a drag has frames without motion), and the window is the time before it stopped. | `MinSpeed`, `WindowSeconds`, `Measure`, `ReleaseGraceSeconds` |
| `ToggleTrigger` | explicit | Each press flips it on or off; triggered while on (toggle crouch, toggle aim). Starts off again when the binding is suppressed. | — |
| `ThresholdTrigger` | explicit | Triggered for one tick when the magnitude crosses `Threshold` rising, falling or either way; or, with **WhileAbove**, for as long as it is above — on at `Threshold + Band/2` (the edge counts as above), off only below `Threshold − Band/2` or at zero, for analog triggers resting near a threshold; a value resting exactly on a threshold without a band crosses once. A value at rest (zero) never crosses up. `Band` stops a noisy value from flickering across. | `Threshold`, `Band`, `Direction` |
| `FlickTrigger` | explicit | Triggered for one tick when a stick goes from rest to nearly full travel within `MaxSeconds`; with a `Direction`, only a flick that way, within `SectorDegrees` (flick right to dodge). Read the direction from the value on that tick. A stick already pushed when the trigger starts watching must come back to rest first. A macro's Flick step recognizes flicks the same way. | `RestRadius`, `FlickRadius`, `MaxSeconds`, `Direction`, `SectorDegrees` |
| `DistanceTrigger` | explicit | For movement (mouse motion, drags): triggered once the movement since it started adds up to `Distance` — "drag 20 px before it counts". A pause shorter than `ResetSeconds` is part of the same movement: past the distance it stays triggered through frames with no motion, at any frame rate (with `OneShot`, it fires once per movement). | `Distance`, `ResetSeconds`, `OneShot` |
| `ShakeTrigger` | explicit | Triggered when the value swings back and forth `Swings` times (each actuated and pointing more than a right angle from the last) within `WindowSeconds`: a shaken pad, a waggled stick to break free, a mashed left-right. Ongoing while swings add up. | `Swings`, `WindowSeconds` |
| `DwellTrigger` | explicit | Look (or point) and hold still to select: ongoing while a position stays within `Radius` of where it settled, triggered once after `DwellSeconds` (again only after it moves away, or every `DwellSeconds` with `Repeat`). A structured value (a touch contact, a pose) says itself whether it is there, so a finger down dwells at the origin too and lifting it starts over; for a plain number, zero counts as "no gaze". For eye trackers, head pointers, accessibility. | `Radius`, `DwellSeconds`, `Repeat` |

On [structured actions](structured-values.md), actuation comes from the value's flags, not from a
threshold: Pressed fires when a contact begins or a pose becomes tracked, Released when the finger lifts,
Hold while it stays down. `ChangedTrigger` compares every field, flag and the phase; `ThresholdTrigger`,
`DistanceTrigger`, `FlickTrigger` and `ReleaseVelocityTrigger` can watch one field (`Field`: a contact's
pressure, a pose's velocity).

## Timing settings

Durations are multiplied by player settings, so a player can make taps more forgiving or holds
shorter without new resources (see [modes and accessibility](modes-and-accessibility.md)):
`hold_time_scale` (hold, its release window, a pulse's first delay), `tap_time_scale` (tap windows and
the gaps between taps) and `repeat_time_scale` (pulse intervals). A custom trigger can use the
same scaling through `Scaled(context, seconds, setting)`.

## Trigger progress

`user.GetTriggerProgress(action)` (GDScript `user.get_trigger_progress(action)`) says how far each of the action's
triggers has come, as of the latest tick: one `TriggerProgress` per enabled trigger with a timer or a count, triggers
inside groups included. The triggers of each active binding of the action come first (`Binding` and `Context` say
whose), then the action's own (no binding). Draw a ring that fills while a hold charges, the taps of a double tap, a
cooldown on an ability icon.

| Trigger | `Elapsed` of `Duration` | `Count` of `Target` |
|---|---|---|
| `HoldTrigger` | held, of `HoldSeconds` (with `FireOnRelease`: of the charge a release fires) | — |
| `TapTrigger` | the press, of `TapSeconds`; with several taps, between them, the pause, of `GapSeconds` | taps made, of `Taps` (1 for a single tap) |
| `PulseTrigger` | since the last pulse (or the press), of the wait for the next (`InitialDelaySeconds`, then `IntervalSeconds`) | pulses fired, of `MaxPulses` (0: no limit) |
| `DwellTrigger` | settled, of `DwellSeconds` | — |
| `IdleTrigger` | at rest, of `IdleSeconds` | — |
| `ShakeTrigger` | — | swings so far, of `Swings` |
| `BufferTrigger` | since the buffered press, of `BufferSeconds` (0 while none is buffered) | — |
| `CooldownTrigger` | since the action last fired, of `CooldownSeconds` (full when ready) | — |

Durations include the user's [timing settings](#timing-settings). `Remaining` is the time left, `Fraction` the share
done (0 to 1: of the duration, else of the target), and `Phase` what the trigger reported. Other triggers have nothing
to show and are left out; a trigger of your own shows progress by overriding `TryGetProgress` (see
[writing your own](#writing-your-own)). Sequences (macros) report their steps through their own events, not here.

# [C#](#tab/csharp)

```csharp
foreach (var progress in user.GetTriggerProgress(heavyAttack))
    if (progress.Trigger is HoldTrigger)
        chargeRing.Value = progress.Fraction;
```

# [GDScript](#tab/gdscript)

```gdscript
const HoldTriggerScript = preload("res://addons/godot_enhanced_input/Triggers/HoldTrigger.cs")
for progress in user.get_trigger_progress(heavy_attack):
    if progress["trigger"] is HoldTriggerScript:
        charge_ring.value = progress["fraction"]
```

---

The list is a copy and allocates; a UI that reads it every frame passes its own list to
`GetTriggerProgress(action, list)`, which adds to it and returns how many it added. Nothing moves between ticks, and a
closed user has none.

Progress describes how the input is recognized, not gameplay. A buffered press, a cooldown or a pulse count says what
the input did; it is not the authority on whether an ability is ready or how many shots were fired. Keep those rules
in the game, which can be paused, slowed or saved while the input's time goes on differently.

### Repeats after a long frame

An evaluation fires at most one pulse. When one long frame (a hitch, a loading stall) covers more than one interval,
`PulseTrigger.MissedPulses` decides what happens to the pulses it missed:

- **CatchUp** (the default): they follow, one per evaluation, until the pulses are on time again. The count of pulses
  ends up where it would have been, a few frames late: a held key in a text field types every character.
- **Skip**: one pulse, and the missed ones are dropped; the next comes on the beat after it. For menus and scrolling,
  where a burst of late repeats would overshoot.

Neither fires several pulses in one step: a handler sees one `Triggered` per step, and `Count` in the trigger's
progress says how many were fired.

## Roles: how a set of triggers combines

- **Explicit**: any one triggered explicit trigger satisfies the set. If the set has no explicit
  triggers, a non-zero value satisfies it instead.
- **Implicit**: every implicit trigger must be triggered as well.
- **Blocker**: a triggered blocker makes the whole set idle.

The set is **triggered** when the explicit side is satisfied, every implicit trigger is triggered
and no blocker is. Otherwise it is **ongoing** when the explicit side shows progress (an explicit
trigger ongoing or triggered, or a non-zero value with no explicit triggers) or an implicit trigger
is ongoing; else **idle**.

So a binding on Space with only a chord (a Condition trigger requiring Shift) is ongoing while Space alone is down,
triggered while both are down, and idle while only Shift is down.

### Combining triggers

Two explicit triggers in one set fire on **either**: a Hold and a Direction on one stick fire on a long hold in any
direction, or as soon as it points up. To need **both**, put them in a `TriggerGroup` with `Mode` **All**: its explicit
triggers must all fire. The other roles work in a group as in any set: a Cooldown or a blocking condition in it still
blocks it, and a chord in it is still required. The group counts in the binding's set as its `GroupRole` (Explicit by
default; Implicit to require it beside other triggers, Blocker to stop them). With **Any**, one explicit trigger is
enough, as in a binding's own set: use it for a group that is itself implicit or a blocker ("a hold or a double tap,
counted as one requirement").

The dock's Graph tab and the Mappings list show a group by how it combines and what it holds: "All of Hold, Direction", with a group inside it in brackets and a disabled trigger marked "(off)". A group that is required (Implicit) or blocks (Blocker) also says so in the Mappings list.

Groups nest, each trigger in them keeps its own memory (also the same trigger resource in two slots), and a disabled
trigger is left out; a group with nothing enabled fires while its value is non-zero, like an empty set, and a blocker
group with nothing enabled never blocks. An action with a group is evaluated at every step of a tick, so triggers can
be added to or removed from a group while it is in use without refreshing anything. A group met again inside itself is idle there, and the
validator reports it (`trigger-group-cycle`), as it does a group with no enabled trigger (`empty-trigger-group`).
A Tap that is a binding's only trigger pairs with a double tap by pointer position inside a group as outside one
(decided when the plan is made: refresh bindings after adding or removing triggers in its group; switching `Enabled`
needs none), and
a chord inside a group shows in prompts ("Shift + Space"), unless the group is a blocker. The profiler shows the
group's phase only.

## Chords and conditions

```
Sprint  ← Shift
Dash    ← Space  [Pressed, Condition(Require: Sprint triggered)]
Jump    ← Space  [Pressed, Condition(Block: Dash triggered)]
```

Set the Dash binding to Pressed and add a condition requiring Sprint to have triggered. Set Jump to Pressed and block it when Dash triggers. In C#, these requirements correspond to `When` for Dash and `Unless` for Jump.

Space alone jumps; Shift + Space dashes and the blocker keeps Jump quiet. The order of bindings and
actions does not matter: a condition that asks for another action gets this step's result (evaluating
that action first if needed). In a dependency cycle, the previous step's phase is used.

A condition can be anything [conditions](conditions.md) express — another action held, triggered or
above a level, the device or control scheme in use, a context active, a time, a setting, code — and
combined with All of, Any of and Not:

On Fire, require an **All Of** condition containing **Device** set to Joypad and **Action Held** set to Aim.

**Modifier-first chords.** With `CheckAt = AtPress` (`.When(condition, atPress: true)`) the condition is
asked once, when the binding's input goes down: LB then A fires the special; A then LB does not, so a
plain A that was already held is not turned into the special. Both in the same step count as LB first.

## Combos

A combo — jump, then dash within 0.6 s — is a [macro](sequences.md): a binding of its own with no input, whose
`SequenceTrigger` waits for the other actions' events in order:

Create a sequence with Jump followed by Dash, with 0.6 seconds allowed for the Dash step. Assign it to a Sequence trigger on Spin. C# can construct the same steps using `InputSequence.Chain`.

A step on an action waits for it to become triggered (or started, completed, canceled, or **Any Of** several
events). For fighting-game motions, the sequence's `ToleranceSeconds` (e.g. 0.05) accepts steps that arrive within
that time of each other in either order — the punch a frame before the last direction — and `StrictOrder` restarts
it when a step's action fires out of turn (off, a stray step action is ignored). See
[how strictly steps come in order](sequences.md).

## Input buffering

A press that comes a little early should not be lost: Jump pressed just before landing, an attack
pressed during the previous one's recovery. Every time an action becomes triggered counts as one
activation; `TryConsumeBufferedTrigger` uses each activation once, if it happened within a window of
**input time** (`user.Diagnostics.InputTime`, the sum of tick deltas — it pauses with the game and replays exactly):

Consume a buffered Jump once and separately check whether Attack has triggered recently. The latter leaves the buffered event available.

# [C#](#tab/csharp)

```csharp
if (IsOnFloor() && user.TryConsumeBufferedTrigger(jumpAction, 0.15))
    Jump();
if (user.HasBufferedTrigger(attack, 0.2))
    QueueNextAttack();
```

# [GDScript](#tab/gdscript)

```gdscript
if is_on_floor() and user.try_consume_buffered_trigger(jump_action, 0.15):
    jump()
if user.has_buffered_trigger(attack, 0.2):
    queue_next_attack()
```

---

`WasTriggered` is an observation of the latest tick. `HasBufferedTrigger` asks whether an unconsumed activation is
available for buffering: the action is triggered now, or became triggered within the window, and no one consumed that
activation; it changes nothing. `TryConsumeBufferedTrigger` changes state: it uses the activation up for the user,
in both loops' frames.

Phases and events are not changed — the release still completes the action, so a variable jump height
read from the release keeps working. To buffer in data instead, put a `BufferTrigger` on the binding:
the action then stays triggered for the window, so `user.TryConsumeBufferedTrigger(jump, 0)` ("triggered now") is enough. A second press
inside the window is a new activation (the action stays triggered, its `ActivationCount` goes up), so it can be consumed
once too.
`ActionSnapshot.ActivationCount` and `LastTriggeredTime` hold the activation count and time.

In `_PhysicsProcess`, read the buffer through the loop's frame: `user.Physics.TryConsumeBufferedTrigger(jumpAction, 0.15)` (GDScript
`user.physics.try_consume_buffered_trigger(jump_action, 0.15)`) uses only what that frame published, so a press that arrived after
the publication waits for the next physics step instead of being taken early. Consumption is shared: an activation
used through a frame is used for the user and the other loop too.

## Tap and hold on one key

Two bindings on F in the same context: Inspect with `TapTrigger` and Pick up with `HoldTrigger`
(`OneShot`). A quick tap triggers Inspect on release and cancels Pick up; a long press triggers
Pick up and cancels Inspect.

## Single and double tap on one key

Select with a `TapTrigger` (`Exclusive`) and Open with a `TapTrigger` (`Taps` 2), on the same input and with
the same `GapSeconds`. One tap selects, once the gap has passed with no second tap; two taps open, and select does
not fire. Exactly one of them fires. The price is the wait: the single tap fires a gap after its release. Each
binding and each player keeps its own count, so two players' taps never mix.

## Writing your own

Implement a custom trigger as a C# `InputTrigger` override. For a latch, set the per-binding runtime memory flag on the first actuated step and return `Triggered` while it is set. Assign the trigger resource in the Inspector. Both languages read the phase it produces.

Mark it `[Tool]` and it appears in the Inspector's *Add Trigger…* menu (no `[GlobalClass]` needed).

Override `Role` to make a trigger implicit or a blocker. Use `context.GetPhase(action)` or `context.GetEvents(action)` to depend on other actions; its action is then evaluated at every step. A trigger of your own counts as reading other actions until it overrides
`ReadsOtherActions`; override it to return false when the trigger reads only its own value, so its action is not
evaluated at every step. A rule that is true or false rather than a phase is better written as an
[`InputCondition`](conditions.md) on a `ConditionTrigger` (a `PredicateCondition` for code): triggers, the Branch
modifier and later layers and macros can share it. Code that decides a phase of its own — ongoing while it charges,
then triggered — or reads the binding's value is a trigger of your own, as above: `Update` gets the whole context
(value, magnitude, delta, player, memory) and returns any phase.

Keep a trigger's state in `context.Memory`, never in fields of the resource (one resource can sit in several slots).
A `TriggerMemory` holds a state of your own, and that is its whole extension contract (with `LastPhase`, the phase the
trigger reported last tick; the timers and counters the built-in triggers use are internal):
`context.Memory.GetCustom<MyState>()` creates it the first time and keeps it per binding and per player, and
`TryGetCustom<MyState>(out var state)` reads it without creating it. It is dropped when the memory resets (the trigger
disabled, the binding cut off or hidden), as on a modifier's memory ([modifiers](modifiers.md#writing-your-own)), and
when the trigger, or another stage of its binding, fails: a trigger that throws or returns a phase that is not a
`TriggerPhase` refuses its binding for that evaluation ([when a stage of your own fails](modifiers.md#when-a-stage-of-your-own-fails)).

To show [progress](#trigger-progress), override `TryGetProgress(in TriggerContext context, out TriggerProgress progress)`:
read the memory (`context.Memory`; the context's value and delta are zero) and return
`new TriggerProgress(elapsed, duration, count, target)` and true. It is read between ticks from a copy of the
memory, so a write to its fields is thrown away; your custom state is your trigger's own object, shared, so
read it with `TryGetCustom` and change nothing in it.
