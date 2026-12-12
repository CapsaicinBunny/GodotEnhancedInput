# ReleaseVelocityTrigger

![Godot Inspector showing the ReleaseVelocityTrigger settings](../../assets/editor/ReleaseVelocityTrigger.png)

Triggered for one tick on release if the value was moving fast just before — throwing, flinging, flick-to-scroll, a swipe that must be quick. The speed is the fastest seen during the last `ReleaseVelocityTrigger.WindowSeconds` before the release (so slowing down at the very end does not spoil a throw, but a fast move followed by a pause does not count); a slow release cancels. Ongoing while actuated. Movement is kept as timestamped samples, so evaluation steps in which no time passes still add their movement to the next sample.

[API reference for ReleaseVelocityTrigger](xref:GodotEnhancedInput.ReleaseVelocityTrigger).

## Inspector settings

- **MinSpeed**. The slowest release that counts, in value units per second (stick: 1 = full travel in a second; pointer: pixels per second).
- **WindowSeconds**. How far back before the release the speed is looked for.
- **Measure**. Whether the value is a position or per-tick movement.
- **ReleaseGraceSeconds**. Motion: how long the motion may stop before it counts as a release (frames with no motion within a drag at high frame rates).

## Try it

Compare a quick swipe and a slow release over the same distance. Adjust WindowSeconds to capture only the motion near release.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
