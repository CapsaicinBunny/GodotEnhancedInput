using Godot;

namespace GodotEnhancedInput;

/// <summary>Input from more windows than the main one (a user's route claims the window: <see cref="InputRoute.ForWindow"/>).</summary>
public partial class EnhancedInput
{
    [IgnoreMember]
    private bool _focusCheckQueued;

    [IgnoreMember]
    internal void QueueFocusCheck()
    {
        if (_focusCheckQueued) return;
        _focusCheckQueued = true;
        Callable.From(CheckFocus).CallDeferred();   // a delegate: CheckFocus is not registered with Godot ([IgnoreMember])
    }

    // Focus left one of the game's windows: is it gone from all of them?
    [IgnoreMember]
    private void CheckFocus()
    {
        _focusCheckQueued = false;
        if (IsInsideTree() && GetWindow() is { } main && main.HasFocus()) return;
        foreach (var window in _userWindowRelays.Keys)
            if (IsInstanceValid(window) && window.HasFocus()) return;
        if (StopHapticsWhenInactive)
            foreach (var runtime in UserRuntimes()) runtime.ReleaseAllHapticOutputs();
        if (ResetInputOnFocusLoss) ResetAllInput(InputEndReason.FocusLost);
    }
}

/// <summary>
/// Hands one window's input to its host: a native window's events never pass the main window, so a window a user's
/// route claims gets this small node. Internal: routes add and remove it.
/// </summary>
internal partial class WindowInputRelay : Node
{
    /// <summary>The host the events go to.</summary>
    public EnhancedInput System { get; set; }

    // The host's own window reaches it directly: a relay there stands back.
    [IgnoreMember]
    private bool Skips => System.MainWindow == GetWindow();

    /// <summary>Creates a relay.</summary>
    public WindowInputRelay() => ProcessMode = ProcessModeEnum.Always;

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (System == null || !IsInstanceValid(System) || Skips) return;
        bool captured = System.FeedEvent(@event, System.GuiPolicy == GuiPolicy.ReadEverything ? IntakeStage.Direct : IntakeStage.Early, GetWindow(), viaRelay: true);
        if (captured) GetViewport()?.SetInputAsHandled();
    }

    /// <inheritdoc/>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (System != null && IsInstanceValid(System) && System.GuiPolicy == GuiPolicy.RespectGui && !Skips)
            System.FeedEvent(@event, IntakeStage.Unhandled, GetWindow(), viaRelay: true);
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut && System != null && IsInstanceValid(System)) System.QueueFocusCheck();
    }
}
