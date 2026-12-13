using System.Globalization;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// A backend of the test's own (Extension tier): registers the world's backend devices when attached and writes their
/// controls with the trace's timestamps, as a driver reporting hardware times would. Its haptic calls are recorded.
/// </summary>
public sealed class SyntheticBackend : InputBackend
{
    private readonly List<DeviceSpec> _devices;

    public SyntheticBackend(IEnumerable<DeviceSpec> devices) => _devices = devices.ToList();

    /// <summary>Called for every output the host sends to a backend device (rumble, force feedback).</summary>
    public Action<InputDeviceInfo, string> Output { get; set; }

    public override string Name => "world";

    public override void Attached()
    {
        foreach (var d in _devices) AddDevice(d.Type, d.Index, $"World {d.Id}", $"world-{d.Id}", ControllerFeatures.Rumble);
    }

    /// <summary>Writes a control on the main thread, stamped with <paramref name="usec"/> on the trace clock.</summary>
    public void Write(DeviceSpec device, string control, Vector4 value, ulong usec) => SetControl(device.Type, device.Index, control, value, usec);

    public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
        => Output?.Invoke(device, string.Create(CultureInfo.InvariantCulture, $"rumble {weak:0.###}/{strong:0.###} for {seconds:0.###} s"));

    public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force) => Output?.Invoke(device, $"force feedback {force}");
}

/// <summary>A run of a world trace: the trace, everything recorded, and what the online invariants found.</summary>
public sealed class WorldRun
{
    public InputTrace Trace { get; init; }
    public WorldLog Log { get; init; }
    public List<WorldFailure> Failures { get; } = new();

    /// <summary>Failures of invariants in <see cref="WorldInvariants.KnownDeviations"/>, kept apart (suspected bugs with their own tests).</summary>
    public List<WorldFailure> Known { get; } = new();

    /// <summary>The actions a known deviation was seen on: paired checks leave them out (they would report the same bug again).</summary>
    public HashSet<string> Excused => Known.Where(f => f.Action != null).Select(f => f.Action).ToHashSet();

    public WorldFailure First => Failures.Count > 0 ? Failures[0] : null;
}

/// <summary>
/// Plays a world trace (<see cref="InputTrace.World"/>) through a real host: an <see cref="EnhancedInput"/> node in the
/// scene tree, users created with routes, joypads registered with <c>NotifyJoypadConnection</c>, backend devices
/// through <see cref="SyntheticBackend"/>, and (with <see cref="WorldIntake.Godot"/>) keyboard, mouse and pad events
/// through Godot's own <c>Input</c> and viewport. It records only through public and Tooling APIs
/// (<c>InputUser.ActionEvent</c>, the profiler, <c>user.Process</c>/<c>Physics</c>, haptics outputs) and runs the
/// invariants after every record.
/// <para>One internal shortcut remains: each user's clock (<c>State.Runtime.Clock</c>) is the virtual clock, because
/// no public API sets arrival times for Godot's own events; backend devices take public timestamps.</para>
/// </summary>
public static class WorldRunner
{
    /// <summary>Operation kinds only world traces use.</summary>
    public static readonly HashSet<TraceOpKind> WorldOnlyOps = new()
    {
        TraceOpKind.BackendControl, TraceOpKind.Connect, TraceOpKind.SetContextPriority, TraceOpKind.Rumble,
        TraceOpKind.SetActionEnabled, TraceOpKind.CloseUser,
    };

    public static WorldRun Run(InputTrace trace, IEnumerable<IWorldInvariant> invariants = null)
    {
        if (trace.World == null) throw new ArgumentException("not a world trace (no World)", nameof(trace));
        var checker = new WorldChecker(trace.World, invariants ?? WorldInvariants.Standard());
        var run = new WorldRun { Trace = trace, Log = new WorldLog() };
        using (var session = new Session(trace, run.Log, checker))
            session.Play();
        checker.Teardown(run.Log);
        foreach (var f in checker.Failures)
        {
            if (!WorldInvariants.ReportKnownDeviations && WorldInvariants.KnownDeviations.ContainsKey(f.Id)) run.Known.Add(f);
            else run.Failures.Add(f);
        }
        return run;
    }

