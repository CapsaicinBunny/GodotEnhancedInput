#if TOOLS
using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The search lists' shared parts (the input list and the modifier, trigger and condition list). Which rows can be
/// picked: in a <see cref="Tree"/> of groups and headings, a row is a choice when column 0 carries metadata of the
/// list's own type (the input list stores a path, the modifier, trigger and condition list an index). Enter picks the
/// selected choice, or else the first one. Also the list itself, Down from the search into it, and where the popup
/// opens.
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

    /// <summary>
    /// A search list: two columns that clip their text, no root, whole rows selected. Activating a row (Enter, a
    /// double-click) or a left click on it hands it to <paramref name="pick"/>.
    /// </summary>
    public static Tree List(Action<TreeItem> pick)
    {
        var tree = new Tree
        {
            Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        tree.SetColumnClipContent(0, true);
        tree.SetColumnClipContent(1, true);
        tree.ItemActivated += () => pick(tree.GetSelected());
        tree.ItemMouseSelected += (_, button) =>
        {
            if ((MouseButton)(int)button == MouseButton.Left) pick(tree.GetSelected());
        };
        return tree;
    }

    /// <summary>
    /// Down in a list's search field moves the focus to the list, selecting its first choice when nothing is selected.
    /// </summary>
    public static void MoveDownToList(InputEvent @event, LineEdit search, Tree tree, Variant.Type kind)
    {
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Down }) return;
        tree.GrabFocus();
        if (tree.GetSelected() == null) First(tree.GetRoot(), kind)?.Select(0);
        search.AcceptEvent();
    }

    /// <summary>
    /// Opens <paramref name="popup"/> at <paramref name="size"/> <paramref name="gap"/> pixels under an anchor whose
    /// top-left is <paramref name="top"/> on the screen and which is <paramref name="anchorHeight"/> tall. A popup in
    /// its own window is kept on the screen <paramref name="window"/> is on: moved left when it would run off the right
    /// edge, and above the anchor when there is no room below.
    /// </summary>
    public static void PopupBelow(Window popup, Vector2I top, int anchorHeight, Vector2I size, Window window, int gap)
    {
        var at = top + new Vector2I(0, anchorHeight + gap);
        if (!popup.IsEmbedded())
        {
            var screen = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
            at.X = Math.Clamp(at.X, screen.Position.X, Math.Max(screen.Position.X, screen.End.X - size.X));
            if (at.Y + size.Y > screen.End.Y) at.Y = Math.Max(screen.Position.Y, top.Y - size.Y - gap);
        }
        popup.Popup(new Rect2I(at, size));
    }
}
#endif
