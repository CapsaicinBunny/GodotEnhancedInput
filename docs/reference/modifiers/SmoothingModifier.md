# SmoothingModifier

![Godot Inspector showing the SmoothingModifier settings](../../assets/editor/SmoothingModifier.png)

Smooths a value over time: an average or the median of the last few ticks, an exponential follow, a rate limit, a high-pass (the drift taken out), or an adaptive follow. Rotations (quaternion actions, a pose's rotation, a ray's direction, a 2D pose's heading) are followed along the shortest arc: at `SmoothingModifier.Rate` per second, or turning at most `SmoothingModifier.MaxRate` radians per second in RateLimit mode. `SmoothingModifier.Predict` looks ahead by the output's estimated velocity, making up for the lag smoothing adds (values, not rotations). Memory is kept per binding and player.

[API reference for SmoothingModifier](xref:GodotEnhancedInput.SmoothingModifier).

## Inspector settings

- **Mode**. How it smooths.
- **Samples**. Number of final tick samples averaged, or whose median is taken (Average, Median).
- **Rate**. How quickly the output catches up, per second (Exponential; HighPass: how quickly the drift is followed; rotations in every mode but RateLimit). Higher is snappier.
- **MaxRate**. The most the output changes per second (RateLimit): units for values, radians for rotations.
- **ReturnRate**. RateLimit, values: the most the output changes per second on its way back towards the centre (0: `SmoothingModifier.MaxRate`, the same both ways). `SmoothingModifier.MaxRate` is then the rise. Keyboard steering: rise 3.33 (full lock in 0.3 s), return 10 (centred in 0.1 s). Going straight from one side to the other, the output first returns to the centre at this rate, then rises on the other side at `SmoothingModifier.MaxRate`, within the same step.
- **MinCutoff**. How much an input at rest is smoothed (Adaptive): its cutoff, in Hz. Lower is steadier and slower.
- **SpeedResponse**. How much faster the output follows as the input speeds up (Adaptive). Higher: less lag in quick moves.
- **Predict**. Look ahead this many seconds: the output moves on by its estimated velocity (smoothed), making up for the lag of smoothing — for tracked hands and pointers. 0: off. Not for HighPass or rotations.

## Try it

Compare a brief spike against a quick intentional move. Test the mode again at the project's normal update rate before adding prediction.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
