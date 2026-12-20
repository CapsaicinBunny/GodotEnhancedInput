using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// Plays a trace through the host and user APIs and records every evaluation step. User 0 claims the trace window and
/// pad 0; the other users claim their own pads. The host stays outside the scene tree and uses the supplied trace clock.
/// The internal runtime is used only to install the clock and observe evaluation steps. Every run also checks that the
/// users' listeners got every callback (<see cref="CallbackAudit"/>): a lost one throws <see cref="CallbackLossException"/>.
/// </summary>
public static class TraceRunner
{
    /// <summary>Where the trace clock starts, in microseconds.</summary>
    public const ulong StartUsec = 1_000_000;

    /// <summary>Plays <paramref name="trace"/> and returns its step log.</summary>
    public static TraceLog Run(InputTrace trace) => Run(trace, out _);

    /// <summary>Plays <paramref name="trace"/>; <paramref name="scenario"/> is the scenario it ran against.</summary>
    public static TraceLog Run(InputTrace trace, out TraceScenario scenario)
    {
        scenario = TraceScenarios.Build(trace.Scenario);
        using var session = new Session(trace, scenario);
        var log = session.Play();
        session.VerifyCallbacks();
        return log;
    }

    /// <summary>
    /// Plays <paramref name="trace"/> while every user records itself (<see cref="InputUserRecording.Start"/>), then
    /// replays each user's recording into the same user of a fresh run of the scenario (the same startup contexts, pads
    /// and routes, and nothing held) with <see cref="InputRecording.ReplayInto"/>. Returns both step logs (Step 8 R3).
    /// The recording contract covers input only: give it a trace without context, layout, profile or ownership changes.
    /// </summary>
    public static (TraceLog Live, TraceLog Replayed) RecordAndReplay(InputTrace trace)
    {
        List<InputRecording> recordings;
        TraceLog live;
        using (var session = new Session(trace, TraceScenarios.Build(trace.Scenario)))
        {
            session.StartRecording();
            live = session.Play();
            recordings = session.StopRecording();
            session.VerifyCallbacks();
        }
        using var replay = new Session(trace.Where((_, _) => false), TraceScenarios.Build(trace.Scenario));
        for (int u = 0; u < recordings.Count; u++) replay.Replay(u, recordings[u]);
        replay.VerifyCallbacks();
        return (live, replay.Log);
    }

    private sealed class Session : IDisposable
    {
        private readonly InputTrace _trace;
        private readonly TraceScenario _scenario;
        private readonly EnhancedInput _host;
        private readonly Window _window;
        private readonly List<InputUser> _users = new();
        private readonly List<StepRecorder> _recorders = new();
        private readonly TraceLog _log = new();
        private readonly CallbackAudit _audit = new();
        private ulong _now = StartUsec;

        public Session(InputTrace trace, TraceScenario scenario)
        {
            _trace = trace;
            _scenario = scenario;
            _host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Auto };
            _window = new Window();
            try { Setup(trace, scenario); }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Setup(InputTrace trace, TraceScenario scenario)
        {
            int count = Math.Max(1, trace.Users);
            for (int u = 0; u < count; u++)
            {
                // Register the virtual pad by index and serial so disconnects travel through normal route teardown.
                _host.NotifyJoypadConnection(u, true, $"trace-pad-{u}", $"trace-serial-{u}", "Trace Pad");
                var pad = _host.GetJoypadDevice(u);
                var route = u == 0 ? InputRoute.ForWindow(_window).WithDevices(pad) : InputRoute.ForDevices(pad);
                var user = _host.CreateUser(route, new InputUserOptions { Name = $"Trace{u}" });
                user.State.Runtime.Clock = () => _now;
                foreach (var (context, priority) in scenario.Startup) user.PushContext(scenario.Contexts[context], priority);
                _users.Add(user);
                _audit.Listen(user, u, scenario.Actions);
            }
            // A first tick at the start of the clock, unrecorded: every frame window of the trace then starts where the
            // previous tick ended.
            _host.Tick(0.0);
            for (int u = 0; u < _users.Count; u++)
            {
                var recorder = new StepRecorder(u, scenario, _log);
                _recorders.Add(recorder);
                recorder.Attach(_users[u].State.Runtime);
            }
        }

        private void FeedWindow(InputEvent input) => _host.FeedEvent(input, IntakeStage.Direct, _window, viaRelay: true);

