# DifferentiateModifier

![Godot Inspector showing the DifferentiateModifier settings](../../assets/editor/DifferentiateModifier.png)

Absolute to relative: outputs how much the value changed since the previous evaluation — a pointer or tracked position into movement, a wheel angle into turning speed (all four components of a 4D value). With `DifferentiateModifier.PerSecond` the output is a rate: the change divided by the time it took. Changes that arrive in evaluations where no time passes (input events within a tick) are added up and divided by the time that passes next, so every change counts once and the unit stays per second; meanwhile the last rate is kept. The first evaluation outputs zero (it sets the baseline).

[API reference for DifferentiateModifier](xref:GodotEnhancedInput.DifferentiateModifier).

## Inspector settings

- **PerSecond**. Divide the change by the time it took (a rate per second).

## Try it

Hold the source still, then change it by a known amount. Compare at two input rates with PerSecond enabled.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
