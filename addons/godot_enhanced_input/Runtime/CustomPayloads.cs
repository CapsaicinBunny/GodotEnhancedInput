using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The device-specific record of a <see cref="ActionValueKind.Custom"/> value: whatever a third-party device
/// reports (a glove's finger bends, a treadmill's state, a sensor array). Make it immutable: a value refers to
/// it, nothing copies it. To be recorded and replayed it must write itself as JSON, and its reader must be
/// registered with <see cref="CustomPayloads.Register"/>.
/// </summary>
public interface ICustomInputPayload
{
    /// <summary>Identifies the payload's type in recordings ("acme.glove/v1").</summary>
    string TypeId { get; }

    /// <summary>
    /// The payload as JSON (read back by the reader registered for <see cref="TypeId"/>). The plugin writes a copy of
    /// the node, so the same node may be returned every time. A recording calls it when it records the value, to count
    /// it against its size budget, and again when it is saved: return the same record each time. When it throws, or
    /// its node cannot be written as JSON, a recording being made stops (keeping its whole ticks before this one) and a
    /// save is refused with <see cref="Error.InvalidData"/>; live input is not affected.
    /// </summary>
    JsonNode ToJson();

    /// <summary>The payload for GDScript (a Dictionary, an Array, a number…).</summary>
    Variant ToVariant();
}

/// <summary>Readers of custom payloads by type id, used when recordings and profiles are loaded.</summary>
public static class CustomPayloads
{
    private static readonly Dictionary<string, Func<JsonNode, ICustomInputPayload>> Readers = new(StringComparer.Ordinal);

    /// <summary>Registers (or replaces) the reader of a payload type.</summary>
    public static void Register(string typeId, Func<JsonNode, ICustomInputPayload> reader)
    {
        if (string.IsNullOrEmpty(typeId)) throw new ArgumentException("A payload type needs an id.", nameof(typeId));
        lock (Readers) Readers[typeId] = reader ?? throw new ArgumentNullException(nameof(reader));
    }

    /// <summary>Removes a payload type's reader.</summary>
    public static bool Unregister(string typeId)
    {
        lock (Readers) return typeId != null && Readers.Remove(typeId);
    }

    /// <summary>Whether a payload type has a reader.</summary>
    public static bool IsRegistered(string typeId)
    {
        lock (Readers) return typeId != null && Readers.ContainsKey(typeId);
    }

