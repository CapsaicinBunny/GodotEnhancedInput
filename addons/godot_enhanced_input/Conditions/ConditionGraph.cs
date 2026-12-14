using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// Conditions that hold other conditions (All of, Any of, Not) form a graph of resources. A resource can be shared, so
/// the same condition may appear in several places; but a condition that holds itself, directly or through others
/// (A holds B, B holds A), is a cycle. These helpers find cycles by reference: the validator reports them, the editor
/// refuses to make them, and asking, describing or listing a cyclic condition stops at the repeat instead of recursing
/// forever.
/// </summary>
public static class ConditionGraph
{
    /// <summary>
    /// A cycle reachable from <paramref name="root"/>, as the conditions along it with the repeated one first and last;
    /// null when there is none.
    /// </summary>
    public static List<InputCondition> FindCycle(InputCondition root)
    {
        // The walk gives the way from the root; the cycle is the part from the repeated condition's first visit on.
        var path = ResourceGraph.FindCycle(root, ChildrenOf);
        if (path == null) return null;
        var repeated = path[^1];
        int start = path.FindIndex(node => ReferenceEquals(node, repeated));
        return path.GetRange(start, path.Count - start);
    }

    /// <summary>Whether conditions nest inside <paramref name="root"/> more than <see cref="ConditionGuard.MaxDepth"/> deep (never asked whole).</summary>
    internal static bool NestsTooDeep(InputCondition root) => ResourceGraph.ExceedsDepth(root, ChildrenOf, ConditionGuard.MaxDepth);

    /// <summary>Whether <paramref name="target"/> is <paramref name="root"/> or held by it, at any depth (safe on cycles).</summary>
    public static bool Contains(InputCondition root, InputCondition target) => ResourceGraph.Reaches(root, target, ChildrenOf);

    /// <summary>Whether putting <paramref name="child"/> inside <paramref name="parent"/> would make a cycle.</summary>
    public static bool WouldCycle(InputCondition parent, InputCondition child) => ResourceGraph.WouldCycle(parent, child, ChildrenOf);

    /// <summary>A cycle in words: "All of → Not → All of".</summary>
    public static string Describe(List<InputCondition> cycle)
    {
        var names = new List<string>();
        foreach (var c in cycle) names.Add(string.IsNullOrEmpty(c.ResourceName) ? Friendly(c.GetType().Name) : c.ResourceName);
        return string.Join(" → ", names);
    }

    private static string Friendly(string typeName) => typeName.EndsWith("Condition", StringComparison.Ordinal) ? typeName[..^"Condition".Length] : typeName;

    // The conditions a condition holds directly, in its own order.
    private static List<InputCondition> ChildrenOf(InputCondition condition)
    {
        var children = new List<InputCondition>();
        condition.CollectConditions(children);
        return children;
    }
}

/// <summary>
/// Stops a walk through conditions from entering the same condition again while it is still inside it, for the same
/// question: the same user and action when asking, the same list when collecting actions. It is a stack of what is
/// being walked, by reference, so it allocates nothing after first use. A shared condition asked again for another
/// action (a rule reading another action whose trigger shares it) is not a repeat: the user orders actions itself.
/// </summary>
internal static class ConditionGuard
{
    /// <summary>How deep conditions may nest (a deeper walk is treated as a cycle).</summary>
    public const int MaxDepth = 64;

    /// <summary>The question "does it read other actions" (its key).</summary>
    public static readonly object Reads = new();

    /// <summary>The question "describe it" (its key).</summary>
    public static readonly object Describing = new();

    [ThreadStatic] private static object[] _nodes;
    [ThreadStatic] private static object[] _first;
    [ThreadStatic] private static object[] _second;
    [ThreadStatic] private static bool[] _reentered;
    [ThreadStatic] private static int _depth;

    /// <summary>Enters <paramref name="node"/> for a question; false (and nothing entered) when it is already being walked for it.</summary>
    public static bool Enter(object node, object first, object second = null)
    {
        _nodes ??= new object[MaxDepth];
        _first ??= new object[MaxDepth];
        _second ??= new object[MaxDepth];
        _reentered ??= new bool[MaxDepth];
        if (_depth >= MaxDepth)
        {
            if (_depth > 0) _reentered[0] = true;   // too deep: the whole ask fails
            return false;
        }
        for (int i = 0; i < _depth; i++)
            if (ReferenceEquals(_nodes[i], node) && ReferenceEquals(_first[i], first) && ReferenceEquals(_second[i], second))
            {
                _reentered[i] = true;   // that condition is inside itself: it answers false when it leaves
                return false;
            }
        _reentered[_depth] = false;
        _nodes[_depth] = node;
        _first[_depth] = first;
        _second[_depth] = second;
        _depth++;
        return true;
    }

    /// <summary>
    /// Leaves the condition entered last; true when it was entered again from inside itself (it is part of a cycle, so
    /// its answer, whatever the parts said, is false: a Not around the repeat must not turn the cycle into true).
    /// </summary>
    public static bool Exit()
    {
        _depth--;
        _nodes[_depth] = _first[_depth] = _second[_depth] = null;
        bool reentered = _reentered[_depth];
        _reentered[_depth] = false;
        return reentered;
    }
}
