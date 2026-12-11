using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What one recorded input did.</summary>
public enum RecordedInputKind
{
    /// <summary>An input event fed to the player.</summary>
    Event,
    /// <summary>A virtual control was set.</summary>
    Virtual,
    /// <summary>A one-tick amount was added to a virtual control.</summary>
    VirtualDelta,
    /// <summary>A value was injected into an action for one tick.</summary>
    Inject,
    /// <summary>A continuous injection started.</summary>
    InjectStart,
    /// <summary>A continuous injection stopped.</summary>
    InjectStop,
    /// <summary>A control of a backend device changed (XR, wheels, custom hardware).</summary>
    DeviceControl,
    /// <summary>A motion sensor was read (pads or the handheld device).</summary>
    Sensor,
    /// <summary>A channel was cut off (device lost, focus lost…) with a reason.</summary>
    Cancel,
    /// <summary>All raw input was cut off with a reason (<see cref="InputPlayer.ClearRawInput"/>).</summary>
    ClearAll,
    /// <summary>A polled channel was read (a joypad touchpad): its kind, code, device and value.</summary>
    Channel,
    /// <summary>A backend committed a whole pose at once (<see cref="InputBackend.SetPose"/>): every field, its tracking and its sequence.</summary>
    Pose,
    /// <summary>The option an enum action had latched when recording started (applied when the replay starts).</summary>
    EnumInitial,
    /// <summary>A backend committed a whole skeleton (<see cref="InputBackend.SetSkeleton"/>), or lost it.</summary>
    Skeleton,
    /// <summary>A backend committed a custom value (<see cref="InputBackend.SetCustom"/>): lanes, flags and its record.</summary>
    Custom,
    /// <summary>Injected input into an action was cut off with a reason (an injection handle canceled): the action ends canceled.</summary>
    InjectCut,
    /// <summary>
    /// What an action's continuous contributors (injection handles and the plain injection) give together changed: held
    /// from now on, with no press of its own (each contribution's press is a <see cref="Inject"/> beside it).
    /// </summary>
    InjectHold,
}

/// <summary>One input that reached a player between two ticks.</summary>
public sealed class RecordedInput
{
    /// <summary>What kind of input this is.</summary>
    public RecordedInputKind Kind { get; init; }

    /// <summary>The event (for <see cref="RecordedInputKind.Event"/>).</summary>
    public InputEvent Event { get; init; }

    /// <summary>Where the event came from in Godot's input propagation.</summary>
    public IntakeStage Stage { get; init; }

    /// <summary>The virtual control or action name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The value set, added or injected.</summary>
    public Vector4 Value { get; init; }

    /// <summary>The device index (device controls, sensors).</summary>
    public int Device { get; init; } = -1;

    /// <summary>The sensor (for <see cref="RecordedInputKind.Sensor"/>).</summary>
    public MotionSensor Sensor { get; init; }

    /// <summary>For a device control: a tracked quantity (pose, gaze) rather than a button or axis.</summary>
    public bool Tracked { get; init; }

    /// <summary>When within its tick the input arrived (0 = at the start, 1 = at the end).</summary>
    public double At { get; set; }

    /// <summary>The channel kind and code of a cut-off (for <see cref="RecordedInputKind.Cancel"/>).</summary>
    public RawKind ChannelKind { get; init; }

    /// <inheritdoc cref="ChannelKind"/>
    public long Code { get; init; }

    /// <summary>Why input was cut off (for <see cref="RecordedInputKind.Cancel"/> and <see cref="RecordedInputKind.ClearAll"/>).</summary>
    public InputEndReason Reason { get; init; }

    /// <summary>The other lanes of a structured value (injections) or a pose's rotation and velocities (<see cref="RecordedInputKind.Pose"/>).</summary>
    public Vector4 Lane1 { get; init; }

    /// <inheritdoc cref="Lane1"/>
    public Vector4 Lane2 { get; init; }

    /// <inheritdoc cref="Lane1"/>
    public Vector4 Lane3 { get; init; }

    /// <summary>A structured value's flags (injections), or a pose's <see cref="TrackingFlags"/> (<see cref="RecordedInputKind.Pose"/>).</summary>
    public int Flags { get; init; }

