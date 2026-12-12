using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Emptying a container before it is filled again, in the ways the editor and diagnostics screens need.</summary>
[ExcludeFromCodeCoverage]
internal static class NodeExtensions
{
    /// <summary>Queues every child for freeing. They stay children (and count) until the end of the frame.</summary>
    public static void QueueFreeChildren(this Node node)
    {
        foreach (var child in node.GetChildren()) child.QueueFree();
    }

    /// <summary>
    /// Takes every child out at once, so the node is empty straight away. Not <paramref name="immediate"/>: each is
    /// queued for freeing, first to last. <paramref name="immediate"/>: each is freed now, last to first, by index (no
    /// Godot array is left for the finalizer, which matters across editor reloads).
    /// </summary>
    public static void ClearChildren(this Node node, bool immediate)
    {
        if (!immediate)
        {
            foreach (var child in node.GetChildren())
            {
                node.RemoveChild(child);
                child.QueueFree();
            }
            return;
        }
        for (int i = node.GetChildCount() - 1; i >= 0; i--)
        {
            var child = node.GetChild(i);
            node.RemoveChild(child);
            child.Free();
        }
    }
}
