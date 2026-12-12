using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The action signals (<c>ActionStarted</c>, <c>ActionOngoing</c>, <c>ActionTriggered</c>, <c>ActionCompleted</c>,
/// <c>ActionCanceled</c>), declared under the same names by the player, the user and the user node.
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
}