    /// <summary>A structured value's contact phase (injections).</summary>
    public ContactPhase Phase { get; init; }

    /// <summary>The kind of an injected value (injections of structured values), or the option index (<see cref="RecordedInputKind.EnumInitial"/>).</summary>
    public int ValueKind { get; init; } = -1;

    /// <summary>The sequence number of a committed pose, or of an injected structured sample.</summary>
    public uint Sequence { get; init; }

    /// <summary>The source id of an injected structured sample.</summary>
    public int SourceId { get; init; }

    /// <summary>The record of a skeleton or custom value (an <see cref="InputSkeleton"/>, an <see cref="ICustomInputPayload"/>), or null.</summary>
    public object Payload { get; init; }

    /// <summary>Arrival time on the player's clock (microseconds), turned into <see cref="At"/> when the tick closes.</summary>
    internal ulong Stamp;

    /// <summary>The injected value this entry holds (structured values keep every lane, flag and the phase).</summary>
    internal ActionValue InjectedValue(ActionValueKind kindOfAction)
    {
        if (ValueKind < 0) return new ActionValue(kindOfAction, Value);
        return new ActionValue((ActionValueKind)ValueKind, Value, Lane1, Lane2, Lane3, (ActionValueFlags)Flags, Phase, new InputSampleInfo(0, Sequence, SourceId), Payload);
    }

    /// <summary>An injection entry for a value (structured values keep every lane, flag and the phase).</summary>
    internal static RecordedInput Injection(RecordedInputKind kind, string action, in ActionValue value)
    {
        bool structured = ValueFields.IsStructured(value.Kind);
        return new RecordedInput
        {
            Kind = kind, Name = action, Value = value.Raw,
            Lane1 = value.Lane1, Lane2 = value.Lane2, Lane3 = value.Lane3, Flags = (int)value.Flags, Phase = value.Phase,
            ValueKind = structured ? (int)value.Kind : -1, Sequence = value.Sample.Sequence, SourceId = value.Sample.SourceId, Payload = value.Payload,
        };
    }
}

/// <summary>Everything a player received before one tick, and the time step of that tick.</summary>
public sealed class RecordedTick
{
    /// <summary>The tick's time step, in seconds.</summary>
    public double Delta { get; set; }
    /// <summary>The inputs received before the tick, in order.</summary>
    public List<RecordedInput> Inputs => _inputs ??= new();

    private List<RecordedInput> _inputs;
    internal List<RecordedInput> ExistingInputs => _inputs;
}

/// <summary>
/// The input a player received, tick by tick: events, virtual controls and injections, with each
/// tick's time step. Replaying it into a player with the same contexts gives the same action values,
/// phases and events on the same ticks — for bug reports, automated tests, demos and attract modes.
/// Values the player polls itself (motion sensors, the project's InputMap) are not recorded and are
/// not polled during a replay. Saved as JSON (<see cref="ToJson"/>, <see cref="Save"/>).
/// </summary>
public sealed class InputRecording
{
    /// <summary>The recorded ticks, in order.</summary>
    public List<RecordedTick> Ticks { get; } = new();

    /// <summary>Free-form notes (build, level, seed…).</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// The kind of each joypad (by index) while recording, so a replay limits mappings to controllers as the session
    /// did (see <see cref="ActionBinding.Controllers"/>), whatever pads are connected then.
    /// </summary>
    public Dictionary<int, ControllerFamily> Pads { get; } = new();

    /// <summary>The kind of each XR controller (by its device index) while recording, like <see cref="Pads"/>.</summary>
    public Dictionary<int, ControllerFamily> XRControllers { get; } = new();

    /// <summary>Recorded time in seconds.</summary>
    public double Duration
    {
        get
        {
            double total = 0;
            foreach (var tick in Ticks) total += tick.Delta;
            return total;
        }
    }

    // Feeds every recorded tick into a runtime and ticks it, right away (ReplayInto(InputUser) and tools).
    internal void ReplayInto(InputPlayer player)
    {
        if (player == null) return;
        player.StartReplay(this);
        for (int i = 0; i < Ticks.Count && player.IsReplaying; i++) player.Tick(0);
    }

