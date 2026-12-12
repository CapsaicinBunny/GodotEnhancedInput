using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="PulseTrigger"/> does with pulses missed during a long frame.</summary>
public enum MissedPulses
{
    /// <summary>The missed pulses follow, one per evaluation, until the pulses are on time again (the time owed carries forward).</summary>
    CatchUp,
    /// <summary>One pulse, and the missed ones are dropped: the next comes one interval after the beat it fell on.</summary>
    Skip,
}

/// <summary>
/// While the value is actuated, triggers in pulses: on the first tick (if <see cref="TriggerOnStart"/>),
/// then once every <see cref="IntervalSeconds"/>, ongoing in between. With a <see cref="MaxPulses"/> limit,
/// it goes idle after the last pulse until the value is released.
/// <para>An evaluation fires at most one pulse. After a long frame (more than one interval in one evaluation),
/// <see cref="MissedPulses"/> says whether the missed pulses follow, one per evaluation, or are dropped.</para>
/// <para>With an <see cref="InitialDelaySeconds"/> it repeats like a held key in a text field: the press, a longer
/// pause, then quick repeats. Without the start pulse it is a long press that then repeats.</para>
/// </summary>
[Tool]
[BuiltInStage]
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

    /// <summary>
    /// What happens to pulses missed while one evaluation covered more than one interval (a long frame, a hitch).
    /// </summary>
    [Help("After a long frame: Catch Up fires the missed pulses one per step until on time again. Skip fires one and drops the rest.")]
    [Export] public MissedPulses MissedPulses { get; set; } = MissedPulses.CatchUp;

    private double Wait(in TriggerContext context, TriggerMemory memory)
        => !memory.Flag && InitialDelaySeconds >= 0f
            ? Scaled(context, InitialDelaySeconds, HoldTimeScaleSetting)
            : Scaled(context, IntervalSeconds, RepeatTimeScaleSetting);

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        // Since the last pulse (or the press), of the wait for the next; the pulses fired of the most.
        var m = context.Memory;
        progress = new TriggerProgress(m.WasActuated ? m.Timer : 0.0, Wait(context, m), m.Count, System.Math.Max(0, MaxPulses));
        return true;
    }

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

        if (MaxPulses > 0 && memory.Count >= MaxPulses) return TriggerPhase.Idle;

        memory.Timer += context.Delta;
        double wait = Wait(context, memory);
        if (memory.Timer + TimeEpsilon >= wait)
        {
            memory.Timer -= wait;
            if (memory.Timer < 0) memory.Timer = 0;
            memory.Flag = true;
            if (MissedPulses == MissedPulses.Skip)
            {
                // The intervals that passed with it are dropped: the next pulse comes on the beat after this one.
                double interval = Wait(context, memory);
                if (interval > 0 && memory.Timer + TimeEpsilon >= interval) memory.Timer %= interval;
            }
            memory.Count++;
            return TriggerPhase.Triggered;
        }
        return TriggerPhase.Ongoing;
    }
}
