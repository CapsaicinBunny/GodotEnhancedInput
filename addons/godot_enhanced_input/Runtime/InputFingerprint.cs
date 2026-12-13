using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A short, stable fingerprint of input setup: a resource with everything it holds (an action, a context, a whole
/// configuration), or what a user evaluates with (its active contexts in order, with their priorities, and its
/// profile). Two setups with the same fingerprint read input the same way; any stored property that differs anywhere in
/// the graph changes it. Read from Godot's property list, so a property added to any resource is part of it without
/// being listed. Not a security hash: a check that a replay, a trace or a bug report matches the setup at hand.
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
    /// The fingerprint of what the user evaluates with: its active contexts in evaluation order with their priorities
    /// (each with everything it holds), and its profile's overrides and settings.
    /// </summary>
    internal static string OfUser(InputPlayer player)
    {
        var text = new StringBuilder();
        var seen = new Dictionary<ulong, int>();
        foreach (var context in player.GetContexts())
        {
            text.Append("context ").Append(player.GetContextPriority(context)?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(' ');
            Write(context, text, seen);
            text.Append('\n');
        }
        text.Append("profile ").Append(player.Profile?.ToJson() ?? "-");
        return Hash(text.ToString());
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
