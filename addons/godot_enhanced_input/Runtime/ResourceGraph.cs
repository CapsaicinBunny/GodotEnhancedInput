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
        // Walked with a stack of its own, not by recursion: a graph nested deeper than the thread's stack is answered too.
        var path = new List<T>();
        var onPath = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var done = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IEnumerator<T>>();
        done.Add(root);
        path.Add(root);
        onPath.Add(root);
        pending.Push(ChildrenOf(root));
        while (pending.Count > 0)
        {
            var children = pending.Peek();
            if (!children.MoveNext())
            {
                children.Dispose();
                pending.Pop();
                onPath.Remove(path[^1]);
                path.RemoveAt(path.Count - 1);
                continue;
            }
            var child = children.Current;
            if (child == null) continue;
            if (onPath.Contains(child))
            {
                path.Add(child);
                while (pending.Count > 0) pending.Pop().Dispose();
                return path;
            }
            if (!done.Add(child)) continue;   // shared, and already walked without a cycle
            path.Add(child);
            onPath.Add(child);
            pending.Push(ChildrenOf(child));
        }
        return null;

        IEnumerator<T> ChildrenOf(T node) => (childrenOf(node) ?? System.Array.Empty<T>()).GetEnumerator();
    }

    /// <summary>
    /// Whether some way down from <paramref name="root"/> passes more than <paramref name="max"/> nodes, not counting a
    /// way back into a node it is still inside (a cycle, which <see cref="FindCycle{T}"/> reports). The walk never goes
    /// deeper than <paramref name="max"/> + 1, so a structure too deep to walk is answered without overflowing the stack.
    /// </summary>
    public static bool ExceedsDepth<T>(T root, Func<T, IEnumerable<T>> childrenOf, int max) where T : class
    {
        if (root == null) return false;
        var onPath = new HashSet<T>(ReferenceEqualityComparer.Instance);
        var height = new Dictionary<T, int>(ReferenceEqualityComparer.Instance);   // nodes walked: how many nodes the deepest way down from each passes
        return Height(root) > max;

        int Height(T node)
        {
            if (height.TryGetValue(node, out int known)) return known;
            if (onPath.Count > max) return 1;   // already past the limit above: the answer is known
            onPath.Add(node);
            int deepest = 0;
            if (childrenOf(node) is { } children)
                foreach (var child in children)
                    if (child != null && !onPath.Contains(child))
                    {
                        deepest = Math.Max(deepest, Height(child));
                        if (onPath.Count + deepest > max) break;
                    }
            onPath.Remove(node);
            int result = deepest + 1;
            if (onPath.Count + result <= max) height[node] = result;   // exact only when not cut short
            return result;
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
