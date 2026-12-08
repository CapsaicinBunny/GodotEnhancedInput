# PulseTrigger

![Godot Inspector showing the PulseTrigger settings](../../assets/editor/PulseTrigger.png)

While the value is actuated, triggers in pulses: on the first tick (if `PulseTrigger.TriggerOnStart`), then once every `PulseTrigger.IntervalSeconds`, ongoing in between. With a `PulseTrigger.MaxPulses` limit, it goes idle after the last pulse until the value is released.

With an `PulseTrigger.InitialDelaySeconds` it repeats like a held key in a text field: the press, a longer pause, then quick repeats. Without the start pulse it is a long press that then repeats.

[API reference for PulseTrigger](xref:GodotEnhancedInput.PulseTrigger).

## Inspector settings

- **IntervalSeconds**. Time between pulses (scaled by `InputTrigger.RepeatTimeScaleSetting`).
- **TriggerOnStart**. Pulse on the tick the value becomes actuated.
- **InitialDelaySeconds**. Time from the start to the second pulse, when it differs from the interval (scaled by `InputTrigger.HoldTimeScaleSetting`, as it is a long press). Negative: the same as the interval.
- **MaxPulses**. Most pulses per press, the start pulse included; 0 for no limit.

## Try it

Hold through the initial delay and several repeats. Count the start pulse toward MaxPulses when TriggerOnStart is enabled.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
