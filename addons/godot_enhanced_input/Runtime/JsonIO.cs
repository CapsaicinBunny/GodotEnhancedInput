using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The JSON pieces every saved format shares: the serializer options, vectors as arrays, enums by name and maps keyed
/// by an integer. The formats themselves stay with their types; this only keeps the primitives written one way.
/// </summary>
internal static class JsonIO
{
    /// <summary>Indented output (profiles, layouts, reports meant to be read).</summary>
    internal static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Compact output (recordings, captures, traces).</summary>
    internal static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    // ---- vectors -------------------------------------------------------------------------------------------------

    /// <summary>[x, y].</summary>
    internal static JsonArray ToArray(Vector2 v) => new(v.X, v.Y);

    /// <summary>[x, y, z].</summary>
    internal static JsonArray ToArray(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>[x, y, z, w].</summary>
    internal static JsonArray ToArray(Vector4 v) => new(v.X, v.Y, v.Z, v.W);

    /// <summary>[x, y, z], with w appended only when it is not zero.</summary>
    internal static JsonArray ToArrayTrimW(Vector4 v) => v.W == 0f ? new(v.X, v.Y, v.Z) : new(v.X, v.Y, v.Z, v.W);

    /// <summary>A vector written by <see cref="ToArray(Vector2)"/>; zero unless the node is an array of at least two numbers.</summary>
    internal static Vector2 ToVector2(JsonNode node)
        => node is JsonArray a && a.Count >= 2 ? new Vector2(Component(a[0]), Component(a[1])) : Vector2.Zero;

    /// <summary>A vector written by <see cref="ToArray(Vector4)"/>; zero unless the node is an array of at least four numbers.</summary>
    internal static Vector4 ToVector4(JsonNode node)
        => node is JsonArray a && a.Count >= 4 ? new Vector4(Component(a[0]), Component(a[1]), Component(a[2]), Component(a[3])) : Vector4.Zero;

    /// <summary>A vector written by <see cref="ToArrayTrimW"/>; zero unless the node is an array of at least three numbers (w is 0 when left out).</summary>
    internal static Vector4 ToVector4TrimW(JsonNode node)
        => node is JsonArray a && a.Count >= 3 ? new Vector4(Component(a[0]), Component(a[1]), Component(a[2]), a.Count >= 4 ? Component(a[3]) : 0f) : Vector4.Zero;

    // A vector's component: a finite number (FiniteFloat). A null one (JSON null) is malformed, as a string is.
    private static float Component(JsonNode node) => FiniteFloat(node) ?? throw new InvalidOperationException("a vector component is null");

    // ---- finite numbers --------------------------------------------------------------------------------------------

    /// <summary>
    /// A number that is finite, or null for a missing node. A number too large for a double (1e400) reads as infinity,
    /// which JSON cannot hold, so what was read could never be written again: it is malformed, as a string is
    /// (InvalidOperationException, which the readers report).
    /// </summary>
    internal static double? FiniteDouble(JsonNode node)
    {
        if (node is null) return null;
        double value = (double)node;
        return double.IsFinite(value) ? value : throw new InvalidOperationException($"{node.ToJsonString()} is out of range");
    }

    /// <summary>As <see cref="FiniteDouble"/>, for a float: a number past a float's range (1e39) is malformed too.</summary>
    internal static float? FiniteFloat(JsonNode node)
    {
        if (node is null) return null;
        float value = (float)node;
        return float.IsFinite(value) ? value : throw new InvalidOperationException($"{node.ToJsonString()} is out of range");
    }

    // ---- whole numbers ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the node is a whole number that fits an int, written as 1 or as 1.0 (GDScript's JSON writes every number
    /// as a float). False for a missing node, a non-number, a fraction or a number out of range.
    /// </summary>
    internal static bool TryWholeNumber(JsonNode node, out int number)
    {
        number = 0;
        if (node is not JsonValue value) return false;
        if (value.TryGetValue(out number)) return true;
        if (!value.TryGetValue(out double d) || !double.IsFinite(d) || d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) return false;
        number = (int)d;
        return true;
    }

    /// <summary>The whole number <see cref="TryWholeNumber"/> reads, or <paramref name="fallback"/>.</summary>
    internal static int WholeNumberOr(JsonNode node, int fallback) => TryWholeNumber(node, out int number) ? number : fallback;

    /// <summary>
    /// A whole number field, written as 1 or as 1.0 (GDScript's JSON): null for a missing node; a
    /// <see cref="FormatException"/> for a non-number, a fraction or a number outside [<paramref name="min"/>, <paramref name="max"/>].
    /// </summary>
    internal static long? Whole(JsonNode node, long min, long max)
    {
        if (node == null) return null;
        if (node is JsonValue value)
        {
            // Parsed text answers for any number type; a node built in memory only for the type it holds.
            if (IntegerOf(value) is { } whole) { if (whole >= min && whole <= max) return whole; }
            else if (DoubleOf(value) is { } d && double.IsFinite(d) && d == Math.Floor(d) && d >= min && d <= max && Math.Abs(d) < 9.2233720368547758e18) return (long)d;
        }
        throw new FormatException($"{node.ToJsonString()} is not a whole number from {min} to {max}");
    }

    private static long? IntegerOf(JsonValue value)
    {
        if (value.TryGetValue(out long l)) return l;
        if (value.TryGetValue(out int i)) return i;
        if (value.TryGetValue(out uint u)) return u;
        if (value.TryGetValue(out ulong ul)) return ul <= long.MaxValue ? (long)ul : null;
        if (value.TryGetValue(out short s)) return s;
        if (value.TryGetValue(out ushort us)) return us;
        if (value.TryGetValue(out byte b)) return b;
        if (value.TryGetValue(out sbyte sb)) return sb;
        return null;
    }

    private static double? DoubleOf(JsonValue value)
    {
        if (value.TryGetValue(out double d)) return d;
        if (value.TryGetValue(out float f)) return f;
        if (value.TryGetValue(out decimal m)) return (double)m;
        if (value.TryGetValue(out ulong ul)) return ul;   // above long.MaxValue: out of every range Whole reads
        return null;
    }

    /// <summary><see cref="Whole"/> as an int.</summary>
    internal static int? Int(JsonNode node) => (int?)Whole(node, int.MinValue, int.MaxValue);

    /// <summary><see cref="Whole"/> as a long.</summary>
    internal static long? Long(JsonNode node) => Whole(node, long.MinValue, long.MaxValue);

    /// <summary>A whole number from 0 to <see cref="ulong.MaxValue"/>, as <see cref="Whole"/> reads one.</summary>
    internal static ulong? ULong(JsonNode node)
    {
        if (node is JsonValue value && value.TryGetValue(out ulong whole)) return whole;
        return (ulong?)Whole(node, 0, long.MaxValue);
    }

    /// <summary><see cref="Whole"/> as a uint.</summary>
    internal static uint? UInt(JsonNode node) => (uint?)Whole(node, uint.MinValue, uint.MaxValue);

    // ---- enums ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Lenient: the enum named by a string node (case-sensitive; numbers are taken as they are, defined or not), or
    /// <paramref name="fallback"/> for a missing node or an unknown name. A node that is not a string throws
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    internal static T EnumOr<T>(JsonNode node, T fallback) where T : struct, Enum
        => TryEnum(node, out T value) ? value : fallback;

    /// <summary>
    /// <see cref="EnumOr{T}"/> for an end reason, which also reads "ModeChanged", the name of
    /// <see cref="InputEndReason.ControlSchemeChanged"/> before 1.0.0-alpha.6 (recordings and profiler traces).
    /// </summary>
    internal static InputEndReason EndReasonOr(JsonNode node, InputEndReason fallback)
        => node is JsonValue value && value.TryGetValue(out string name) && name == "ModeChanged"
            ? InputEndReason.ControlSchemeChanged
            : EnumOr(node, fallback);

    /// <summary>Lenient, like <see cref="EnumOr{T}"/>: whether the string node names a value of <typeparamref name="T"/>.</summary>
    internal static bool TryEnum<T>(JsonNode node, out T value) where T : struct, Enum
        => Enum.TryParse((string)node, out value);

    /// <summary>
    /// Strict: the property <paramref name="name"/> must name a defined value (case-sensitive). A missing property is
    /// <paramref name="fallback"/>, or a <see cref="FormatException"/> without one; an unknown name is a <see cref="FormatException"/>.
    /// </summary>
    internal static T RequireEnum<T>(JsonObject json, string name, T? fallback = null) where T : struct, Enum
    {
        var text = (string)json[name];
        if (text == null)
        {
            if (fallback.HasValue) return fallback.Value;
            throw new FormatException($"missing {name}");
        }
        if (Enum.TryParse<T>(text, ignoreCase: false, out var value) && Enum.IsDefined(value)) return value;
        throw new FormatException($"unknown {name} '{text}'");
    }

    // ---- maps keyed by an integer ----------------------------------------------------------------------------------

    /// <summary>The map as an object: keys in invariant digits, enum values by name.</summary>
    internal static JsonObject EnumMap<T>(Dictionary<int, T> map) where T : struct, Enum
    {
        var node = new JsonObject();
        foreach (var pair in map) node[pair.Key.ToString(CultureInfo.InvariantCulture)] = pair.Value.ToString();
        return node;
    }

    /// <summary>Adds the entries of an object written by <see cref="EnumMap{T}"/>; keys that are not integers and unknown names are skipped.</summary>
    internal static void ReadEnumMap<T>(JsonNode node, Dictionary<int, T> into) where T : struct, Enum
    {
        if (node is not JsonObject map) return;
        foreach (var pair in map)
            if (int.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int key) && TryEnum(pair.Value, out T value))
                into[key] = value;
    }
}
