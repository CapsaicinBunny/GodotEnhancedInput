using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>The limit every <see cref="ReentryGuard{T}"/> shares.</summary>
internal static class ReentryGuard
{
    /// <summary>
    /// How deep resources of one type may nest while walked or evaluated (trigger groups in groups, branch modifiers in
    /// branches, macros in macros). Deeper counts as a cycle: that part is cut, the way a resource met inside itself is,
    /// rather than recursing until the stack overflows and the process ends.
    /// </summary>
    internal const int MaxDepth = 64;
}

/// <summary>
/// The resources of one type being walked or evaluated on this thread, innermost last, so that one met again inside
/// itself (a cycle) is refused instead of recursing forever. Entries match by reference: the same resource (and, when
/// given, the same <c>scope</c>, such as the action it is evaluated for) is a repeat; the same resource in two sibling
/// places is not, as it is left before the next is entered. Allocates nothing after first use on a thread.
/// </summary>
internal static class ReentryGuard<T> where T : class
{
    [ThreadStatic] private static List<(T Item, object Scope)> _active;

    /// <summary>
    /// Enters <paramref name="item"/> (for <paramref name="scope"/>); false, with nothing entered, when it is already
    /// being walked for it, or when <see cref="ReentryGuard.MaxDepth"/> are already entered. Pair a true answer with
    /// <see cref="Leave"/> in a finally.
    /// </summary>
    public static bool Enter(T item, object scope = null)
    {
        var active = _active ??= new List<(T, object)>();
        if (active.Count >= ReentryGuard.MaxDepth) return false;
        for (int i = 0; i < active.Count; i++)
            if (ReferenceEquals(active[i].Item, item) && ReferenceEquals(active[i].Scope, scope)) return false;
        active.Add((item, scope));
        return true;
    }

    /// <summary>Leaves the entry entered last.</summary>
    public static void Leave() => _active.RemoveAt(_active.Count - 1);
}

/// <summary>Helpers for warnings given once (a cycle met every tick warns the first time only).</summary>
internal static class WarnOnce
{
    /// <summary>
    /// True the first time it is asked with <paramref name="warned"/> (which it then sets): build and push the warning
    /// only then, so later ticks build no message.
    /// </summary>
    public static bool First(ref bool warned)
    {
        if (warned) return false;
        warned = true;
        return true;
    }
}
