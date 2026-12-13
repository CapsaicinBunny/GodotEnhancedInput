#if TOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Editing a list property the undoable way: change a copy, then set the copy. The copy keeps the list's element type: a
/// typed list is copied into a new list of its type, an untyped handle to a typed Godot array is duplicated.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class ArrayEdit
{
    /// <summary>A shallow copy of <paramref name="list"/> with <paramref name="change"/> made to it.</summary>
    public static Godot.Collections.Array<T> Edited<[MustBeVariant] T>(Godot.Collections.Array<T> list, Action<Godot.Collections.Array<T>> change)
    {
        var copy = new Godot.Collections.Array<T>(list);
        change(copy);
        return copy;
    }

    /// <summary>A shallow duplicate of <paramref name="list"/> with <paramref name="change"/> made to it.</summary>
    public static Godot.Collections.Array Edited(Godot.Collections.Array list, Action<Godot.Collections.Array> change)
    {
        var copy = list.Duplicate();
        change(copy);
        return copy;
    }

    /// <summary>A shallow copy of <paramref name="list"/> with <paramref name="item"/> added at the end.</summary>
    public static Godot.Collections.Array<T> Added<[MustBeVariant] T>(Godot.Collections.Array<T> list, T item)
        => Edited(list, copy => copy.Add(item));

    /// <summary>Swaps two items in place.</summary>
    public static void Swap(Godot.Collections.Array items, int a, int b) => (items[a], items[b]) = (items[b], items[a]);
}
#endif
