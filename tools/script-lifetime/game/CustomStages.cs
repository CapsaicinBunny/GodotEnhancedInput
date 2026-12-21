using Godot;
using GodotEnhancedInput;

// A game's own extension stages: C# RefCounted subclasses in the game's assembly, so their scripts are the game's, not
// the add-on's. The add-on holds a game subclass's script from its first object (ScriptRetention.EnsureOwnScript).
public partial class GameTapTrigger : InputTrigger
{
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => actuated && !wasActuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
}

public partial class GameHalfModifier : InputModifier
{
    public override Vector4 Apply(Vector4 value, in ModifierContext context) => value * 0.5f;
}

public partial class GameAlwaysCondition : InputCondition
{
    public override bool Evaluate(in ConditionContext context) => true;
    public override string Describe() => "always";
}
