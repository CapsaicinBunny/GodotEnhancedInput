using Godot;
using Godot.Collections;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// Calls a generated script form the way GDScript does: by its Godot name, through the method Godot registered, so the
/// result crosses the same marshalling a script's call does. The forms that return a Godot collection are GDScript's
/// alone (#169): written private, they are reachable from C# only like this. The collection returned is the test's own
/// wrapper of the value Godot handed back; the plugin's wrapper is released by ScriptCollectionRelease.
/// </summary>
internal static class ScriptCalls
{
    /// <summary>A form returning a Dictionary, or null where it returned null.</summary>
    public static Dictionary ScriptDictionary(this GodotObject target, StringName method, params Variant[] args)
    {
        using var result = target.Call(method, args);
        return result.VariantType == Variant.Type.Nil ? null : result.AsGodotDictionary();
    }

    /// <summary>A form returning a typed Array (Array[T] in GDScript).</summary>
    public static Array<T> ScriptArray<[MustBeVariant] T>(this GodotObject target, StringName method, params Variant[] args)
    {
        using var result = target.Call(method, args);
        return result.AsGodotArray<T>();
    }
}
