# Structured values

Most actions are numbers: on/off, an axis, a stick, a rotation. Some input is a **record** whose parts
belong together — a tracked controller's position, rotation and velocities, a pointing ray, one finger on a
screen, a pen sample, a whole tracked hand — or a **choice** rather than a number, like a gear or a fire mode.
Nine value kinds cover them:

| Kind | What it is | Typical source |
|---|---|---|
| `Integer` | A whole number | `touch:count`, `pad:touchpad/fingers`, a virtual control |
| `Enum` | One of the action's named options | buttons that select options, a rotary selector |
| `Pose2D` | Position and heading in 2D, with velocities | `pose2d(position, heading)` |
| `Pose3D` | Tracked position and rotation, velocities and tracking state | `pose(@xr:aim)`, `pose(@eye:head)` |
| `Ray3D` | Origin and unit direction | `ray(@xr:aim)`, `ray(mouse:position)` |
| `TouchContact` | One finger: position, delta, velocity, pressure, phase | `touch:contact`, `touch2:contact` |
| `PenSample` | Position, delta, pressure, tilt, eraser | `pen:sample` |
| `Skeleton` | A tracked hand or body: every joint, as one snapshot | `@xr:hand`, `@xr:body`, a backend's `SetSkeleton` |
| `Custom` | A third-party device's own record, with four numeric lanes and its own flags | a backend's `SetCustom` |

# [C#](#tab/csharp)

```csharp
var hand   = EnhancedInputAction.Pose("hand");
var point  = EnhancedInputAction.Ray("point");
var finger = EnhancedInputAction.Contact("finger");
var gear   = EnhancedInputAction.Enum("gear", "reverse", "neutral", "first", "second");
gear.DefaultOptionId = "neutral";

var context = EnhancedInputMappingContext.Create("vehicle")
    .Bind(hand, "pose(@xr:grip)")
    .Bind(point, "ray(@xr:aim)", "ray(mouse:position)")
    .Bind(finger, "touch:contact");
context.Add(gear, "pad:dpad_up").Selects("first");
context.Add(gear, "pad:dpad_down").Selects("reverse");

InputPose pose = hand.ReadPose();          // Position, Rotation, LinearVelocity, AngularVelocity, Tracking
InputRay ray = point.ReadRay();            // Origin, Direction, IsValid, PointAt(distance)
TouchContact touch = finger.ReadTouch();   // FingerId, Position, Delta, Velocity, Pressure, Phase
string selected = gear.ReadOptionId();     // "neutral" until a selector is held
```

# [GDScript](#tab/gdscript)

Create the Hand, Point, Finger and Gear resources and the matching bindings in the Inspector. Then read them from main's facade:

```gdscript
var pose := EnhancedInput.get_pose_data("hand")
var ray := EnhancedInput.get_ray("point")
var touch := EnhancedInput.get_touch("finger")
var gear := EnhancedInput.get_option_id("gear")
```

---

## Numbers, flags and samples are kept apart

An `ActionValue` has a kind, four numeric lanes and — separately — `Flags`, a contact `Phase` and `Sample`
information. Lanes are storage; read **fields** by name with `GetField(ValueField.Position)`,
`GetField(ValueField.Rotation)`, `GetField(ValueField.Pressure)`… or the typed readers above. Flags are never
stored in a number, so no modifier and no magnitude ever sees them.

| Flag | Means |
|---|---|
| `Present` | A reading exists: a tracked pose, a contact (including its final sample), a pen in contact, a selected or kept option |
| `Valid` | Present, and the fields the kind needs are real readings (coherent, tracked) |
| `Actuated` | The kind's own actuation, which triggers use: a valid pose or ray, a finger down, a pen touching, a selector held |
| `Coherent` | Every field came from one device and one committed sample |
| `PositionTracked`, `RotationTracked`, `LinearVelocityTracked`, `AngularVelocityTracked` | Which parts are tracked |
| `Eraser`, `Hovering`, `Latched` | A pen's eraser; hovering (never set by Godot's events); an option kept while idle |

`IsPresent`, `IsValid`, `IsActuated` and `Magnitude` are separate questions: a tracked controller resting at
the origin is present, valid and actuated with a magnitude of 0. `Sample` carries the arrival time in
microseconds on the player's clock (`TimestampUsec`, `TimestampSeconds`), the **sequence** of the committed
sample and the device or finger it came from.

