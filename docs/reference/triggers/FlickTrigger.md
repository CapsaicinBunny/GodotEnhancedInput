# FlickTrigger

![Godot Inspector showing the FlickTrigger settings](../../assets/editor/FlickTrigger.png)

Triggered for one tick when a stick (or any vector) goes from rest to nearly full travel within `FlickTrigger.MaxSeconds` — a flick; with a `FlickTrigger.Direction`, only a flick that way (flick right to dodge). Slow pushes and flicks the wrong way do not count. Read the direction from the value on the triggering tick. It re-arms once the value returns to rest, and a stick already pushed when the trigger starts watching (its context opened while the stick was held) must come back to rest first. A macro's Flick step recognizes flicks the same way.

[API reference for FlickTrigger](xref:GodotEnhancedInput.FlickTrigger).

## Inspector settings

- **RestRadius**. Below this magnitude the value is at rest.
- **FlickRadius**. The magnitude a flick must reach.
- **MaxSeconds**. The longest time from leaving rest to reaching `FlickTrigger.FlickRadius`.
- **Direction**. The way a flick must go, in X and Y (zero: any way). Screen-style: Y down is (0, 1).
- **SectorDegrees**. With a `FlickTrigger.Direction`: how wide the cone of accepted directions is, in degrees.

## Try it

Flick from rest inside the time window, then compare a slow move and a move starting from an already displaced stick.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
