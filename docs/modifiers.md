# Modifiers

![Scale modifier settings in the Godot Inspector](assets/editor/ScaleModifier.png)

A modifier changes a value. Put modifiers on an `ActionBinding` to change one source's value
before that binding's triggers, or on an `EnhancedInputAction` to change the combined value before the
action's triggers. They run in list order; a disabled modifier (`Enabled` off) passes values
through, and its memory is cleared while it is off, so it starts afresh when switched back on. Modifiers that remember earlier ticks keep that memory per binding and per player, so
one modifier resource can be shared.

| Modifier | What it does | Settings |
|---|---|---|
| `DeadzoneModifier` | Below `Lower` → 0; between `Lower` and `Upper` → stretched to 0…1; above `Upper` → 1. **Axial** works per component, **Radial** on the vector's length. With **`Adaptive`** it learns where a drifting stick rests and how much it jitters there, and centres a radial deadzone on that point with a radius just above the jitter (between `MinDeadzone` and `MaxDeadzone`); it learns only while the stick rests near the centre and still. | `Shape`, `Lower`, `Upper`, `LowerSetting`; `Adaptive`, `MinDeadzone`, `MaxDeadzone`, `LearnRadius`, `LearnRate`, `Margin`, `RestSeconds`, `StillThreshold`, `MaxCenterOffset`, `FreezeLearning` |
| `ScaleModifier` | Multiplies per component (sensitivity, axis weighting). Also, when on: by `ReferenceDpi / screen DPI` (**`ByScreenDpi`**: the same hand movement turns the camera equally on any screen; `user.View.ScreenDpiOverride` wins), by `tan(fov/2) / tan(reference/2)` of the view camera (**`ByFieldOfView`**: aiming feels the same zoomed), by the tick's delta time (**`ByDeltaTime`**: a rate into a per-tick amount; delta sources are left alone unless `ScaleDeltaValues`). Put a delta-time scale on the held inputs' bindings when an action mixes them with mouse motion: on the action it cannot tell them apart and slows the mouse too (the validator warns). | `Scale`, `ScaleW`, `ByScreenDpi`, `ReferenceDpi` (96), `ByFieldOfView`, `ReferenceFov` (75), `ByDeltaTime`, `ScaleDeltaValues` |
| `NegateModifier` | Flips the sign of the chosen components: "invert Y" in a settings menu (X becomes −X). Swapping X and Y is `SwizzleModifier`. | `X`, `Y`, `Z` |
| `SwizzleModifier` | Reorders or swaps components (`XYZ`, `YXZ`, `XZY`, `ZYX`, `YZX`, `ZXY`). A key feeds X; `YXZ` puts it on Y. The named orders leave W; **`Custom`** picks all four from `Components`, each the index of the component it takes (0 = X … 3 = W; any other number gives zero): `(3, 0, 1, 2)` moves W to the front, `(0, 1, -1, -1)` keeps X and Y only. | `Order`, `Components` |
| `SmoothingModifier` | **Average** or **Median** (single spikes ignored) of the last N ticks; **Exponential** follow at a rate per second (a low-pass); **RateLimit**: at most `MaxRate` units per second (with `ReturnRate`, a different rate back towards the centre: keyboard steering that reaches full lock in 0.3 s and centres in 0.1 s; crossing from one side to the other returns at `ReturnRate`, then rises at `MaxRate`); **HighPass**: the input minus its slow drift (a creeping bias fades); **Adaptive** (a 1€ filter): steady at rest, quick in a fast move — for pointers, aim and tracked values. Rotations (quaternion actions, a pose's rotation, a ray's direction) are followed along the shortest arc; in HighPass a rotation gives the turn from that slow follow to the input (no turn once it is held still). Works on poses, rays, contacts and pens too. **`Predict`** (seconds) moves the output on by its estimated velocity, making up for the lag smoothing adds — for tracked hands and pointers (values, not rotations; not HighPass). Rotations follow `Rate` in every mode but RateLimit. Stateful modifiers (smoothing, integrate, an adaptive deadzone, hysteresis, latch, differentiate, gyro calibration) take a sample that is not a number (NaN, an infinity) as no input, so it cannot stay in their memory. | `Mode`, `Samples`, `Rate`, `MaxRate`, `ReturnRate`, `MinCutoff`, `SpeedResponse`, `Predict` |
| `CurveModifier` | Remaps each component through a response curve: a Godot `Curve` (Bezier, straight pieces; sampled at the magnitude with the sign kept, or at the signed value when `Symmetric` is off), or with **`Shape` Exponent** `sign(v)·|v|^e` (>1 fine control near the centre, <1 boosts small inputs). **`Radial`** shapes the vector's length instead (with `CurveX` or `Exponent.X`) and keeps its direction — for sticks, whose diagonals a per-axis curve bends towards the axes; a 4D value's length includes W. | `Shape`, `CurveX`, `CurveY`, `CurveZ`, `Symmetric`, `Exponent`, `Radial` |
| `NormalizeModifier` | **Unit**: scales to unit length; very short vectors become zero. With `OnlyIfLonger`, only shortens vectors longer than 1 (stops fast diagonals without changing analog magnitudes). Or a stick's gate shape, on X and Y (Z passes through): **CircleToSquare** — a full diagonal of a round gate reaches (1, 1), as fast on each axis as straight; **SquareToCircle** — a square gate's (or keys') corner comes onto the circle, so diagonals are not faster. | `Mode`, `MinLength`, `OnlyIfLonger` |
| `ClampModifier` | Clamps each component to a range. | `Min`, `Max` |
| `WorldAxesModifier` | Places a 2D input in 3D: `GroundXZ` maps (x, y) → (x, 0, y), so up on a stick (−Y) becomes −Z, Godot's forward; `UprightXY` maps to (x, −y, 0). Use on an `Axis3D` action. | `Plane` |
| `ViewRelativeModifier` | Rotates a world direction by the player's view, so forward is "away from the camera" — or, with `RelativeTo` **NodeInGroup**, by the first node of a group (a vehicle, the character's facing; a Node2D turns a 2D value by its rotation). `YawOnly` uses only the heading (stays on the ground). | `RelativeTo`, `Group`, `YawOnly` |
| `PointerSpaceModifier` | Converts a pointer position (viewport pixels, from `MousePosition` or a touch position) to 0…1 viewport coordinates, −1…1 centred coordinates, 0…1 within a rect, or 2D world coordinates through the viewport's canvas transform. Uses the player's `PointerViewport` (its own by default) for split screen and SubViewports. | `Space`, `Rect` |
| `RemapModifier` | Maps each component linearly from an input range to an output range (a pedal resting at −1 onto 0…1, a throttle onto 0…100), optionally clamped. | `InputMin`, `InputMax`, `OutputMin`, `OutputMax`, `Clamp` |
| `CalibrationModifier` | Maps measured min / centre / max readings to −1…0…1 per component, for worn sticks, wheels and pedals. | `Min`, `Center`, `Max` |
| `SensitivityModifier` | Scales by a sensitivity the player chose (a profile setting) and optionally inverts X or Y by yes/no settings. Use one setting per device group. **`SettingX`** and **`SettingY`** add separate horizontal and vertical sliders, times the main one. On a quaternion action it scales the rotation's angle (as `ScaleModifier` does). | `Setting`, `SettingX`, `SettingY`, `Scale`, `InvertXSetting`, `InvertYSetting` |
| `AccelerationModifier` | **Speed**: pointer acceleration, gain `1 + Acceleration · speed^Exponent`, capped at `MaxGain`; slow movement stays 1:1. **EdgeRamp**: turn acceleration for look sticks — once the stick has stayed past `EdgeThreshold` for `RampDelay`, the gain rises to `MaxGain` over `RampTime`, and drops back when the stick leaves the edge. Speed is per second for movement (mouse motion, drags) and the value's own length for held values (a stick at half is speed 0.5), so the gain does not change with the frame rate. | `Mode`, `Acceleration`, `Exponent`, `MaxGain`, `EdgeThreshold`, `RampDelay`, `RampTime` |
| `AntiDeadzoneModifier` | Lifts small non-zero values to `Minimum` and scales the rest into `Minimum…1`, to cancel a deadzone applied later (on all four components, like `DeadzoneModifier`). | `Shape`, `Minimum` |
| `QuantizeModifier` | Rounds to steps (a throttle in 10 % notches); a direction to the nearest of N (4- or 8-way sticks), turned by `AngleOffset` (45° with 4 gives the diagonals); or **DominantAxis**: only the strongest component stays (four-way movement with analog strength). **`SnapAngle`** snaps a direction only within that many degrees of one, else leaves it free — walking straight is easy and the stick still moves freely in between (0: always snap). **`StickyDegrees`** (directions) and **`AxisMargin`** (dominant axis) keep the last choice until the stick is clearly past the border, so a stick held near a diagonal does not flicker between two directions. | `Mode`, `Step`, `Directions`, `AngleOffset`, `SnapAngle`, `StickyDegrees`, `AxisMargin` |
| `HysteresisModifier` | Holds the output still until the input moves more than `Band` away — removes jitter without smoothing lag. | `Band` |
| `IntegrateModifier` | Adds the value up into a position (mouse motion into an aim offset, a stick into a throttle that stays put), clamped, optionally returning to zero. | `Min`, `Max`, `PerSecond`, `ReturnRate` |
| `DifferentiateModifier` | Outputs the change since the previous evaluation (a tracked position into movement), all four components. With `PerSecond` it is a rate: changes that arrive at input events, where no time passes, are added up and divided by the time that passes next, so 0.5 in 20 ms reads 25 per second. | `PerSecond` |
| `GyroCalibrationModifier` | Learns a gyroscope's resting bias while the device is still and subtracts it, removing drift. Put it first on a gyroscope binding. The first bias waits until the reading has held steady for `RestSeconds`, so a pad that is moving when the binding starts is not taken for drift (the reading passes through uncorrected until then). A reading that is not a number counts as zero. | `StillThreshold`, `LearnRate`, `RestSeconds` |
| `GyroSpaceModifier` | Gyro aiming: turns a gyroscope's angular velocity into yaw (X), pitch (Y) and roll (Z) in a space — **Local** (the pad's own axes), **Player** (yaw about gravity's up within the pad's up–forward plane: a tilted pad still yaws as the body turns, leaning it sideways changes nothing) or **World** (yaw about the world's up, pitch about the pad's right axis laid level). Player and World read the device's gravity from another action (`Gravity`, pointing down in the gyroscope's axes); without it, Local. | `Space`, `Gravity`, `UpAxis`, `RightAxis` |
| `SpringDamperModifier` | Follows the input like a mass on a spring: `Frequency` sets how fast, `DampingRatio` how it settles (1 = no overshoot, less = overshoot and wobble). Keeps momentum, unlike smoothing — steering, a leaning camera, a cursor with weight. Frame-rate independent and stable at every setting and frame length (each step follows the spring's exact motion). | `Frequency`, `DampingRatio` |

## Other actions and logic

| Modifier | What it does | Settings |
|---|---|---|
| `CombineModifier` | Combines the value with another action's: **Multiply** by its strength (an analog sprint, aiming slowing the look), **Add** it (an offset), **Blend** towards it by `Weight`, the **Strongest** per component, **Gate** (only while it is triggered) or **Block** (zero while it is triggered). | `Action`, `Operation`, `Weight` |
| `BranchModifier` | Runs one of two modifier chains, `Then` or `Else`, as a condition holds: another action triggered, an Enum action on an option, a player setting on, a control scheme active, or any [`InputCondition`](conditions.md) (`Condition` **Condition**, `When`: "Aim held and a gamepad in use"). **OptionCases** runs one chain per option of an Enum action (`Cases`: each an option id and its modifiers; `Else` when none is for it) — a switch over a fire mode, a gear, a stance. Or **Blend**s `Then` and `Else` by a weight from `WeightFrom`: another action's strength, a fixed `Weight`, or a player setting (0…1, a slider). An empty chain passes the value through. A chain chosen again after another one ran starts from a fresh memory (a smoothing in it follows the value from where it is now). | `Condition`, `Action`, `Option`, `Setting`, `ControlScheme`, `When`, `Mix`, `WeightFrom`, `Weight`, `Then`, `Cases`, `Else` |
| `LatchModifier` | Keeps a value: **LastNonZero** (a facing direction that stays after the stick is let go, optionally forgotten after `ForgetAfter`), **Peak** (the strongest recent value, held `HoldSeconds`, then falling at `DecayRate`), **Sample** (while `Action` is triggered, the value it began with). | `Mode`, `ForgetAfter`, `HoldSeconds`, `DecayRate`, `Action` |

A modifier that reads another action (`ReadsOtherActions`) makes its action be evaluated at the steps of a tick
where what it reads changes (at every step when that cannot be known), as condition triggers do, so it sees the other
action's changes in order. The validator reports one with no
action, or whose action is bound nowhere. A modifier of your own counts as reading other actions until it overrides
`ReadsOtherActions`; override it to return false when it reads only its own value.

Modifiers know the **nature** of what they receive (`context.Nature`: state, delta or absolute; see
[sources](sources-and-devices.md#value-natures)), so the same modifier can treat a held stick and a
mouse movement correctly.

## Rotations

| Modifier | What it does | Settings |
|---|---|---|
| `RotationConvertModifier` | Converts Euler angles (radians) ↔ quaternion, degrees → radians, rotation vector (axis × angle, as gyroscopes give) ↔ quaternion. Lets any rotation source drive any rotation action. | `Conversion` |
| `RotationOffsetModifier` | Turns a quaternion by a fixed offset (a controller's grip angle, a sensor mounted sideways), applied in the rotation's own frame or before it; the offset can come from player settings (`<prefix>_x/_y/_z`, degrees) for a "recenter" option. | `OffsetDegrees`, `Local`, `SettingPrefix` |

`DeadzoneModifier`, `ScaleModifier`, `NegateModifier` and `NormalizeModifier` understand rotations: on a
`Quaternion` action they work on the rotation angle instead of on the four raw numbers: a deadzone
ignores small rotations (its `Lower` is a fraction of half a turn, so 0.03 is about 5°), a scale of 0.5
halves the turn, negate inverts it, normalize keeps it a unit quaternion. `SmoothingModifier` follows a rotation
along the shortest arc (Exponential mode at a rate of 20 per second is a quick, frame-rate independent follow).

## Structured values

On [structured actions](structured-values.md) (poses, rays, contacts, pens) a modifier changes **one
field** — its `Field`, by default the kind's first (a pose's position, a ray's direction) — and only fields it
supports (`SupportedFieldsFor`): Scale, Deadzone, Normalize, RotationOffset, Smoothing (positions, velocities,
pressure, and rotations along the shortest arc), Sensitivity, Quantize and Remap have fields there; the others are numeric only and are skipped (the
validator says so, the profiler marks them skipped, and the editor does not offer them). Custom values are the
exception: every modifier works on their four lanes; on a Skeleton only Scale works, on the root position. Flags are never numbers, so no modifier can change
whether a pose is tracked. Enum actions take no modifiers. To support structured kinds in your own modifier,
override `SupportedFieldsFor(kind)` (and `WorksOnRotations`, or `TreatsAsRotation(field)` per field, if it works on
rotations).

## Which kinds a modifier works on

Every modifier says which value kinds it works on with `SupportedFieldsFor(kind)`: `Primary` for a numeric kind (the
whole value), the fields it can change for a structured one. `SupportsValueKind(kind)` and `Supports(kind, field)` are
read from it and nothing else, and every part of the plug-in follows them alike:

- **the runtime** runs a modifier only on a kind it supports, numeric or structured, and skips it otherwise (the
  profiler shows it as skipped);
- **the validator** reports a modifier on a kind it does not support (*Modifier cannot apply*), on a binding or on the
  action, for numeric and structured actions alike, and inside a `BranchModifier`, against the kind the branch hands
  its chains: the action's on a numeric action, the field's on a structured one (a number, a vector or a rotation). A
  disabled modifier, or any inside a disabled branch, is not reported: it never runs;
- **the editor** offers a modifier type only for the kinds it supports, and a sequence graph warns about a modifier
  wired into a step whose value it cannot take.

`FieldMaskModifier` is the one exception to fields: on a structured action it works on the whole value (it drops the
fields in `Fields`), so its own `Field` is not read and the validator does not check it. It works on every structured
kind and on no numeric one.

A modifier never claims a field its kind does not have (a pen sample has no velocity, so no modifier offers one there).
Triggers look at the whole value, except those that measure one quantity (`ThresholdTrigger`, `DistanceTrigger`,
`FlickTrigger`, `ReleaseVelocityTrigger`): their `Field` picks it on a structured action, and the validator warns when
the kind does not have that field (the trigger then reads zero).

On a `Quaternion` action every modifier gives a rotation or none: whatever the modifiers do to the four numbers, the
action's value is made a unit quaternion again (a zero result stays no rotation). Only the rotation-aware modifiers listed
under [Rotations](#rotations) treat the value as a rotation; the others work on the raw numbers.

## Four components

A modifier works on four components (X, Y, Z, W). On a 4D action, W is changed only by the modifiers that work on all
four: `ScaleModifier` (`ScaleW`), `NegateModifier` (`W`), `CurveModifier` (**Radial**), `NormalizeModifier` (**Unit**),
`RotationOffsetModifier` (a non-zero offset turns the value as a quaternion),
`DeadzoneModifier` (unless **Adaptive**, which works on a stick's X and Y), `AntiDeadzoneModifier` (axial per component,
radial on the 4D length), `DifferentiateModifier`, `SpringDamperModifier`, `LatchModifier`,
`CombineModifier`, `BranchModifier`, `RotationConvertModifier` and `SwizzleModifier` (**Custom** order). The others —
Acceleration, Calibration, Clamp, GyroCalibration, GyroSpace, Hysteresis, Integrate, PointerSpace, Quantize, Remap,
Sensitivity, Smoothing (outside rotations), ViewRelative and WorldAxes — change X, Y and Z and leave W as it is.

`FieldMaskModifier` works on the whole value instead: it drops the fields in `Fields` (a pose's rotation, a contact's
pressure, a ray's origin) — they read as zero and their tracking flag is cleared, so a pose without its rotation reads
as position-only. It is offered for structured actions only.

## Recipes

**Four keys as four bindings** (instead of a `KeyAxis2D` source), with `Sum` accumulation:

| Key | Modifiers |
|---|---|
| D | — |
| A | Negate |
| S | Swizzle `YXZ` |
| W | Swizzle `YXZ`, Negate |

**Camera-relative movement on a 3D action:** stick → `DeadzoneModifier` (radial) on the binding;
`WorldAxesModifier` then `ViewRelativeModifier` on the action.

To preserve analog strength outside a radial deadzone, set `DeadzoneModifier.RescaleRadial = false`.
Magnitudes below `Lower` become zero. Magnitudes at or above it keep their original length up to `Upper`.

For captured mouse look, use `mouse:screen_motion` → `SensitivityModifier` (`mouse_sensitivity`, `invert_look_y`), optionally
a `ScaleModifier` with `ByScreenDpi`, `AccelerationModifier` and a `ScaleModifier` with `ByFieldOfView`. Stick look: `JoyStick` Right → radial
deadzone → `CurveModifier` (`Shape` Exponent) → `ScaleModifier` with `ByDeltaTime` → `SensitivityModifier` (`stick_sensitivity`, degrees per
second as `Scale`).

**Gyro aiming:** `pad:gyroscope` → `GyroCalibrationModifier` → `GyroSpaceModifier` (Player, with the pad's gravity as its `Gravity` action) → `HysteresisModifier` → `SensitivityModifier`.
Godot 4.8 calibrates pad gyroscopes itself (automatic calibration is on by default): leave the
`GyroCalibrationModifier` out for pads unless you turn Godot's calibration off
(`Input.SetJoyMotionSensorsAutoCalibrationEnabled`), or the bias is removed twice. Phones and tablets
(`device:gyroscope`) still need it.

**Motion steering with weight:** `pad:orientation` (a fused orientation, see
[sources](sources-and-devices.md#fused-orientation)) on a Quaternion action → `RotationConvertModifier`
to Euler → `SpringDamperModifier`.

**Worn pad:** `pad:left_stick` → `DeadzoneModifier` with `Adaptive` on instead of a fixed deadzone.

**Velocity-based sensitivity** (faster mouse movement turns further) is `AccelerationModifier`.

**Opposing directions** (left and right held together) are a setting of the source, not a modifier:
see [opposing inputs](sources-and-devices.md#opposing-inputs).

**Pedal:** `pad:axis2` → `CalibrationModifier` (or a `DeviceProfile` calibration) → `RemapModifier` −1…1 → 0…1.

## Writing your own

To snap a stick to eight directions, add a Quantize modifier in **Directions** mode and set **Directions** to 8. For custom C# behavior, override `InputModifier.Apply`. Preserve the zero vector, snap the input angle in increments of π/4, and return a vector at that angle with the original magnitude.

Override **`Apply(Vector4 value, in ModifierContext context)`**: it is the one the pipeline calls and it sees all four
components (a value with fewer has the rest zero: return them unchanged). It is the only extension signature.
**`Run`** is for calling a modifier, not for writing one: it applies the
modifier only when it is `Enabled`, which is what the pipeline does; call `Run` when you chain modifiers yourself (a tool,
a test, another modifier).

Override `SupportedFieldsFor(kind)` to say which kinds your modifier works on (see
[above](#which-kinds-a-modifier-works-on)): by default every numeric kind and the lanes of a custom value.

Mark it `[Tool]` and it appears in the Inspector's *Add Modifier…* menu. Leave out `[GlobalClass]`
unless you also want it in *Create New Resource*.

`context` gives the action's value kind, the tick's delta, the player and a `ModifierMemory` for
anything that must survive between ticks (never store it in fields of the resource). Keep your own state in one class
and read it with `context.Memory.GetCustom<MyState>()`: it is created the first time and kept per binding and per
player; `TryGetCustom<MyState>(out var state)` reads it without creating it. That is the memory's whole extension
contract: the samples and previous values the built-in modifiers keep are internal. A tick may evaluate a modifier more than
once (every step of a tick); `context.IsFrameSample` is true on the tick's last.

The memory starts over by itself (everything forgotten, the custom state dropped) when the binding's input is cut off
rather than released (a device lost), while the binding is hidden (a blocking context, a pause, a disabled action, a
binding the layout disables or the control scheme leaves out), while the modifier itself is disabled (`Enabled` off),
for a chain of a `BranchModifier` when it is chosen again after another chain ran, and, for an action's own modifiers,
when the action is cut off with no input left or all its bindings are hidden. A context removed and added again, and a
binding whose source or modifier list changes, get a new memory. An ordinary release does not reset it. A state that is
dropped or replaced is not disposed, so keep nothing in it that needs releasing.

Diagnostics hand out copies of a memory (`InputUser.Diagnostics.GetModifierMemory`); the plug-in never runs a modifier
on a copy. A copy holds the same custom state object as the live memory, unless the state implements `ICloneable`, in
which case the copy holds its `Clone()`. That is only as deep as your `Clone` makes it: clone the lists and objects the
state changes too.

### When a stage of your own fails

A modifier, trigger, condition (`PredicateCondition` included) or sequence node of your project can fail while a binding
is evaluated: it throws, a modifier gives a component that is not finite (`NaN`, ±infinity) from a finite value, or a
trigger or node gives a phase or result that is not one of its enum's values. The player then **refuses the binding for
that evaluation**, as it does a binding that nests too deep ([limits](limits.md#nested-graphs)):

- The binding gives nothing: its later stages do not run, and no part of the failed value reaches the action. Zero is a
  valid value, not a failure. Hardware input is never refused: only what your stage gave.
- **Its memory starts over**: every modifier, trigger and sequence memory of that binding, with the custom state of each
  (`GetCustom` gives a new one). When the failing stage is one of the action's own modifiers or triggers, only the
  action's own memories start over; its bindings keep theirs. Other bindings, actions and users are not touched.
- An action that this binding was carrying, with no other binding giving it input, ends **canceled** with
  `InputEndReason.BindingChanged`, never released or completed. An action that was not active raises nothing. An action
  another binding still carries goes on. A structured action does the same; a touch contact ends with a canceled sample.
- Input that the binding consumed before it failed stays consumed while it is held, so a lower context's action does
  not start because the binding above failed. It is let go when that input is released, loses tracking or disconnects,
  or when the binding's context goes away. A failing binding consumes nothing new: a key pressed (or pressed again), a
  pad, finger or controller that comes in while it fails goes to the contexts below it.
- Once the binding evaluates normally again it consumes as any binding does, input already held included: an action
  below that has it is taken away (`Blocked`), not released.
- Once the binding evaluates normally again, input that is still held starts the action **as held all along**: there is
  no new press (`WasPressed` stays false), a one-shot trigger does not fire again, and a hold or tap starts timing over.
  Nothing is buffered while the binding fails.
- The failure is **logged once** when the binding starts failing and once when it evaluates normally again. The same
  failure coming back after that is logged once more, and then no longer; a different failure is logged as new. This
  is remembered for as long as the binding stays in its context: a rebuild of the bindings (a rebind, a layout or
  control scheme change) keeps it, so a failure that goes on is not logged again. A context removed and added back
  starts afresh, so its failing binding is logged once more.

What your stage did outside its memory before it failed (a sound it played, a counter in another object, a message it
sent) is yours to undo: the plugin resets only the memory it keeps for the stage. A failure the runtime cannot go on
from (out of memory, out of stack) is not refused. A failure of the plugin's own code is not refused either: it reaches
the caller of the tick (the host still ticks its other users, then throws the first such exception). Such a failure is
not rolled back: what the failed tick changed before it stays as it is, and an event that tick did not raise is not
raised later (an action can already be started without its `Started` having been raised). The next tick goes on from
there without raising anything twice.

The same goes for the properties the player reads when it compiles the bindings (`Role`, `ReadsOtherActions`,
`CollectActions`, `CollectConditions`, `SupportedFieldsFor` and the like): if one throws, that binding is left out of the
plan (logged once), with nothing guessed for it, and the other bindings compile. It is tried again whenever the player
compiles its bindings: a context added, removed or edited, a rebind, a layout or control scheme change, an edit to the
binding's lists, or `InputUser.RefreshBindings()`. The [validator](recording-and-tools.md#validation) reports such a binding as an
error with the rule `stage-threw`, and goes on checking the others. A `Describe` that throws shows the stage's type name
instead (logged once per type). `TryGetProgress` is the exception: what it throws reaches the caller of
`GetTriggerProgress`, as documented there.

Triggers have the same typed state: `context.Memory.GetCustom<MyState>()` and `TryGetCustom` on a `TriggerMemory`,
dropped when the memory resets.

This example implements the custom stage in C#. Once it is added to a binding
or action, both C# and GDScript read the processed action through the user.

```csharp
[Tool]
public partial class PeakHoldModifier : InputModifier
{
    private sealed class Peak { public float Value; }

    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var peak = context.Memory.GetCustom<Peak>();
        peak.Value = Mathf.Max(peak.Value - (float)context.Delta, value.Length());   // falls one unit per second
        return value.Length() > 0f ? value.Normalized() * peak.Value : value;
    }
}
```
