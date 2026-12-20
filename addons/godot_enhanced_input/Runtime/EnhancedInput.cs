using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A host of input users, normally the autoload: it receives Godot's input events, routes each
/// to the users whose routes take it, and ticks its users together. It never marks events as handled (except a press
/// captured for rebinding), so the GUI and other nodes keep receiving all input. It creates no user by itself: the
/// game creates them (<see cref="CreateUser"/>, or an <see cref="InputUserNode"/>).
/// </summary>
public partial class EnhancedInput : Node
{
    /// <summary>
    /// The main host (normally the autoload), or null. Only a host with <see cref="IsMainHost"/> sets it, when it
    /// enters the tree. A convenient reference to the usual host, not a second way to create users: every member
    /// of a host is an instance member.
    /// </summary>
    public static EnhancedInput Instance { get; private set; }

    [IgnoreMember]
    private bool _isMainHost = true;

    /// <summary>
    /// Whether this is the game's main host (default): it becomes <see cref="Instance"/> when it enters the tree, takes
    /// the project settings, answers the debugger and is the one host whose routes can poll Godot's InputMap
    /// (<see cref="InputRoute.WithInputMap"/>). Off for an editor plugin's, a tool's or a test's own host. Turned off
    /// while it is <see cref="Instance"/>, it stops being it, and a route of its that polls the InputMap loses it (cut
    /// off, <see cref="InputEndReason.DeviceReassigned"/>; turned on again, it polls again); turned on, it becomes
    /// <see cref="Instance"/> the next time it enters the tree. With two main hosts in the tree, the one that entered
    /// last is <see cref="Instance"/>, and none is once it leaves.
    /// </summary>
    [Export]
    public bool IsMainHost
    {
        get => _isMainHost;
        set
        {
            if (_isMainHost == value) return;
            _isMainHost = value;
            if (!value && Instance == this) Instance = null;
            MainHostChanged();
        }
    }

    /// <summary>When users are ticked.</summary>
    [Export]
    public TickMode TickMode
    {
        get => _tickMode;
        set
        {
            _tickMode = value;
            // Real-time ticking places each change at the moment it arrived; manual ticks are not wall-clock time.
            foreach (var runtime in UserRuntimes()) runtime.UseEventTimes = value != TickMode.Manual;
        }
    }

    [IgnoreMember]
    private TickMode _tickMode = TickMode.Auto;

    /// <summary>
    /// The game's input configuration: control schemes, contexts by id, startup contexts, default settings. A user
    /// created without one of its own loads it as it is at its creation (<see cref="InputUserOptions.Configuration"/>);
    /// a later change does not reach existing users. Optional.
    /// </summary>
    [Export] public EnhancedInputConfig Configuration { get; set; }

    /// <summary>An action of <see cref="Configuration"/> by id, else by name (null: none, or a name several share).</summary>
    [IgnoreMember]
    [ScriptBind("find_action", Via = nameof(ScriptFindAction))]
    public EnhancedInputAction FindAction(string idOrName) => FindAction(idOrName, out _);

    // The user's lookup rules (InputUser.Lookup) over the configuration's actions and the ones its contexts bind: an
    // exact id, then a former id, then a name; a name two actions share finds none (ambiguous).
    [IgnoreMember]
    internal EnhancedInputAction FindAction(string idOrName, out bool ambiguous)
    {
        ambiguous = false;
        if (string.IsNullOrEmpty(idOrName) || Configuration is not { } config) return null;
        var candidates = new List<EnhancedInputAction>();
        foreach (var action in config.Actions) candidates.Add(action);
        foreach (var context in config.Contexts)
            if (context != null)
                foreach (var binding in context.BindingList.Items)
                    if (binding?.Action != null) candidates.Add(binding.Action);
        try { return InputUser.Lookup(candidates, idOrName, a => a.Id, a => a.FormerIds, a => a.Name, "action"); }
        catch (ArgumentException) { ambiguous = true; return null; }
    }

