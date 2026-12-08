# TapTrigger

![Godot Inspector showing the TapTrigger settings](../../assets/editor/TapTrigger.png)

Ongoing while the value is actuated; triggered for one tick on release if it was released within `TapTrigger.TapSeconds`. Held longer, it goes idle (canceling the action) until released.

With `TapTrigger.Taps` above 1 it is a multi-tap (2 for a double tap): triggered on the release that completes the taps, each press released within `TapTrigger.TapSeconds` and the next one started within `TapTrigger.GapSeconds`. Ongoing while a sequence is under way; a press held too long or a gap too long starts over (canceling the action). With `TapTrigger.MaxDistance`, a press too far from the first one (in pixels, measured at the pointer that made it: a touch binding's finger, else the mouse) starts a new sequence — a double tap must land on the same spot.

With `TapTrigger.Exclusive` it fires only when exactly `TapTrigger.Taps` taps are made: after the last release it waits `TapTrigger.GapSeconds` for another tap, and one that comes makes the sequence too long for it. A single tap and a double tap on the same input can share a sequence. Give them matching press durations, gaps, thresholds and distances. For simple digital mouse or touch bindings in the same context, a single tap with no distance takes the matching double tap's distance. The single tap fires when the gap passes or the next press is outside its distance or is held too long to count as a tap.

A `TapTrigger.TapSeconds` of 0 accepts presses of any length: with several taps, that counts mashing ("press 5 times within the gaps").

[API reference for TapTrigger](xref:GodotEnhancedInput.TapTrigger).

## Inspector settings

- **TapSeconds**. The longest press that still counts as a tap (0: any length).
- **Taps**. How many taps are needed (1: a single tap).
- **GapSeconds**. With several taps (or `TapTrigger.Exclusive`): the longest pause allowed between them.
- **MaxDistance**. With several taps: how far (in pixels) a press may be from where the first tap was pressed; 0 = anywhere. Each press is measured at the pointer that made it: a touch binding's finger, the mouse for a mouse button and for an input with no pointer of its own.
- **Exclusive**. Fire only when exactly `TapTrigger.Taps` taps are made: wait `TapTrigger.GapSeconds` after the last release, and stay quiet if another tap in the sequence comes.

## Try it

Test a short tap, an overlong hold, and taps separated by more than GapSeconds. With Exclusive enabled, wait out the gap before checking the result.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
