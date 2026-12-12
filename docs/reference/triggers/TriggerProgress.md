# TriggerProgress

How far one trigger of an action has come, as `InputUser.GetTriggerProgress(action)` reads it between ticks: the trigger, the binding and context it belongs to (none for the action's own triggers), its phase, the time `Elapsed` of its `Duration` (with `Remaining`), and for a counted trigger the `Count` of its `Target`. `Fraction` is the time done, else the count done, else 1 when triggered. Hold, tap and multi-tap, pulse, cooldown, dwell and buffer triggers report it, the triggers inside groups included; a trigger of your own reports it by overriding `InputTrigger.TryGetProgress`. Reading allocates nothing with the overload that fills your own list.

[Generated API reference](xref:GodotEnhancedInput.TriggerProgress).

## Example

Bind a charge attack with a Hold trigger of one second and draw a ring from the first progress's `Fraction` each frame; it fills while the button is held and empties on release.

## Related guide

[triggers](../../triggers.md#trigger-progress)
