#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// <b>Add modifier</b> and <b>Add trigger</b>: a list like the input list, with a search (by name, by what it does:
/// "drift", "double tap") and a category filter, grouped by category (<see cref="StackEntryInfo"/>) with a line on
/// each. Modifiers are those that work on the action's control type. Click or Enter adds one.
/// </summary>
public partial class EnhancedInputDock
{
    private PopupPanel _stackPicker;
    private Label _stackTitle;
    private LineEdit _stackSearch;
    private OptionButton _stackFilter;
    private Tree _stackTree;
    private bool _stackModifiers;
    private List<Type> _stackTypes = new();

    private Button BuildStackAddButton(bool modifiers)
    {
        Button button = null;
        button = _ui.Button(modifiers ? "Add modifier" : "Add trigger", () => OpenStackPicker(modifiers, button), "Add",
            modifiers ? "Add a modifier: search by name or by what it does, or filter by category." : "Add a trigger: search by name or by what it does, or filter by category.");
        button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        return button;
    }

    private void EnsureStackPicker()
    {
        if (_stackPicker != null) return;
        _stackPicker = new PopupPanel { Name = "StackPicker" };
        var box = _ui.Column(6);
        _stackTitle = _ui.MutedLabel(string.Empty, wrap: true);
        _stackTitle.CustomMinimumSize = new Vector2(_ui.Px(360), 0);   // a width to wrap against before the first layout
        box.AddChild(_stackTitle);
        var head = _ui.Row(6);
        _stackSearch = new LineEdit
        {
            PlaceholderText = "Search names, or what it does", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            RightIcon = Icon("Search"),
        };
        _stackSearch.TextChanged += _ => FillStackPicker();
        _stackSearch.TextSubmitted += _ => AddSelectedOrFirst();
        _stackSearch.GuiInput += @event =>
        {
            if (@event is not InputEventKey { Pressed: true, Keycode: Key.Down }) return;
            _stackTree.GrabFocus();
            if (_stackTree.GetSelected() == null) FirstChoice(_stackTree.GetRoot())?.Select(0);
            _stackSearch.AcceptEvent();
        };
        head.AddChild(_stackSearch);
        _stackFilter = new OptionButton { FitToLongestItem = false, TooltipText = "Show one category" };
        _stackFilter.ItemSelected += _ => FillStackPicker();
        head.AddChild(_stackFilter);
        box.AddChild(head);
        _stackTree = new Tree
        {
            Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        // Names keep their width (the longest is about 16 letters); the line takes the rest.
        _stackTree.SetColumnExpand(0, false);
        _stackTree.SetColumnCustomMinimumWidth(0, _ui.Px(170));
        _stackTree.SetColumnClipContent(0, true);
        _stackTree.SetColumnClipContent(1, true);
        _stackTree.ItemActivated += () => AddStackChoice(_stackTree.GetSelected());
        _stackTree.ItemMouseSelected += (_, button) =>
        {
            if ((MouseButton)(int)button == MouseButton.Left) AddStackChoice(_stackTree.GetSelected());
        };
        box.AddChild(_stackTree);
        box.AddChild(_ui.MutedLabel("Click or Enter adds  ·  ↓ moves from the search to the list  ·  Esc closes", small: true));
        _stackPicker.AddChild(box);
        AddChild(_stackPicker);
    }

    private void OpenStackPicker(bool modifiers, Control anchor)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        EnsureStackPicker();
        _stackModifiers = modifiers;
        var kind = binding.Action?.ValueKind ?? ActionValueKind.Digital;
        _stackTypes = modifiers ? BindingEditing.ModifierTypesFor(kind) : BindingEditing.TriggerTypes.ToList();
        string action = binding.Action?.Name ?? "this mapping";
        _stackTitle.Text = modifiers
            ? $"Add a modifier to {action}'s mapping: the ones that work on {kind}, in the order they run (it goes last)."
            : $"Add a trigger to {action}'s mapping: when it fires.";

        // Every category that has something here, in their order.
        var order = modifiers ? StackEntryInfo.ModifierCategories : StackEntryInfo.TriggerCategories;
        _stackFilter.Clear();
        _stackFilter.AddItem($"All ({_stackTypes.Count})");
        foreach (var category in order)
        {
            int count = _stackTypes.Count(t => StackEntryInfo.CategoryOf(t) == category);
            if (count == 0) continue;
            _stackFilter.AddItem($"{category} ({count})");
            _stackFilter.SetItemMetadata(_stackFilter.ItemCount - 1, category);
        }
        _stackFilter.Selected = 0;
        _stackSearch.Text = string.Empty;
        FillStackPicker();

        var size = new Vector2I(Math.Max(_ui.Px(560), (int)anchor.Size.X), _ui.Px(440));
        var top = (Vector2I)anchor.GetScreenPosition();
        var at = top + new Vector2I(0, (int)anchor.Size.Y + _ui.Px(2));
        if (!_stackPicker.IsEmbedded())
        {
            var screen = DisplayServer.ScreenGetUsableRect(GetWindow().CurrentScreen);
            at.X = Math.Clamp(at.X, screen.Position.X, Math.Max(screen.Position.X, screen.End.X - size.X));
            if (at.Y + size.Y > screen.End.Y) at.Y = Math.Max(screen.Position.Y, top.Y - size.Y - _ui.Px(2));
        }
        _stackPicker.Popup(new Rect2I(at, size));
        _stackSearch.GrabFocus();
    }

