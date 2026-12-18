using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What one recorded input did.</summary>
public enum RecordedInputKind
{
    /// <summary>An input event fed to the user.</summary>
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
    /// <summary>All raw input was cut off with a reason (<see cref="InputUser.ClearInput"/>).</summary>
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

/// <summary>One input that reached a user between two ticks.</summary>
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

    /// <summary>
    /// The sequence number of a committed pose, or of an injected structured sample. For a cut-off
    /// (<see cref="RecordedInputKind.Cancel"/>): the loss it belongs to; cut-offs with the same number (not 0) were one
    /// input event and replay as one.
    /// </summary>
    public uint Sequence { get; init; }

    /// <summary>The source id of an injected structured sample.</summary>
    public int SourceId { get; init; }

    /// <summary>The record of a skeleton or custom value (an <see cref="InputSkeleton"/>, an <see cref="ICustomInputPayload"/>), or null.</summary>
    public object Payload { get; init; }

    /// <summary>Arrival time on the user's clock (microseconds), turned into <see cref="At"/> when the tick closes.</summary>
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

/// <summary>Everything a user received before one tick, and the time step of that tick.</summary>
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
/// The input a user received, tick by tick: events, virtual controls and injections, with each
/// tick's time step. Replaying it into a user with the same contexts gives the same action values,
/// phases and events on the same ticks — for bug reports, automated tests, demos and attract modes.
/// Values the user polls itself (motion sensors, the project's InputMap) are not recorded and are
/// not polled during a replay. Saved as JSON (<see cref="ToJson"/>, <see cref="Save"/>).
/// </summary>
public sealed class InputRecording
{
    /// <summary>The recorded ticks, in order.</summary>
    [ApiTier(ApiTier.Tooling)]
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
    [ApiTier(ApiTier.Tooling)]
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
        if (Pads.Count > 0) root["pads"] = JsonIO.EnumMap(Pads);
        if (XRControllers.Count > 0) root["xr"] = JsonIO.EnumMap(XRControllers);
        return root.ToJsonString(JsonIO.Compact);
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
            // The envelope (JSON object, no repeated key, a format number this version reads, a "ticks" key) is checked
            // as every saved format's is. A whole number may be written as 3.0 (GDScript's JSON); a file without a
            // format number is refused.
            switch (SavedJsonFormats.Recording.Open(text, out var root, out int format, out var problem))
            {
                case SavedJsonStatus.Ok:
                    break;
                case SavedJsonStatus.Newer or SavedJsonStatus.Older:
                    string age = format > FormatVersion ? "newer" : "older";
                    GD.PushWarning($"[GodotEnhancedInput] The recording has format {format}, {age} than the one this version reads ({FormatVersion}); it is not loaded.");
                    return null;
                default:
                    GD.PushWarning($"[GodotEnhancedInput] The recording could not be read: {problem}");
                    return null;
            }
            if (root["ticks"] is not JsonArray ticks)
            {
                GD.PushWarning("[GodotEnhancedInput] Not an input recording (no \"ticks\").");
                return null;
            }
            var recording = new InputRecording { Notes = (string)root["notes"] ?? string.Empty };
            JsonIO.ReadEnumMap(root["pads"], recording.Pads);
            JsonIO.ReadEnumMap(root["xr"], recording.XRControllers);
            int skipped = 0;
            foreach (var t in ticks)
            {
                if (t is not JsonObject tickNode) continue;
                var tick = new RecordedTick { Delta = JsonIO.FiniteDouble(tickNode["dt"]) ?? 0.0 };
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
        // ArgumentException: an object that repeats a key throws it when first read, not when the text is parsed.
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            GD.PushWarning($"[GodotEnhancedInput] The recording could not be read: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Saves the recording as JSON (e.g. under user://). <see cref="Error.InvalidData"/>, with an error, when it holds
    /// a number JSON cannot write (NaN or infinity: a device event that carried one, or an entry made in code), or a
    /// custom payload whose <see cref="ICustomInputPayload.ToJson"/> throws (the error names its type): nothing is written
    /// then, and a file already there is left as it was. Values given to the user from code are refused before they are
    /// recorded.
    /// </summary>
    public Error Save(string path)
    {
        string json;
        try { json = ToJson(); }
        catch (Exception e) when (CustomPayloads.PayloadFailed(e, out var payload))   // a custom payload's own ToJson
        {
            GD.PushError($"[GodotEnhancedInput] The recording could not be saved to {path}: {CustomPayloads.RefusedSave(payload, e)}\n{e}");
            return Error.InvalidData;
        }
        // What the writer cannot write: a NaN or infinity (ArgumentException), more nesting than a saved file may have.
        catch (Exception e) when (FaultRuns.Recoverable(e))
        {
            GD.PushError($"[GodotEnhancedInput] The recording could not be saved to {path}: it cannot be written as JSON ({e.GetType().Name}: {e.Message}); nothing was written, and the file there is unchanged.");
            return Error.InvalidData;
        }
        // A file there that this version cannot read (a newer format, a damaged file) is kept first (SavedFileBackups).
        return SavedFileBackups.Save(SavedJsonFormats.Recording, path, json);
    }

    /// <summary>Loads a recording saved with <see cref="Save"/>, or returns null.</summary>
    public static InputRecording Load(string path)
    {
        var read = TextFiles.Read(path, SavedJsonFormats.Recording.MaxBytes, out var text);
        if (read == Error.ParameterRangeError) GD.PushWarning($"[GodotEnhancedInput] {path}: larger than the {SavedJsonFormats.Recording.MaxSize} a recording may be; not loaded.");
        return text == null ? null : FromJson(text);
    }

    private static JsonArray V2(Vector2 v) => JsonIO.ToArray(v);
    private static JsonArray V3(Vector4 v) => JsonIO.ToArrayTrimW(v);
    private static Vector2 ToV2(JsonNode node) => JsonIO.ToVector2(node);
    private static Vector4 ToV3(JsonNode node) => JsonIO.ToVector4TrimW(node);

    private static JsonObject WriteInput(RecordedInput input)
    {
        var node = WriteInputCore(input);
        if (node != null && input.At > 0) node["at"] = Math.Round(input.At, 6);
        return node;
    }

    // ------------------------------------------------------------------
    //  Size budget (Step 6 D9): what a recording being made may still take
    // ------------------------------------------------------------------

    // The most an entry's place in the order ("at", written when a tick closes) and its comma add: ,"at":0.123456 and ,
    private const int EntryExtraBytes = 15;

    /// <summary>The most a tick adds to the saved text besides its entries: <c>{"dt":…,"in":[]},</c> with any number.</summary>
    internal const int TickBytesBound = 48;

    // An entry sits 4 levels down in the saved text (the root, "ticks", a tick, "in"), and the text may nest 64 levels
    // (System.Text.Json's limit, which the reader keeps too): an entry is measured with the 60 it may have.
    private static readonly JsonSerializerOptions EntryMeasure = new() { WriteIndented = false, NewLine = "\n", MaxDepth = 60 };

    /// <summary>
    /// The most <paramref name="input"/> can add to the saved text, measured with the writer itself (the entry as written
    /// now, plus the most its place in the tick can add when the tick closes). An entry the writer cannot write (a NaN)
    /// counts as 64 bytes; the save refuses it anyway.
    /// </summary>
    internal static long EntryBytesBound(RecordedInput input) => EntryBytesBound(input, out _);

    /// <summary>
    /// As <see cref="EntryBytesBound(RecordedInput)"/>, without throwing: it runs on the live input path. When the entry
    /// cannot be written (its custom payload's TypeId or ToJson throws, or the payload's node or the entry cannot be
    /// written as JSON where a recording puts it), <paramref name="failure"/> is what was thrown and the size is 0: the
    /// recording cannot keep the entry. A NaN outside a payload keeps its 64 bytes, as it always did.
    /// </summary>
    internal static long EntryBytesBound(RecordedInput input, out Exception failure)
    {
        failure = null;
        try
        {
            var node = WriteInputCore(input);
            return node == null ? 0 : System.Text.Encoding.UTF8.GetByteCount(node.ToJsonString(EntryMeasure)) + EntryExtraBytes;
        }
        catch (Exception e) when (CustomPayloads.PayloadFailed(e, out _)) { failure = e; }
        catch (ArgumentException) { return 64; }
        catch (Exception e) when (FaultRuns.Recoverable(e)) { failure = e; }
        return 0;
    }

    /// <summary>The saved size of everything but the ticks (format, notes, controllers), with room for 4 KiB more controllers.</summary>
    internal long HeaderBytesBound()
    {
        var root = new JsonObject { ["format"] = FormatVersion, ["notes"] = Notes, ["ticks"] = new JsonArray() };
        if (Pads.Count > 0) root["pads"] = JsonIO.EnumMap(Pads);
        if (XRControllers.Count > 0) root["xr"] = JsonIO.EnumMap(XRControllers);
        return System.Text.Encoding.UTF8.GetByteCount(root.ToJsonString(JsonIO.Compact)) + 4096;
    }

    private static RecordedInput ReadInput(JsonObject node)
    {
        var input = ReadInputCore(node);
        if (input != null) input.At = Math.Clamp(JsonIO.FiniteDouble(node["at"]) ?? 0.0, 0.0, 1.0);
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
            {
                var node = new JsonObject
                {
                    ["t"] = "cancel", ["kind"] = input.ChannelKind.ToString(), ["code"] = input.Code, ["dev"] = input.Device,
                    ["name"] = input.Name, ["why"] = input.Reason.ToString(),
                };
                if (input.Sequence != 0) node["seq"] = input.Sequence;   // the loss it belongs to (optional)
                return node;
            }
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
            if (!JsonIO.TryEnum<ActionValueKind>(kindNode, out var k))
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
            Lane1 = ToV3(node["l1"]), Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = JsonIO.Int(node["flags"]) ?? 0,
            Phase = JsonIO.EnumOr(node["phase"], ContactPhase.None),
            Sequence = JsonIO.UInt(node["seq"]) ?? 0, SourceId = JsonIO.Int(node["src"]) ?? 0,
            Payload = payload,
        };
    }

    private static InputEndReason ReasonOf(JsonObject node)
        => JsonIO.EnumOr(node["why"], InputEndReason.Cleared);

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
                    Kind = RecordedInputKind.Pose, Name = name, Device = JsonIO.Int(node["dev"]) ?? -1, Value = value, Lane1 = ToV3(node["l1"]),
                    Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = JsonIO.Int(node["track"]) ?? 0, Sequence = JsonIO.UInt(node["seq"]) ?? 0,
                };
            case "enum_initial": return new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = name, ValueKind = JsonIO.Int(node["option"]) ?? -1 };
            case "skeleton":
            {
                object skeleton = null;
                if (node["payload"] != null)
                {
                    skeleton = CustomPayloads.Read(node["payload"], out bool known);
                    if (!known) return null;   // an unknown layout: skipped (with a warning)
                }
                return new RecordedInput { Kind = RecordedInputKind.Skeleton, Name = name, Device = JsonIO.Int(node["dev"]) ?? -1, Sequence = JsonIO.UInt(node["seq"]) ?? 0, Payload = skeleton };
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
                    Kind = RecordedInputKind.Custom, Name = name, Device = JsonIO.Int(node["dev"]) ?? -1, Value = value, Lane1 = ToV3(node["l1"]),
                    Lane2 = ToV3(node["l2"]), Lane3 = ToV3(node["l3"]), Flags = JsonIO.Int(node["flags"]) ?? 0, Sequence = JsonIO.UInt(node["seq"]) ?? 0, Payload = payload,
                };
            }
            case "inject_stop": return new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = name };
            case "inject_cut": return new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = name, Reason = ReasonOf(node) };
            case "device_control": return new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = name, Device = JsonIO.Int(node["dev"]) ?? -1, Value = value, Tracked = (bool?)node["tracked"] ?? false };
            case "sensor":
                return new RecordedInput
                {
                    Kind = RecordedInputKind.Sensor, Device = JsonIO.Int(node["dev"]) ?? -1, Value = value,
                    Sensor = JsonIO.EnumOr(node["sensor"], MotionSensor.Gyroscope),
                };
            case "cancel":
                return JsonIO.TryEnum<RawKind>(node["kind"], out var kind)
                    ? new RecordedInput
                    {
                        Kind = RecordedInputKind.Cancel, ChannelKind = kind, Code = JsonIO.Long(node["code"]) ?? 0, Device = JsonIO.Int(node["dev"]) ?? -1,
                        Name = (string)node["name"], Reason = ReasonOf(node), Sequence = JsonIO.UInt(node["seq"]) ?? 0,
                    }
                    : null;
            case "clear": return new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = ReasonOf(node) };
            case "channel":
                return JsonIO.TryEnum<RawKind>(node["kind"], out var channelKind)
                    ? new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = channelKind, Code = JsonIO.Long(node["code"]) ?? 0, Device = JsonIO.Int(node["dev"]) ?? -1, Name = (string)node["name"], Value = value }
                    : null;
        }
        var @event = ReadEvent(type, node);
        if (@event == null) return null;
        var stage = JsonIO.EnumOr(node["stage"], IntakeStage.Direct);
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
        int mods = JsonIO.Int(node["mods"]) ?? 0;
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
                    Keycode = (Key)(JsonIO.Long(n["code"]) ?? 0), PhysicalKeycode = (Key)(JsonIO.Long(n["phys"]) ?? 0), KeyLabel = (Key)(JsonIO.Long(n["label"]) ?? 0),
                    Unicode = JsonIO.Long(n["uni"]) ?? 0, Pressed = down, Echo = (bool?)n["echo"] ?? false,
                    Location = (KeyLocation)(JsonIO.Long(n["loc"]) ?? 0),
                };
                ReadMods(n, k);
                e = k;
                break;
            case "mouse_button":
                var b = new InputEventMouseButton
                {
                    ButtonIndex = (MouseButton)(JsonIO.Long(n["button"]) ?? 0), Pressed = down, DoubleClick = (bool?)n["double"] ?? false,
                    Position = ToV2(n["pos"]), Factor = JsonIO.FiniteFloat(n["factor"]) ?? 1f, ButtonMask = (MouseButtonMask)(JsonIO.Long(n["mask"]) ?? 0),
                    Canceled = (bool?)n["canceled"] ?? false,
                };
                ReadMods(n, b);
                e = b;
                break;
            case "mouse_motion":
                var m = new InputEventMouseMotion
                {
                    Position = ToV2(n["pos"]), Relative = ToV2(n["rel"]), Velocity = ToV2(n["vel"]), Pressure = JsonIO.FiniteFloat(n["pressure"]) ?? 0f,
                    ScreenRelative = ToV2(n["screenRel"]),
                    Tilt = ToV2(n["tilt"]), PenInverted = (bool?)n["eraser"] ?? false, ButtonMask = (MouseButtonMask)(JsonIO.Long(n["mask"]) ?? 0),
                };
                ReadMods(n, m);
                e = m;
                break;
            case "pad_button":
                e = new InputEventJoypadButton { ButtonIndex = (JoyButton)(JsonIO.Long(n["button"]) ?? 0), Pressed = down };
                break;
            case "pad_axis":
                e = new InputEventJoypadMotion { Axis = (JoyAxis)(JsonIO.Long(n["axis"]) ?? 0), AxisValue = JsonIO.FiniteFloat(n["value"]) ?? 0f };
                break;
            case "touch":
                e = new InputEventScreenTouch
                {
                    Index = JsonIO.Int(n["finger"]) ?? 0, Position = ToV2(n["pos"]), Pressed = down, Canceled = (bool?)n["canceled"] ?? false, DoubleTap = (bool?)n["double"] ?? false,
                };
                break;
            case "drag":
                e = new InputEventScreenDrag
                {
                    Index = JsonIO.Int(n["finger"]) ?? 0, Position = ToV2(n["pos"]), Relative = ToV2(n["rel"]), Velocity = ToV2(n["vel"]),
                    Pressure = JsonIO.FiniteFloat(n["pressure"]) ?? 0f, Tilt = ToV2(n["tilt"]), PenInverted = (bool?)n["eraser"] ?? false,
                };
                break;
            case "magnify":
                e = new InputEventMagnifyGesture { Position = ToV2(n["pos"]), Factor = JsonIO.FiniteFloat(n["factor"]) ?? 1f };
                break;
            case "pan":
                e = new InputEventPanGesture { Position = ToV2(n["pos"]), Delta = ToV2(n["delta"]) };
                break;
            case "action":
                e = new InputEventAction { Action = (string)n["action"] ?? string.Empty, Pressed = down, Strength = JsonIO.FiniteFloat(n["strength"]) ?? 1f };
                break;
            default:
                return null;
        }
        e.Device = JsonIO.Int(n["dev"]) ?? 0;
        return e;
    }
}
