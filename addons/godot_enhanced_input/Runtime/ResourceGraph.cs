using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// Walks graphs of resources that hold others: conditions inside conditions, branches inside branch chains, a
/// composite's parts, sequences nested through Trigger steps. A resource can be shared, so one node may be met by
/// several ways; a cycle is a node met again while the walk is still inside it. Every check is by identity (reference),
/// never by value, and each graph supplies its own children.
/// </summary>
internal static class ResourceGraph
{
    /// <summary>
    /// The way from <paramref name="root"/> to the first node met again while still inside it: the root first and the
    /// repeated node last (so that node appears twice); null when nothing reachable holds itself, or the root is null.
    /// The walk is depth first, in the order <paramref name="childrenOf"/> lists each node's children (null children,
    /// and a null list, are skipped). A shared node already walked without finding a cycle is not walked again.
    /// </summary>
    public static List<T> FindCycle<T>(T root, Func<T, IEnumerable<T>> childrenOf) where T : class
    {
        if (root == null) return null;
        var path = new List<T>();
        var onPath = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var done = new HashSet<T>(ReferenceEqualityComparer.Instance);
        return Walk(root) ? path : null;

        bool Walk(T node)
        {
            if (onPath.Contains(node))
            {
                path.Add(node);
                return true;
            }
            if (!done.Add(node)) return false;   // shared, and already walked without a cycle
            path.Add(node);
            onPath.Add(node);
            if (childrenOf(node) is { } children)
                foreach (var child in children)
                    if (child != null && Walk(child)) return true;
            path.RemoveAt(path.Count - 1);
            onPath.Remove(node);
            return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="target"/> is <paramref name="root"/> or held by it at any depth (false when either is
    /// null). Safe on cycles: each node is walked once.
    /// </summary>
    public static bool Reaches<T>(T root, T target, Func<T, IEnumerable<T>> childrenOf) where T : class
    {
        if (root == null || target == null) return false;
        var seen = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<T>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (ReferenceEquals(node, target)) return true;
            if (!seen.Add(node) || childrenOf(node) is not { } children) continue;
            foreach (var child in children)
                if (child != null) pending.Push(child);
        }
        return false;
    }

    /// <summary>
    /// Whether putting <paramref name="child"/> inside <paramref name="parent"/> would make a cycle: the child is the
    /// parent or already holds it. False when either is null.
    /// </summary>
    public static bool WouldCycle<T>(T parent, T child, Func<T, IEnumerable<T>> childrenOf) where T : class
        => Reaches(child, parent, childrenOf);
}
