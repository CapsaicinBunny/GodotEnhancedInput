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

    /// <summary>
    /// How many resources (of any of those types) one evaluation may enter in all, between <see cref="BeginWork"/> and
    /// <see cref="EndWork"/>: a binding's modifiers and triggers, or an action's. A graph that reaches one resource by
    /// many ways (a group holding the next group twice, a branch with the next branch in Then and Else) or macros
    /// nested in macros can take exponential time without ever passing <see cref="MaxDepth"/>; past this budget the
    /// rest of the evaluation is refused as too deep is, so a tick stays bounded. The largest legitimate graph measured
    /// (5,461 distinct groups) entered about 5,500.
    /// </summary>
    internal const int MaxEntries = 16_384;

    [ThreadStatic] private static int _depth;
    [ThreadStatic] private static int _refusals;
    [ThreadStatic] private static int _entries;
    [ThreadStatic] private static bool _overBudget;
    [ThreadStatic] private static bool _working;
    [ThreadStatic] private static int _windowRefusals;   // _refusals when the evaluation under way began
    [ThreadStatic] private static bool _stage;            // the last refusal was for a stage's failure (StageGuard)

    /// <summary>How many resources are entered on this thread.</summary>
    internal static int Depth => _depth;

    /// <summary>Whether a further <see cref="ReentryGuard{T}.Enter"/> is refused for depth or for the work budget (not a cycle).</summary>
    internal static bool AtLimit => _depth >= MaxDepth || OverBudget;

    // Entries are counted only inside an evaluation or a priming walk (BeginWork): other walks (a description) count nothing.
    private static bool OverBudget => _working && _entries >= MaxEntries;

    /// <summary>
    /// Counts refusals for depth or for the work budget on this thread: compare before and after an evaluation to see
    /// one.
    /// </summary>
    internal static int DepthRefusals => _refusals;

    /// <summary>Whether an evaluation's work budget is open on this thread (between <see cref="BeginWork"/> and <see cref="EndWork"/>).</summary>
    internal static bool InWork => _working;

    /// <summary>Whether the last refusal on this thread was for the work budget (<see cref="MaxEntries"/>) rather than depth.</summary>
    internal static bool LastRefusalWasWork => _overBudget;

    /// <summary>Whether the last refusal on this thread was for a stage that failed (<see cref="StageGuard"/>), not for depth or work.</summary>
    internal static bool LastRefusalWasStage => _stage;

    /// <summary>
    /// Whether the evaluation under way (since its <see cref="BeginWork"/>) was refused already: its later stages are
    /// not run, as their result would be dropped.
    /// </summary>
    internal static bool RefusedInWork => _working && _refusals != _windowRefusals;

    /// <summary>The evaluation an inner one interrupts, kept by <see cref="BeginWork"/> for <see cref="EndWork"/>.</summary>
    internal readonly struct Work
    {
        internal readonly int Entries;      // its count so far (−1: none was under way)
        internal readonly int Refusals;     // the refusal count when it began

        internal Work(int entries, int refusals)
        {
            Entries = entries;
            Refusals = refusals;
        }
    }

    /// <summary>
    /// Starts counting one evaluation's entries against <see cref="MaxEntries"/>; returns the evaluation it interrupts (an
    /// action another action's stage reads while it is evaluated), for <see cref="EndWork"/>.
    /// </summary>
    internal static Work BeginWork()
    {
        var outer = new Work(_working ? _entries : -1, _windowRefusals);
        _working = true;
        _entries = 0;
        _windowRefusals = _refusals;
        return outer;
    }

    /// <summary>Ends what <see cref="BeginWork"/> started: the interrupted evaluation goes on counting where it was.</summary>
    internal static void EndWork(Work outer)
    {
        _working = outer.Entries >= 0;
        _entries = outer.Entries >= 0 ? outer.Entries : 0;
        _windowRefusals = outer.Refusals;
    }

    /// <summary>Counts a refusal for a stage that failed (see <see cref="StageGuard"/>).</summary>
    internal static void RefuseStage()
    {
        _refusals++;
        _overBudget = false;
        _stage = true;
    }

    /// <summary>
    /// Puts the refusal count back to <paramref name="refusals"/> (taken before): an action evaluated in the middle of
    /// another's evaluation (one of its stages reads it) is an evaluation of its own, so its refusals are not the reading
    /// binding's — that one reads the refused action as giving nothing.
    /// </summary>
    internal static void RestoreRefusals(int refusals) => _refusals = refusals;

    /// <summary>
    /// Closes a work budget left open on this thread when nothing is entered (an exception out of a custom stage skipped
    /// its <see cref="EndWork"/>), so walks outside evaluations are not counted against it. Called as a tick starts;
    /// inside an entered resource it does nothing.
    /// </summary>
    internal static void ResetWorkOutside()
    {
        if (_depth != 0) return;
        _working = false;
        _entries = 0;
    }

    internal static bool TryDeeper()
    {
        if (_depth >= MaxDepth || OverBudget)
        {
            _overBudget = _depth < MaxDepth;
            _stage = false;
            _refusals++;
            return false;
        }
        _depth++;
        _entries++;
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
