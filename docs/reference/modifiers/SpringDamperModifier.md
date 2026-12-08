# SpringDamperModifier

![Godot Inspector showing the SpringDamperModifier settings](../../assets/editor/SpringDamperModifier.png)

Follows the input like a mass on a spring: the output is pulled towards the input with a natural `SpringDamperModifier.Frequency` and slowed by `SpringDamperModifier.DampingRatio` — 1 settles as fast as possible without overshooting, below 1 overshoots and wobbles, above 1 creeps in. Unlike plain smoothing it keeps momentum, which feels right for steering, a camera that leans into turns, or a cursor with weight. Frame-rate independent and stable at any setting and frame length: each step follows the spring's exact motion towards the input of that step. All four components follow their own spring.

[API reference for SpringDamperModifier](xref:GodotEnhancedInput.SpringDamperModifier).

## Inspector settings

- **Frequency**. The spring's natural frequency in hertz: higher follows faster.
- **DampingRatio**. 1 = critically damped (no overshoot), less overshoots, more is sluggish.

## Try it

Apply a step input and watch how long the output takes to settle. Raise damping to reduce overshoot.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
