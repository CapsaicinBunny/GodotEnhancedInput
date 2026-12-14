using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>The depth every <see cref="ReentryGuard{T}"/> shares.</summary>
internal static class ReentryGuard
{
    /// <summary>
    /// How deep resources may nest while walked or evaluated on one thread, all types together (trigger groups in
    /// groups, branch modifiers in branches, macros in macros, and any mix): deeper is refused, rather than recursing
    /// until the stack overflows and the process ends. A refusal for depth is told apart from a cycle
    /// (<see cref="AtLimit"/>, <see cref="DepthRefusals"/>): a player gives nothing from a binding whose evaluation was
    /// cut there, as its graph was not evaluated whole.
    /// </summary>
    internal const int MaxDepth = 64;

    [ThreadStatic] private static int _depth;
    [ThreadStatic] private static int _refusals;

    /// <summary>How many resources are entered on this thread.</summary>
    internal static int Depth => _depth;

    /// <summary>Whether a further <see cref="ReentryGuard{T}.Enter"/> is refused for depth.</summary>
    internal static bool AtLimit => _depth >= MaxDepth;

    /// <summary>Counts refusals for depth on this thread: compare before and after an evaluation to see one.</summary>
    internal static int DepthRefusals => _refusals;

    internal static bool TryDeeper()
    {
        if (_depth >= MaxDepth)
        {
            _refusals++;
            return false;
        }
        _depth++;
        return true;
    }

    internal static void Shallower() => _depth--;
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
    /// being walked for it (a cycle), or when <see cref="ReentryGuard.MaxDepth"/> resources of any type are already
    /// entered on this thread (too deep: <see cref="ReentryGuard.AtLimit"/>). Pair a true answer with <see cref="Leave"/>
    /// in a finally.
    /// </summary>
    public static bool Enter(T item, object scope = null)
    {
        var active = _active ??= new List<(T, object)>();
        for (int i = 0; i < active.Count; i++)
            if (ReferenceEquals(active[i].Item, item) && ReferenceEquals(active[i].Scope, scope)) return false;
        if (!ReentryGuard.TryDeeper()) return false;
        active.Add((item, scope));
        return true;
    }

    /// <summary>Leaves the entry entered last.</summary>
    public static void Leave()
    {
        _active.RemoveAt(_active.Count - 1);
        ReentryGuard.Shallower();
    }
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
