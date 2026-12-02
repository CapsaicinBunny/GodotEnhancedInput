using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Implicit: triggered only while <see cref="ChordAction"/> is triggered this tick. Combined with the
/// binding's own value, "Shift + Space" becomes a binding on Space with a chord on a Shift action.
/// Now <see cref="ConditionTrigger"/> requiring an <see cref="ActionTriggeredCondition"/>; this type stays so saved
/// mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ConditionTrigger))]
public partial class ChordTrigger : ConditionTrigger
{
    private readonly ActionTriggeredCondition _chord = new();

    /// <summary>The action that must be triggered at the same time.</summary>
    [Export]
    public EnhancedInputAction ChordAction
    {
        get => _chord.Action;
        set => _chord.Action = value;
    }

    /// <inheritdoc/>
    public override InputCondition ActiveCondition => Condition ?? (ChordAction != null ? _chord : null);
}