        public TraceLog Play()
        {
            foreach (var op in _trace.Ops) Apply(op);
            return _log;
        }

        public TraceLog Log => _log;

        public void VerifyCallbacks() => _audit.Verify();

        public void StartRecording()
        {
            foreach (var user in _users) user.Recording.Start();
        }

        public List<InputRecording> StopRecording() => _users.Select(u => u.Recording.Stop()).ToList();

        public void Replay(int user, InputRecording recording) => recording.ReplayInto(_users[user]);

        private void Apply(TraceOp op)
        {
            if (op.Kind != TraceOpKind.OnEvent) _now = Math.Max(_now, op.At);
            var user = op.User >= 0 && op.User < _users.Count ? _users[op.User] : null;
            switch (op.Kind)
            {
                case TraceOpKind.Tick:
                    _host.Tick(op.Delta);
                    break;
                case TraceOpKind.Key:
                    FeedWindow(new InputEventKey { PhysicalKeycode = Enum.Parse<Key>(op.Name), Pressed = op.Pressed });
                    break;
                case TraceOpKind.MouseButton:
                    FeedWindow(new InputEventMouseButton { ButtonIndex = (MouseButton)op.Code, Pressed = op.Pressed });
                    break;
                case TraceOpKind.MouseMotion:
                    FeedWindow(new InputEventMouseMotion { Relative = new Vector2(op.X, op.Y), ScreenRelative = new Vector2(op.X, op.Y) });
                    break;
                case TraceOpKind.JoyButton:
                    _host.FeedEvent(new InputEventJoypadButton { ButtonIndex = (JoyButton)op.Code, Pressed = op.Pressed, Device = op.Device });
                    break;
                case TraceOpKind.JoyAxis:
                    _host.FeedEvent(new InputEventJoypadMotion { Axis = (JoyAxis)op.Code, AxisValue = op.X, Device = op.Device });
                    break;
                case TraceOpKind.Disconnect:
                    _host.NotifyJoypadConnection(op.Device, false);
                    break;
                case TraceOpKind.TransferDevice:
                    if (user != null) _host.TransferDevice(_host.GetJoypadDevice(op.Device), user);
                    break;
                case TraceOpKind.SelectBinding:
                    user?.Ownership.SelectBinding(_scenario.Action(op.Name), new BindingAddress(
                        _scenario.Contexts["gameplay"], op.Text));
                    break;
                case TraceOpKind.Virtual:
                    user?.SetVirtualControl(op.Name, op.Value);
                    break;
                case TraceOpKind.CancelVirtual:
                    user?.CancelVirtualControl(op.Name, Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.Inject:
                    user?.Inject(_scenario.Action(op.Name), DifferentialTraceTests.InjectionValue(_scenario.Action(op.Name), op.Value));
                    break;
                case TraceOpKind.StartInjecting:
                    user?.StartInjecting(_scenario.Action(op.Name), DifferentialTraceTests.InjectionValue(_scenario.Action(op.Name), op.Value));
                    break;
                case TraceOpKind.StopInjecting:
                    user?.StopInjecting(_scenario.Action(op.Name));
                    break;
                case TraceOpKind.AddContext:
                    user?.PushContext(_scenario.Contexts[op.Name], op.Priority);
                    break;
                case TraceOpKind.RemoveContext:
                    user?.ForceRemoveContext(_scenario.Contexts[op.Name]);
                    break;
                case TraceOpKind.SetLayout:
                    user?.Layouts.Set(string.IsNullOrEmpty(op.Name) ? null : _scenario.Layouts[op.Name]);
                    break;
                case TraceOpKind.Rebind:
                    user?.Profiles.Current.SetOverride(op.Name, string.IsNullOrEmpty(op.Text) ? null : InputSourcePath.Parse(op.Text));
                    break;
                case TraceOpKind.ClearInput:
                    user?.ClearInput(Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.OnEvent:
                    if (user == null) break;
                    var then = op.Then;
                    user.On(_scenario.Action(op.Name), Enum.Parse<ActionEvents>(op.Text), _ => Apply(then));
                    break;
                case TraceOpKind.Connect:
                    // The same serial as at the start, so the pad comes back to the user that lost it.
                    _host.NotifyJoypadConnection(op.Device, true, $"trace-pad-{op.Device}", $"trace-serial-{op.Device}", "Trace Pad");
                    break;
                case TraceOpKind.Fault:
                    if (user == null) break;
                    if (op.Pressed) _scenario.Faults.Add((user.Name, op.Name));
                    else _scenario.Faults.Remove((user.Name, op.Name));
                    break;
                case TraceOpKind.ConsumeBuffered:
                    if (user == null) break;
                    (_log.Consumed ??= new()).Add(user.TryConsumeBufferedTrigger(_scenario.Action(op.Name), 0.0));
                    break;
            }
        }

        public void Dispose()
        {
            foreach (var recorder in _recorders) recorder.Detach();
            if (GodotObject.IsInstanceValid(_host)) _host.Free();
            if (GodotObject.IsInstanceValid(_window)) _window.Free();
            _audit.Dispose();
        }
    }
}

/// <summary>
/// Records one player's evaluation steps into a log: after each step's events are dispatched, the actions of the scenario
/// whose state changed and the events, in order. Uses the player's internal step hook, so nothing is recorded or
/// allocated by the runtime when no recorder is attached.
/// </summary>
internal sealed class StepRecorder : IStepObserver
{
    private readonly int _user;
    private readonly TraceScenario _scenario;
    private readonly TraceLog _log;
    private readonly Dictionary<string, ActionSample> _last = new();
    private readonly List<TraceEvent> _pending = new();
    private InputPlayer _player;
    private ulong _tick = ulong.MaxValue;
    private int _tickIndex = -1, _stepInTick;