Numeric kinds have no flags and no extra lanes, and their actions store and compare only their numbers, so their
ticks cost about what they did before structured values existed (see Performance).

## One sample from one place

**Bindings are never mixed.** A structured action's value is one whole sample from one binding, its
**owner** (`ActionState.SourceBinding`), which gives both the value and the phase. `Accumulation` does not
apply; the action's **Ownership** decides which binding owns it:

| Ownership | The owner keeps the action… | Then |
|---|---|---|
| `WhilePresent` | while its sample is present (a tracked pose, a contact until its final sample, a pen in contact) | the first actuated binding in priority order, else the first present one |
| `WhileActuated` | while it is actuated | the first actuated binding; while none is, a still-present owner stays |
| `WhileTriggered` | while its binding's triggers are Ongoing or Triggered (no triggers: while actuated) | as `WhileActuated` |
| `Strongest` | — chosen every step: the actuated binding with the greatest `ActionValue.Strength` (pressure; for poses, how many fields are tracked) | ties: priority order; none actuated: a still-present owner stays |
| `Latest` | — chosen every step: the binding that became actuated last, by the order of the frame's input events | in one event: priority order; none actuated: a still-present owner stays |
| `Explicit` | — the binding set with `player.SetBindingOwner(action, binding)`, or the injected input (`SetInjectedInputOwner`), whatever its value | none set: nothing gives a value, injected input neither |

`Default` follows the kind: `WhilePresent` for poses, contacts, pens, skeletons and custom values, so a
finger, a stroke or a controller never changes hands half-way and a contact's final Ended or Canceled sample
is always delivered; `WhileActuated` for rays, so a pointer that stops aiming yields to one that aims. Only
`WhilePresent` guarantees a contact's final sample reaches the action. The owner set with `SetBindingOwner`
is not recorded: set it again before a replay. Enum actions pick by their selection instead (for options:
the selector pressed last wins).

