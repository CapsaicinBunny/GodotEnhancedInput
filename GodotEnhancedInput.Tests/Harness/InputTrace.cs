using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>What one operation of a trace does.</summary>
public enum TraceOpKind
{
    /// <summary>A key event (keyboard: user 0's route).</summary>
    Key,
    /// <summary>A mouse button event (user 0's route).</summary>
    MouseButton,
    /// <summary>Mouse motion (user 0's route).</summary>
    MouseMotion,
    /// <summary>A joypad button of <see cref="TraceOp.Device"/> (routed to the pad's owner).</summary>
    JoyButton,
    /// <summary>A joypad axis of <see cref="TraceOp.Device"/>.</summary>
    JoyAxis,
    /// <summary>Sets a virtual control of a user.</summary>
    Virtual,
    /// <summary>Cuts a virtual control off (<see cref="TraceOp.Text"/>: the end reason).</summary>
    CancelVirtual,
    /// <summary>Injects one tick of a value into an action.</summary>
    Inject,
    /// <summary>Injects a value into an action until stopped.</summary>
    StartInjecting,
    /// <summary>Stops injecting into an action.</summary>
    StopInjecting,
    /// <summary>Activates a context of the scenario at <see cref="TraceOp.Priority"/>.</summary>
    AddContext,
    /// <summary>Removes a context.</summary>
    RemoveContext,
    /// <summary>Switches the user's binding layout (empty: the base bindings).</summary>
    SetLayout,
    /// <summary>Overrides a rebind slot in the user's profile (<see cref="TraceOp.Text"/>: a source path; empty clears it).</summary>
    Rebind,
    /// <summary>Clears the user's raw input as cut off (<see cref="TraceOp.Text"/>: the end reason).</summary>
    ClearInput,
    /// <summary>Joypad <see cref="TraceOp.Device"/> disconnects (reported to the host).</summary>
    Disconnect,
    /// <summary>Gives a joypad to another user.</summary>
    TransferDevice,
    /// <summary>Selects a binding of an action explicitly by context and binding id.</summary>
    SelectBinding,
    /// <summary>
    /// A modelled callback: from now on, whenever <see cref="TraceOp.Name"/> raises <see cref="TraceOp.Text"/> for the
    /// user, <see cref="TraceOp.Then"/> runs inside the dispatch, as game code reacting to the event would.
    /// </summary>
    OnEvent,
    /// <summary>The host ticks every user: the clock reaches <see cref="TraceOp.At"/> and <see cref="TraceOp.Delta"/> passes.</summary>
    Tick,

    // Added in Step 8 (R3), after the kinds above so that every existing trace, golden and corpus file reads as before.

    /// <summary>Joypad <see cref="TraceOp.Device"/> connects again with its serial (it comes back to the user that lost it).</summary>
    Connect,
    /// <summary>Turns the user's stage fault <see cref="TraceOp.Name"/> on (<see cref="TraceOp.Pressed"/>) or off (see <see cref="TraceFaultModifier"/>).</summary>
    Fault,
    /// <summary>The game asks <c>TryConsumeBufferedTrigger</c> for action <see cref="TraceOp.Name"/>; the answer is logged.</summary>
    ConsumeBuffered,
}

/// <summary>
/// One operation of a trace: an input event with its arrival time, a host or user operation, or a tick. Only the fields
/// the kind uses are set; the rest keep their defaults (and are left out of the JSON).
/// </summary>
public sealed class TraceOp
{
    public TraceOpKind Kind { get; set; }

    /// <summary>The user the operation belongs to (for events: the user whose route the device is on).</summary>
    public int User { get; set; }

    /// <summary>Microseconds on the trace clock: when an event arrives, or when a tick ends.</summary>
    public ulong At { get; set; }

    /// <summary>A key, context, layout, rebind slot, virtual control or action name.</summary>
    public string Name { get; set; }

    /// <summary>A mouse button, joypad button or joypad axis (the Godot enum value).</summary>
    public int Code { get; set; }

    /// <summary>A joypad device index.</summary>
    public int Device { get; set; }

