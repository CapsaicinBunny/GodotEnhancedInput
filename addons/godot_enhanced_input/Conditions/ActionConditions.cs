using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>Shared parts of the conditions (and other stages) that read another action.</summary>
internal static class ActionConditions
{
    /// <summary>
    /// Whether a stage reading <paramref name="action"/> reads other actions: when it has one, or when it is a project's
    /// subclass (what it reads is not known).
    /// </summary>
    public static bool Reads(object self, EnhancedInputAction action) => action != null || BuiltInTypes.MayReadOtherActions(self);

    /// <summary>Adds the action a stage reads, when it has one.</summary>
    public static void Collect(EnhancedInputAction action, List<EnhancedInputAction> into)
    {
        if (action != null) into.Add(action);
    }

    /// <summary>
    /// The player to read <paramref name="action"/> from, with the action evaluated first at this step if needed; null
    /// (the condition does not hold) without an action or a player.
    /// </summary>
    public static InputPlayer Evaluated(in ConditionContext context, EnhancedInputAction action)
    {
        var player = context.Player;
        if (action == null || player == null) return null;
        player.GetPhaseThisTick(action);
        return player;
    }

    /// <summary>Whether <paramref name="value"/> passes a comparison with a level (and the upper level of a range).</summary>
    public static bool Compare(double value, ValueComparison comparison, double level, double upperLevel) => comparison switch
    {
        ValueComparison.Below => value <= level,
        ValueComparison.Between => value >= level && value <= upperLevel,
        ValueComparison.Outside => value < level || value > upperLevel,
        _ => value >= level,
    };
}