**Injected input** (`InjectInput`, `StartInjecting`) is one more candidate under the same policy, after the
bound ones in priority order: it does not replace a present owner under `WhilePresent` (so it never cuts a
contact's final sample short), takes over an idle one under `WhileActuated`, is compared by strength under
`Strongest` and by when it became actuated under `Latest`, and reaches an `Explicit` action only when it is the
owner set in code. While it gives the value, `SourceBinding` is null.

**The activation follows its owner.** Only the owner's own cut-offs end its activation: another binding's
controller disconnecting, or its binding being replaced, does not turn the owner's release into a cancel. The
owner's tracking is the action's (`ActionState.IsTracked`): another binding still tracked does not hide the
owner losing tracking (`TrackingLost`). When the owner changes hands, the new owner continues the activation;
when it is gone with nothing to take over, the activation ends with the old owner's reason.

**Poses and rays read every part from one device.** `pose(@xr:aim)` expands to
`@xr:aim/position`, `/orientation`, `/linear_velocity` and `/angular_velocity`; with two controllers the
reading picks one (the one it already follows while it has a position, else the first one that has one) and
reads all parts from it — never the left controller's rotation with the right one's position. **Partial
tracking is a valid reading:** when no device has a position, a rotation-only tracker (a three-degrees-of-freedom
controller, a phone's orientation, a headset that lost positional tracking) is followed while it is there; its
pose is valid with `Tracking` = `Rotation`, `State` = `Partial`, and a neutral position (zero) that
`Tracking` says is not real. A device with a position is still preferred as soon as one appears.
Parts that name different devices are refused (the reading is present but not valid, the validator says so
and the profiler gives the reason) unless the source's **Allow Mixed Devices** is on; then each part that names
a device is read from it, the others from the first part's device, and their samples are not compared.

**Samples are committed whole.** A backend writes a pose with `SetPose(type, index, poseName, pose)`
(`ClearPose` when tracking is lost): every part is written as one group that no evaluation step splits, with
one sequence number. A reading whose parts carry different sequences (say, one pose's position and another
pose's rotation) is present but not valid. `XRInputBackend` and `EyeTrackerBackend` commit their poses this
way; the individual channels (`@xr:aim/orientation`…) are still there for numeric actions.

## Reading a value as what it holds

Storage shape, kind, meaning, validity, actuation and ownership are separate. A value is read only as what it
holds — never by its size: three numbers are not Euler angles, and two are not a position.

| Value | `AsEuler()` / `AsQuaternion()` | `AsPose()` | `AsPose2D()` |
|---|---|---|---|
| `Euler` | as it is / converted | rotation-only pose | throws |
| `Quaternion` | converted / as it is | rotation-only pose | throws |
| `Pose3D` | its rotation (zero / identity while not tracked) | as it is | projected |
| `Pose2D` | throws — use `AsPose2D()` | lifted onto XY | as it is |
| `Ray3D`, `Axis*`, `TouchContact`, `PenSample`, `Skeleton`… | throws | throws | throws |

Each strict accessor throws `InvalidOperationException` for a kind that does not hold it, and has a non-throwing
partner — `TryAsEuler`, `TryAsQuaternion`, `TryAsPose`, `TryAsPose2D`, `TryAsRay`, `TryAsTouch`, `TryAsPen` —
that returns false for another kind **or** when there is no reading now (a pose's rotation not tracked, no
contact, an invalid ray), giving the neutral value. `AsRay`, `AsTouch` and `AsPen` read their own kind only.
The players' readers (`ReadRotation`, `ReadPose`…) read nothing for no action and throw for an action of
another kind; the GDScript getters report the error and return the empty value instead of throwing.

## Touch contacts

`touch:contact` follows one finger through its life: **Began**, **Moved** or **Stationary**, then **Ended**
— or **Canceled** when the system takes the touch away (an incoming call, a system gesture).

- On any finger, `ContactSelection` decides which: `LockedUntilRelease` (default: the first finger down,
  kept until it lifts), `First` (down longest) or `Latest`. `touch2:contact` follows finger 2. With `Latest`,
  a newer finger takes over a finger still down: the followed contact first ends as **Canceled** (reason
  `TakenOver`: it was not lifted, so release-type triggers do not fire), and the newer one begins in the next frame.
- A contact that began in a frame reads as Began until the frame ends, so code that polls once per frame
  sees it start.
- The final sample is always delivered: the action **completes** with the Ended sample (or **cancels**
  with the Canceled one, reason `SystemCanceled`), and that sample stays the reading for the rest of its
  frame. Another finger takes over in the next frame.
- **Release velocity.** The system clears a lifted finger's velocity; the Ended sample keeps the velocity the
  finger last moved with, for flicks, throws and momentum scrolling — unless it was held still for longer than
  the source's `ReleaseVelocityWindow` (0.1 s) before it was lifted, when it ends at rest (zero). A Canceled
  sample keeps the last known position and reports no movement: zero delta, velocity and pressure, with
  `TouchContact.VelocityValid` false (the value's `LinearVelocityTracked` flag).
- Pressure is 0 on screens that do not report it. `touch:count` (fingers down) feeds an `Integer` action.

## Pens

`pen:sample` is the pen's position, movement, pressure, tilt and eraser as one sample, present while the pen
touches. Godot does not report proximity or barrel rotation: `Hovering` is never set and `BarrelRotation`
is 0 with its events.

## Rays

A ray is an origin and a unit direction. `ray(origin, direction)` takes a direction, or an orientation
(the ray points along its −Z, Godot's forward); `ray(@xr:aim)` is the aim pose's ray. `ray(mouse:position)`
and `ray(touch:position)` project the pointer through the player's view camera **once per tick**; the
projected ray is recorded, so a replay uses the rays that were seen even if the camera has moved since
(`InputPlayer.PointerRayProjector` replaces the camera for tests and custom views). Hit testing stays in
the game.

A ray is **valid** (and actuated) only with both an origin and a direction. A direction alone — a
three-degrees-of-freedom pointer with no position, or a single orientation bound to a ray action — is a partial
ray: present, with `RotationTracked` but not `PositionTracked`, `InputRay.HasDirection` true and `HasOrigin`
false, and its origin zero only as a placeholder, never a ray from (0, 0, 0). Bind `ray(origin, direction)` to
give it an origin of your choosing (the head, say).

## Skeletons

A `Skeleton` value is a whole tracked hand or body: an `InputSkeleton` snapshot of every joint of a
`SkeletonLayout` — position, rotation, radius, linear and angular velocity and tracking per joint. The root
joint (a hand's wrist, a body's hips) is the value's own position and rotation, so modifiers on `Position` and
field triggers see it. A skeleton is not read as a pose or a rotation (`AsPose`, `AsEuler` throw): pick the
joint you mean — `value.AsSkeleton().Root`, or `TryGetJoint("wrist", out var wrist)` and `wrist.Rotation`.

# [C#](#tab/csharp)

```csharp
var hand = EnhancedInputAction.Skeleton("hand");
context.Bind(hand, "@xr:hand");            // every joint of the XR hand
InputSkeleton s = hand.ReadSkeleton();     // null while the hand is not tracked
float pinch = s?.Distance("thumb_tip", "index_finger_tip") ?? -1f;
if (s != null && s.TryGetJoint("index_finger_tip", out var tip) && tip.IsTracked) Point(tip.Transform);
```

# [GDScript](#tab/gdscript)

Assign `@xr:hand` to the Skeleton action in the Inspector. To read one joint from GDScript on main:

```gdscript
var tip := EnhancedInput.get_joint("hand", "index_finger_tip")
```

---

- `XRInputBackend` commits every hand tracker as `@xr:hand` (all 26 joints of `SkeletonLayout.XRHand`, with
  radius and velocities) and every body tracker as `@xr:body` (`SkeletonLayout.XRBody`, rooted at the hips) when
  its **`Skeletons`** is on — off by default, since a snapshot is built and recorded every frame the joints move;
  bodies also need `XRServer.TrackerType.Body` in `TrackerTypes`. The seven per-joint channels
  (`@xr:hand/index_tip/position`…), `hand/pinch` and `hand/grab` are there either way.
- **One snapshot, never copied.** A backend builds a snapshot with `InputSkeleton.Builder` and commits it with
  `SetSkeleton(type, index, name, skeleton)`; the action's value, events, recordings and the profiler all refer
  to that one object. Ticks allocate nothing; building a snapshot does (about 1.8 KB for a hand, 5 KB for a
  body), so commit only when the joints changed (`Builder.SameAs(last)` — the XR backend does).
- **One hand per action.** With "any device", the action follows one tracker while it is there (the
  lowest-numbered one first); bind `@xr0:hand` and `@xr1:hand` (or the trackers by index) for each hand.
- Losing tracking (`ClearSkeleton`, an untracked skeleton) cancels the action with `TrackingLost`.
- Your own rigs: `SkeletonLayout.Create("glove", joints, parents, root)`; layouts are found by name, which is
  how recordings refer to them.
- Only `ScaleModifier` works on a skeleton (on the root's position); move or retarget skeletons in the game.

## Custom values

A `Custom` value carries a third-party device's own record — an `ICustomInputPayload` you write — next to four
numeric lanes and flags the device chooses:

# [C#](#tab/csharp)

```csharp
sealed class GloveBends : ICustomInputPayload
{
    public float[] Bends { get; init; }
    public string TypeId => "acme.glove/v1";
    public JsonNode ToJson() => new JsonArray(Bends.Select(b => (JsonNode)b).ToArray());
    public Variant ToVariant() => Variant.From(Bends);
}
CustomPayloads.Register("acme.glove/v1", json => new GloveBends { Bends = json.AsArray().Select(n => (float)n).ToArray() });

// In the backend: lane 0 = overall grip, lane 1 = index bend; actuated while gripping.
SetCustom("glove", 0, "bends", ActionValue.FromCustom(reading,
    ActionValueFlags.Present | ActionValueFlags.Valid | (grip > 0.5f ? ActionValueFlags.Actuated : 0),
    new Vector4(grip, 0, 0, 0), new Vector4(reading.Bends[1], 0, 0, 0)));

var glove = EnhancedInputAction.Custom("glove");
context.Bind(glove, "@glove:bends");
GloveBends bends = glove.ReadCustom<GloveBends>();
```

# [GDScript](#tab/gdscript)

Implement and register the custom payload in the C# backend. `ToVariant()` defines the data passed to GDScript. The caller reads the configured Glove action with `EnhancedInput.get_custom("glove")`.

---

- Triggers take actuation from the device's `Actuated` flag; field-targeted triggers and the numeric modifiers
  work on its lanes (`Field = ValueField.Lane1`…).
- A value without `Present` (or `ClearCustom`) ends the action canceled.
- Recordings write the record with `ToJson()` and read it back with the reader registered for its `TypeId`;
  an unregistered type is skipped with a warning (the rest of the recording still loads).

## Enum options

An `Enum` action has **options** (`InputEnumOption`: an `Id` and a `DisplayName`). Bindings select an
option **by id** (`ActionBinding.OptionId`, or `.Selects("first")` in code), so reordering options never changes
what a binding selects, and neither does renaming one once its `Id` is set (an empty `Id` follows the display
name). Option 0 is a real option. A binding with triggers selects its option only while they trigger ("hold to
switch" switches when the hold completes).

| Selection | Behaviour |
|---|---|
| `WhileHeld` | The held selector's option; the default option (`DefaultOptionId`, else the first) when none is held |
| `Latch` | The held selector's option, **kept** after release (present, not actuated, flagged `Latched`) |
| `Direct` | Each binding's value, rounded, is the index — rotary and multi-position selectors; the last valid one is kept |

When a selector is pressed while another is held, the one pressed last wins, and the change is a change
(an `OnChange` action raises Triggered). An index or id the action does not have follows `InvalidOption`:
`UseDefault`, `KeepCurrent` or `Clamp`. Read the option with `ReadOption()` (index), `ReadOptionId()`.

## Integers

An `Integer` action rounds after its modifiers by `IntegerRounding` — `Round` (halves away from zero),
`Floor`, `Ceiling` or `Truncate` — and clamps to `IntegerMinimum`…`IntegerMaximum` when `ClampInteger` is on.
Values are exact up to ±16,777,216 (2^24) and saturate beyond. Bindings combine by accumulation as usual
(`Sum` adds counts).

## Modifiers and triggers

Modifiers change **one field** each — `Field` (default `Primary`: a pose's position, a ray's direction, a
contact's position) — and only the fields they support for the kind (`SupportedFieldsFor`); the editor only
offers those and the validator reports the rest, which are skipped.

| Modifier | Pose2D / Pose3D | Ray3D | TouchContact / PenSample | Enum |
|---|---|---|---|---|
| Scale | Position, Velocity, AngularVelocity | Direction (kept a unit vector), Origin | Position, Delta, Velocity*, Pressure | — |
| Deadzone | Velocity, AngularVelocity | — | Delta, Velocity*, Pressure | — |
| Normalize | — | Direction | — | — |
| RotationOffset | Rotation (3D), Heading (2D) | Direction | — | — |
| Sensitivity | Velocity, AngularVelocity | — | Delta | — |
| Quantize | Position | — | Position | — |
| Remap | Position | — | Pressure | — |

Triggers take actuation from the value's **flags**: Pressed fires when a contact begins or a pose becomes
tracked, Released when the finger lifts, Hold while it stays down. Tracking loss and system cancellations end
actions **canceled**, never released. `ChangedTrigger` compares every field, flag and the phase (a
controller turned in place is a change). `ThresholdTrigger`, `DistanceTrigger` (position displacement),
`FlickTrigger` and `ReleaseVelocityTrigger` can watch a chosen field — a contact's pressure, a pose's
velocity.

## Recording, injection and tools

`InjectInput(action, ActionValue)` and `StartInjecting` take whole structured values. Plain numbers
(`InjectInput(action, 2f)`, an `InputEventAction`) select an enum option by index; other structured kinds cannot
be made from numbers, so those are ignored with a warning, as is a value of another kind (only its numbers are
kept). Recordings (format 3)
keep every lane, flag, the phase, the sample and the record (skeleton or custom payload) of injected values,
committed poses, skeletons and custom values as one entry each, and each enum action's selection when
recording starts; replays stamp samples with their recorded moments (so the spacing between samples is the
same). A recording of another format is refused.

\* Velocity: touch contacts only (pen samples have none).

The profiler shows structured values by field, with flags, phase and sample information, which field each
modifier changed (or that it was skipped), and why a pose or ray reading was not coherent. The Inspector groups
the value kinds (Discrete, Numerical, Rotation, Spatial, Contact, Tracking & devices), shows the Enum and Integer settings of the kind chosen, and offers a binding's option ids as a
dropdown.

GDScript: `get_int`, `get_option`, `get_option_id`, `get_pose` (Transform3D), `get_pose_data`,
`get_pose2d` (Transform2D), `get_pose2d_data`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton` (with a
`joints` array), `get_joint` (Transform3D by name), `get_custom` (lanes and the record's `ToVariant()`)
— the dictionaries carry `present`, `valid`, `actuated`, `flags` and `timestamp` — plus `is_present` and
`is_value_valid`, each with a `_for(player)` variant.

## Performance

Structured ticks allocate nothing in steady state. Numeric actions store only their numbers, so their ticks
cost the same as before (within measurement noise; the opt-in benchmarks in
`GodotEnhancedInput.Tests/Pipeline/PerformanceTests.cs` compare both).