    public bool Pressed { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float W { get; set; }
    public int Priority { get; set; }

    /// <summary>A tick's delta, in seconds.</summary>
    public double Delta { get; set; }

    /// <summary>A source path, an end reason or an event name, as the kind says.</summary>
    public string Text { get; set; }

    /// <summary>What a modelled callback does (<see cref="TraceOpKind.OnEvent"/>).</summary>
    public TraceOp Then { get; set; }

    public TraceOp Clone()
    {
        var copy = (TraceOp)MemberwiseClone();
        copy.Then = Then?.Clone();
        return copy;
    }

    public Vector4 Value => new(X, Y, Z, W);

    public override string ToString() => Kind switch
    {
        TraceOpKind.Tick => $"tick {Delta * 1000:0.###} ms (to {At} µs)",
        TraceOpKind.Key => $"{At} µs: key {Name} {(Pressed ? "down" : "up")}",
        TraceOpKind.MouseButton => $"{At} µs: mouse {Code} {(Pressed ? "down" : "up")}",
        TraceOpKind.MouseMotion => $"{At} µs: mouse motion ({X}, {Y})",
        TraceOpKind.JoyButton => $"{At} µs: pad {Device} button {Code} {(Pressed ? "down" : "up")}",
        TraceOpKind.JoyAxis => $"{At} µs: pad {Device} axis {Code} = {X}",
        TraceOpKind.OnEvent => $"user {User}: on {Name} {Text} → {Then}",
        _ => $"{At} µs: user {User} {Kind} {Name} {Text} ({X}, {Y}, {Z}, {W})",
    };
}

/// <summary>
/// A trace: a scenario's name (its actions, contexts and layouts, built by <see cref="TraceScenarios"/>), how many users,
/// and the ordered operations. Plain data, saved as JSON, independent of the runtime that plays it: the same trace is
/// replayed into any runtime and the step logs (<see cref="TraceLog"/>) are compared.
/// </summary>
public sealed class InputTrace
{
    public int Version { get; set; } = 1;
    public string Scenario { get; set; }
    public int Users { get; set; } = 1;
    public int Seed { get; set; }
    public string Note { get; set; }
    public List<TraceOp> Ops { get; set; } = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static InputTrace FromJson(string json) => JsonSerializer.Deserialize<InputTrace>(json, Json);

    /// <summary>A copy with the same header and the operations <paramref name="keep"/> accepts.</summary>
    public InputTrace Where(Func<TraceOp, int, bool> keep)
    {
        var copy = new InputTrace { Version = Version, Scenario = Scenario, Users = Users, Seed = Seed, Note = Note };
        for (int i = 0; i < Ops.Count; i++)
            if (keep(Ops[i], i)) copy.Ops.Add(Ops[i].Clone());
        return copy;
    }

    /// <summary>
    /// The user whose input an operation is (ticks: none, −1). A pad's events and connection belong to the pad's user: its
    /// index for traces that never move a pad (every builder sets <see cref="TraceOp.User"/> to it), and the user it was
    /// moved to afterwards, which the rich generator writes in <see cref="TraceOp.User"/>.
    /// </summary>
    public static int OwnerOf(TraceOp op) => op.Kind switch
    {
        TraceOpKind.Tick => -1,
        TraceOpKind.JoyButton or TraceOpKind.JoyAxis => op.User,
        TraceOpKind.Disconnect or TraceOpKind.Connect => op.Device,
        TraceOpKind.Key or TraceOpKind.MouseButton or TraceOpKind.MouseMotion => 0,
        _ => op.User,
    };
}

/// <summary>
/// Writes traces by hand: events are placed at an offset into the tick they arrive in (<see cref="At"/>), and
/// <see cref="Tick"/> ends that tick. Times are microseconds on the trace clock, which starts at
/// <see cref="TraceRunner.StartUsec"/>.
/// </summary>
public sealed class TraceBuilder
{
    private readonly InputTrace _trace;
    private ulong _tickStart = TraceRunner.StartUsec;
    private ulong _now = TraceRunner.StartUsec;

    public TraceBuilder(string scenario, int users = 1, string note = null)
        => _trace = new InputTrace { Scenario = scenario, Users = users, Note = note };

    public InputTrace Trace => _trace;

    /// <summary>Events that follow arrive this many milliseconds into the coming tick.</summary>
    public TraceBuilder At(double ms)
    {
        _now = _tickStart + (ulong)Math.Round(ms * 1000.0);
        return this;
    }

