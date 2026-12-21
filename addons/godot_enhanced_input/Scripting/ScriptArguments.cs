using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The checks the generated script bindings make on arguments before forwarding them (tools/BindingGenerator). A script
/// passes an enum as a 64-bit int: one the enum's type cannot hold is refused with an error and the binding's neutral
/// value, instead of reaching the member as a different, truncated number. Which values of the type the member accepts
/// stays the member's own contract (it throws for one it refuses, and the binding reports that).
/// </summary>
internal static class ScriptArguments
{
    /// <summary>
    /// <paramref name="value"/> as a <typeparamref name="T"/> when the enum's underlying type can hold it; otherwise
    /// false, after reporting "[GodotEnhancedInput] method: …".
    /// </summary>
    internal static bool Enum<T>(long value, string method, string parameter, out T result) where T : struct, Enum
    {
        if (Fits(value, Underlying<T>.Code))
        {
            // The low bytes of the value are the enum's (no boxing; every platform Godot's .NET runs on is little-endian).
            result = BitConverter.IsLittleEndian ? System.Runtime.CompilerServices.Unsafe.As<long, T>(ref value) : (T)System.Enum.ToObject(typeof(T), value);
            return true;
        }
        GD.PushError($"[GodotEnhancedInput] {method}: {parameter} is {value}, which a {typeof(T).Name} cannot hold.");
        result = default;
        return false;
    }

    /// <summary>A list of C# values as an Array of their dictionaries (snapshots, trigger progress), in order.</summary>
    internal static Godot.Collections.Array ArrayOf<T>(System.Collections.Generic.IEnumerable<T> items, Func<T, Godot.Collections.Dictionary> convert)
    {
        var all = new Godot.Collections.Array();
        foreach (var item in items) all.AppendOwned(convert(item));   // each dictionary handed over (#169)
        return all;
    }

    private static class Underlying<T> where T : struct, Enum
    {
        public static readonly TypeCode Code = Type.GetTypeCode(System.Enum.GetUnderlyingType(typeof(T)));
    }

    private static bool Fits(long value, TypeCode underlying) => underlying switch
    {
        TypeCode.SByte => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        TypeCode.Byte => value is >= byte.MinValue and <= byte.MaxValue,
        TypeCode.Int16 => value is >= short.MinValue and <= short.MaxValue,
        TypeCode.UInt16 => value is >= ushort.MinValue and <= ushort.MaxValue,
        TypeCode.Int32 => value is >= int.MinValue and <= int.MaxValue,
        TypeCode.UInt32 => value is >= uint.MinValue and <= uint.MaxValue,
        TypeCode.UInt64 => value >= 0,
        _ => true,
    };
}
