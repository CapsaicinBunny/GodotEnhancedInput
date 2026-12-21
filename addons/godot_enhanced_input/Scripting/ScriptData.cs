using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// How the builders of the collections scripts get (#169) put values in: every <see cref="Variant"/> made for a key or a
/// value is released here, on the calling thread, as soon as the collection holds its own reference, and a nested
/// collection the builder made is handed over: its C# wrapper is released once the outer collection holds it. Left to
/// themselves, an untyped indexer or <c>Add</c> makes an implicit <see cref="Variant"/> that only the .NET finalizer
/// releases, on its own thread, where the release of an object only C# holds swaps its GC handle while the engine
/// thread uses it.
/// <para>
/// Only what the builder made is released: a value passed in (a device, an action, a resource, a list the game owns)
/// keeps every reference it had; the collection takes one of its own. The binding generator's SB059 check keeps the
/// builders on these methods (tools/BindingGenerator/README.md).
/// </para>
/// </summary>
internal static class ScriptData
{
    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/>, a value the caller keeps (an object, a number, a string).</summary>
    public static Godot.Collections.Dictionary Put<[MustBeVariant] T>(this Godot.Collections.Dictionary data, string key, T value)
    {
        using var k = Variant.From(key);
        using var v = Variant.From(value);
        data[k] = v;
        return data;
    }

    /// <summary>Sets <paramref name="key"/> to a dictionary the builder made: its C# wrapper is released once <paramref name="data"/> holds it.</summary>
    public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary data, string key, Godot.Collections.Dictionary value)
    {
        try { return data.Put(key, value); }
        finally { value?.Dispose(); }
    }

    /// <summary>Sets <paramref name="key"/> to an array the builder made: its C# wrapper is released once <paramref name="data"/> holds it.</summary>
    public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary data, string key, Godot.Collections.Array value)
    {
        try { return data.Put(key, value); }
        finally { value?.Dispose(); }
    }

    /// <summary>Sets <paramref name="key"/> to a typed array the builder made: its C# wrapper is released once <paramref name="data"/> holds it.</summary>
    public static Godot.Collections.Dictionary PutOwned<[MustBeVariant] T>(this Godot.Collections.Dictionary data, string key, Godot.Collections.Array<T> value)
        => data.PutOwned(key, (Godot.Collections.Array)value);

    /// <summary>Sets <paramref name="key"/> to a <see cref="Variant"/> the builder made (or was handed to own): released once <paramref name="data"/> holds its value.</summary>
    public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary data, string key, Variant value)
    {
        try
        {
            using var k = Variant.From(key);
            data[k] = value;
            return data;
        }
        finally { value.Dispose(); }
    }

    /// <summary>Appends <paramref name="value"/>, a value the caller keeps.</summary>
    public static Godot.Collections.Array Append<[MustBeVariant] T>(this Godot.Collections.Array list, T value)
    {
        using var v = Variant.From(value);
        list.Add(v);
        return list;
    }

    /// <summary>Appends a dictionary the builder made: its C# wrapper is released once <paramref name="list"/> holds it.</summary>
    public static Godot.Collections.Array AppendOwned(this Godot.Collections.Array list, Godot.Collections.Dictionary value)
    {
        try { return list.Append(value); }
        finally { value?.Dispose(); }
    }

    /// <summary>Appends a dictionary the builder made to a typed array: its C# wrapper is released once <paramref name="list"/> holds it.</summary>
    public static Godot.Collections.Array<Godot.Collections.Dictionary> AppendOwned(this Godot.Collections.Array<Godot.Collections.Dictionary> list, Godot.Collections.Dictionary value)
    {
        // The typed Add releases the variant it makes; the dictionary's own wrapper is the builder's to release.
        try { list.Add(value); return list; }
        finally { value?.Dispose(); }
    }
}
