using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// Plays a trace into the current runtime from fresh state and records every evaluation step. The host is a standalone
/// <see cref="EnhancedInput"/> (not in the tree, so nothing ticks on its own, and it has no effect on the engine): user 0
/// is its player 0 (keyboard, mouse and pads nobody owns), user <c>n</c> is an added player that owns pad <c>n</c>.
/// Events go through the host's routing, every player reads the trace clock and places events at their arrival
/// time, and the host ticks them together. External effects stay out: no haptics outputs, no InputMap mirroring.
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
        return session.Play();
    }

    private sealed class Session : IDisposable
    {
        private readonly InputTrace _trace;
        private readonly TraceScenario _scenario;
        private readonly EnhancedInput _host;
        private readonly List<InputPlayer> _users = new();
        private readonly List<StepRecorder> _recorders = new();
        private readonly TraceLog _log = new();
        private ulong _now = StartUsec;

        public Session(InputTrace trace, TraceScenario scenario)
        {
            _trace = trace;
            _scenario = scenario;
            _host = new EnhancedInput { TickMode = TickMode.Auto };   // Auto: the runtimes place events at their arrival time
            try { Setup(trace, scenario); }
            catch
            {
                _host.Free();   // a trace that cannot be set up (an unknown context, say) leaks no host
                throw;
            }
        }

        private void Setup(InputTrace trace, TraceScenario scenario)
        {
            // The runtimes the trace drives, under the host (whose devices they read), routed by the runner itself as the
            // traces were recorded: the first takes the keyboard, the mouse and every pad nobody else has; runtime u
            // takes pad u.
            for (int u = 0; u < Math.Max(1, trace.Users); u++)
            {
                var player = new InputPlayer { Name = $"Trace{u}" };
                if (u > 0)
                {
                    player.AcceptKeyboardMouse = false;
                    player.AcceptTouch = false;
                    player.AcceptActionEvents = false;
                    player.ReceivesUnownedJoypads = false;
                    player.JoypadDevices.Add(u);
                }
                _host.AddChild(player);
                player.Clock = () => _now;
                player.UseEventTimes = true;
                player.MirrorsToInputMap = false;
                player.PollInputMap = false;
                foreach (var (context, priority) in scenario.Startup) player.AddContext(scenario.Contexts[context], priority);
                _users.Add(player);
            }
            // A first tick at the start of the clock, unrecorded: every frame window of the trace then starts where the
            // previous tick ended.
            TickAll(0.0);
            for (int u = 0; u < _users.Count; u++)
            {
                var recorder = new StepRecorder(u, scenario, _log);
                _recorders.Add(recorder);
                recorder.Attach(_users[u]);
            }
        }

        private InputPlayer PadOwner(int device) => device > 0 && device < _users.Count ? _users[device] : _users[0];

        private void TickAll(double delta)
        {
            foreach (var runtime in _users) runtime.Tick(delta);
        }

        public TraceLog Play()
        {
            foreach (var op in _trace.Ops) Apply(op);
            return _log;
        }

        private void Apply(TraceOp op)
        {
            if (op.Kind != TraceOpKind.OnEvent) _now = Math.Max(_now, op.At);
            var player = op.User >= 0 && op.User < _users.Count ? _users[op.User] : null;
            switch (op.Kind)
            {
                case TraceOpKind.Tick:
                    TickAll(op.Delta);
                    break;
                case TraceOpKind.Key:
                    _users[0].FeedEvent(new InputEventKey { PhysicalKeycode = Enum.Parse<Key>(op.Name), Pressed = op.Pressed });
                    break;
                case TraceOpKind.MouseButton:
                    _users[0].FeedEvent(new InputEventMouseButton { ButtonIndex = (MouseButton)op.Code, Pressed = op.Pressed });
                    break;
                case TraceOpKind.MouseMotion:
                    _users[0].FeedEvent(new InputEventMouseMotion { Relative = new Vector2(op.X, op.Y), ScreenRelative = new Vector2(op.X, op.Y) });
                    break;
                case TraceOpKind.JoyButton:
                    PadOwner(op.Device).FeedEvent(new InputEventJoypadButton { ButtonIndex = (JoyButton)op.Code, Pressed = op.Pressed, Device = op.Device });
                    break;
                case TraceOpKind.JoyAxis:
                    PadOwner(op.Device).FeedEvent(new InputEventJoypadMotion { Axis = (JoyAxis)op.Code, AxisValue = op.X, Device = op.Device });
                    break;
                case TraceOpKind.Disconnect:
                    foreach (var runtime in _users) runtime.Raw.ClearDevice(op.Device);   // what a pad's loss cuts off
                    break;
                case TraceOpKind.Virtual:
                    player?.SetVirtualControl(op.Name, op.Value);
                    break;
                case TraceOpKind.CancelVirtual:
                    player?.CancelVirtualControl(op.Name, Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.Inject:
                    player?.InjectInput(_scenario.Action(op.Name), ActionValue.From(_scenario.Action(op.Name).ValueKind, op.Value));
                    break;
                case TraceOpKind.StartInjecting:
                    player?.StartInjecting(_scenario.Action(op.Name), ActionValue.From(_scenario.Action(op.Name).ValueKind, op.Value));
                    break;
                case TraceOpKind.StopInjecting:
                    player?.StopInjecting(_scenario.Action(op.Name));
                    break;
                case TraceOpKind.AddContext:
                    player?.AddContext(_scenario.Contexts[op.Name], op.Priority);
                    break;
                case TraceOpKind.RemoveContext:
                    player?.RemoveContext(_scenario.Contexts[op.Name]);
                    break;
                case TraceOpKind.SetLayout:
                    player?.SetLayout(string.IsNullOrEmpty(op.Name) ? null : _scenario.Layouts[op.Name]);
                    break;
                case TraceOpKind.Rebind:
                    player?.Profile.SetOverride(op.Name, string.IsNullOrEmpty(op.Text) ? null : InputSourcePath.Parse(op.Text));
                    break;
                case TraceOpKind.ClearInput:
                    player?.ClearRawInput(Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.OnEvent:
                    if (player == null) break;
                    var then = op.Then;
                    player.Bind(_scenario.Action(op.Name), Enum.Parse<ActionEvents>(op.Text), _ => Apply(then));
                    break;
            }
        }

        public void Dispose()
        {
            foreach (var recorder in _recorders) recorder.Detach();
            if (GodotObject.IsInstanceValid(_host)) _host.Free();   // frees its players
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
        sample.Edges = state.InputEdges;
        sample.Down = state.IsInputDown;
        sample.Cut = state.InputCut;
        return sample;
    }
}