    /// <summary>Reads a payload of a type; null (with a warning) when the type has no reader or the reader fails.</summary>
    public static ICustomInputPayload Read(string typeId, JsonNode data)
    {
        Func<JsonNode, ICustomInputPayload> reader;
        lock (Readers) Readers.TryGetValue(typeId ?? string.Empty, out reader);
        if (reader == null)
        {
            GD.PushWarning($"[GodotEnhancedInput] No reader is registered for custom payload type \"{typeId}\" (CustomPayloads.Register); the entry is skipped.");
            return null;
        }
        try
        {
            var payload = reader(data);
            if (payload == null) GD.PushWarning($"[GodotEnhancedInput] The reader for custom payload type \"{typeId}\" returned nothing; the entry is skipped.");
            return payload;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[GodotEnhancedInput] Reading a custom payload of type \"{typeId}\" failed; the entry is skipped. {e}");
            return null;
        }
    }

    // ------------------------------------------------------------------
    //  Payloads in JSON (recordings, profiler)
    // ------------------------------------------------------------------

    /// <summary>
    /// A value's payload as JSON: a skeleton or a custom record (null when there is none or it cannot be written). What a
    /// custom payload's own <see cref="ICustomInputPayload.TypeId"/> or <see cref="ICustomInputPayload.ToJson"/> throws
    /// goes through unchanged, and is noted so a save can tell it from any other failure (<see cref="PayloadFailed"/>).
    /// The node ToJson returns is copied through its text, never adopted: a payload may return the same node every time,
    /// or a node of a JSON tree of its own, and that node is left as it was; a node that cannot be written as JSON is the
    /// payload's failure, noted as a throwing ToJson is.
    /// </summary>
    internal static JsonNode Write(object payload) => payload switch
    {
        InputSkeleton skeleton => new JsonObject { ["skeleton"] = skeleton.ToJson() },
        ICustomInputPayload custom => WriteCustom(custom),
        _ => null,
    };

    /// <summary>
    /// The payload's type for display (ActionValue.ToString, the profiler's text, the debugger): a custom payload's
    /// TypeId, or, when its TypeId throws, its class name and what was thrown, so showing a value never throws. Another
    /// payload object's class name, or "-" for none.
    /// </summary>
    internal static string DisplayType(object payload)
    {
        if (payload is not ICustomInputPayload custom) return payload?.GetType().Name ?? "-";
        try { return custom.TypeId ?? custom.GetType().Name; }
        catch (Exception e) when (FaultRuns.Recoverable(e)) { return $"{custom.GetType().Name} (its TypeId threw {e.GetType().Name})"; }
    }

    // The last failure of a payload's own code while it was written as JSON, on this thread, and the payload's type.
    [ThreadStatic] private static Exception _payloadFailure;
    [ThreadStatic] private static string _failedPayload;

    private static JsonNode WriteCustom(ICustomInputPayload custom)
    {
        string type;
        JsonNode data;
        try
        {
            type = custom.TypeId;
            // Copied through its text, never adopted: adopting the node would give it a parent (the next write of a
            // cached node would throw, and a node of the payload's own tree cannot be adopted at all). Writing it here
            // also makes a node that cannot be written as JSON (a value System.Text.Json does not support, a NaN, more
            // nesting than a saved file may have) the payload's failure now, not an exception from wherever the whole
            // is written later.
            var node = custom.ToJson();
            data = node == null ? null : JsonNode.Parse(node.ToJsonString(JsonIO.Compact));
        }
        catch (Exception e) when (NotePayloadFailure(custom, e)) { throw; }   // never caught: the filter only notes it
        return new JsonObject { ["type"] = type, ["data"] = data };
    }

    private static bool NotePayloadFailure(ICustomInputPayload custom, Exception e)
    {
        _payloadFailure = e;
        _failedPayload = custom.GetType().FullName;
        return false;
    }

    /// <summary>
    /// Whether an exception out of writing a recording or a trace is a custom payload's own failure to write itself (what
    /// <see cref="Write"/> noted), and which payload type failed. A save that gets one refuses to write (owner decision D3
    /// of the Step 7 closure, #148).
    /// </summary>
    internal static bool PayloadFailed(Exception e, out string payloadType)
    {
        payloadType = null;
        if (e == null || !ReferenceEquals(e, _payloadFailure)) return false;
        payloadType = _failedPayload;
        _payloadFailure = null;
        _failedPayload = null;
        return FaultRuns.Recoverable(e);
    }

    /// <summary>
    /// The message a save refused for a custom payload that could not write itself gives, after where it was saving.
    /// </summary>
    internal static string RefusedSave(string payloadType, Exception e)
        => $"the custom payload {payloadType} could not be written as JSON ({e.GetType().Name}: {e.Message}); nothing was written, and the file there is unchanged.";

    /// <summary>A payload written by <see cref="Write"/>; <paramref name="known"/> is false when it was written but cannot be read here.</summary>
    internal static object Read(JsonNode node, out bool known)
    {
        known = true;
        if (node is not JsonObject o) return null;
        if (o["skeleton"] is JsonNode s)
        {
            var skeleton = InputSkeleton.FromJson(s);
            if (skeleton == null)
            {
                GD.PushWarning(s is JsonObject so && so["layout"] is JsonNode layout && SkeletonLayout.Find((string)layout) == null
                    ? $"[GodotEnhancedInput] Unknown skeleton layout \"{(string)layout}\" (SkeletonLayout.Create); the entry is skipped."
                    : "[GodotEnhancedInput] A recorded skeleton could not be read; the entry is skipped.");
                known = false;
            }
            return skeleton;
        }
        var custom = Read((string)o["type"], o["data"]);
        known = custom != null;
        return custom;
    }
}
