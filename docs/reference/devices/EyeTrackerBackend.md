# EyeTrackerBackend

Turns an `IEyeTracker` into a device of type "eye" with these controls: "gaze" (0…1 screen position), "gaze_pixels" (viewport pixels), "gaze_centered" (−1…1 from the screen centre), "gaze_valid" (1 while the gaze is known), "present" (1 while a user is present), "head/position", "head/orientation" (quaternion) and "head/rotation" (Euler). Bind with `@eye:gaze` or `InputSource.ForDeviceControl("eye", "gaze_centered")`; pair with a `DwellTrigger` for look-to-select. With no tracker connected the device disconnects, so control schemes and prompts fall back to other devices.

[API reference for EyeTrackerBackend](xref:GodotEnhancedInput.EyeTrackerBackend).

## Related guide

[sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
