# HapticEffect

![Godot Inspector showing the HapticEffect settings](../../assets/editor/HapticEffect.png)

A vibration pattern: motor strengths, a length, an attack and release, an optional intensity `HapticEffect.Envelope`, repeats, a frequency for XR controllers, trigger motors for outputs that drive them, and a buzz on phones. Play it with `InputPlayer.PlayHaptic`; several effects playing at once mix (the strongest wins per motor), scaled by the player's vibration strength setting. Ready-made patterns: `HapticEffect.Tap`, `HapticEffect.Click`, `HapticEffect.Bump`, `HapticEffect.Thud`, `HapticEffect.Heartbeat`, `HapticEffect.Explosion`, `HapticEffect.Engine`, `HapticEffect.Constant`.

[API reference for HapticEffect](xref:GodotEnhancedInput.HapticEffect).

## Related guide

[sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
