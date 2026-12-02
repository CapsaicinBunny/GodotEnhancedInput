using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// While the value is actuated, triggers in pulses: on the first tick (if <see cref="TriggerOnStart"/>),
/// then once every <see cref="IntervalSeconds"/>, ongoing in between. With a <see cref="MaxPulses"/> limit,
/// it goes idle after the last pulse until the value is released.
/// <para>With an <see cref="InitialDelaySeconds"/> it repeats like a held key in a text field: the press, a longer
/// pause, then quick repeats. Without the start pulse it is a long press that then repeats.</para>
/// </summary>
[Tool]
public partial class PulseTrigger : InputTrigger
{
    /// <summary>Time between pulses (scaled by <see cref="InputTrigger.RepeatTimeScaleSetting"/>).</summary>
    [Help("Time between pulses while held.")]
    [Export(PropertyHint.Range, "0.01,10,0.01,or_greater,suffix:s")] public float IntervalSeconds { get; set; } = 0.5f;

    /// <summary>Pulse on the tick the value becomes actuated.</summary>
    [Help("Pulse on the step the input goes down.")]
    [Export] public bool TriggerOnStart { get; set; } = true;

    /// <summary>
    /// Time from the start to the second pulse, when it differs from the interval (scaled by
    /// <see cref="InputTrigger.HoldTimeScaleSetting"/>, as it is a long press). Negative: the same as the interval.
    /// </summary>
    [Help("Wait this long before the second pulse, like a held key in a text field (-1: the same as the interval).")]
    [Export(PropertyHint.Range, "-1,5,0.01,or_greater,suffix:s")] public float InitialDelaySeconds { get; set; } = -1f;

    /// <summary>Most pulses per press, the start pulse included; 0 for no limit.</summary>
    [Help("Most pulses per press, the first included (0: no limit).")]
    [Export(PropertyHint.Range, "0,100,1,or_greater")] public int MaxPulses { get; set; }

    /// <summary>The pulse limit in force (the superseded <see cref="RepeatTrigger"/> counts its own way).</summary>
    protected virtual int PulseLimit => MaxPulses;

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var memory = context.Memory;   // Timer: time since the last pulse (or the start) · Count: pulses · Flag: past the first delay
        if (!actuated)
        {
            memory.Timer = 0;
            memory.Count = 0;
            memory.Flag = false;
            return TriggerPhase.Idle;
        }

        if (!wasActuated)
        {
            memory.Timer = 0;
            memory.Count = 0;
            memory.Flag = false;
            if (TriggerOnStart)
            {
                memory.Count = 1;
                return TriggerPhase.Triggered;
            }
            return TriggerPhase.Ongoing;
        }

        int limit = PulseLimit;
        if (limit > 0 && memory.Count >= limit) return TriggerPhase.Idle;

        memory.Timer += context.Delta;
        double wait = !memory.Flag && InitialDelaySeconds >= 0f
            ? Scaled(context, InitialDelaySeconds, HoldTimeScaleSetting)
            : Scaled(context, IntervalSeconds, RepeatTimeScaleSetting);
        if (memory.Timer + TimeEpsilon >= wait)
        {
            memory.Timer -= wait;
            if (memory.Timer < 0) memory.Timer = 0;
            memory.Flag = true;
            memory.Count++;
            return TriggerPhase.Triggered;
        }
        return TriggerPhase.Ongoing;
    }
}
