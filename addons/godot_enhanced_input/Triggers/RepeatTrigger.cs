using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Repeats like a held key in a text field: triggered on the press (if <see cref="TriggerOnPress"/>),
/// again after <see cref="PulseTrigger.InitialDelaySeconds"/>, then every <see cref="PulseTrigger.IntervalSeconds"/>
/// while held; ongoing in between. An optional <see cref="MaxRepeats"/> stops it (idle until released). Now
/// <see cref="PulseTrigger"/> with an initial delay; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(PulseTrigger))]
public partial class RepeatTrigger : PulseTrigger
{
    /// <summary>A key-style repeat.</summary>
    public RepeatTrigger()
    {
        InitialDelaySeconds = 0.4f;
        IntervalSeconds = 0.08f;
    }

    /// <summary>Trigger on the press itself, not only on repeats.</summary>
    [Export]
    public bool TriggerOnPress
    {
        get => TriggerOnStart;
        set => TriggerOnStart = value;
    }

    /// <summary>Most repeats after the press (0: no limit).</summary>
    [Export(PropertyHint.Range, "0,1000,1,or_greater")] public int MaxRepeats { get; set; }

    /// <inheritdoc/>
    protected override int PulseLimit => MaxRepeats > 0 ? MaxRepeats + (TriggerOnStart ? 1 : 0) : 0;
}