    private sealed class HapticSink(Session session, int user) : IHapticsOutput
    {
        public void StartJoypad(int device, float weak, float strong, float seconds) => session.Haptic(user, $"pad {device}", string.Create(CultureInfo.InvariantCulture, $"start {weak:0.###}/{strong:0.###} for {seconds:0.###} s"), start: seconds);
        public void StopJoypad(int device) => session.Haptic(user, $"pad {device}", "stop", stop: true);
        public void SetJoypadLight(int device, Color color) => session.Haptic(user, $"pad {device}", $"light {color}");
        public void VibrateHandheld(int milliseconds, float amplitude) => session.Haptic(user, "handheld", string.Create(CultureInfo.InvariantCulture, $"vibrate {milliseconds} ms at {amplitude:0.###}"));
    }

    private sealed class Session : IDisposable
    {
        private readonly InputTrace _trace;
        private readonly WorldSpec _spec;
        private readonly WorldLog _log;
        private readonly WorldChecker _checker;
        private readonly WorldResources _res;
        private readonly SceneTree _tree;
        private readonly EnhancedInput _host;
        private readonly SyntheticBackend _backend;
        private readonly List<InputUser> _users = new();
        private readonly List<InputProfiler> _profilers = new();
        private readonly List<EnhancedInputAction> _observed;
        private readonly List<EnhancedInputAction> _fillers;
        private readonly HashSet<string> _observedNames;
        private readonly Dictionary<string, (ulong Start, double Seconds)> _outputs = new();
        private readonly HashSet<InputEvent> _godotHeld = new();
        private readonly Dictionary<string, InputEvent> _heldByKey = new();
        private readonly List<int> _stepInTick = new();
        private ulong _now = TraceRunner.StartUsec;
        private int _tick;
        private bool _recording;

