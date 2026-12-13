using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="ConditionTrigger"/> does with its condition.</summary>
public enum ConditionTriggerMode
{
    /// <summary>Implicit: the binding fires only while the condition holds ("Shift + Space": Space, requiring Shift).</summary>
    Require,

    /// <summary>Blocker: the binding stays idle while the condition holds (plain Space stays quiet while Shift is held).</summary>
    Block,

    /// <summary>Explicit: the binding fires while the condition holds, whatever its own input.</summary>
    Fire,
}

/// <summary>When a <see cref="ConditionTrigger"/> asks its condition.</summary>
public enum ConditionCheck
{
    /// <summary>At every step.</summary>
    Always,

    /// <summary>
    /// Once, when the binding's own input goes down; the answer is kept until the input is released. With
    /// <see cref="ConditionTriggerMode.Require"/> this makes modifier-first chords: LB must already be held when A is
    /// pressed, so LB then A fires and A then LB does not. Pressing both in the same step counts as LB first.
    /// </summary>
    AtPress,
}

/// <summary>
/// A trigger decided by an <see cref="InputCondition"/>: chords ("requires Sprint triggered"), blockers ("not while
/// Aim is held"), and anything the conditions can express ("only with a gamepad", "only in the vehicle context",
/// "only when Brake is above half"). For a rule that needs a phase of its own (ongoing while it charges, say) or the
/// binding's value, write your own <see cref="InputTrigger"/>.
/// </summary>
[Tool]
[BuiltInStage("Other actions and conditions", "Requires, blocks on or fires by a condition: chords, \"not while aiming\", \"only with a gamepad\".")]
public partial class ConditionTrigger : InputTrigger
{
    /// <summary>The condition (empty: never holds).</summary>
    [Help("What must be true: other actions held or firing or past a level, the device, the control scheme, a context, a time, a setting, a rule or code; combined with All Of, Any Of and Not.")]
    [Export]
    public InputCondition Condition
    {
        get => _condition;
        set
        {
            if (ReferenceEquals(_condition, value)) return;
            _condition = value;
            InputPlayer.ChordResourceEdited();   // the chord a prompt shows
        }
    }

    [IgnoreMember]
    private InputCondition _condition;

    /// <summary>What the trigger does with the condition.</summary>
    [Help("Require: the mapping fires only while the condition holds (a chord). Block: it stays quiet while it holds. Fire: it fires while it holds, whatever its own input.")]
    [Export]
    public ConditionTriggerMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            InputPlayer.ChordResourceEdited();   // only a required condition is a chord
        }
    }

    [IgnoreMember]
    private ConditionTriggerMode _mode = ConditionTriggerMode.Require;

    /// <summary>When the condition is asked.</summary>
    [Help("Always: asked at every step. At Press: asked once, when the input goes down, and kept until release, so LB then A fires but A then LB does not.")]
    [Export] public ConditionCheck CheckAt { get; set; } = ConditionCheck.Always;

    /// <summary>
    /// The action a chord needs: in <see cref="ConditionTriggerMode.Require"/> mode, the action of an
    /// <see cref="ActionTriggeredCondition"/> or <see cref="ActionHeldCondition"/> (prompts show it in front: "Shift + Space").
    /// Null otherwise.
    /// </summary>
    [IgnoreMember]
    internal EnhancedInputAction RequiredAction => Role != TriggerRole.Implicit ? null : Condition switch
    {
        ActionTriggeredCondition triggered => triggered.Action,
        ActionHeldCondition held => held.Action,
        _ => null,
    };

    /// <inheritdoc/>
    public override TriggerRole Role => Mode switch
    {
        ConditionTriggerMode.Block => TriggerRole.Blocker,
        ConditionTriggerMode.Fire => TriggerRole.Explicit,
        _ => TriggerRole.Implicit,
    };

    /// <inheritdoc/>
    public override bool ReadsOtherActions => GuardedMembers.ReadsOtherActions(Condition) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var condition = Condition;
        if (condition == null) return TriggerPhase.Idle;
        bool holds, faulted = false;
        if (CheckAt == ConditionCheck.AtPress)
        {
            if (!actuated) context.Memory.Flag = false;
            else if (!wasActuated) context.Memory.Flag = condition.IsMet(new ConditionContext(context.Player, context.Action, context.Delta), out faulted);
            holds = context.Memory.Flag;
        }
        else
        {
            holds = condition.IsMet(new ConditionContext(context.Player, context.Action, context.Delta), out faulted);
        }
        // A condition that threw fails the whole set closed, whatever the mode: Block must not let input through.
        if (faulted) context.Memory.Faulted = true;
        return holds ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }
}
