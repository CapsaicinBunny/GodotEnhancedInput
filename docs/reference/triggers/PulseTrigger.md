# PulseTrigger

![Godot Inspector showing the PulseTrigger settings](../../assets/editor/PulseTrigger.png)

While the value is actuated, triggers in pulses: on the first tick (if `PulseTrigger.TriggerOnStart`), then once every `PulseTrigger.IntervalSeconds`, ongoing in between. With a `PulseTrigger.MaxPulses` limit, it goes idle after the last pulse until the value is released.

With `PulseTrigger.InitialDelaySeconds` it repeats like a held key in a text field: the press, a longer pause, then quick repeats. Without the start pulse it is a long press that then repeats.

Each evaluation reports at most one pulse. When more than one interval elapses, `PulseTrigger.MissedPulses` decides what happens to the pulses missed: **CatchUp** (the default) carries the remaining time forward, so they follow one per evaluation; **Skip** drops them and keeps the beat. Releasing the input clears that accumulated time. See [repeats after a long frame](../../triggers.md#repeats-after-a-long-frame).

[API reference for PulseTrigger](xref:GodotEnhancedInput.PulseTrigger).

## Inspector settings

- **IntervalSeconds**. Time between pulses (scaled by `InputTrigger.RepeatTimeScaleSetting`).
- **TriggerOnStart**. Pulse on the tick the value becomes actuated.
- **InitialDelaySeconds**. Time from actuation to the first delayed pulse. With `TriggerOnStart` enabled, this is the second pulse. A non-negative delay uses `InputTrigger.HoldTimeScaleSetting`. A negative value uses the scaled interval.
- **MaxPulses**. Most pulses per press, the start pulse included; 0 for no limit.
- **MissedPulses**. After a long frame: **CatchUp** fires the missed pulses one per step until on time again; **Skip** fires one and drops the rest.
- **MinIntervalSeconds**. Repeat faster the longer it is held, down to this interval (0: no speed-up).
- **SpeedUpSeconds**. With a min interval: how long from the press the interval takes to reach it.

## Try it

Hold through the initial delay and several repeats. Count the start pulse toward MaxPulses when TriggerOnStart is enabled.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
