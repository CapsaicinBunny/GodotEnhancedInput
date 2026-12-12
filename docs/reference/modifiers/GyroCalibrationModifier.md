# GyroCalibrationModifier

![Godot Inspector showing the GyroCalibrationModifier settings](../../assets/editor/GyroCalibrationModifier.png)

Removes gyroscope drift: while the reading stays close to the learned resting bias (the device is still), the bias slowly follows it; the output is the reading minus the bias. Put it first on a gyroscope binding. The first tick only learns (outputs zero).

[API reference for GyroCalibrationModifier](xref:GodotEnhancedInput.GyroCalibrationModifier).

## Inspector settings

- **StillThreshold**. Readings within this distance of the bias (per component) count as still.
- **LearnRate**. How fast the bias follows the resting reading, per second.
- **RestSeconds**. How long the reading must hold steady before the first bias is taken (0: the first reading). Until then the reading passes through uncorrected.

## Try it

Place the device at rest to learn bias, then rotate it. The resting output should settle close to zero while deliberate motion remains.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