    /// <summary>
    /// Release keys and buttons that Godot's <c>Input</c> no longer reports as held — when game code
    /// marked their release as handled before it reached this node, they would otherwise stay held.
    /// Only ever releases; checked once per tick for held channels only, for the users whose routes take Godot's
    /// own input, on a host in the tree — never input given with <see cref="InputUser.Feed"/>. On by default.
    /// </summary>
    [Export] public bool ReleaseStuckInput { get; set; } = true;

    /// <summary>How many stuck keys or buttons <see cref="ReleaseStuckInput"/> has released (diagnostics).</summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Tooling)]
    public int StuckInputReleased { get; private set; }

    /// <summary>How often the device registry is checked against Godot's list of connected pads (seconds).</summary>
    [Export] public double DeviceCheckSeconds { get; set; } = 2.0;

    [IgnoreMember]
    private bool _tickedThisFrame;
    // TickMode.Auto's game clock: the sum of the frames' process deltas (scaled by Engine.TimeScale, fixed under
    // --fixed-fps and Movie Maker), and where it stood at the last tick. NaN: no tick yet.
    [IgnoreMember]
    private double _autoClock;
    [IgnoreMember]
    private double _autoClockAtTick = double.NaN;

    /// <summary>How event intake shares input with the GUI.</summary>
    [Export] public GuiPolicy GuiPolicy { get; set; } = GuiPolicy.RespectGui;

    // A pressed pointer (mouse = -1, touch = its index), for the split-screen capture of pointer regions.
    private const int NoPointer = int.MinValue;

    [IgnoreMember]
    private static int PointerId(InputEvent @event) => @event switch
    {
        InputEventMouse => -1,
        InputEventScreenTouch touch => touch.Index,
        InputEventScreenDrag drag => drag.Index,
        _ => NoPointer,
    };

