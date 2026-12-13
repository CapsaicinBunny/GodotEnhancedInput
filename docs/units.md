# Units and value natures

Every value a source gives is one of four kinds of quantity, its `ValueNature`. Modifiers use it to treat time
correctly. For example, `ScaleModifier.ByDeltaTime` and `IntegrateModifier` must not multiply a movement that was
already summed over the tick by the frame time again. Each built-in control also says its unit (`InputControlDescriptor.Unit`).

## Natures

| Nature | Means | Examples | Time |
|---|---|---|---|
| `State` | where a control is now; held between samples | buttons (0 or 1), sticks (−1…1), triggers and pedals (0…1), pressure (0…1), an accelerometer (m/s²) | multiply by delta time to move at a speed |
| `Delta` | how far something moved during the tick, summed | mouse motion and touch drags (pixels), wheel scrolling, gestures (pinch, twist in radians) | already per tick: never multiply by delta time |
| `Absolute` | where something is | pointer and touch positions (viewport pixels), tracked poses (metres, radians), gaze | a position: neither scale it by delta time nor integrate it (the validator warns: `delta-time-on-position`) |
| `Rate` | how fast something moves, per second; held between samples | a gyroscope's angular velocity (radians per second) | integrate over time to get how far |

A backend's device controls (XR poses, head tracking, gaze, a custom device) read as the nature their backend
describes in `DescribeDevice`: a tracked position is `Absolute`, a backend's own motion can be `Delta`. The runtime
learns it when a device of that type connects. Until one has, those controls read as `State`. The answer is kept on
the source, so reading it costs nothing per tick.

When one action mixes natures (mouse motion and a stick), its own modifiers see the mix as `State`. Put time
steps on the bindings instead; the validator warns (`delta-time-on-mixed-inputs`).

## Conventions

- **Normalized controls** read −1…1 (sticks, axes) or 0…1 (buttons, triggers, pressure). Every built-in control that
  reads beyond that range names its unit.
- **Pixels** are viewport pixels for positions and `mouse:motion`, and unscaled screen pixels for
  `mouse:screen_motion`.
- **Angles** are radians, and angular velocity is radians per second. Rotations are quaternions.
- **Positions in space** are metres, in the XR origin's space.
- **Time** is seconds of input time (see [time and determinism](timing.md)). Timestamps are microseconds on Godot's
  monotonic clock (`Time.GetTicksUsec`).
- **Haptic strength** is 0…1.

## How this is checked

`GodotEnhancedInput.Tests/Pipeline/UnitContractTests.cs` checks every built-in control (gamepad with every feature,
keyboard and mouse, touch, pen):

- the control and the source that reads it state the same nature;
- buttons read 0…1, and movements go both ways;
- a rate has a unit per second;
- a control that reads beyond the normalized range has a unit.

- a backend's device control reads as the nature its backend describes, so the validator warns about delta time on a
  tracked position, and a delta-time scale leaves a backend's motion alone.

The test also checks that this page describes every nature.
