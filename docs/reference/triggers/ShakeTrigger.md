# ShakeTrigger

Triggered when the value swings back and forth `ShakeTrigger.Swings` times within `ShakeTrigger.WindowSeconds`: a shaken controller (its accelerometer), a waggled stick to break free of a grab, a mashed back-and-forth on a direction pad. A swing is the value actuated pointing more than a right angle away from the previous swing. Ongoing while swings add up, triggered for one tick when the last one comes.

[API reference for ShakeTrigger](xref:GodotEnhancedInput.ShakeTrigger).

## Inspector settings

![Shake Trigger settings in the Godot Inspector](../../assets/editor/ShakeTrigger.png)

- **Swings**. How many back-and-forth swings make a shake (the first push counts).
- **WindowSeconds**. The swings must all come within this time.

## Try it

Waggle a stick left and right quickly, then slowly: only the quick waggle fires.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