    private void FillStackPicker()
    {
        _stackTree.Clear();
        var root = _stackTree.CreateItem();
        string search = _stackSearch.Text;
        bool searching = !string.IsNullOrWhiteSpace(search);
        string only = _stackFilter.Selected > 0 ? _stackFilter.GetItemMetadata(_stackFilter.Selected).AsString() : null;
        var colour = _stackModifiers ? _ui.Modifier : _ui.Trigger;
        var order = _stackModifiers ? StackEntryInfo.ModifierCategories : StackEntryInfo.TriggerCategories;
        foreach (var category in order)
        {
            if (only != null && category != only) continue;
            TreeItem group = null;
            foreach (var type in _stackTypes)
            {
                if (StackEntryInfo.CategoryOf(type) != category || !StackEntryInfo.Matches(type, search)) continue;
                if (group == null)
                {
                    group = _stackTree.CreateItem(root);
                    group.SetText(0, category);
                    group.SetExpandRight(0, true);   // across both columns
                    group.SetCustomColor(0, colour);
                    if (_ui.BoldFont != null) group.SetCustomFont(0, _ui.BoldFont);
                    group.SetSelectable(1, false);
                }
                string name = BindingEditing.ShortName(type);
                string summary = StackEntryInfo.SummaryOf(type);
                var item = _stackTree.CreateItem(group);
                item.SetText(0, name);
                item.SetText(1, summary.Length > 0 ? summary : type.FullName);
                item.SetCustomColor(1, _ui.Muted);
                item.SetMetadata(0, name);
                string tip = summary.Length > 0 ? $"{name}: {summary}" : type.FullName;
                item.SetTooltipText(0, tip);
                item.SetTooltipText(1, tip);
            }
        }
        if (root.GetChildCount() == 0)
        {
            var nothing = _stackTree.CreateItem(root);
            nothing.SetText(0, only == null ? "Nothing matches." : "Nothing matches in this category.");
            nothing.SetCustomColor(0, _ui.Muted);
            nothing.SetSelectable(0, false);
            nothing.SetSelectable(1, false);
            return;
        }
        // While searching, Enter adds the first match.
        if (searching) FirstChoice(root)?.Select(0);
    }

    private void AddSelectedOrFirst()
    {
        var item = _stackTree.GetSelected();
        if (!IsChoice(item)) item = FirstChoice(_stackTree.GetRoot());
        AddStackChoice(item);
    }

    /// <summary>A choice adds it; a category opens or folds.</summary>
    private void AddStackChoice(TreeItem item)
    {
        if (item == null) return;
        if (!IsChoice(item))
        {
            if (item.GetChildCount() > 0) item.Collapsed = !item.Collapsed;
            return;
        }
        _stackPicker.Hide();
        AddStackItem(_stackModifiers, item.GetMetadata(0).AsString());
    }
}
#endif
