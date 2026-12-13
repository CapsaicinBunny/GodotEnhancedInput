using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A short, stable fingerprint of input setup data. There are two kinds:
/// <list type="bullet">
/// <item><see cref="Of"/>, an authored hash: a resource with everything it holds (an action, a context, a whole
/// configuration). Any stored property that differs anywhere in the graph changes it.</item>
/// <item><see cref="OfUser"/>, an effective setup hash: everything a user's evaluation reads that is data, namely its
/// configuration (actions, contexts, control schemes, layouts, default settings...), its active contexts in order with
/// their priorities, its active control scheme and layout, its profile (overrides and settings), and the device
/// profiles that adjust raw events.</item>
/// </list>
/// Read from Godot's property list, so a property added to any resource is part of it without being listed. It covers
/// data, not code or runtime state: a custom modifier or trigger whose code changed, a different plugin version, held
/// inputs, what adaptive modifiers learned and which devices are connected do not change it. Equal fingerprints mean the
/// same setup data, so a replay should play back the same; unequal ones mean it may not. Not a security hash.
/// </summary>
internal static class InputFingerprint
{
    /// <summary>The fingerprint of a resource and every resource it holds (16 hex digits), or "" for none.</summary>
    internal static string Of(Resource resource)
    {
        if (resource == null) return string.Empty;
        var text = new StringBuilder();
        Write(resource, text, new Dictionary<ulong, int>());
        return Hash(text.ToString());
    }

    /// <summary>
    /// The effective setup hash of what the user evaluates with: its configuration, its active contexts in evaluation
    /// order with their priorities, its active control scheme and layout, its profile's overrides and settings, and the
    /// device profiles in use (see the class summary for what it leaves out).
    /// </summary>
    internal static string OfUser(InputPlayer player)
    {
        var text = new StringBuilder();
        var seen = new Dictionary<ulong, int>();
        // The configuration first: the contexts, scheme and layout below are usually its own, written then as a reference.
        text.Append("configuration ");
        WriteOrNone(player.Configuration, text, seen);
        foreach (var context in player.GetContexts())
        {
            text.Append("\ncontext ").Append(player.GetContextPriority(context)?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(' ');
            Write(context, text, seen);
        }
        text.Append("\nscheme ");
        WriteOrNone(player.ActiveMode, text, seen);
        text.Append("\nlayout ");
        WriteOrNone(player.Layout, text, seen);
        text.Append("\nprofile ").Append(player.Profile?.ToJson() ?? "-");
        text.Append("\ndevices ");
        var devices = EnhancedInput.Instance is { } host && GodotObject.IsInstanceValid(host) ? host.DeviceProfiles : null;
        if (devices == null || devices.Count == 0) text.Append('-');
        else foreach (var device in devices) { WriteOrNone(device, text, seen); text.Append(','); }
        return Hash(text.ToString());
    }

    private static void WriteOrNone(Resource resource, StringBuilder text, Dictionary<ulong, int> seen)
    {
        if (resource == null) text.Append('-');
        else Write(resource, text, seen);
    }

    private static string Hash(string text)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        return Convert.ToHexStringLower(hash[..8]);
    }

    // A resource as text: its class, then each stored property its script adds, sorted by name. One met before (a
    // shared action, say) is written by the order it was first met, so a graph with a cycle ends.
    private static void Write(Resource resource, StringBuilder text, Dictionary<ulong, int> seen)
    {
        ulong id = resource.GetInstanceId();
        if (seen.TryGetValue(id, out int first))
        {
            text.Append('#').Append(first.ToString(CultureInfo.InvariantCulture));
            return;
        }
        seen[id] = seen.Count;
        text.Append(resource.GetType().Assembly == typeof(InputFingerprint).Assembly ? resource.GetType().Name : resource.GetClass()).Append('{');
        var names = StoredNames(resource);
        foreach (var name in names)
        {
            text.Append(name).Append('=');
            WriteValue(resource.Get(name), text, seen);
            text.Append(';');
        }
        text.Append('}');
    }

    // The stored properties a script adds, sorted (the engine's own, such as resource_name and resource_path, are not
    // what the input reads). An engine resource (a Curve) has no script: its own stored properties are its content.
    private static List<string> StoredNames(GodotObject obj)
    {
        bool scripted = obj.GetScript().VariantType != Variant.Type.Nil;
        var native = new HashSet<string>(StringComparer.Ordinal);
        if (scripted)
            foreach (var p in ClassDB.ClassGetPropertyList(obj.GetClass())) native.Add((string)p["name"]);
        else native.UnionWith(new[] { "resource_local_to_scene", "resource_path", "resource_name", "resource_scene_unique_id" });
        var names = new List<string>();
        foreach (var p in obj.GetPropertyList())
        {
            string name = (string)p["name"];
            var usage = (PropertyUsageFlags)(long)p["usage"];
            if ((usage & PropertyUsageFlags.Storage) == 0 || native.Contains(name) || name == "script" || name.StartsWith("metadata/", StringComparison.Ordinal)) continue;
            names.Add(name);
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static void WriteValue(Variant value, StringBuilder text, Dictionary<ulong, int> seen)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Object:
                if (value.AsGodotObject() is Resource resource) Write(resource, text, seen);
                else text.Append(value.AsGodotObject() == null ? "null" : "<" + value.AsGodotObject().GetClass() + ">");
                break;
            case Variant.Type.Array:
                text.Append('[');
                foreach (var item in value.AsGodotArray())
                {
                    WriteValue(item, text, seen);
                    text.Append(',');
                }
                text.Append(']');
                break;
            case Variant.Type.Dictionary:
                // Keys sorted by their text, so the order entries were added in does not count.
                var entries = new List<(string Key, Variant Value)>();
                foreach (var pair in value.AsGodotDictionary()) entries.Add((GD.VarToStr(pair.Key), pair.Value));
                entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                text.Append('{');
                foreach (var (key, item) in entries)
                {
                    text.Append(key).Append(':');
                    WriteValue(item, text, seen);
                    text.Append(',');
                }
                text.Append('}');
                break;
            case Variant.Type.Float:
                text.Append(value.AsDouble().ToString("R", CultureInfo.InvariantCulture));
                break;
            default:
                text.Append(GD.VarToStr(value));
                break;
        }
    }
}
