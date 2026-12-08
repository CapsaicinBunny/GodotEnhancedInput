# XRInputBackend

Makes XR trackers devices of type "xr": controllers, hands, the headset, the face and eyes (VR, AR and mixed reality alike — whatever the active XR interface reports). **Controllers and the head**: every button, trigger and thumbstick as a control with the name XR uses ("trigger", "grip", "primary", "ax_button"…); every pose as "<pose>/position", "<pose>/orientation" (quaternion), "<pose>/rotation" (Euler angles), "<pose>/linear_velocity" and "<pose>/angular_velocity". Eye gaze from the XR runtime is a tracker with a pose too (see `XRInputBackend.Poses`).**Hands** (hand tracking): "hand/<joint>/position" and "…/orientation" for the wrist, palm and fingertips, "hand/pinch" (thumb to index, 0…1), "hand/grab" (fingers curled, 0…1) and "hand/tracked".**Skeletons**: "hand" — every one of a hand's 26 joints with radius and velocities, as one `InputSkeleton` (`@xr:hand`, for `ActionValueKind.Skeleton` actions) — and "body" for body trackers (`@xr:body`). A new snapshot is committed only when the joints changed.**Face**: "eyes/gaze" (where both eyes look, −1…1, right and down positive), "eyes/closed_left", "eyes/closed_right", "eyes/wide", "jaw_open". Bind with `InputSource.ForDeviceControl("xr", "trigger")` or the path `@xr:hand/pinch`. Device indices are stable per tracker name (`XRInputBackend.IndexOf`). Vibration goes to the controller it is played on (per hand) at the effect's frequency. Add it with `EnhancedInput.Instance.AddBackend(new XRInputBackend())`.

[API reference for XRInputBackend](xref:GodotEnhancedInput.XRInputBackend).

## Related guide

[sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
