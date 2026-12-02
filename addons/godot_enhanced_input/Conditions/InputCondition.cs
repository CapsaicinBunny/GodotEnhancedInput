using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a condition is asked with: the player, the action being evaluated (if any) and the moment.</summary>
public readonly struct ConditionContext
{
    /// <summary>Creates a context.</summary>
    public ConditionContext(InputPlayer player, EnhancedInputAction action = null, double delta = 0)
    {
        Player = player;
        Action = action;
        Delta = delta;
        InputTime = player?.InputTime ?? 0;
    }

    /// <summary>The player the condition is evaluated for (null in isolated tests: every condition is then false).</summary>
    public InputPlayer Player { get; }

    /// <summary>The action whose trigger or modifier asks (null when a context or layer asks).</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>Seconds since the previous evaluation of the asking action (0 when unknown).</summary>
    public double Delta { get; }

    /// <summary>The player's input time at the step being evaluated (see <see cref="InputPlayer.InputTime"/>).</summary>
    public double InputTime { get; }
}

/// <summary>How a value is compared with a level (<see cref="ActionValueCondition"/>).</summary>
public enum ValueComparison
{
    /// <summary>At or above the level.</summary>
    Above,
    /// <summary>At or below the level.</summary>
    Below,
    /// <summary>Between the level and the upper level (both included).</summary>
    Between,
    /// <summary>Below the level or above the upper level.</summary>
    Outside,
}

/// <summary>Which time of an action a <see cref="TimeCondition"/> measures.</summary>
public enum TimeMeasure
{
    /// <summary>How long the action has been under way (ongoing or triggered) without going idle.</summary>
    Held,
    /// <summary>How long it has been triggered.</summary>
    Triggered,
    /// <summary>How long ago it last became triggered (forever when it never was).</summary>
    SinceTriggered,
}

/// <summary>
/// A question about the player's input that is true or false right now: is Aim held, is a gamepad in use, is the
/// vehicle context active, has Sprint been held for half a second. Conditions are their own resources, separate from
/// modifiers and triggers, so one condition can be shared: by a <see cref="ConditionTrigger"/> (a chord, a blocker),
/// by a <see cref="BranchModifier"/> (a different response while aiming), and later by contexts and layers.
/// Conditions hold no state of their own (times come from the actions' states), and asking one allocates nothing.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public abstract partial class InputCondition : Resource
{
    /// <summary>Whether the condition holds.</summary>
    public abstract bool Evaluate(in ConditionContext context);

    /// <summary>Whether the condition holds for a player (and the action asking, if any).</summary>
    public bool Evaluate(InputPlayer player, EnhancedInputAction action = null) => Evaluate(new ConditionContext(player, action));

    /// <summary>
    /// True for conditions that read other actions: whoever holds them (a trigger, a modifier) is evaluated at every step
    /// of a tick, so it sees the other actions' changes in order.
    /// </summary>
    public virtual bool ReadsOtherActions => false;

    /// <summary>Adds the actions this condition reads (for the validator and tools).</summary>
    public virtual void CollectActions(List<EnhancedInputAction> into) { }

    /// <summary>
    /// Adds the conditions this one holds (All of, Any of, Not; nothing for the others), for walks through the graph of
    /// conditions such as <see cref="ConditionGraph.FindCycle"/>. A condition that holds others overrides it.
    /// </summary>
    public virtual void CollectConditions(List<InputCondition> into) { }

    /// <summary>The condition in words ("Aim held", "Gamepad in use", "All of (…)").</summary>
    public abstract string Describe();

    /// <inheritdoc/>
    public override string ToString() => Describe();

    /// <summary>The name of an action for <see cref="Describe"/>.</summary>
    protected static string NameOf(EnhancedInputAction action) => action == null ? "(no action)" : action.GetDisplayName();
}