    /// <summary>
    /// Feeds every recorded tick into a user and ticks it, right away (a tool or a test; in a game, start the replay with
    /// <see cref="InputUserRecording.StartReplay"/> and let the host tick). The user should hold the same contexts as
    /// when the recording was made. Frames are not published in between, so the next publication shows the whole
    /// replay at once. A user closed from a callback during the replay closes, and the replay stops.
    /// </summary>
    /// <exception cref="ArgumentNullException">No user.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public void ReplayInto(InputUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.Recording.StartReplay(this);
        var state = user.State;
        var host = state.Host;
        for (int i = 0; i < Ticks.Count && state.IsOpen && state.Runtime.IsReplaying; i++) host.TickUser(state, 0);
    }

    // ------------------------------------------------------------------
    //  JSON
    // ------------------------------------------------------------------

    /// <summary>The recording as JSON text.</summary>
    public string ToJson()
    {
        var ticks = new JsonArray();
        foreach (var tick in Ticks)
        {
            var t = new JsonObject { ["dt"] = tick.Delta };
            if (tick.ExistingInputs is { Count: > 0 } recorded)
            {
                var inputs = new JsonArray();
                foreach (var input in recorded)
                {
                    var node = WriteInput(input);
                    if (node != null) inputs.Add(node);
                }
                if (inputs.Count > 0) t["in"] = inputs;
            }
            ticks.Add(t);
        }
        var root = new JsonObject { ["format"] = FormatVersion, ["notes"] = Notes, ["ticks"] = ticks };
        if (Pads.Count > 0)
        {
            var pads = new JsonObject();
            foreach (var pair in Pads) pads[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)] = pair.Value.ToString();
            root["pads"] = pads;
        }
        if (XRControllers.Count > 0)
        {
            var xr = new JsonObject();
            foreach (var pair in XRControllers) xr[pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture)] = pair.Value.ToString();
            root["xr"] = xr;
        }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>
    /// The JSON format written and read: committed poses, skeletons and custom values, structured injections (every lane,
    /// flag, the phase and the record) and enum selections at the start. A recording of another format is refused.
    /// </summary>
    public const int FormatVersion = 3;

    /// <summary>
    /// Reads a recording from JSON text, or returns null (with a warning saying why). Entries of unknown types are
    /// skipped; a malformed entry is skipped with a warning and the rest still loads; a recording of an older or newer
    /// format than <see cref="FormatVersion"/> is refused.
    /// </summary>
    public static InputRecording FromJson(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root || root["ticks"] is not JsonArray ticks)
            {
                GD.PushWarning("[GodotEnhancedInput] Not an input recording (no \"ticks\").");
                return null;
            }
            int format = (int?)root["format"] ?? 1;   // no number: taken as the first format
            if (format != FormatVersion)
            {
                string age = format > FormatVersion ? "newer" : "older";
                GD.PushWarning($"[GodotEnhancedInput] The recording has format {format}, {age} than the one this version reads ({FormatVersion}); it is not loaded.");
                return null;
            }
            var recording = new InputRecording { Notes = (string)root["notes"] ?? string.Empty };
            if (root["pads"] is JsonObject pads)
                foreach (var pair in pads)
                    if (int.TryParse(pair.Key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int index)
                        && Enum.TryParse<ControllerFamily>((string)pair.Value, out var family))
                        recording.Pads[index] = family;
            if (root["xr"] is JsonObject xrNode)
                foreach (var pair in xrNode)
                    if (int.TryParse(pair.Key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int index)
                        && Enum.TryParse<ControllerFamily>((string)pair.Value, out var family))
                        recording.XRControllers[index] = family;
            int skipped = 0;
            foreach (var t in ticks)
            {
                if (t is not JsonObject tickNode) continue;
                var tick = new RecordedTick { Delta = (double?)tickNode["dt"] ?? 0.0 };
                if (tickNode["in"] is JsonArray inputs)
                    foreach (var i in inputs)
                    {
                        if (i is not JsonObject inputNode) continue;
                        try
                        {
                            if (ReadInput(inputNode) is { } input) tick.Inputs.Add(input);
                        }
                        catch (Exception e) when (e is InvalidOperationException or FormatException or OverflowException or InvalidCastException or ArgumentException)
                        {
                            if (skipped++ == 0) GD.PushWarning($"[GodotEnhancedInput] A malformed recording entry was skipped ({e.Message}); the rest still loads.");
                        }
                    }
                recording.Ticks.Add(tick);
            }
            if (skipped > 1) GD.PushWarning($"[GodotEnhancedInput] {skipped} malformed recording entries were skipped.");
            return recording;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            GD.PushWarning($"[GodotEnhancedInput] The recording could not be read: {e.Message}");
            return null;
        }
    }

    /// <summary>Saves the recording as JSON (e.g. under user://).</summary>
    public Error Save(string path)
    {
        var folder = path.GetBaseDir();
        if (!string.IsNullOrEmpty(folder)) DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder));
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null) return FileAccess.GetOpenError();
        file.StoreString(ToJson());
        return Error.Ok;
    }

    /// <summary>Loads a recording saved with <see cref="Save"/>, or returns null.</summary>
    public static InputRecording Load(string path)
    {
        if (!FileAccess.FileExists(path)) return null;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        return file == null ? null : FromJson(file.GetAsText());
    }

    private static JsonArray V2(Vector2 v) => new(v.X, v.Y);
    private static JsonArray V3(Vector4 v) => v.W == 0f ? new(v.X, v.Y, v.Z) : new(v.X, v.Y, v.Z, v.W);
    private static Vector2 ToV2(JsonNode node) => node is JsonArray a && a.Count >= 2 ? new Vector2((float)a[0], (float)a[1]) : Vector2.Zero;
    private static Vector4 ToV3(JsonNode node) => node is JsonArray a && a.Count >= 3 ? new Vector4((float)a[0], (float)a[1], (float)a[2], a.Count >= 4 ? (float)a[3] : 0f) : Vector4.Zero;

    private static JsonObject WriteInput(RecordedInput input)
    {
        var node = WriteInputCore(input);
        if (node != null && input.At > 0) node["at"] = Math.Round(input.At, 6);
        return node;
    }

    private static RecordedInput ReadInput(JsonObject node)
    {
        var input = ReadInputCore(node);
        if (input != null) input.At = Math.Clamp((double?)node["at"] ?? 0.0, 0.0, 1.0);
        return input;
    }

    private static JsonObject WriteInputCore(RecordedInput input)
    {
        switch (input.Kind)
        {
            case RecordedInputKind.Event:
                var e = WriteEvent(input.Event);
                if (e == null) return null;
                if (input.Stage != IntakeStage.Direct) e["stage"] = input.Stage.ToString();
                return e;
            case RecordedInputKind.Virtual: return new JsonObject { ["t"] = "virtual", ["name"] = input.Name, ["v"] = V3(input.Value) };
            case RecordedInputKind.VirtualDelta: return new JsonObject { ["t"] = "virtual_delta", ["name"] = input.Name, ["v"] = V3(input.Value) };
            case RecordedInputKind.Inject: return WriteStructured(new JsonObject { ["t"] = "inject", ["name"] = input.Name, ["v"] = V3(input.Value) }, input);
            case RecordedInputKind.InjectStart: return WriteStructured(new JsonObject { ["t"] = "inject_start", ["name"] = input.Name, ["v"] = V3(input.Value) }, input);
            case RecordedInputKind.InjectHold: return WriteStructured(new JsonObject { ["t"] = "inject_hold", ["name"] = input.Name, ["v"] = V3(input.Value) }, input);
            case RecordedInputKind.Pose:
                return new JsonObject
                {
                    ["t"] = "pose", ["name"] = input.Name, ["dev"] = input.Device, ["v"] = V3(input.Value), ["l1"] = V3(input.Lane1),
                    ["l2"] = V3(input.Lane2), ["l3"] = V3(input.Lane3), ["track"] = input.Flags, ["seq"] = input.Sequence,
                };
            case RecordedInputKind.EnumInitial: return new JsonObject { ["t"] = "enum_initial", ["name"] = input.Name, ["option"] = input.ValueKind };
            case RecordedInputKind.Skeleton:
            {
                var node = new JsonObject { ["t"] = "skeleton", ["name"] = input.Name, ["dev"] = input.Device, ["seq"] = input.Sequence };
                if (input.Payload is InputSkeleton skeleton) node["payload"] = CustomPayloads.Write(skeleton);
                else node["lost"] = true;
                return node;
            }
            case RecordedInputKind.Custom:
            {
                var node = new JsonObject
                {
                    ["t"] = "custom", ["name"] = input.Name, ["dev"] = input.Device, ["v"] = V3(input.Value), ["l1"] = V3(input.Lane1),
                    ["l2"] = V3(input.Lane2), ["l3"] = V3(input.Lane3), ["flags"] = input.Flags, ["seq"] = input.Sequence,
                };
                if (CustomPayloads.Write(input.Payload) is { } payload) node["payload"] = payload;
                return node;
            }
            case RecordedInputKind.InjectStop: return new JsonObject { ["t"] = "inject_stop", ["name"] = input.Name };
            case RecordedInputKind.InjectCut: return new JsonObject { ["t"] = "inject_cut", ["name"] = input.Name, ["why"] = input.Reason.ToString() };
            case RecordedInputKind.DeviceControl:
                var dc = new JsonObject { ["t"] = "device_control", ["name"] = input.Name, ["dev"] = input.Device, ["v"] = V3(input.Value) };
                if (input.Tracked) dc["tracked"] = true;
                return dc;
            case RecordedInputKind.Sensor: return new JsonObject { ["t"] = "sensor", ["sensor"] = input.Sensor.ToString(), ["dev"] = input.Device, ["v"] = V3(input.Value) };
            case RecordedInputKind.Cancel:
                return new JsonObject
                {
                    ["t"] = "cancel", ["kind"] = input.ChannelKind.ToString(), ["code"] = input.Code, ["dev"] = input.Device,
                    ["name"] = input.Name, ["why"] = input.Reason.ToString(),
                };
            case RecordedInputKind.ClearAll: return new JsonObject { ["t"] = "clear", ["why"] = input.Reason.ToString() };
            case RecordedInputKind.Channel:
                return new JsonObject { ["t"] = "channel", ["kind"] = input.ChannelKind.ToString(), ["code"] = input.Code, ["dev"] = input.Device, ["name"] = input.Name, ["v"] = V3(input.Value) };
        }
        return null;
    }

    // A structured injection keeps its kind, every lane, its flags, phase and sample identity.
    private static JsonObject WriteStructured(JsonObject node, RecordedInput input)
    {
        if (input.ValueKind < 0) return node;
        node["kind"] = ((ActionValueKind)input.ValueKind).ToString();
        if (input.Lane1 != Vector4.Zero) node["l1"] = V3(input.Lane1);
        if (input.Lane2 != Vector4.Zero) node["l2"] = V3(input.Lane2);
        if (input.Lane3 != Vector4.Zero) node["l3"] = V3(input.Lane3);
        if (input.Flags != 0) node["flags"] = input.Flags;
        if (input.Phase != ContactPhase.None) node["phase"] = input.Phase.ToString();
        if (input.Sequence != 0) node["seq"] = input.Sequence;
        if (input.SourceId != 0) node["src"] = input.SourceId;
        if (CustomPayloads.Write(input.Payload) is { } payload) node["payload"] = payload;
        return node;
    }

    private static RecordedInput ReadStructured(RecordedInputKind kind, string name, Vector4 value, JsonObject node)
    {
        int valueKind = -1;
        if (node["kind"] is JsonNode kindNode)
        {
            // A kind this version does not know would replay as a stripped value: the entry is skipped instead.
            if (!Enum.TryParse<ActionValueKind>((string)kindNode, out var k))
            {
                GD.PushWarning($"[GodotEnhancedInput] A recorded injection into {name} has an unknown value kind \"{(string)kindNode}\"; the entry is skipped.");
                return null;
            }
            valueKind = (int)k;
        }
        object payload = null;
        if (node["payload"] != null)
        {
            payload = CustomPayloads.Read(node["payload"], out bool known);
            if (!known) return null;   // an unknown payload type or layout: skipped (with a warning)
        }
        return new RecordedInput
        {
            Kind = kind, Name = name, Value = value, ValueKind = valueKind,
            Lane1 = ToV3(node["l1"]), Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = (int?)node["flags"] ?? 0,
            Phase = Enum.TryParse<ContactPhase>((string)node["phase"], out var phase) ? phase : ContactPhase.None,
            Sequence = (uint?)node["seq"] ?? 0, SourceId = (int?)node["src"] ?? 0,
            Payload = payload,
        };
    }

    private static InputEndReason ReasonOf(JsonObject node)
        => Enum.TryParse<InputEndReason>((string)node["why"], out var reason) ? reason : InputEndReason.Cleared;

    private static RecordedInput ReadInputCore(JsonObject node)
    {
        string type = (string)node["t"];
        string name = (string)node["name"] ?? string.Empty;
        var value = ToV3(node["v"]);
        switch (type)
        {
            case "virtual": return new RecordedInput { Kind = RecordedInputKind.Virtual, Name = name, Value = value };
            case "virtual_delta": return new RecordedInput { Kind = RecordedInputKind.VirtualDelta, Name = name, Value = value };
            case "inject": return ReadStructured(RecordedInputKind.Inject, name, value, node);
            case "inject_start": return ReadStructured(RecordedInputKind.InjectStart, name, value, node);
            case "inject_hold": return ReadStructured(RecordedInputKind.InjectHold, name, value, node);
            case "pose":
                return new RecordedInput
                {
                    Kind = RecordedInputKind.Pose, Name = name, Device = (int?)node["dev"] ?? -1, Value = value, Lane1 = ToV3(node["l1"]),
                    Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = (int?)node["track"] ?? 0, Sequence = (uint?)node["seq"] ?? 0,
                };
            case "enum_initial": return new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = name, ValueKind = (int?)node["option"] ?? -1 };
            case "skeleton":
            {
                object skeleton = null;
                if (node["payload"] != null)
                {
                    skeleton = CustomPayloads.Read(node["payload"], out bool known);
                    if (!known) return null;   // an unknown layout: skipped (with a warning)
                }
                return new RecordedInput { Kind = RecordedInputKind.Skeleton, Name = name, Device = (int?)node["dev"] ?? -1, Sequence = (uint?)node["seq"] ?? 0, Payload = skeleton };
            }
            case "custom":
            {
                object payload = null;
                if (node["payload"] != null)
                {
                    payload = CustomPayloads.Read(node["payload"], out bool known);
                    if (!known) return null;   // an unregistered payload type: skipped (with a warning)
                }
                return new RecordedInput
                {
                    Kind = RecordedInputKind.Custom, Name = name, Device = (int?)node["dev"] ?? -1, Value = value, Lane1 = ToV3(node["l1"]),
                    Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = (int?)node["flags"] ?? 0, Sequence = (uint?)node["seq"] ?? 0, Payload = payload,
                };
            }
            case "inject_stop": return new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = name };
            case "inject_cut": return new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = name, Reason = ReasonOf(node) };
            case "device_control": return new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = name, Device = (int?)node["dev"] ?? -1, Value = value, Tracked = (bool?)node["tracked"] ?? false };
            case "sensor":
                return new RecordedInput
                {
                    Kind = RecordedInputKind.Sensor, Device = (int?)node["dev"] ?? -1, Value = value,
                    Sensor = Enum.TryParse<MotionSensor>((string)node["sensor"], out var sensor) ? sensor : MotionSensor.Gyroscope,
                };
            case "cancel":
                return Enum.TryParse<RawKind>((string)node["kind"], out var kind)
                    ? new RecordedInput
                    {
                        Kind = RecordedInputKind.Cancel, ChannelKind = kind, Code = (long?)node["code"] ?? 0, Device = (int?)node["dev"] ?? -1,
                        Name = (string)node["name"], Reason = ReasonOf(node),
                    }
                    : null;
            case "clear": return new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = ReasonOf(node) };
            case "channel":
                return Enum.TryParse<RawKind>((string)node["kind"], out var channelKind)
                    ? new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = channelKind, Code = (long?)node["code"] ?? 0, Device = (int?)node["dev"] ?? -1, Name = (string)node["name"], Value = value }
                    : null;
        }
        var @event = ReadEvent(type, node);
        if (@event == null) return null;
        var stage = Enum.TryParse<IntakeStage>((string)node["stage"] ?? nameof(IntakeStage.Direct), out var s) ? s : IntakeStage.Direct;
        return new RecordedInput { Kind = RecordedInputKind.Event, Event = @event, Stage = stage };
    }

    private static JsonObject WriteEvent(InputEvent @event)
    {
        JsonObject node;
        switch (@event)
        {
            case InputEventKey k:
                node = new JsonObject
                {
                    ["t"] = "key", ["code"] = (long)k.Keycode, ["phys"] = (long)k.PhysicalKeycode, ["label"] = (long)k.KeyLabel,
                    ["uni"] = k.Unicode, ["down"] = k.Pressed, ["echo"] = k.Echo, ["loc"] = (long)k.Location,
                };
                WriteMods(node, k);
                break;
            case InputEventMouseButton b:
                node = new JsonObject
                {
                    ["t"] = "mouse_button", ["button"] = (long)b.ButtonIndex, ["down"] = b.Pressed, ["double"] = b.DoubleClick,
                    ["pos"] = V2(b.Position), ["factor"] = b.Factor, ["mask"] = (long)b.ButtonMask, ["canceled"] = b.Canceled,
                };
                WriteMods(node, b);
                break;
            case InputEventMouseMotion m:
                node = new JsonObject
                {
                    ["t"] = "mouse_motion", ["pos"] = V2(m.Position), ["rel"] = V2(m.Relative), ["vel"] = V2(m.Velocity),
                    ["screenRel"] = V2(m.ScreenRelative),
                    ["pressure"] = m.Pressure, ["tilt"] = V2(m.Tilt), ["eraser"] = m.PenInverted, ["mask"] = (long)m.ButtonMask,
                };
                WriteMods(node, m);
                break;
            case InputEventJoypadButton jb:
                node = new JsonObject { ["t"] = "pad_button", ["button"] = (long)jb.ButtonIndex, ["down"] = jb.Pressed };
                break;
            case InputEventJoypadMotion jm:
                node = new JsonObject { ["t"] = "pad_axis", ["axis"] = (long)jm.Axis, ["value"] = jm.AxisValue };
                break;
            case InputEventScreenTouch st:
                node = new JsonObject
                {
                    ["t"] = "touch", ["finger"] = st.Index, ["pos"] = V2(st.Position), ["down"] = st.Pressed, ["canceled"] = st.Canceled, ["double"] = st.DoubleTap,
                };
                break;
            case InputEventScreenDrag sd:
                node = new JsonObject
                {
                    ["t"] = "drag", ["finger"] = sd.Index, ["pos"] = V2(sd.Position), ["rel"] = V2(sd.Relative), ["vel"] = V2(sd.Velocity),
                    ["pressure"] = sd.Pressure, ["tilt"] = V2(sd.Tilt), ["eraser"] = sd.PenInverted,
                };
                break;
            case InputEventMagnifyGesture mg:
                node = new JsonObject { ["t"] = "magnify", ["pos"] = V2(mg.Position), ["factor"] = mg.Factor };
                break;
            case InputEventPanGesture pg:
                node = new JsonObject { ["t"] = "pan", ["pos"] = V2(pg.Position), ["delta"] = V2(pg.Delta) };
                break;
            case InputEventAction a:
                node = new JsonObject { ["t"] = "action", ["action"] = a.Action.ToString(), ["down"] = a.Pressed, ["strength"] = a.Strength };
                break;
            default:
                return null;
        }
        node["dev"] = @event.Device;
        return node;
    }

    private static void WriteMods(JsonObject node, InputEventWithModifiers e)
    {
        int mods = (e.ShiftPressed ? 1 : 0) | (e.CtrlPressed ? 2 : 0) | (e.AltPressed ? 4 : 0) | (e.MetaPressed ? 8 : 0);
        if (mods != 0) node["mods"] = mods;
    }

    private static void ReadMods(JsonObject node, InputEventWithModifiers e)
    {
        int mods = (int?)node["mods"] ?? 0;
        e.ShiftPressed = (mods & 1) != 0;
        e.CtrlPressed = (mods & 2) != 0;
        e.AltPressed = (mods & 4) != 0;
        e.MetaPressed = (mods & 8) != 0;
    }

    private static InputEvent ReadEvent(string type, JsonObject n)
    {
        bool down = (bool?)n["down"] ?? false;
        InputEvent e;
        switch (type)
        {
            case "key":
                var k = new InputEventKey
                {
                    Keycode = (Key)((long?)n["code"] ?? 0), PhysicalKeycode = (Key)((long?)n["phys"] ?? 0), KeyLabel = (Key)((long?)n["label"] ?? 0),
                    Unicode = (long?)n["uni"] ?? 0, Pressed = down, Echo = (bool?)n["echo"] ?? false,
                    Location = (KeyLocation)((long?)n["loc"] ?? 0),
                };
                ReadMods(n, k);
                e = k;
                break;
            case "mouse_button":
                var b = new InputEventMouseButton
                {
                    ButtonIndex = (MouseButton)((long?)n["button"] ?? 0), Pressed = down, DoubleClick = (bool?)n["double"] ?? false,
                    Position = ToV2(n["pos"]), Factor = (float?)n["factor"] ?? 1f, ButtonMask = (MouseButtonMask)((long?)n["mask"] ?? 0),
                    Canceled = (bool?)n["canceled"] ?? false,
                };
                ReadMods(n, b);
                e = b;
                break;
            case "mouse_motion":
                var m = new InputEventMouseMotion
                {
                    Position = ToV2(n["pos"]), Relative = ToV2(n["rel"]), Velocity = ToV2(n["vel"]), Pressure = (float?)n["pressure"] ?? 0f,
                    ScreenRelative = ToV2(n["screenRel"]),
                    Tilt = ToV2(n["tilt"]), PenInverted = (bool?)n["eraser"] ?? false, ButtonMask = (MouseButtonMask)((long?)n["mask"] ?? 0),
                };
                ReadMods(n, m);
                e = m;
                break;
            case "pad_button":
                e = new InputEventJoypadButton { ButtonIndex = (JoyButton)((long?)n["button"] ?? 0), Pressed = down };
                break;
            case "pad_axis":
                e = new InputEventJoypadMotion { Axis = (JoyAxis)((long?)n["axis"] ?? 0), AxisValue = (float?)n["value"] ?? 0f };
                break;
            case "touch":
                e = new InputEventScreenTouch
                {
                    Index = (int?)n["finger"] ?? 0, Position = ToV2(n["pos"]), Pressed = down, Canceled = (bool?)n["canceled"] ?? false, DoubleTap = (bool?)n["double"] ?? false,
                };
                break;
            case "drag":
                e = new InputEventScreenDrag
                {
                    Index = (int?)n["finger"] ?? 0, Position = ToV2(n["pos"]), Relative = ToV2(n["rel"]), Velocity = ToV2(n["vel"]),
                    Pressure = (float?)n["pressure"] ?? 0f, Tilt = ToV2(n["tilt"]), PenInverted = (bool?)n["eraser"] ?? false,
                };
                break;
            case "magnify":
                e = new InputEventMagnifyGesture { Position = ToV2(n["pos"]), Factor = (float?)n["factor"] ?? 1f };
                break;
            case "pan":
                e = new InputEventPanGesture { Position = ToV2(n["pos"]), Delta = ToV2(n["delta"]) };
                break;
            case "action":
                e = new InputEventAction { Action = (string)n["action"] ?? string.Empty, Pressed = down, Strength = (float?)n["strength"] ?? 1f };
                break;
            default:
                return null;
        }
        e.Device = (int?)n["dev"] ?? 0;
        return e;
    }
}