        public Session(InputTrace trace, WorldLog log, WorldChecker checker)
        {
            _trace = trace;
            _spec = trace.World;
            _log = log;
            _checker = checker;
            _res = WorldResources.Build(_spec);
            _observed = _spec.Actions.Where(a => !a.Filler).Select(a => _res.Action(a.Name)).ToList();
            _fillers = _spec.Actions.Where(a => a.Filler).Select(a => _res.Action(a.Name)).ToList();
            _observedNames = _observed.Select(a => a.Name).ToHashSet();
            _tree = (SceneTree)Godot.Engine.GetMainLoop();
            // ReleaseStuckInput compares with Godot's Input state, which only the Godot intake keeps.
            _host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Auto, ReleaseStuckInput = _spec.Intake == WorldIntake.Godot };
            try
            {
                _tree.Root.AddChild(_host);
                if (_spec.Devices.Any(d => d.Kind == WorldDeviceKind.Backend))
                {
                    _backend = new SyntheticBackend(_spec.Devices.Where(d => d.Kind == WorldDeviceKind.Backend)) { Output = BackendOutput };
                    _host.AddBackend(_backend);
                }
                foreach (var pad in _spec.Devices.Where(d => d.Kind == WorldDeviceKind.Pad))
                    _host.NotifyJoypadConnection(pad.Index, true, $"world-pad-{pad.Index}", $"world-serial-{pad.Index}", "World Pad");
                Setup();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private InputDeviceInfo DeviceInfo(DeviceSpec d) => d.Kind switch
        {
            WorldDeviceKind.Pad => _host.GetJoypadDevice(d.Index),
            WorldDeviceKind.Backend => _host.GetCustomDevice(d.Type, d.Index),
            _ => throw new ArgumentException($"{d.Id} is not a routable device"),
        };

        private void Setup()
        {
            for (int u = 0; u < _spec.Users.Count; u++)
            {
                var spec = _spec.Users[u];
                var devices = spec.Devices.Select(id => DeviceInfo(_spec.Device(id))).ToArray();
                var route = spec.Window
                    ? (devices.Length > 0 ? InputRoute.ForWindow(_tree.Root).WithDevices(devices) : InputRoute.ForWindow(_tree.Root))
                    : devices.Length > 0 ? InputRoute.ForDevices(devices) : InputRoute.Manual();
                var user = _host.CreateUser(route, new InputUserOptions { Name = spec.Name ?? $"U{u}" });
                // The one internal shortcut: the virtual clock.
                user.State.Runtime.Clock = () => _now;
                user.Haptics.Output = new HapticSink(this, u);
                _ = user.Process;
                _ = user.Physics;
                foreach (var c in spec.Startup)
                    user.PushContext(_res.Contexts[c.Context], c.Priority, c.IgnoreHeld ? new ContextOptions { IgnoreHeldSourcesUntilReleased = true } : null);
                _users.Add(user);
                _stepInTick.Add(0);
            }
            // A first tick at the start of the clock, unrecorded: the first recorded tick's window starts there.
            _host.Tick(0.0);
            PublishAll();
            for (int u = 0; u < _users.Count; u++)
            {
                int user = u;
                _users[u].ActionEvent += e => OnEvent(user, e);
                var profiler = _users[u].Diagnostics.StartProfiling(4);
                profiler.IncludeIdle = true;
                profiler.IncludeSuppressedBindings = true;
                profiler.Actions = new HashSet<string>(_observedNames);
                profiler.FrameRecorded += frame => OnFrame(user, frame);
                _profilers.Add(profiler);
            }
            _recording = true;
        }

        private WorldRecord Append(WorldRecord record)
        {
            record.Seq = _log.Records.Count;
            record.Tick = _tick;
            record.Clock = _now;
            _log.Records.Add(record);
            _checker.OnRecord(record, _log);
            return record;
        }

        private static float[] Floats(Vector4 v) => new[] { v.X, v.Y, v.Z, v.W };

        private void OnEvent(int user, ActionEventArgs e)
        {
            if (!_recording || e.Action == null) return;
            Append(new WorldRecord
            {
                Kind = WorldRecordKind.Event,
                User = user,
                Event = new EventRecord
                {
                    Action = e.Action.Name,
                    Event = e.Event,
                    Phase = e.Phase,
                    Kind = e.Value.Kind,
                    Value = Floats(e.Value.Raw),
                    Elapsed = e.ElapsedSeconds,
                    TriggeredSeconds = e.TriggeredSeconds,
                    Timestamp = e.Timestamp,
                    Device = e.Device?.Id,
                    Source = e.Source?.ToString(),
                    Binding = string.IsNullOrEmpty(e.Binding?.Id) ? null : e.Binding.Id,
                    Context = e.BindingAddress.Context?.Name,
                    Reason = e.EndReason,
                    EventUser = e.User?.Name,
                },
            });
        }

        private void OnFrame(int user, ProfiledFrame frame)
        {
            if (!_recording) return;
            // The profiler hands a tick over at its end: its steps are recorded then, in order. Entries of one step
            // share its kind and time; a new BeforeEvent, Event or Frame entry for an action already seen starts a new step.
            WorldRecord step = null;
            var seen = new HashSet<string>();
            foreach (var a in frame.Actions)
            {
                if (step == null || step.StepKind != a.Step.ToString() || step.TimeInTick != a.TimeInTick || seen.Contains(a.Action))
                {
                    if (step != null) Append(step);
                    step = new WorldRecord { Kind = WorldRecordKind.Step, User = user, Step = _stepInTick[user]++, StepKind = a.Step.ToString(), TimeInTick = a.TimeInTick, Actions = new() };
                    seen.Clear();
                }
                seen.Add(a.Action);
                step.Actions.Add(new ActionStepRecord
                {
                    Action = a.Action,
                    Phase = a.Phase,
                    Value = Floats(a.Value),
                    Events = a.Events,
                    Reason = a.EndReason,
                    Firing = a.Bindings.Where(b => b.Fires).Select(b => $"{b.Context}@{b.ContextPriority}/{b.Source}").ToList() is { Count: > 0 } f ? f : null,
                    Suppressed = a.Bindings.Where(b => !string.IsNullOrEmpty(b.SuppressedBy)).Select(b => $"{b.Context}@{b.ContextPriority}/{b.Source}: {b.SuppressedBy}").ToList() is { Count: > 0 } s ? s : null,
                });
            }
            if (step != null) Append(step);
        }

        public void Haptic(int user, string device, string what, double start = -1, bool stop = false)
        {
            if (stop) _outputs.Remove(device);
            else if (start >= 0) _outputs[device] = (_now, start);
            if (_recording) Append(new WorldRecord { Kind = WorldRecordKind.Haptic, User = user, What = $"{device}: {what}" });
        }

        private void BackendOutput(InputDeviceInfo device, string what)
        {
            int user = -1;
            for (int u = 0; u < _users.Count; u++)
                if (_users[u].IsOpen && _users[u].GetOwnedDevices().Contains(device)) user = u;
            if (_recording) Append(new WorldRecord { Kind = WorldRecordKind.Haptic, User = user, What = $"{device.Id}: {what}" });
        }

        private void PublishAll()
        {
            _host.PublishFrames(InputLoop.Process);
            _host.PublishFrames(InputLoop.Physics);
        }

        private void RecordPublication()
        {
            for (int u = 0; u < _users.Count; u++)
            {
                var user = _users[u];
                if (!user.IsOpen) continue;
                var record = new WorldRecord { Kind = WorldRecordKind.Publication, User = u, Snapshots = new() };
                var frame = user.Process;
                foreach (var action in _observed) record.Snapshots.Add(Snapshot(frame.GetState(action), action));
                foreach (var action in _fillers)
                    if (frame.GetPhase(action) != TriggerPhase.Idle || frame.IsInputDown(action) || frame.WasStarted(action))
                        record.Snapshots.Add(Snapshot(frame.GetState(action), action));
                foreach (var action in _observed)
                {
                    var p = user.Physics.GetState(action);
                    var q = frame.GetState(action);
                    if (p.Phase != q.Phase || p.Events != q.Events || p.Value.Raw != q.Value.Raw || p.StartedCount != q.StartedCount || p.TriggeredCount != q.TriggeredCount)
                        record.PhysicsAgrees = false;
                }
                Append(record);
            }
        }

        private static SnapshotRecord Snapshot(ActionSnapshot s, EnhancedInputAction action) => new()
        {
            Action = action.Name,
            Phase = s.Phase,
            PreviousPhase = s.PreviousPhase,
            Kind = s.Value.Kind,
            Value = Floats(s.Value.Raw),
            Down = s.IsInputDown,
            Edges = s.InputEdges,
            Events = s.Events,
            Started = s.StartedCount,
            Triggered = s.TriggeredCount,
            Completed = s.CompletedCount,
            Canceled = s.CanceledCount,
            Presses = s.PressCount,
            Releases = s.ReleaseCount,
            Dropped = s.DroppedEventCount,
            Elapsed = s.ElapsedSeconds,
            TriggeredSeconds = s.TriggeredSeconds,
            EndReason = s.EndReason,
            Device = s.Provenance.Device?.Id,
            Context = s.Provenance.Context?.Name,
            Binding = string.IsNullOrEmpty(s.Provenance.Binding?.Id) ? null : s.Provenance.Binding.Id,
            Log = s.EventLog.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Event}{(r.EndReason is { } why ? "/" + why : "")}@{r.Time * 1000:0.###}")).ToList(),
        };

        private void Mutation(int user, string what, TraceOpKind kind)
        {
            if (user < 0 || user >= _users.Count || !_users[user].IsOpen)
            {
                Append(new WorldRecord { Kind = WorldRecordKind.Mutation, User = user, What = what, OpKind = kind });
                return;
            }
            var u = _users[user];
            Append(new WorldRecord
            {
                Kind = WorldRecordKind.Mutation,
                User = user,
                What = what,
                OpKind = kind,
                Contexts = u.Contexts.Select(c => $"{c.Name}@{u.GetContextPriority(c)}").ToList(),
            });
        }

        public void Play()
        {
            foreach (var op in _trace.Ops) Apply(op);
        }

        private void Deliver(InputEvent e, string heldKey, bool down)
        {
            if (heldKey != null)
            {
                if (down) _heldByKey[heldKey] = e;
                else _heldByKey.Remove(heldKey);
            }
            if (_spec.Intake == WorldIntake.Godot)
            {
                Input.ParseInputEvent(e);
                Input.FlushBufferedEvents();
            }
            else _host.FeedEvent(e);
        }

        // The source path a button-like input op drives, for the input record (null: motion, sticks, axes).
        private string SourceOf(TraceOp op) => op.Kind switch
        {
            TraceOpKind.Key => InputSourcePath.Format(InputSource.ForKey(Enum.Parse<Key>(op.Name))),
            TraceOpKind.MouseButton => InputSourcePath.Format(InputSource.ForMouseButton((MouseButton)op.Code)),
            TraceOpKind.JoyButton => InputSourcePath.Format(InputSource.ForJoyButton((JoyButton)op.Code)),
            TraceOpKind.BackendControl => "@" + _spec.Device(op.Text).Type + ":" + op.Name,
            TraceOpKind.Virtual => "virtual:" + op.Name,
            _ => null,
        };

        private void RecordInput(TraceOp op)
        {
            if (!_recording) return;
            float value = op.Kind switch
            {
                TraceOpKind.Key or TraceOpKind.MouseButton or TraceOpKind.JoyButton => op.Pressed ? 1f : 0f,
                _ => op.X,
            };
            Append(new WorldRecord { Kind = WorldRecordKind.Input, User = WorldChecks.OwnerOf(_spec, op), What = op.ToString(), Source = SourceOf(op), InputValue = value, Device = WorldChecks.DeviceOf(_spec, op), OpKind = op.Kind });
        }

        private void Apply(TraceOp op)
        {
            if (op.Kind != TraceOpKind.OnEvent) _now = Math.Max(_now, op.At);
            var user = op.User >= 0 && op.User < _users.Count ? _users[op.User] : null;
            if (op.Kind is TraceOpKind.Key or TraceOpKind.MouseButton or TraceOpKind.MouseMotion or TraceOpKind.JoyButton or TraceOpKind.JoyAxis or TraceOpKind.BackendControl or TraceOpKind.Virtual)
                RecordInput(op);
            switch (op.Kind)
            {
                case TraceOpKind.Tick:
                    _tick++;
                    for (int u = 0; u < _stepInTick.Count; u++) _stepInTick[u] = 0;
                    _host.Tick(op.Delta);
                    PublishAll();
                    RecordPublication();
                    return;
                case TraceOpKind.Key:
                    Deliver(new InputEventKey { PhysicalKeycode = Enum.Parse<Key>(op.Name), Keycode = Enum.Parse<Key>(op.Name), Pressed = op.Pressed }, "key:" + op.Name, op.Pressed);
                    return;
                case TraceOpKind.MouseButton:
                    Deliver(new InputEventMouseButton { ButtonIndex = (MouseButton)op.Code, Pressed = op.Pressed }, "mouse:" + op.Code, op.Pressed);
                    return;
                case TraceOpKind.MouseMotion:
                    Deliver(new InputEventMouseMotion { Relative = new Vector2(op.X, op.Y), ScreenRelative = new Vector2(op.X, op.Y) }, null, false);
                    return;
                case TraceOpKind.JoyButton:
                    Deliver(new InputEventJoypadButton { ButtonIndex = (JoyButton)op.Code, Pressed = op.Pressed, Device = op.Device }, $"pad{op.Device}:b{op.Code}", op.Pressed);
                    return;
                case TraceOpKind.JoyAxis:
                    Deliver(new InputEventJoypadMotion { Axis = (JoyAxis)op.Code, AxisValue = op.X, Device = op.Device }, $"pad{op.Device}:a{op.Code}", op.X != 0f);
                    return;
                case TraceOpKind.BackendControl:
                    _backend.Write(_spec.Device(op.Text), op.Name, op.Value, op.At);
                    return;
            }

            Mutation(op.User, "before " + op, op.Kind);
            string result = null;
            switch (op.Kind)
            {
                case TraceOpKind.Virtual:
                    user?.SetVirtualControl(op.Name, op.X);
                    break;
                case TraceOpKind.CancelVirtual:
                    user?.CancelVirtualControl(op.Name, Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.Inject:
                    user?.Inject(_res.Action(op.Name), DifferentialTraceTests.InjectionValue(_res.Action(op.Name), op.Value));
                    break;
                case TraceOpKind.AddContext:
                    user?.PushContext(_res.Contexts[op.Name], op.Priority);
                    break;
                case TraceOpKind.RemoveContext:
                    user?.ForceRemoveContext(_res.Contexts[op.Name]);
                    break;
                case TraceOpKind.SetContextPriority:
                    user?.SetContextPriority(_res.Contexts[op.Name], op.Priority);
                    break;
                case TraceOpKind.ClearInput:
                    user?.ClearInput(Enum.Parse<InputEndReason>(op.Text));
                    break;
                case TraceOpKind.Disconnect:
                    _host.NotifyJoypadConnection(op.Device, false);
                    break;
                case TraceOpKind.Connect:
                    _host.NotifyJoypadConnection(op.Device, true, $"world-pad-{op.Device}", string.IsNullOrEmpty(op.Text) ? $"world-serial-{op.Device}" : op.Text, "World Pad");
                    break;
                case TraceOpKind.TransferDevice:
                    if (user != null) _host.TransferDevice(_host.GetJoypadDevice(op.Device), user);
                    break;
                case TraceOpKind.Rumble:
                    result = user?.Haptics.Rumble(DeviceInfo(_spec.Device(op.Text)), op.X, op.Y, op.Z) is { } handle ? "playing" : "refused (no handle)";
                    break;
                case TraceOpKind.SetActionEnabled:
                    user?.SetActionEnabled(_res.Action(op.Name), op.Pressed);
                    break;
                case TraceOpKind.CloseUser:
                    user?.Close();
                    break;
                case TraceOpKind.OnEvent:
                    if (user == null) break;
                    var then = op.Then;
                    user.On(_res.Action(op.Name), Enum.Parse<ActionEvents>(op.Text), _ => Apply(then));
                    break;
                default:
                    throw new NotSupportedException($"world traces do not support {op.Kind}");
            }
            Mutation(op.User, "after " + op.Kind + (result != null ? ": " + result : ""), op.Kind);
        }

        public void Dispose()
        {
            _recording = false;
            var problems = _log.TeardownProblems;
            // Recovery: closing every user and freeing the host leaves nothing running or held.
            foreach (var user in _users)
            {
                if (!user.IsOpen) continue;
                user.Close();
                if (user.IsOpen) problems.Add($"{user.Name} is still open after Close");
                foreach (var action in _observed)
                    if (user.GetPhase(action) != TriggerPhase.Idle || user.IsInputDown(action))
                        problems.Add($"{user.Name} closed, but {action.Name} reads {user.GetPhase(action)}{(user.IsInputDown(action) ? ", down" : "")}");
            }
            if (_backend != null && GodotObject.IsInstanceValid(_host)) _host.RemoveBackend(_backend);
            if (GodotObject.IsInstanceValid(_host))
            {
                _host.GetParent()?.RemoveChild(_host);
                _host.Free();
            }
            foreach (var (device, output) in _outputs)
                if (output.Seconds <= 0 || output.Start + (ulong)Math.Round(output.Seconds * 1_000_000) > _now)
                    problems.Add($"{device}: an output started at {WorldFormat.Ms(output.Start)} for {output.Seconds} s still runs after teardown at {WorldFormat.Ms(_now)}");
            // Let go of what this run held in Godot's Input, so no other test sees it.
            if (_spec.Intake == WorldIntake.Godot)
            {
                foreach (var held in _heldByKey.Values)
                {
                    InputEvent release = held switch
                    {
                        InputEventKey k => new InputEventKey { PhysicalKeycode = k.PhysicalKeycode, Keycode = k.Keycode, Pressed = false },
                        InputEventMouseButton m => new InputEventMouseButton { ButtonIndex = m.ButtonIndex, Pressed = false },
                        InputEventJoypadButton b => new InputEventJoypadButton { ButtonIndex = b.ButtonIndex, Device = b.Device, Pressed = false },
                        InputEventJoypadMotion a => new InputEventJoypadMotion { Axis = a.Axis, Device = a.Device, AxisValue = 0f },
                        _ => null,
                    };
                    if (release != null) Input.ParseInputEvent(release);
                }
                Input.FlushBufferedEvents();
            }
            _heldByKey.Clear();
        }
    }
}
