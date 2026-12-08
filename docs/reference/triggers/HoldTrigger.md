# HoldTrigger

![Godot Inspector showing the HoldTrigger settings](../../assets/editor/HoldTrigger.png)

Ongoing while the value has been actuated for less than `HoldTrigger.HoldSeconds`, then triggered — on every tick after that, or only once with `HoldTrigger.OneShot` (then idle until released). Releasing early returns to idle, which cancels the action.

With `HoldTrigger.FireOnRelease` it is a charge: ongoing while held, triggered for one tick on release if it was held at least `HoldTrigger.HoldSeconds` (and, with `HoldTrigger.MaxSeconds`, no longer than that: held too long, the charge fizzles and the trigger goes idle until released).

[API reference for HoldTrigger](xref:GodotEnhancedInput.HoldTrigger).

## Inspector settings

- **HoldSeconds**. How long the value must stay actuated.
- **OneShot**. Trigger only on the first tick the hold time is reached (not with `HoldTrigger.FireOnRelease`).
- **FireOnRelease**. Trigger on release, if the value was held long enough, instead of while held.
- **MaxSeconds**. With `HoldTrigger.FireOnRelease`: the longest hold whose release still fires (0: no limit). Scaled like `HoldTrigger.HoldSeconds`.

## Try it

Test one press shorter than HoldSeconds and one longer. For FireOnRelease, also test releasing beyond MaxSeconds when that limit is enabled.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