    public StepRecorder(int user, TraceScenario scenario, TraceLog log)
    {
        _user = user;
        _scenario = scenario;
        _log = log;
    }

    public void Attach(InputPlayer player)
    {
        _player = player;
        player.StepObserver = this;
        player.ActionEventRaised += OnEvent;
        // The state the recording starts from is the baseline every later change is relative to.
        foreach (var action in _scenario.Actions) _last[action.Name] = Sample(action);
    }

    public void Detach()
    {
        if (_player == null || !GodotObject.IsInstanceValid(_player)) return;
        _player.StepObserver = null;
        _player.ActionEventRaised -= OnEvent;
    }

    private void OnEvent(ActionEventArgs e) => _pending.Add(new TraceEvent
    {
        Action = e.Action?.Name,
        Event = e.Event,
        Reason = e.Event is ActionEvents.Completed or ActionEvents.Canceled ? e.EndReason : null,
        Binding = string.IsNullOrEmpty(e.Binding?.Id) ? null : e.Binding.Id,
    });

    public void StepEvaluated(InputPlayer player, ulong tick, ProfiledStepKind kind, double secondsIntoTick)
    {
        if (tick != _tick)
        {
            _tick = tick;
            _tickIndex++;
            _stepInTick = 0;
        }
        var step = new TraceStep { User = _user, Tick = _tickIndex, Step = _stepInTick++, Kind = kind.ToString(), Time = secondsIntoTick };
        foreach (var action in _scenario.Actions)
        {
            var sample = Sample(action);
            if (_last.TryGetValue(action.Name, out var before) && before.SameAs(sample, 0f)) continue;
            _last[action.Name] = sample;
            step.Changed.Add(sample);
        }
        step.Events.AddRange(_pending);
        _pending.Clear();
        _log.Steps.Add(step);
    }

    private ActionSample Sample(EnhancedInputAction action)
    {
        var sample = new ActionSample { Action = action.Name };
        if (!_player.TryPeekState(action, out var state)) return sample;
        var value = state.ValueRaw;
        sample.Phase = state.Phase;
        sample.Value = new[] { value.X, value.Y, value.Z, value.W };
        if (action.ValueKind == ActionValueKind.Pose3D)
        {
            sample.Flags = state.Value.Flags;
            if (state.Value.TryAsPose(out var pose))
            {
                var q = pose.Rotation;
                sample.Pose = new[] { pose.Position.X, pose.Position.Y, pose.Position.Z, q.X, q.Y, q.Z, q.W,
                    pose.LinearVelocity.X, pose.LinearVelocity.Y, pose.LinearVelocity.Z };
            }
        }
        sample.Edges = state.InputEdges;
        sample.Down = state.IsInputDown;
        sample.Cut = state.InputCut;
        return sample;
    }
}