    [IgnoreMember]
    private static bool IsPointerPress(InputEvent @event)
        => @event is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true };

    // The interaction ends when the last mouse button is let go, or the finger lifts (or is canceled).
    [IgnoreMember]
    private static bool IsPointerRelease(InputEvent @event) => @event switch
    {
        InputEventMouseButton { Pressed: false } button => button.ButtonMask == 0,
        InputEventScreenTouch { Pressed: false } => true,
        _ => false,
    };

    [IgnoreMember]
    private bool _joySignalConnected;

    /// <summary>Creates a host (normally the autoload).</summary>
    public EnhancedInput()
    {
        // Godot runs this again over a node that already exists when it makes the node's C# object anew: at every C#
        // reload in the editor. A host in the tree is such a node and keeps what it was given (a tool host's name, a
        // disabled host). A new host is never in the tree yet, whether made with new, from a scene or as the autoload.
        if (IsInsideTree()) return;
        Name = "EnhancedInput";
        // Keep receiving events and ticking while the tree is paused; actions decide for themselves.
        ProcessMode = ProcessModeEnum.Always;
        // Tick before any gameplay node reads input, whatever priorities the game uses.
        ProcessPriority = int.MinValue;
        ProcessPhysicsPriority = int.MinValue;
    }

    /// <summary>When on (default), losing window or application focus cuts off all held input of every user.</summary>
    [Export] public bool ResetInputOnFocusLoss { get; set; } = true;

    /// <summary>Cuts off all held input of every user (their actions end on the next tick).</summary>
    [IgnoreMember]
    public void ResetAllInput() => ResetAllInput(InputEndReason.Cleared);

    /// <summary>Cuts off all held input of every user for a reason (release triggers do not fire).</summary>
    [IgnoreMember]
    [ScriptBind("reset_all_input", Via = nameof(ScriptResetAllInput))]
    public void ResetAllInput(InputEndReason reason)
    {
        foreach (var runtime in UserRuntimes()) runtime.ClearRawInput(reason);
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            ReleaseUserOutputs(final: true);
            CloseAllUsers();   // each through Closing: held input cut off, then Closed
            RemoveAllUserWindowRelays();
            // Backends may listen to engine-wide signals (XR trackers coming and going): they must stop calling
            // into a host that is being deleted.
            // The same teardown as RemoveBackend (docs/backends.md): devices disconnected, indices forgotten, the
            // attachment ended (token canceled, posts refused) before Detached, Host cleared and waiting posts dropped.
            foreach (var backend in _backends.ToArray())
            {
                try { RemoveBackend(backend); }
                catch (System.Exception e) { GD.PushError($"[GodotEnhancedInput] backend {backend.Name} failed to detach: {e}"); }
            }
            _backends.Clear();
            _attachedBackends = null;
            return;
        }
        if (what == NotificationWMWindowFocusOut && _userWindowRelays.Count > 0)
        {
            // Focus may only be moving to another of the game's windows: decide once it has moved.
            QueueFocusCheck();
            return;
        }
        bool focusOut = what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut;
        bool suspended = what == NotificationApplicationPaused;
        if ((focusOut || suspended) && StopHapticsWhenInactive)
            foreach (var runtime in UserRuntimes()) runtime.ReleaseAllHapticOutputs();
        if (!ResetInputOnFocusLoss) return;
        if (focusOut) ResetAllInput(InputEndReason.FocusLost);
        else if (suspended) ResetAllInput(InputEndReason.ApplicationSuspended);
    }

    /// <summary>
    /// When on (default), losing focus or being suspended stops every user's vibration, trigger
    /// resistance and force feedback, so nothing keeps buzzing or pushing while the game is in the
    /// background.
    /// </summary>
    [Export] public bool StopHapticsWhenInactive { get; set; } = true;

    // ------------------------------------------------------------------
    //  Events and ticking
    // ------------------------------------------------------------------

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        if (IsMainHost)
        {
            Instance = this;
            if (!Engine.IsEditorHint()) EnhancedInputSettings.ApplyTo(this);
        }
        if (!_joySignalConnected)
        {
            Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
            _joySignalConnected = true;
        }
        if (IsMainHost) RegisterDebuggerCapture();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        ReleaseUserOutputs();
        UnregisterDebuggerCapture();
        if (_joySignalConnected)
        {
            Input.Singleton.JoyConnectionChanged -= OnJoyConnectionChanged;
            _joySignalConnected = false;
        }
        if (Instance == this) Instance = null;
    }

    // The host leaving the tree or being deleted: nothing its users started keeps running on their devices or in the
    // InputMap.
    [IgnoreMember]
    private void ReleaseUserOutputs(bool final = false)
    {
        foreach (var runtime in UserRuntimes())
        {
            if (!IsInstanceValid(runtime)) continue;
            runtime.ReleaseInputMapOutput();
            runtime.ReleaseAllHapticOutputs();
            if (final) runtime.RetryHapticStops();
        }
    }

    /// <summary>
    /// Offers an event to the users the routes give it to: the host's window's events to the
    /// users claiming that window, a joypad's or a backend device's to the users claiming or selecting it. Returns
    /// true when a user's running rebind capture took it.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("feed_event", Via = nameof(ScriptFeedEvent))]
    public bool FeedEvent(InputEvent @event, IntakeStage stage = IntakeStage.Direct) => FeedEvent(@event, stage, MainWindow, viaRelay: false);

    // The backends FeedEvent offers an event to, and a tick polls, each with the attachment it had when the copy was
    // made: a copy of _backends, made again after one is added or removed (#162). An entry whose attachment ended is
    // skipped; a backend added meanwhile, or removed and added again (a new attachment), is in the next copy, so it
    // starts with the next event or tick.
    [IgnoreMember]
    private AttachedBackend[] _attachedBackends;

    private readonly struct AttachedBackend
    {
        public readonly InputBackend Backend;
        public readonly BackendAttachment Attachment;
        public AttachedBackend(InputBackend backend) { Backend = backend; Attachment = backend.HostAttachment; }
        // Not once the attachment ended: the backend was removed, and if it was added again since, its new attachment
        // starts with the next event or tick.
        public bool Attached => Attachment is { IsActive: true };
    }

    [IgnoreMember]
    private AttachedBackend[] AttachedBackends()
    {
        if (_attachedBackends != null) return _attachedBackends;
        var copy = new AttachedBackend[_backends.Count];
        for (int i = 0; i < copy.Length; i++) copy[i] = new AttachedBackend(_backends[i]);
        return _attachedBackends = copy;
    }

    // The event a backend took at the Early stage, so the Unhandled offer of the same event skips the users.
    [IgnoreMember]
    private InputEvent _backendTakenEvent;

    /// <summary>
    /// Offers an event that came from <paramref name="window"/>. <paramref name="viaRelay"/>: it came through the
    /// relay of another window. Godot hands events that belong to no window (joypads, MIDI) to every window, so
    /// through a relay only the window's own events (and its game action events) reach users: the rest already came
    /// through the host.
    /// </summary>
    [IgnoreMember]
    internal bool FeedEvent(InputEvent @event, IntakeStage stage, Window window, bool viaRelay)
    {
        if (@event == null) return false;
        bool windowEvent = @event is InputEventFromWindow or InputEventAction;
        if (viaRelay && !windowEvent) return false;
        // An event a backend took when it was first offered is not the users' when Godot offers it again, unhandled by
        // the GUI (RespectGui reads presses at that stage): a backend's event never reaches a user (#154).
        if (stage == IntakeStage.Unhandled && _backendTakenEvent != null && ReferenceEquals(@event, _backendTakenEvent))
        {
            _backendTakenEvent = null;
            return false;
        }
        // Events a backend turns into its own controls (MIDI): once, before any user sees them.
        // A backend may add or remove backends (itself) from HandleEvent, as from Poll (#162): the loop runs over the
        // attachments current when the event came, and one that ended meanwhile gets the event no more. A backend added
        // meanwhile, or removed and added again, starts with the next event.
        if (stage != IntakeStage.Unhandled && _backends.Count > 0)
            foreach (var entry in AttachedBackends())
            {
                if (!entry.Attached) continue;
                var backend = entry.Backend;
                // A backend that fails on the event has not taken it: the other backends and the users still get it.
                bool taken;
                try
                {
                    taken = backend.HandleEvent(@event);
                    // Succeeded does nothing while nothing failed: the attachment is read only when something did.
                    if (BackendFaults.Kept != 0 && entry.Attached) BackendFaults.Succeeded(backend, nameof(InputBackend.HandleEvent));
                }
                catch (Exception e) when (FaultRuns.Recoverable(e))
                {
                    // The failure is the attachment's: one that ended during the call (the backend removed itself) is
                    // logged and kept by none, so it does not count against a later attachment.
                    if (entry.Attached) BackendFaults.Failed(backend, nameof(InputBackend.HandleEvent), e);
                    else BackendFaults.FailedUnkept(backend, nameof(InputBackend.HandleEvent), e);
                    taken = false;
                }
                if (taken)
                {
                    if (stage == IntakeStage.Early) _backendTakenEvent = @event;   // Godot may offer it again, unhandled
                    return false;
                }
            }
        @event = ApplyDeviceProfile(@event);
        // A pad whose owner is still being asked (ResolveJoypadReconnect) gives nobody anything yet.
        if (@event is InputEventJoypadButton or InputEventJoypadMotion && IsJoypadReconnectPending(@event.Device)) return false;
        return RouteToUsers(@event, stage, window);
    }

    /// <summary>Every open user's <see cref="InputUserDiagnostics.DescribeState"/>, plus the host's settings.</summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Tooling)]
    public string DescribeState(bool onlyActive = false)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine($"EnhancedInput  tick: {TickMode}  gui: {GuiPolicy}  main host: {IsMainHost}  users: {_world.Open.Count}");
        foreach (var state in _world.Open)
        {
            if (state.Runtime == null) continue;
            text.AppendLine($"User {state.Name} ({state.Id}, {state.Lifecycle.ToString().ToLowerInvariant()}, route {state.Route})");
            text.Append(state.Runtime.DescribeState(onlyActive));
        }
        return text.ToString();
    }

    /// <summary>Ticks every user (call it in <see cref="TickMode.Manual"/>; the host ticks itself otherwise).</summary>
    /// <remarks>
    /// A user whose tick throws does not keep the other users from ticking. A project's trigger, modifier, condition or
    /// sequence node that throws does not reach here at all: its binding is refused for the evaluation (see
    /// <see cref="InputEndReason.BindingChanged"/>). What does is a failure of the plugin itself: once every user has
    /// ticked, the first one is thrown again as it was, and any later one in the same tick is logged.
    /// </remarks>
    [IgnoreMember]
    public void Tick(double delta)
    {
        PollBackends(delta);
        // A backend, or a handler of what it reported, may free the host: the tick ends there (its users closed with it).
        if (!IsInstanceValid(this)) return;
        bool live = IsInsideTree() && !Engine.IsEditorHint();
        if (live)
        {
            _joypadCheckTimer += delta;
            if (_joypadCheckTimer >= DeviceCheckSeconds)
            {
                _joypadCheckTimer = 0;
                VerifyConnectedDevices(onlyEngineReported: true);
                if (!IsInstanceValid(this)) return;   // a connection handler freed it
            }
        }
        TickUsers(delta, live && ReleaseStuckInput);
    }

    // Ticks once per frame, by the game time since the last tick (not the wall clock: a stepped or fixed-fps run, a
    // movie render or a hitch must not run holds and taps on real time). A frame's own process delta is known only in
    // _Process, so a tick in the first physics step uses the time up to the previous frame; the sum stays exact.
    [IgnoreMember]
    private void AutoTick(double fallbackDelta)
    {
        if (_tickedThisFrame) return;
        _tickedThisFrame = true;
        double delta = double.IsNaN(_autoClockAtTick) ? fallbackDelta : _autoClock - _autoClockAtTick;
        _autoClockAtTick = _autoClock;
        Tick(System.Math.Clamp(delta, 0.0, System.Math.Max(1.0, Engine.TimeScale)));   // at most a second of game time
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        bool captured = FeedEvent(@event, GuiPolicy == GuiPolicy.ReadEverything ? IntakeStage.Direct : IntakeStage.Early);

        // The one exception to "never mark events handled": a press captured for rebinding must not
        // also click the focused button or reach gameplay.
        if (captured && IsInsideTree()) GetViewport()?.SetInputAsHandled();
    }

    /// <inheritdoc/>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (GuiPolicy == GuiPolicy.RespectGui) FeedEvent(@event, IntakeStage.Unhandled);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (TickMode == TickMode.Process) Tick(delta);
        else if (TickMode == TickMode.Auto)
        {
            if (double.IsFinite(delta) && delta > 0) _autoClock += delta;   // this frame's game time
            AutoTick(delta);
            if (!IsInstanceValid(this)) return;
            _tickedThisFrame = false;   // this node processes first; the next frame ticks again
        }
        if (!IsInstanceValid(this)) return;   // freed by something the tick ran
        PublishFrames(InputLoop.Process);
        StreamProfilerFrames(delta);
    }

    /// <inheritdoc/>
    public override void _PhysicsProcess(double delta)
    {
        if (TickMode == TickMode.Physics) Tick(delta);
        else if (TickMode == TickMode.Auto) AutoTick(delta);
        if (!IsInstanceValid(this)) return;   // freed by something the tick ran
        PublishFrames(InputLoop.Physics);
    }

    /// <summary>
    /// Starts a new frame of a loop for every user's view of it (<see cref="InputUser.Physics"/>,
    /// <see cref="InputUser.Process"/>). The host calls it at the start of each physics step and each rendered frame,
    /// after any tick in that loop, whatever the <see cref="TickMode"/>.
    /// </summary>
    /// <exception cref="System.ArgumentOutOfRangeException">Not a loop (<see cref="InputLoop.Process"/> or <see cref="InputLoop.Physics"/>).</exception>
    [IgnoreMember]
    [ScriptBind("publish_frames", Via = nameof(ScriptPublishFrames))]
    public void PublishFrames(InputLoop loop)
    {
        if (loop is not (InputLoop.Process or InputLoop.Physics))
            throw new System.ArgumentOutOfRangeException(nameof(loop), loop, "Not an InputLoop.");
        // Every frame, so by index and without a copy: publishing allocates nothing in steady state.
        var open = _world.Open;
        for (int i = 0; i < open.Count; i++)
            if (open[i].Runtime is { } runtime) runtime.PublishFrameIfUsed(loop);
    }
}