    public TraceBuilder Add(TraceOp op)
    {
        if (op.Kind != TraceOpKind.Tick) op.At = _now;
        _trace.Ops.Add(op);
        return this;
    }

    public TraceBuilder Press(Key key) => Add(new TraceOp { Kind = TraceOpKind.Key, Name = key.ToString(), Pressed = true });
    public TraceBuilder Release(Key key) => Add(new TraceOp { Kind = TraceOpKind.Key, Name = key.ToString() });
    public TraceBuilder MouseButton(MouseButton button, bool pressed) => Add(new TraceOp { Kind = TraceOpKind.MouseButton, Code = (int)button, Pressed = pressed });
    public TraceBuilder MouseMotion(float x, float y) => Add(new TraceOp { Kind = TraceOpKind.MouseMotion, X = x, Y = y });
    public TraceBuilder JoyButton(JoyButton button, bool pressed, int device) => Add(new TraceOp { Kind = TraceOpKind.JoyButton, Code = (int)button, Pressed = pressed, Device = device, User = device });
    public TraceBuilder JoyAxis(JoyAxis axis, float value, int device) => Add(new TraceOp { Kind = TraceOpKind.JoyAxis, Code = (int)axis, X = value, Device = device, User = device });
    public TraceBuilder Virtual(string name, float value, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Virtual, Name = name, X = value, User = user });
    public TraceBuilder CancelVirtual(string name, InputEndReason reason = InputEndReason.Cleared, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.CancelVirtual, Name = name, Text = reason.ToString(), User = user });
    public TraceBuilder Inject(string action, float value, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Inject, Name = action, X = value, User = user });
    public TraceBuilder StartInjecting(string action, float value, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.StartInjecting, Name = action, X = value, User = user });
    public TraceBuilder StopInjecting(string action, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.StopInjecting, Name = action, User = user });
    public TraceBuilder AddContext(string context, int priority, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.AddContext, Name = context, Priority = priority, User = user });
    public TraceBuilder RemoveContext(string context, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.RemoveContext, Name = context, User = user });
    public TraceBuilder SetLayout(string layout, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.SetLayout, Name = layout ?? string.Empty, User = user });
    public TraceBuilder Rebind(string slot, string sourcePath, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Rebind, Name = slot, Text = sourcePath ?? string.Empty, User = user });
    public TraceBuilder ClearInput(InputEndReason reason = InputEndReason.Cleared, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.ClearInput, Text = reason.ToString(), User = user });
    public TraceBuilder Disconnect(int device) => Add(new TraceOp { Kind = TraceOpKind.Disconnect, Device = device, User = device });
    public TraceBuilder Connect(int device) => Add(new TraceOp { Kind = TraceOpKind.Connect, Device = device, User = device });
    public TraceBuilder TransferDevice(int device, int toUser) => Add(new TraceOp { Kind = TraceOpKind.TransferDevice, Device = device, User = toUser });
    public TraceBuilder SelectBinding(string action, string bindingId, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.SelectBinding, Name = action, Text = bindingId, User = user });
    public TraceBuilder Fault(string fault, bool on, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Fault, Name = fault, Pressed = on, User = user });
    public TraceBuilder ConsumeBuffered(string action, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.ConsumeBuffered, Name = action, User = user });

    public TraceBuilder OnEvent(string action, ActionEvents events, TraceOp then, int user = 0)
        => Add(new TraceOp { Kind = TraceOpKind.OnEvent, Name = action, Text = events.ToString(), Then = then, User = user });

    /// <summary>Ends the current tick after <paramref name="dt"/> seconds (repeated <paramref name="count"/> times).</summary>
    public TraceBuilder Tick(double dt = Rig.Dt, int count = 1)
    {
        for (int i = 0; i < count; i++)
        {
            ulong end = _tickStart + (ulong)Math.Round(dt * 1_000_000.0);
            if (_now > end) throw new InvalidOperationException($"an event at {_now} µs arrives after the tick ending at {end} µs");
            _trace.Ops.Add(new TraceOp { Kind = TraceOpKind.Tick, At = end, Delta = dt });
            _tickStart = _now = end;
        }
        return this;
    }
}
