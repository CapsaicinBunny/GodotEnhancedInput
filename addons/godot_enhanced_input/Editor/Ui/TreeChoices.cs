#if TOOLS
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The search lists' rule for which rows can be picked: in a <see cref="Tree"/> of groups and headings, a row is a
/// choice when column 0 carries metadata of the list's own type (the input list stores a path, the modifier,
/// trigger and condition list an index). Enter picks the selected choice, or else the first one.
/// </summary>
internal static class TreeChoices
{
    /// <summary>Whether <paramref name="item"/> is a choice: its column 0 metadata is of type <paramref name="kind"/>.</summary>
    public static bool IsChoice(TreeItem item, Variant.Type kind) => item != null && item.GetMetadata(0).VariantType == kind;

    /// <summary>
    /// The first choice under <paramref name="item"/> in list order, depth first (a row comes before the rows under it),
    /// or null when there is none.
    /// </summary>
    public static TreeItem First(TreeItem item, Variant.Type kind)
    {
        for (var child = item?.GetFirstChild(); child != null; child = child.GetNext())
        {
            if (IsChoice(child, kind)) return child;
            var inside = First(child, kind);
            if (inside != null) return inside;
        }
        return null;
    }

    /// <summary>The tree's selected row when it is a choice, else its first choice (null when it has none).</summary>
    public static TreeItem SelectedOrFirst(Tree tree, Variant.Type kind)
    {
        var item = tree.GetSelected();
        return IsChoice(item, kind) ? item : First(tree.GetRoot(), kind);
    }
}
#endif
