# DeadzoneModifier

![Godot Inspector showing the DeadzoneModifier settings](../../assets/editor/DeadzoneModifier.png)

Ignores small values and rescales the rest. Below `DeadzoneModifier.Lower` the value is zero; between `DeadzoneModifier.Lower` and `DeadzoneModifier.Upper` it is stretched to 0…1; above `DeadzoneModifier.Upper` it is 1. `DeadzoneShape.Axial` does this per component (keeping each sign); `DeadzoneShape.Radial` does it on the vector's length (keeping its direction). Turn off `DeadzoneModifier.RescaleRadial` to preserve the length across the active range and cap it at `DeadzoneModifier.Upper`.

`DeadzoneModifier.Adaptive` makes it a radial deadzone that adapts to the stick: it learns where a drifting stick rests and how much it jitters there, and centres the deadzone on that rest point with a radius just above the jitter — so a worn pad stops creeping without every player raising a fixed deadzone. It learns only while the stick rests: near the centre (within `DeadzoneModifier.LearnRadius`) and still (moving less than `DeadzoneModifier.StillThreshold` per tick) for `DeadzoneModifier.RestSeconds`, so a stick held a little off-centre on purpose is not mistaken for drift once it moves; the learned centre never goes further than `DeadzoneModifier.MaxCenterOffset`, and `DeadzoneModifier.FreezeLearning` stops learning. The radius stays between `DeadzoneModifier.MinDeadzone` and `DeadzoneModifier.MaxDeadzone`; outside it the value is rescaled to 0…1 from the learned centre (up to `DeadzoneModifier.Upper`). It works on the first two components (a stick); the rest pass through.

[API reference for DeadzoneModifier](xref:GodotEnhancedInput.DeadzoneModifier).

## Inspector settings

- **Shape**. Per component (axial) or on the vector's length (radial, keeps the direction).
- **RescaleRadial**. Stretch radial values above the deadzone to 0…1. Off: preserve their length and cap it at Upper.
- **Lower**. Below this the output is zero (for rotations: a fraction of half a turn).
- **Upper**. Above this the output is full, or capped at this value when radial rescaling is off.
- **LowerSetting**. Optional player setting that replaces `DeadzoneModifier.Lower` (e.g. "stick_deadzone"), so players can tune it.
- **Adaptive**. Learn the stick's rest point and jitter, and centre a radial deadzone on them (see the class summary).
- **MinDeadzone**. The smallest deadzone radius (adaptive).
- **MaxDeadzone**. The largest deadzone radius, however noisy the stick (adaptive).
- **LearnRadius**. Readings within this distance of the centre are taken as "at rest" and learned from (adaptive).
- **LearnRate**. How fast the rest point and jitter are followed, per second (adaptive).
- **Margin**. The deadzone radius is the learned jitter times this (adaptive).
- **RestSeconds**. How long the stick must rest (near the centre and still) before anything is learned (adaptive).
- **StillThreshold**. Movement per tick below which the stick counts as still (adaptive).
- **MaxCenterOffset**. The furthest the learned centre may move from (0, 0) (adaptive).
- **FreezeLearning**. Stop learning: the centre and jitter learned so far are kept (adaptive).

## Try it

Watch a resting stick, then move it slowly through the lower threshold. For Radial, compare a diagonal and a straight movement at the same distance from center.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
