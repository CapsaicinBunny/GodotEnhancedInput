# GyroSpaceModifier

Turns a gyroscope's angular velocity (a 3D value in the device's axes, radians per second) into aim: X the yaw rate, Y the pitch rate, Z the roll rate, in the space `GyroSpaceModifier.Space` names. World and Player need the device's gravity: another action (`GyroSpaceModifier.Gravity`, a 3D value pointing down in the same axes — an accelerometer or a gravity sensor, best smoothed). Without a gravity reading it falls back to Local. Put it after `GyroCalibrationModifier` and before the sensitivity.

[API reference for GyroSpaceModifier](xref:GodotEnhancedInput.GyroSpaceModifier).

## Inspector settings

![Gyro Space Modifier settings in the Godot Inspector](../../assets/editor/GyroSpaceModifier.png)

- **Space**. **Local**: the pad's own axes. **Player**: yaw about gravity's up within the pad's up–forward plane (a tilted pad still yaws as the body turns; leaning it sideways changes nothing). **World**: yaw about the world's up, pitch about the pad's right axis laid level.
- **Gravity**. World and Player: an action giving the device's gravity (pointing down, in the gyroscope's axes).
- **UpAxis**. The device's up axis when held normally, in the gyroscope's axes.
- **RightAxis**. The device's right axis when held normally, in the gyroscope's axes.

## Try it

Hold the pad tilted forward and turn your body: in Local the turn leaks into roll, in Player and World it stays yaw. Lean the pad sideways and compare Player with World.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
