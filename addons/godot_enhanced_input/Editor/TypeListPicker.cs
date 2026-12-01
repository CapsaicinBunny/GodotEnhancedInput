#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The list that adds a modifier, trigger or condition: a search (by name, by what it does: "drift", "double tap",
/// "gamepad") and a category filter, grouped by category (<see cref="StackEntryInfo"/>) with a line on each. Click or
/// Enter picks one. The dock's Add modifier and Add trigger and the Inspector's condition slots and lists use it.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class TypeListPicker : PopupPanel
{
    private readonly DockUi _ui;
    private readonly Label _title;
    private readonly LineEdit _search;
    private readonly OptionButton _filter;
    private readonly Tree _tree;
    private IReadOnlyList<Type> _types = Array.Empty<Type>();
    private IReadOnlyList<string> _categories = Array.Empty<string>();
    private Color _colour;
    private Action<Type> _picked;
    private Func<Type, string> _categoryOf = StackEntryInfo.CategoryOf;

    /// <summary>A picker coloured from the editor theme.</summary>
    public TypeListPicker() : this(new DockUi(EditorInterface.Singleton?.GetEditorTheme())) { }

    internal TypeListPicker(DockUi ui)
    {
        _ui = ui;
        Name = "TypeListPicker";
        var box = _ui.Column(6);
        _title = _ui.MutedLabel(string.Empty, wrap: true);
        _title.CustomMinimumSize = new Vector2(_ui.Px(360), 0);   // a width to wrap against before the first layout
        box.AddChild(_title);
        var head = _ui.Row(6);
        _search = new LineEdit
        {
            PlaceholderText = "Search names, or what it does", ClearButtonEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            RightIcon = EditorInterface.Singleton?.GetEditorTheme()?.GetIcon("Search", "EditorIcons"),
        };
        _search.TextChanged += _ => Fill();
        _search.TextSubmitted += _ => PickSelectedOrFirst();
        _search.GuiInput += @event =>
        {
            if (@event is not InputEventKey { Pressed: true, Keycode: Key.Down }) return;
            _tree.GrabFocus();
            if (_tree.GetSelected() == null) FirstChoice(_tree.GetRoot())?.Select(0);
            _search.AcceptEvent();
        };
        head.AddChild(_search);
        _filter = new OptionButton { FitToLongestItem = false, TooltipText = "Show one category" };
        _filter.ItemSelected += _ => Fill();
        head.AddChild(_filter);
        box.AddChild(head);
        _tree = new Tree
        {
            Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        // Names keep their width (the longest is about 16 letters); the line takes the rest.
        _tree.SetColumnExpand(0, false);
        _tree.SetColumnCustomMinimumWidth(0, _ui.Px(170));
        _tree.SetColumnClipContent(0, true);
        _tree.SetColumnClipContent(1, true);
        _tree.ItemActivated += () => Pick(_tree.GetSelected());
        _tree.ItemMouseSelected += (_, button) =>
        {
            if ((MouseButton)(int)button == MouseButton.Left) Pick(_tree.GetSelected());
        };
        box.AddChild(_tree);
        box.AddChild(_ui.MutedLabel("Click or Enter picks  ·  ↓ moves from the search to the list  ·  Esc closes", small: true));
        AddChild(box);
    }

    /// <summary>Opens below <paramref name="anchor"/> with <paramref name="types"/> grouped by <paramref name="categories"/>.</summary>
    public void Open(Control anchor, string title, IReadOnlyList<Type> types, IReadOnlyList<string> categories, Color colour, Action<Type> picked,
        Func<Type, string> categoryOf = null)
    {
        _categoryOf = categoryOf ?? StackEntryInfo.CategoryOf;
        _types = types;
        _categories = categories;
        _colour = colour;
        _picked = picked;
        _title.Text = title;

        FillFilter();

        var top = (Vector2I)anchor.GetScreenPosition();
        ShowAt(top, (int)anchor.Size.Y, Math.Max(_ui.Px(560), (int)anchor.Size.X), anchor.GetWindow());
    }

    /// <summary>Opens at a point on the screen (where the mouse was), as <see cref="Open"/> does below a control.</summary>
    public void OpenAt(Vector2 screenPosition, Window window, string title, IReadOnlyList<Type> types, IReadOnlyList<string> categories, Color colour, Action<Type> picked,
        Func<Type, string> categoryOf = null)
    {
        _categoryOf = categoryOf ?? StackEntryInfo.CategoryOf;
        _types = types;
        _categories = categories;
        _colour = colour;
        _picked = picked;
        _title.Text = title;
        FillFilter();
        ShowAt((Vector2I)screenPosition, 0, _ui.Px(560), window);
    }

    private void ShowAt(Vector2I top, int anchorHeight, int width, Window window)
    {
        var size = new Vector2I(width, _ui.Px(440));
        var at = top + new Vector2I(0, anchorHeight + _ui.Px(2));
        if (!IsEmbedded())
        {
            var screen = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
            at.X = Math.Clamp(at.X, screen.Position.X, Math.Max(screen.Position.X, screen.End.X - size.X));
            if (at.Y + size.Y > screen.End.Y) at.Y = Math.Max(screen.Position.Y, top.Y - size.Y - _ui.Px(2));
        }
        Popup(new Rect2I(at, size));
        _search.GrabFocus();
    }

    private void FillFilter()
    {
        // Every category that has something here, in their order.
        _filter.Clear();
        _filter.AddItem($"All ({_types.Count})");
        foreach (var category in _categories)
        {
            int count = _types.Count(t => _categoryOf(t) == category);
            if (count == 0) continue;
            _filter.AddItem($"{category} ({count})");
            _filter.SetItemMetadata(_filter.ItemCount - 1, category);
        }
        _filter.Selected = 0;
        _search.Text = string.Empty;
        Fill();
    }

    private void Fill()
    {
        _tree.Clear();
        var root = _tree.CreateItem();
        string search = _search.Text;
        string only = _filter.Selected > 0 ? _filter.GetItemMetadata(_filter.Selected).AsString() : null;
        foreach (var category in _categories)
        {
            if (only != null && category != only) continue;
            TreeItem group = null;
            for (int i = 0; i < _types.Count; i++)
            {
                var type = _types[i];
                if (_categoryOf(type) != category || !StackEntryInfo.Matches(type, search)) continue;
                if (group == null)
                {
                    group = _tree.CreateItem(root);
                    group.SetText(0, category);
                    group.SetExpandRight(0, true);   // across both columns
                    group.SetCustomColor(0, _colour);
                    if (_ui.BoldFont != null) group.SetCustomFont(0, _ui.BoldFont);
                    group.SetSelectable(1, false);
                }
                string name = BindingEditing.ShortName(type);
                string summary = StackEntryInfo.SummaryOf(type);
                var item = _tree.CreateItem(group);
                item.SetText(0, name);
                item.SetText(1, summary.Length > 0 ? summary : type.FullName);
                item.SetCustomColor(1, _ui.Muted);
                item.SetMetadata(0, i);
                string tip = summary.Length > 0 ? $"{name}: {summary}" : type.FullName;
                item.SetTooltipText(0, tip);
                item.SetTooltipText(1, tip);
            }
        }
        if (root.GetChildCount() == 0)
        {
            var nothing = _tree.CreateItem(root);
            nothing.SetText(0, only == null ? "Nothing matches." : "Nothing matches in this category.");
            nothing.SetCustomColor(0, _ui.Muted);
            nothing.SetSelectable(0, false);
            nothing.SetSelectable(1, false);
            return;
        }
        // While searching, Enter picks the first match.
        if (!string.IsNullOrWhiteSpace(search)) FirstChoice(root)?.Select(0);
    }

    private void PickSelectedOrFirst()
    {
        var item = _tree.GetSelected();
        if (!IsChoice(item)) item = FirstChoice(_tree.GetRoot());
        Pick(item);
    }

    /// <summary>A choice picks it; a category opens or folds.</summary>
    private void Pick(TreeItem item)
    {
        if (item == null) return;
        if (!IsChoice(item))
        {
            if (item.GetChildCount() > 0) item.Collapsed = !item.Collapsed;
            return;
        }
        Hide();
        _picked?.Invoke(_types[item.GetMetadata(0).AsInt32()]);
    }

    private static bool IsChoice(TreeItem item) => item != null && item.GetMetadata(0).VariantType == Variant.Type.Int;

    private static TreeItem FirstChoice(TreeItem item)
    {
        for (var child = item?.GetFirstChild(); child != null; child = child.GetNext())
        {
            if (IsChoice(child)) return child;
            var inside = FirstChoice(child);
            if (inside != null) return inside;
        }
        return null;
    }
}
#endif
