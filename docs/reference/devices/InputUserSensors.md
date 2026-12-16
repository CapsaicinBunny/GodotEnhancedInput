# InputUserSensors

Use `user.Sensors` in C# or `user.sensors` in GDScript to configure motion
input for one user. Its route determines which joypad sensors it can read.
Use [`MotionSensor`](xref:GodotEnhancedInput.MotionSensor) when building
a sensor source in C#.

| Task | C# | GDScript |
|---|---|---|
| Toggle pad motion polling | `Poll` | `set_poll(enabled)` |
| Adjust how fast gravity corrects the orientation's tilt | `OrientationGravityRate` | `set_orientation_gravity_rate(rate)` |
| Inspect the latest fused orientation for a device index | `GetOrientation(device)` | `get_orientation(device)` |
| Recenter a device's orientation | `ResetOrientation(device)` | `reset_orientation(device)` |

Read a Quaternion action bound to `pad:orientation` or `device:orientation`
when gameplay also needs to know whether a fused reading is present. The direct
orientation getter returns the identity when it has no reading.

[Generated API reference](xref:GodotEnhancedInput.InputUserSensors) ·
[Fused orientation](../../sources-and-devices.md#fused-orientation)
