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

    /// <summary>The payload as JSON (read back by the reader registered for <see cref="TypeId"/>).</summary>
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
            ExtensionFaults.Report(ExtensionSlot.Payload, reader, "reader of " + typeId, e);   // the entry is skipped
            return null;
        }
    }

    // ------------------------------------------------------------------
    //  Payloads in JSON (recordings, profiler)
    // ------------------------------------------------------------------

    // A custom payload as JSON; null (left out, reported) when its own code throws.
    private static JsonNode WriteCustom(ICustomInputPayload custom)
    {
        try { return new JsonObject { ["type"] = custom.TypeId, ["data"] = custom.ToJson() }; }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Payload, custom, nameof(ICustomInputPayload.ToJson), e); return null; }
    }

    /// <summary>A value's payload as JSON: a skeleton or a custom record (null when there is none or it cannot be written).</summary>
    internal static JsonNode Write(object payload) => payload switch
    {
        InputSkeleton skeleton => new JsonObject { ["skeleton"] = skeleton.ToJson() },
        ICustomInputPayload custom => WriteCustom(custom),
        _ => null,
    };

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
