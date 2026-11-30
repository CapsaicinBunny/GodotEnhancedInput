# Structured values

Most actions are numbers: on/off, an axis, a stick, a rotation. Some input is a **record** whose parts
belong together — a tracked controller's position, rotation and velocities, a pointing ray, one finger on a
screen, a pen sample — or a **choice** rather than a number, like a gear or a fire mode. Seven value kinds
cover them:

| Kind | What it is | Typical source |
|---|---|---|
| `Integer` | A whole number | `touch:count`, `pad:touchpad/fingers`, a virtual control |
| `Enum` | One of the action's named options | buttons that select options, a rotary selector |
| `Pose2D` | Position and heading in 2D, with velocities | `pose2d(position, heading)` |
| `Pose3D` | Tracked position and rotation, velocities and tracking state | `pose(@xr:aim)`, `pose(@eye:head)` |
| `Ray3D` | Origin and unit direction | `ray(@xr:aim)`, `ray(mouse:position)` |
| `TouchContact` | One finger: position, delta, velocity, pressure, phase | `touch:contact`, `touch2:contact` |
| `PenSample` | Position, delta, pressure, tilt, eraser | `pen:sample` |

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

Numeric kinds have no flags and no extra lanes, and their actions store only their numbers — they cost
exactly what they did before structured values existed.

## One sample from one place

**Bindings are never mixed.** A structured action's value is one whole sample from one binding, its
**owner**: the binding that gave the value last time, while its sample is present; else the first actuated
binding in priority order (for options: the selector pressed last); else the first present one. The owner
gives both the value and the phase. `Accumulation` does not apply.

**Poses and rays read every part from one device.** `pose(@xr:aim)` expands to
`@xr:aim/position`, `/orientation`, `/linear_velocity` and `/angular_velocity`; with two controllers the
reading picks one (the one it already follows while it is there, else the lowest-numbered one that has the
pose) and reads all parts from it — never the left controller's rotation with the right one's position.
Parts that name different devices are refused by the validator unless the source's **Allow Mixed Devices**
is on.

**Samples are committed whole.** A backend writes a pose with `SetPose(type, index, poseName, pose)`
(`ClearPose` when tracking is lost): every part is written as one group that no evaluation step splits, with
one sequence number. A reading whose parts carry different sequences (say, one pose's position and another
pose's rotation) is present but not valid. `XRInputBackend` and `EyeTrackerBackend` commit their poses this
way; the individual channels (`@xr:aim/orientation`…) are still there for numeric actions.

## Touch contacts

`touch:contact` follows one finger through its life: **Began**, **Moved** or **Stationary**, then **Ended**
— or **Canceled** when the system takes the touch away (an incoming call, a system gesture).

- On any finger, `ContactSelection` decides which: `LockedUntilRelease` (default: the first finger down,
  kept until it lifts), `First` (down longest) or `Latest`. `touch2:contact` follows finger 2.
- A contact that began in a frame reads as Began until the frame ends, so code that polls once per frame
  sees it start.
- The final sample is always delivered: the action **completes** with the Ended sample (or **cancels**
  with the Canceled one, reason `SystemCanceled`), and that sample stays the reading for the rest of its
  frame. Another finger takes over in the next frame.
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

## Enum options

An `Enum` action has **options** (`InputEnumOption`: an `Id` and a `DisplayName`). Bindings select an
option **by id** (`ActionBinding.OptionId`, or `.Selects("first")` in code), so reordering or renaming
options never changes what a binding selects. Option 0 is a real option.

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
| Scale | Position, Velocity, AngularVelocity | Direction (kept a unit vector), Origin | Position, Delta, Velocity, Pressure | — |
| Deadzone | Velocity, AngularVelocity | — | Delta, Velocity, Pressure | — |
| Normalize | — | Direction | — | — |
| RotationOffset, RotationSmoothing | Rotation (3D), Heading (2D) | Direction | — | — |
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

`InjectInput(action, ActionValue)` and `StartInjecting` take whole structured values. Recordings (format 2)
keep every lane, flag, the phase and the sample of injected values, committed poses as one entry, and each
enum action's selection when recording starts; replays stamp samples with their recorded moments (so the
spacing between samples is the same). Format 1 recordings still load.

The profiler shows structured values by field, with flags, phase and sample information, and which field
each modifier changed. The Inspector groups the value kinds (Discrete, Numerical, Rotation, Spatial,
Contact), shows the Enum and Integer settings of the kind chosen, and offers a binding's option ids as a
dropdown.

GDScript: `get_int`, `get_option`, `get_option_id`, `get_pose` (Transform3D), `get_pose_data`,
`get_pose2d` (Transform2D), `get_pose2d_data`, `get_ray`, `get_touch`, `get_pen` (dictionaries with
`present`, `valid`, `actuated`, `flags` and `timestamp`), `is_present` and `is_value_valid` — each with a
`_for(player)` variant.

## Performance

Structured ticks allocate nothing in steady state. Numeric actions store only their numbers, so their ticks
cost the same as before (within measurement noise; the opt-in benchmarks in
`GodotEnhancedInput.Tests/Pipeline/PerformanceTests.cs` compare both).
