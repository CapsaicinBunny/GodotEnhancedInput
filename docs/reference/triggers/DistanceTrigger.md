# DistanceTrigger

![Godot Inspector showing the DistanceTrigger settings](../../assets/editor/DistanceTrigger.png)

For movement values (mouse motion, touch drag, deltas): adds up how far the value has moved since it started moving and is triggered once the total reaches `DistanceTrigger.Distance` — "drag at least 20 pixels before it counts". Ongoing before that. The total starts over after `DistanceTrigger.ResetSeconds` without movement. With `DistanceTrigger.OneShot` it triggers once per movement.

[API reference for DistanceTrigger](xref:GodotEnhancedInput.DistanceTrigger).

## Inspector settings

- **Distance**. How far the movement must add up to.
- **ResetSeconds**. A pause this long starts the count over.
- **OneShot**. Trigger once per movement instead of on every tick past the distance.

## Try it

Drag along the configured input until the distance is met. Test a second drag to check how the trigger resets.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
