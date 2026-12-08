using System;

namespace GodotEnhancedInput;

/// <summary>
/// What an extension (a trigger, a modifier, a condition, a sequence node) reads about other actions while the user is
/// evaluated: each action as of the step being evaluated. An action not evaluated yet in this step is evaluated first,
/// so the order bindings are listed in never matters; in a dependency cycle the action being evaluated answers with its
/// state from its last evaluation. Outside a tick, the last tick's state, only looked at: a read never creates or
/// brings back an action's state. With no runtime (an isolated test or a tool), every read gives the neutral answer.
/// </summary>
internal static class StepReads
{
    public static InputUser User(InputPlayer runtime) => runtime?.OwningUser?.View();

    public static ActionValue Read(InputPlayer runtime, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (runtime == null) return ActionValue.Zero(action.ValueKind);
        runtime.GetPhaseThisTick(action);   // evaluates it at this step, during a tick; outside one, only a look
        return runtime.GetValue(action);
    }

    public static T Read<T>(InputPlayer runtime, EnhancedInputAction action)
    {
        if (!ValueReads.TryConvert(action, Facts(runtime, action), out T value, out var error) && error != null) throw error;
        return value;
    }

    public static bool TryRead<T>(InputPlayer runtime, EnhancedInputAction action, out T value)
        => ValueReads.TryConvert(action, Facts(runtime, action), out value, out _);

    public static TriggerPhase Phase(InputPlayer runtime, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return runtime?.GetPhaseThisTick(action) ?? TriggerPhase.Idle;
    }

    public static ActionEvents Events(InputPlayer runtime, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return runtime?.GetEventsThisTick(action) ?? ActionEvents.None;
    }

    public static bool InputDown(InputPlayer runtime, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (runtime == null) return false;
        runtime.GetPhaseThisTick(action);
        return runtime.TryPeekState(action, out var state) && state.InputValue.IsNonZero;
    }

    public static double Setting(InputPlayer runtime, string name, double fallback)
        => runtime == null || string.IsNullOrEmpty(name) ? fallback : runtime.GetSetting(name, fallback);

    private static ActionFacts Facts(InputPlayer runtime, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (runtime == null) return ActionFacts.None(action);
        runtime.GetPhaseThisTick(action);
        return runtime.ValueFactsOf(action);
    }
}
