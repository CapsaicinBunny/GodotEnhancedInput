using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The action signals (<c>ActionStarted</c>, <c>ActionOngoing</c>, <c>ActionTriggered</c>, <c>ActionCompleted</c>,
/// <c>ActionCanceled</c>), declared under the same names by the user and the user node.
/// </summary>
internal static class ActionSignals
{
    /// <summary>The signal of one event, or null for anything but exactly one event flag.</summary>
    public static StringName Of(ActionEvents @event) => @event switch
    {
        ActionEvents.Started => InputUser.SignalName.ActionStarted,
        ActionEvents.Ongoing => InputUser.SignalName.ActionOngoing,
        ActionEvents.Triggered => InputUser.SignalName.ActionTriggered,
        ActionEvents.Completed => InputUser.SignalName.ActionCompleted,
        ActionEvents.Canceled => InputUser.SignalName.ActionCanceled,
        _ => null,
    };

    // Each raises the event's signal through the generated emitters (#169); anything but exactly one event flag raises
    // ActionCanceled, as Of(...) ?? ActionCanceled names it.

    /// <summary>The user node's signal of one event, for its action (the variant the emitter makes is released at once).</summary>
    public static void Emit(InputUserNode node, ActionEvents @event, EnhancedInputAction action)
    {
        switch (@event)
        {
            case ActionEvents.Started: node.EmitActionStartedSignal(action); break;
            case ActionEvents.Ongoing: node.EmitActionOngoingSignal(action); break;
            case ActionEvents.Triggered: node.EmitActionTriggeredSignal(action); break;
            case ActionEvents.Completed: node.EmitActionCompletedSignal(action); break;
            default: node.EmitActionCanceledSignal(action); break;
        }
    }

    /// <summary>A user's signal of one event, with the action's variant the caller keeps (never released here).</summary>
    public static void EmitBorrowed(InputUser user, ActionEvents @event, in Variant action)
    {
        switch (@event)
        {
            case ActionEvents.Started: user.EmitActionStartedSignalBorrowed(action); break;
            case ActionEvents.Ongoing: user.EmitActionOngoingSignalBorrowed(action); break;
            case ActionEvents.Triggered: user.EmitActionTriggeredSignalBorrowed(action); break;
            case ActionEvents.Completed: user.EmitActionCompletedSignalBorrowed(action); break;
            default: user.EmitActionCanceledSignalBorrowed(action); break;
        }
    }

    /// <inheritdoc cref="EmitBorrowed(InputUser, ActionEvents, in Variant)"/>
    public static void EmitBorrowed(InputPlayer player, ActionEvents @event, in Variant action)
    {
        switch (@event)
        {
            case ActionEvents.Started: player.EmitActionStartedSignalBorrowed(action); break;
            case ActionEvents.Ongoing: player.EmitActionOngoingSignalBorrowed(action); break;
            case ActionEvents.Triggered: player.EmitActionTriggeredSignalBorrowed(action); break;
            case ActionEvents.Completed: player.EmitActionCompletedSignalBorrowed(action); break;
            default: player.EmitActionCanceledSignalBorrowed(action); break;
        }
    }
}
