# Modifiers

A modifier changes a value. Put modifiers on an `ActionBinding` to change one source's value
before that binding's triggers, or on an `EnhancedInputAction` to change the combined value before the
action's triggers. They run in list order; a disabled modifier (`Enabled` off) passes values
through. Modifiers that remember earlier ticks keep that memory per binding and per player, so
one modifier resource can be shared.

| Modifier | What it does | Settings |
|---|---|---|
| `DeadzoneModifier` | Below `Lower` → 0; between `Lower` and `Upper` → stretched to 0…1; above `Upper` → 1. **Axial** works per component, **Radial** on the vector's length. With **`Adaptive`** it learns where a drifting stick rests and how much it jitters there, and centres a radial deadzone on that point with a radius just above the jitter (between `MinDeadzone` and `MaxDeadzone`); it learns only while the stick rests near the centre and still. | `Shape`, `Lower`, `Upper`, `LowerSetting`; `Adaptive`, `MinDeadzone`, `MaxDeadzone`, `LearnRadius`, `LearnRate`, `Margin`, `RestSeconds`, `StillThreshold`, `MaxCenterOffset`, `FreezeLearning` |
| `ScaleModifier` | Multiplies per component (sensitivity, axis weighting). Also, when on: by `ReferenceDpi / screen DPI` (**`ByScreenDpi`**: the same hand movement turns the camera equally on any screen; `InputPlayer.ScreenDpiOverride` wins), by `tan(fov/2) / tan(reference/2)` of the view camera (**`ByFieldOfView`**: aiming feels the same zoomed), by the tick's delta time (**`ByDeltaTime`**: a rate into a per-tick amount; delta sources are left alone unless `ScaleDeltaValues`). Put a delta-time scale on the held inputs' bindings when an action mixes them with mouse motion: on the action it cannot tell them apart and slows the mouse too (the validator warns). | `Scale`, `ScaleW`, `ByScreenDpi`, `ReferenceDpi` (96), `ByFieldOfView`, `ReferenceFov` (75), `ByDeltaTime`, `ScaleDeltaValues` |
| `DeltaTimeScaleModifier` | Now `ScaleModifier` with `ByDeltaTime` (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `ScaleModifier` |
| `NegateModifier` | Flips the sign of the chosen components: "invert Y" in a settings menu (X becomes −X). Swapping X and Y is `SwizzleModifier`. | `X`, `Y`, `Z` |
| `SwizzleModifier` | Reorders or swaps components (`XYZ`, `YXZ`, `XZY`, `ZYX`, `YZX`, `ZXY`). A key feeds X; `YXZ` puts it on Y. | `Order` |
| `SmoothingModifier` | **Average** or **Median** (single spikes ignored) of the last N ticks; **Exponential** follow at a rate per second (a low-pass); **RateLimit**: at most `MaxRate` units per second (with `ReturnRate`, a different rate back towards the centre: keyboard steering that reaches full lock in 0.3 s and centres in 0.1 s; crossing from one side to the other returns at `ReturnRate`, then rises at `MaxRate`); **HighPass**: the input minus its slow drift (a creeping bias fades); **Adaptive** (a 1€ filter): steady at rest, quick in a fast move — for pointers, aim and tracked values. Rotations (quaternion actions, a pose's rotation, a ray's direction) are followed along the shortest arc. Works on poses, rays, contacts and pens too. **`Predict`** (seconds) moves the output on by its estimated velocity, making up for the lag smoothing adds — for tracked hands and pointers (values, not rotations; not HighPass). | `Mode`, `Samples`, `Rate`, `MaxRate`, `ReturnRate`, `MinCutoff`, `SpeedResponse`, `Predict` |
| `ExponentCurveModifier` | Now `CurveModifier` with `Shape` Exponent (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `CurveModifier` |
| `CurveModifier` | Remaps each component through a response curve: a Godot `Curve` (Bezier, straight pieces; sampled at the magnitude with the sign kept, or at the signed value when `Symmetric` is off), or with **`Shape` Exponent** `sign(v)·|v|^e` (>1 fine control near the centre, <1 boosts small inputs). **`Radial`** shapes the vector's length instead (with `CurveX` or `Exponent.X`) and keeps its direction — for sticks, whose diagonals a per-axis curve bends towards the axes; a 4D value's length includes W. | `Shape`, `CurveX`, `CurveY`, `CurveZ`, `Symmetric`, `Exponent`, `Radial` |
| `NormalizeModifier` | **Unit**: scales to unit length; very short vectors become zero. With `OnlyIfLonger`, only shortens vectors longer than 1 (stops fast diagonals without changing analog magnitudes). Or a stick's gate shape, on X and Y (Z passes through): **CircleToSquare** — a full diagonal of a round gate reaches (1, 1), as fast on each axis as straight; **SquareToCircle** — a square gate's (or keys') corner comes onto the circle, so diagonals are not faster. | `Mode`, `MinLength`, `OnlyIfLonger` |
| `ClampModifier` | Clamps each component to a range. | `Min`, `Max` |
| `WorldAxesModifier` | Places a 2D input in 3D: `GroundXZ` maps (x, y) → (x, 0, y), so up on a stick (−Y) becomes −Z, Godot's forward; `UprightXY` maps to (x, −y, 0). Use on an `Axis3D` action. | `Plane` |
| `ViewRelativeModifier` | Rotates a world direction by the player's view, so forward is "away from the camera" — or, with `RelativeTo` **NodeInGroup**, by the first node of a group (a vehicle, the character's facing; a Node2D turns a 2D value by its rotation). `YawOnly` uses only the heading (stays on the ground). | `RelativeTo`, `Group`, `YawOnly` |
| `PointerSpaceModifier` | Converts a pointer position (viewport pixels, from `MousePosition` or a touch position) to 0…1 viewport coordinates, −1…1 centred coordinates, 0…1 within a rect, or 2D world coordinates through the viewport's canvas transform. Uses the player's `PointerViewport` (its own by default) for split screen and SubViewports. | `Space`, `Rect` |
| `FovScaleModifier` | Now `ScaleModifier` with `ByFieldOfView` (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `ScaleModifier` |
| `RemapModifier` | Maps each component linearly from an input range to an output range (a pedal resting at −1 onto 0…1, a throttle onto 0…100), optionally clamped. | `InputMin`, `InputMax`, `OutputMin`, `OutputMax`, `Clamp` |
| `CalibrationModifier` | Maps measured min / centre / max readings to −1…0…1 per component, for worn sticks, wheels and pedals. | `Min`, `Center`, `Max` |
| `SensitivityModifier` | Scales by a sensitivity the player chose (a profile setting) and optionally inverts X or Y by yes/no settings. Use one setting per device group. | `Setting`, `Scale`, `InvertXSetting`, `InvertYSetting` |
| `AccelerationModifier` | **Speed**: pointer acceleration, gain `1 + Acceleration · speed^Exponent`, capped at `MaxGain`; slow movement stays 1:1. **EdgeRamp**: turn acceleration for look sticks — once the stick has stayed past `EdgeThreshold` for `RampDelay`, the gain rises to `MaxGain` over `RampTime`, and drops back when the stick leaves the edge. | `Mode`, `Acceleration`, `Exponent`, `MaxGain`, `EdgeThreshold`, `RampDelay`, `RampTime` |
| `AntiDeadzoneModifier` | Lifts small non-zero values to `Minimum` and scales the rest into `Minimum…1`, to cancel a deadzone applied later. | `Shape`, `Minimum` |
| `QuantizeModifier` | Rounds to steps (a throttle in 10 % notches); a direction to the nearest of N (4- or 8-way sticks), turned by `AngleOffset` (45° with 4 gives the diagonals); or **DominantAxis**: only the strongest component stays (four-way movement with analog strength). **`SnapAngle`** snaps a direction only within that many degrees of one, else leaves it free — walking straight is easy and the stick still moves freely in between (0: always snap). | `Mode`, `Step`, `Directions`, `AngleOffset`, `SnapAngle` |
| `HysteresisModifier` | Holds the output still until the input moves more than `Band` away — removes jitter without smoothing lag. | `Band` |
| `IntegrateModifier` | Adds the value up into a position (mouse motion into an aim offset, a stick into a throttle that stays put), clamped, optionally returning to zero. | `Min`, `Max`, `PerSecond`, `ReturnRate` |
| `DifferentiateModifier` | Outputs the change since the previous evaluation (a tracked position into movement), all four components. With `PerSecond` it is a rate: changes that arrive at input events, where no time passes, are added up and divided by the time that passes next, so 0.5 in 20 ms reads 25 per second. | `PerSecond` |
| `DpiScaleModifier` | Now `ScaleModifier` with `ByScreenDpi` (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `ScaleModifier` |
| `GyroCalibrationModifier` | Learns a gyroscope's resting bias while the device is still and subtracts it, removing drift. Put it first on a gyroscope binding. | `StillThreshold`, `LearnRate` |
| `AdaptiveDeadzoneModifier` | Now `DeadzoneModifier` with `Adaptive` (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `DeadzoneModifier` |
| `SpringDamperModifier` | Follows the input like a mass on a spring: `Frequency` sets how fast, `DampingRatio` how it settles (1 = no overshoot, less = overshoot and wobble). Keeps momentum, unlike smoothing — steering, a leaning camera, a cursor with weight. Frame-rate independent and stable at every setting and frame length (each step follows the spring's exact motion). | `Frequency`, `DampingRatio` |

## Other actions and logic

| Modifier | What it does | Settings |
|---|---|---|
| `CombineModifier` | Combines the value with another action's: **Multiply** by its strength (an analog sprint, aiming slowing the look), **Add** it (an offset), **Blend** towards it by `Weight`, the **Strongest** per component, **Gate** (only while it is triggered) or **Block** (zero while it is triggered). | `Action`, `Operation`, `Weight` |
| `BranchModifier` | Runs one of two modifier chains, `Then` or `Else`, as a condition holds: another action triggered, an Enum action on an option, a player setting on, an input mode active, or any [`InputCondition`](conditions.md) (`Condition` **Condition**, `When`: "Aim held and a gamepad in use"). **OptionCases** runs one chain per option of an Enum action (`Cases`: each an option id and its modifiers; `Else` when none is for it) — a switch over a fire mode, a gear, a stance. Or **Blend**s `Then` and `Else` by a weight from `WeightFrom`: another action's strength, a fixed `Weight`, or a player setting (0…1, a slider). An empty chain passes the value through. | `Condition`, `Action`, `Option`, `Setting`, `InputMode`, `When`, `Mix`, `WeightFrom`, `Weight`, `Then`, `Cases`, `Else` |
| `LatchModifier` | Keeps a value: **LastNonZero** (a facing direction that stays after the stick is let go, optionally forgotten after `ForgetAfter`), **Peak** (the strongest recent value, held `HoldSeconds`, then falling at `DecayRate`), **Sample** (while `Action` is triggered, the value it began with). | `Mode`, `ForgetAfter`, `HoldSeconds`, `DecayRate`, `Action` |

A modifier that reads another action (`ReadsOtherActions`) makes its action be evaluated at every step of a
tick, as chord triggers do, so it sees the other action's changes in order. The validator reports one with no
action, or whose action is bound nowhere.

Modifiers know the **nature** of what they receive (`context.Nature`: state, delta or absolute; see
[sources](sources-and-devices.md#value-natures)), so the same modifier can treat a held stick and a
mouse movement correctly.

## Rotations

| Modifier | What it does | Settings |
|---|---|---|
| `RotationConvertModifier` | Converts Euler angles (radians) ↔ quaternion, degrees → radians, rotation vector (axis × angle, as gyroscopes give) ↔ quaternion. Lets any rotation source drive any rotation action. | `Conversion` |
| `RotationOffsetModifier` | Turns a quaternion by a fixed offset (a controller's grip angle, a sensor mounted sideways), applied in the rotation's own frame or before it; the offset can come from player settings (`<prefix>_x/_y/_z`, degrees) for a "recenter" option. | `OffsetDegrees`, `Local`, `SettingPrefix` |
| `RotationSmoothingModifier` | Now `SmoothingModifier` in Exponential mode, which follows rotations along the shortest arc (it is that, with this on). Kept so saved mappings load; Add modifier no longer offers it. | as `SmoothingModifier` |

`DeadzoneModifier`, `ScaleModifier`, `NegateModifier` and `NormalizeModifier` understand rotations: on a
`Quaternion` action they work on the rotation angle instead of on the four raw numbers: a deadzone
ignores small rotations (its `Lower` is a fraction of half a turn, so 0.03 is about 5°), a scale of 0.5
halves the turn, negate inverts it, normalize keeps it a unit quaternion.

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
`DpiScaleModifier`, `AccelerationModifier` and `FovScaleModifier`. Stick look: `JoyStick` Right → radial deadzone → `ExponentCurveModifier` →
`DeltaTimeScaleModifier` → `SensitivityModifier` (`stick_sensitivity`, degrees per second as `Scale`).

**Gyro aiming:** `pad:gyroscope` → `GyroCalibrationModifier` → `HysteresisModifier` → `SensitivityModifier`.
Godot 4.8 calibrates pad gyroscopes itself (automatic calibration is on by default): leave the
`GyroCalibrationModifier` out for pads unless you turn Godot's calibration off
(`Input.SetJoyMotionSensorsAutoCalibrationEnabled`), or the bias is removed twice. Phones and tablets
(`device:gyroscope`) still need it.

**Motion steering with weight:** `pad:orientation` (a fused orientation, see
[sources](sources-and-devices.md#fused-orientation)) on a Quaternion action → `RotationConvertModifier`
to Euler → `SpringDamperModifier`.

**Worn pad:** `pad:left_stick` → `AdaptiveDeadzoneModifier` instead of a fixed deadzone.

**Velocity-based sensitivity** (faster mouse movement turns further) is `AccelerationModifier`.

**Opposing directions** (left and right held together) are a setting of the source, not a modifier:
see [opposing inputs](sources-and-devices.md#opposing-inputs).

**Pedal:** `pad:axis2` → `CalibrationModifier` (or a `DeviceProfile` calibration) → `RemapModifier` −1…1 → 0…1.

## Writing your own

```csharp
[Tool]
public partial class SnapToEightModifier : InputModifier
{
    public override Vector3 Apply(Vector3 value, in ModifierContext context)
    {
        var v = new Vector2(value.X, value.Y);
        if (v == Vector2.Zero) return value;
        float angle = Mathf.Snapped(v.Angle(), Mathf.Pi / 4f);
        return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * v.Length();
    }
}
```

Mark it `[Tool]` and it appears in the Inspector's *Add Modifier…* menu. Leave out `[GlobalClass]`
unless you also want it in *Create New Resource*.

`context` gives the action's value kind, the tick's delta, the player and a `ModifierMemory` for
anything that must survive between ticks (never store it in fields of the resource).
