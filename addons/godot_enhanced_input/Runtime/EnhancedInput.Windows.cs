using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Input from more windows than the main one.</summary>
public partial class EnhancedInput
{
    private readonly List<Window> _windows = new();
    private readonly Dictionary<Window, (WindowInputRelay Relay, System.Action Exiting)> _windowRelays = new();
    private bool _focusCheckQueued;

    /// <summary>The extra windows whose input reaches the players (see <see cref="AttachWindow"/>).</summary>
    public IReadOnlyList<Window> AttachedWindows => _windows;

    /// <summary>
    /// Lets a window's input reach the players: a native window's events never pass the main window, so
    /// without this they are not seen. A small relay node is added to the window; it hands the window's
    /// events over in the same GUI-aware way as the main window. With <paramref name="players"/>, only those
    /// players get the window's events (a second screen for player 2, a tool window). Focus moving between
    /// the game's own windows no longer counts as losing focus.
    /// </summary>
    public void AttachWindow(Window window, params InputPlayer[] players)
    {
        if (!IsInstanceValid(window) || _windowRelays.ContainsKey(window)) return;
        var relay = new WindowInputRelay { System = this, Players = players ?? global::System.Array.Empty<InputPlayer>(), Name = "EnhancedInputRelay" };
        System.Action exiting = () => DetachWindow(window);
        _windowRelays.Add(window, (relay, exiting));
        _windows.Add(window);
        window.TreeExiting += exiting;
        window.AddChild(relay, forceReadableName: true, InternalMode.Front);
        if (!IsInstanceValid(relay) || relay.GetParent() != window) RemoveWindowRelay(window);
    }

    /// <summary>
    /// Stops a window's input from reaching the players. Input held through the window is released as cut
    /// off (<see cref="InputEndReason.FocusLost"/>): for the window's players, or for every player when the
    /// window belonged to all of them.
    /// </summary>
    public void DetachWindow(Window window)
    {
        if (RemoveWindowRelay(window) is not { } attachedPlayers) return;
        var players = attachedPlayers.Count > 0 ? attachedPlayers : (IReadOnlyCollection<InputPlayer>)_players;
        foreach (var player in players)
            if (IsInstanceValid(player)) player.ClearRawInput(InputEndReason.FocusLost);
    }

    private IReadOnlyCollection<InputPlayer> RemoveWindowRelay(Window window)
    {
        if (window == null || !_windowRelays.Remove(window, out var registration)) return null;
        _windows.Remove(window);
        if (IsInstanceValid(window)) window.TreeExiting -= registration.Exiting;

        var relay = registration.Relay;
        if (!IsInstanceValid(relay)) return global::System.Array.Empty<InputPlayer>();
        var players = relay.Players ?? global::System.Array.Empty<InputPlayer>();
        relay.System = null;
        relay.Players = global::System.Array.Empty<InputPlayer>();
        relay.QueueFree();
        return players;
    }

    internal void QueueFocusCheck()
    {
        if (_focusCheckQueued) return;
        _focusCheckQueued = true;
        CallDeferred(MethodName.CheckFocus);
    }

    private void CheckFocus()
    {
        _focusCheckQueued = false;
        if (IsInsideTree() && GetWindow() is { } main && main.HasFocus()) return;
        foreach (var window in _windows)
            if (IsInstanceValid(window) && window.HasFocus()) return;
        foreach (var window in _userWindowRelays.Keys)
            if (IsInstanceValid(window) && window.HasFocus()) return;
        if (StopHapticsWhenInactive)
        {
            foreach (var player in _players) player.ReleaseAllHapticOutputs();
            foreach (var runtime in UserRuntimes()) runtime.ReleaseAllHapticOutputs();
        }
        if (ResetInputOnFocusLoss) ResetAllInput(InputEndReason.FocusLost);
    }
}

/// <summary>Hands one window's input to <see cref="EnhancedInput"/> (added by <see cref="EnhancedInput.AttachWindow"/>).</summary>
public partial class WindowInputRelay : Node
{
    /// <summary>The system the events go to.</summary>
    public EnhancedInput System { get; set; }

    /// <summary>The players the window belongs to (empty: any).</summary>
    public IReadOnlyCollection<InputPlayer> Players { get; set; } = global::System.Array.Empty<InputPlayer>();

    /// <summary>A relay for a window only users claim: its events reach no player.</summary>
    internal bool UsersOnly { get; set; }

    // A users-only relay stands back when the window's events already reach the host another way: through a relay
    // attached for players (which hands them to users too), or because it is the host's own window.
    private bool Skips => UsersOnly && (System.HasPlayerRelay(GetWindow()) || System.MainWindow == GetWindow());

    /// <summary>Creates a relay.</summary>
    public WindowInputRelay() => ProcessMode = ProcessModeEnum.Always;

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (System == null || !IsInstanceValid(System) || Skips) return;
        bool captured = System.FeedEvent(@event, System.GuiPolicy == GuiPolicy.ReadEverything ? IntakeStage.Direct : IntakeStage.Early, Players, GetWindow(), !UsersOnly, viaRelay: true);
        if (captured) GetViewport()?.SetInputAsHandled();
    }

    /// <inheritdoc/>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (System != null && IsInstanceValid(System) && System.GuiPolicy == GuiPolicy.RespectGui && !Skips)
            System.FeedEvent(@event, IntakeStage.Unhandled, Players, GetWindow(), !UsersOnly, viaRelay: true);
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut && System != null && IsInstanceValid(System)) System.QueueFocusCheck();
    }
}
