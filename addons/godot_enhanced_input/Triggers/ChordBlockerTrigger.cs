using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Blocker: keeps its set idle while <see cref="BlockingAction"/> is triggered this tick. Put it on a
/// plain action (Space → Jump) so it stays quiet while a chorded variant (Shift + Space → Dash) fires.
/// Now <see cref="ConditionTrigger"/> in <see cref="ConditionTriggerMode.Block"/> mode with an
/// <see cref="ActionTriggeredCondition"/>; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ConditionTrigger))]
public partial class ChordBlockerTrigger : ConditionTrigger
{
    private readonly ActionTriggeredCondition _blocking = new();

    /// <summary>A blocker.</summary>
    public ChordBlockerTrigger()
    {
        Mode = ConditionTriggerMode.Block;
    }

    /// <summary>The action whose triggering blocks this set.</summary>
    [Export]
    public EnhancedInputAction BlockingAction
    {
        get => _blocking.Action;
        set => _blocking.Action = value;
    }

    /// <inheritdoc/>
    public override InputCondition ActiveCondition => Condition ?? (BlockingAction != null ? _blocking : null);
}
