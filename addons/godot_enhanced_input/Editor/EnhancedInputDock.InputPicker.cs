#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Choosing an input from a list. The ▾ button next to the mapping's Input opens every input
/// <see cref="InputControlCatalog"/> knows, grouped by device, with a search field and Listen at the top; a path
/// typed into the search that the list lacks (<c>pad2:a</c>, <c>key:ctrl + key:s</c>) is offered too. Compound
/// inputs (key sets, <c>axis1d</c> / <c>axis2d</c>) show their parts under the Input row: each part opens the same
/// list, limited to inputs that can be a part, or listens for one. <b>Choose 4 / 2 from the list</b> in the
/// Compound menu picks the parts one after another.
/// </summary>
public partial class EnhancedInputDock
{
    private PopupPanel _picker;
    private Label _pickerTitle;
    private LineEdit _pickerSearch;
    private Tree _pickerTree;
    private HBoxContainer _pathRow;
    // What the open list offers: the catalogue and this project's own inputs (gathered when it opens).
    private List<InputControlEntry> _pickerEntries = new();
    private VBoxContainer _partsField;
    private GridContainer _partsGrid;

    // What the open picker sets: the whole input (-1) or one part of the mapping's compound input.
    private int _pickerPart = -1;
    // Choosing a new compound input part by part: the parts so far and how many it needs (0: not doing that).
    private readonly List<InputSource> _pickedParts = new();
    private int _pickNeeded;
    // Listening for one part of the compound input (-1: Listen sets the whole input).
    private int _listenPart = -1;

    private Button BuildPickerButton()
    {
        var button = _ui.Button(string.Empty, () => OpenInputPicker(-1), "GuiDropdown",
            "Choose the input from a list: every key, mouse button, gamepad control, touch, pen and XR input, with search.");
        return button;
    }

    private void EnsurePicker()
    {
        if (_picker != null) return;
        _picker = new PopupPanel { Name = "InputPicker" };
        var box = _ui.Column(6);
        _pickerTitle = _ui.MutedLabel(string.Empty, wrap: true);
        // A width to wrap against before the first layout (else the popup grows to fit a one-word-per-line title).
        _pickerTitle.CustomMinimumSize = new Vector2(_ui.Px(340), 0);
        box.AddChild(_pickerTitle);
        var head = _ui.Row(6);
        head.AddChild(_ui.Button("Listen", ListenFromPicker, "InputEventKey", "Close the list and press the input instead (Esc cancels)."));
        _pickerSearch = new LineEdit
        {
            PlaceholderText = "Search names, or type a path", ClearButtonEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            RightIcon = Icon("Search"),
        };
        _pickerSearch.TextChanged += FillPicker;
        _pickerSearch.TextSubmitted += _ => PickSelectedOrFirst();
        _pickerSearch.GuiInput += OnPickerSearchInput;
        head.AddChild(_pickerSearch);
        box.AddChild(head);
        _pickerTree = new Tree
        {
            Columns = 2, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _pickerTree.SetColumnExpandRatio(0, 3);
        _pickerTree.SetColumnExpandRatio(1, 2);
        _pickerTree.SetColumnClipContent(0, true);
        _pickerTree.SetColumnClipContent(1, true);
        _pickerTree.ItemActivated += () => PickItem(_pickerTree.GetSelected());
        _pickerTree.ItemMouseSelected += (_, button) =>
        {
            if ((MouseButton)(int)button == MouseButton.Left) PickItem(_pickerTree.GetSelected());
        };
        box.AddChild(_pickerTree);
        box.AddChild(_ui.MutedLabel("Click or Enter chooses  ·  ↓ moves from the search to the list  ·  Esc closes", small: true));
        _picker.AddChild(box);
        _picker.PopupHide += OnPickerHidden;
        AddChild(_picker);
    }

    /// <summary>Opens the list under <paramref name="anchor"/> (the Input row by default) for the whole input (-1) or one part.</summary>
    private void OpenInputPicker(int part, Control anchor = null)
    {
        if (SelectedBinding() == null) return;
        if (_listening) StopListening(null);
        if (_compoundNeeded > 0) StopCompound(null);
        EnsurePicker();
        _pickerPart = part;
        _pickerEntries = PickerEntries();
        _pickerSearch.Text = string.Empty;
        UpdatePickerTitle(null);
        FillPicker(string.Empty);

        anchor ??= _pathRow;
        var size = new Vector2I(Math.Max(_ui.Px(380), (int)anchor.Size.X), _ui.Px(460));
        var top = (Vector2I)anchor.GetScreenPosition();
        var at = top + new Vector2I(0, (int)anchor.Size.Y + _ui.Px(2));
        if (!_picker.IsEmbedded())
        {
            // Keep it on screen: right-aligned when the dock sits at the right edge, above the anchor when there is no room below.
            var screen = DisplayServer.ScreenGetUsableRect(GetWindow().CurrentScreen);
            at.X = Math.Clamp(at.X, screen.Position.X, Math.Max(screen.Position.X, screen.End.X - size.X));
            if (at.Y + size.Y > screen.End.Y) at.Y = Math.Max(screen.Position.Y, top.Y - size.Y - _ui.Px(2));
        }
        _picker.Popup(new Rect2I(at, size));
        _pickerSearch.GrabFocus();
    }

    private void UpdatePickerTitle(string warning)
    {
        if (_pickerTitle == null) return;
        var binding = SelectedBinding();
        string action = binding?.Action?.Name ?? "this mapping";
        string text;
        if (_pickNeeded > 0)
        {
            int index = _pickedParts.Count;
            text = $"Choose {PartName(index, _pickNeeded)} ({index + 1} of {_pickNeeded}) for {action}.";
            if (index > 0) text += $" So far: {string.Join(", ", _pickedParts.Select(p => InputPrompts.GetName(p)))}.";
        }
        else if (_pickerPart >= 0) text = $"Choose {PartName(_pickerPart, PartCount(binding))} for {action}.";
        else text = $"Choose the input for {action}.";
        _pickerTitle.Text = warning ?? text;
        _pickerTitle.AddThemeColorOverride("font_color", warning != null ? _ui.Warning : _ui.Muted);
    }

    /// <summary>The path the list marks as chosen now: the input, or the part being changed.</summary>
    private string CurrentPickerPath()
    {
        if (_pickNeeded > 0) return null;
        var source = SelectedBinding()?.Source;
        if (_pickerPart < 0) return BindingEditing.PathOf(source);
        if (!IsAxisCompound(source)) return null;
        var parts = source.GetParts();
        return _pickerPart < parts.Count ? InputSourcePath.Format(parts[_pickerPart]) : null;
    }

    private void FillPicker(string search)
    {
        if (_pickerTree == null) return;
        _pickerTree.Clear();
        var root = _pickerTree.CreateItem();
        bool partsOnly = _pickerPart >= 0 || _pickNeeded > 0;
        bool searching = !string.IsNullOrWhiteSpace(search);
        string current = CurrentPickerPath();
        TreeItem chosen = null;

        // A path typed into the search that the list does not have.
        if (searching)
        {
            var typed = InputSourcePath.TryParse(search.Trim());
            string path = typed == null ? null : InputSourcePath.Format(typed);
            if (path != null && !_pickerEntries.Any(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                var use = _pickerTree.CreateItem(root);
                use.SetText(0, $"Use {path}");
                use.SetIcon(0, Icon("Edit"));
                use.SetMetadata(0, path);
                use.SetTooltipText(0, "The path you typed: not in the list, but a valid input.");
                use.SetSelectable(1, false);
            }
        }

        var groups = new Dictionary<string, TreeItem>();
        // Controls by section and path: one input can sit in several sections (axis 0 is roll and steering).
        var controls = new Dictionary<string, TreeItem>();
        foreach (var entry in _pickerEntries)
        {
            if (partsOnly && !entry.CanBePart) continue;
            if (!entry.Matches(search)) continue;
            // A part (a stick's "Up") sits under its control; the control is shown for it even when it is not a choice here.
            var parent = entry.Parent.Length == 0 ? GroupItem(root, groups, entry.Group, searching)
                : controls.TryGetValue($"{entry.Group}|{entry.Parent}", out var whole) ? whole
                : ControlHeading(root, groups, controls, InputControlCatalog.ParentOf(entry), searching || partsOnly);
            var item = _pickerTree.CreateItem(parent);
            controls[$"{entry.Group}|{entry.Path}"] = item;
            item.SetText(0, entry.Label);
            item.SetText(1, entry.Path);
            item.SetCustomColor(1, _ui.Muted);
            if (_ui.MonoFont != null) item.SetCustomFont(1, _ui.MonoFont);
            item.SetMetadata(0, entry.Path);
            string full = entry.Parent.Length > 0 ? entry.Keywords : entry.Label;
            string tip = $"{full}\n{entry.Path}  ·  gives {entry.Kind}";
            item.SetTooltipText(0, tip);
            item.SetTooltipText(1, tip);
            // Its parts start folded (open while searching); the arrow opens them, a click chooses the control.
            item.Collapsed = !searching;
            if (current != null && string.Equals(entry.Path, current, StringComparison.OrdinalIgnoreCase))
            {
                chosen ??= item;   // marked wherever it sits; the list opens on the first
                item.SetCustomColor(0, _ui.Accent);
                item.SetText(0, entry.Label + "  (current)");
            }
        }
        if (root.GetChildCount() == 0)
        {
            var nothing = _pickerTree.CreateItem(root);
            nothing.SetText(0, "Nothing matches. Type a path, like pad2:a or key:ctrl + key:s.");
            nothing.SetCustomColor(0, _ui.Muted);
            nothing.SetSelectable(0, false);
            nothing.SetSelectable(1, false);
        }
        if (chosen == null) return;
        for (var parent = chosen.GetParent(); parent != null && parent != root; parent = parent.GetParent()) parent.Collapsed = false;
        chosen.Select(0);
        Callable.From(() => { if (IsInstanceValid(_pickerTree) && IsInstanceValid(chosen) && chosen.GetTree() == _pickerTree) _pickerTree.ScrollToItem(chosen, true); }).CallDeferred();
    }

    /// <summary>
    /// A control shown only to hold its parts (the stick while choosing a part, or when the search found its parts but
    /// not it): not a choice, so clicking it opens or folds it.
    /// </summary>
    private TreeItem ControlHeading(TreeItem root, Dictionary<string, TreeItem> groups, Dictionary<string, TreeItem> controls, InputControlEntry control, bool expanded)
    {
        var item = _pickerTree.CreateItem(GroupItem(root, groups, control.Group, expanded));
        item.SetText(0, control.Label);
        item.SetCustomColor(0, _ui.Muted);
        item.SetSelectable(1, false);
        item.SetTooltipText(0, $"{control.Label}: choose one of its parts.");
        item.Collapsed = !expanded;
        controls[$"{control.Group}|{control.Path}"] = item;
        return item;
    }

    /// <summary>The catalogue, then this project's own inputs: its Input Map actions and the virtual controls its mappings read.</summary>
    private List<InputControlEntry> PickerEntries()
    {
        var list = new List<InputControlEntry>(InputControlCatalog.Entries);
        var own = new List<string>();
        var builtIn = new List<string>();
        foreach (var property in ProjectSettings.Singleton.GetPropertyList())
        {
            string name = property["name"].AsString();
            if (!name.StartsWith("input/", StringComparison.Ordinal)) continue;
            string action = name["input/".Length..];
            if (action.StartsWith("spatial_editor/", StringComparison.Ordinal)) continue;   // the editor's own
            (InputMapImporter.IsBuiltIn(action) ? builtIn : own).Add(action);
        }
        own.Sort(StringComparer.Ordinal);
        builtIn.Sort(StringComparer.Ordinal);
        foreach (var (group, names) in new[] { ("Other/Input Map actions", own), ("Other/Built-in UI actions", builtIn) })
            foreach (var action in names)
                list.Add(new InputControlEntry(group, action, InputSourcePath.Format(InputSource.ForInputMapAction(action)), ActionValueKind.Axis1D, "inputmap project settings"));

        var virtuals = new SortedDictionary<string, ActionValueKind>(StringComparer.Ordinal);
        foreach (var (_, context) in _contexts)
            foreach (var binding in context.Bindings)
                if (binding?.Source != null) CollectVirtual(binding.Source, binding.Action?.ValueKind ?? ActionValueKind.Axis1D, virtuals);
        foreach (var (name, kind) in virtuals)
            list.Add(new InputControlEntry("Other/Virtual controls", name, InputSourcePath.Format(InputSource.ForVirtual(name)), kind, "virtual on-screen touch code"));
        return list;
    }

    // Virtual control names a source reads; a whole source gives its action's kind, a part of a composite one axis.
    private static void CollectVirtual(InputSource source, ActionValueKind kind, IDictionary<string, ActionValueKind> into)
    {
        if (source.Kind == SourceKind.Virtual && !string.IsNullOrEmpty(source.VirtualName)) into.TryAdd(source.VirtualName, kind);
        else if (source.Kind == SourceKind.Composite)
            foreach (var part in source.Parts)
                if (part != null) CollectVirtual(part, ActionValueKind.Axis1D, into);
    }

    /// <summary>The tree item of a group ("Gamepad/Triggers"), made on first use with its device above it.</summary>
    private TreeItem GroupItem(TreeItem root, Dictionary<string, TreeItem> groups, string group, bool expanded)
    {
        if (groups.TryGetValue(group, out var item)) return item;
        int slash = group.LastIndexOf('/');
        var parent = slash < 0 ? root : GroupItem(root, groups, group[..slash], expanded);
        item = _pickerTree.CreateItem(parent);
        item.SetText(0, slash < 0 ? group : group[(slash + 1)..]);
        item.SetSelectable(1, false);
        if (slash < 0)
        {
            item.SetIcon(0, Icon(DeviceIconName(group)));
            if (_ui.BoldFont != null) item.SetCustomFont(0, _ui.BoldFont);
        }
        if (InputControlCatalog.GroupNotes.TryGetValue(group, out var note))
        {
            // One line first, across both columns (a wrapped row upsets the tree's row heights); the rest as a tooltip.
            item.SetTooltipText(0, note.Detail);
            var row = _pickerTree.CreateItem(item);
            row.SetText(0, note.Short);
            row.SetTooltipText(0, note.Detail);
            row.SetCustomColor(0, _ui.Muted);
            row.SetIcon(0, Icon("NodeInfo"));
            row.SetIconMaxWidth(0, _ui.Px(14));
            row.SetExpandRight(0, true);
            row.SetSelectable(0, false);
            row.SetSelectable(1, false);
        }
        else item.SetCustomColor(0, _ui.Muted);
        item.Collapsed = !expanded;
        groups[group] = item;
        return item;
    }

    private static string DeviceIconName(string device) => device switch
    {
        "Keyboard" => "Keyboard",
        "Mouse" => "InputEventMouseButton",
        "Gamepad" => "JoyButton",
        "Touchscreen" => "InputEventScreenTouch",
        "Pen" => "InputEventMouseMotion",
        "Device sensors" => "InputEventMagnifyGesture",
        "Joysticks and wheels" => "JoyAxis",
        "XR" => "XRController3D",
        "Eye tracker" => "GuiVisibilityVisible",
        _ => "InputEventAction",
    };

    private void OnPickerSearchInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Down }) return;
        var first = FirstChoice(_pickerTree.GetRoot());
        _pickerTree.GrabFocus();
        if (_pickerTree.GetSelected() == null && first != null) first.Select(0);
        _pickerSearch.AcceptEvent();
    }

    private void PickSelectedOrFirst()
    {
        var item = _pickerTree.GetSelected();
        if (!IsChoice(item)) item = FirstChoice(_pickerTree.GetRoot());
        PickItem(item);
    }

    /// <summary>An item that sets an input (it carries a path), as against a group or a heading.</summary>
    private static bool IsChoice(TreeItem item) => item != null && item.GetMetadata(0).VariantType == Variant.Type.String;

    /// <summary>The first choice in list order (a control comes before its parts).</summary>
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

    /// <summary>A choice sets the input; a group or a heading opens or folds.</summary>
    private void PickItem(TreeItem item)
    {
        if (item == null) return;
        if (IsChoice(item)) PickPath(item.GetMetadata(0).AsString());
        else if (item.GetChildCount() > 0) item.Collapsed = !item.Collapsed;
    }

    private void PickPath(string path)
    {
        var source = InputSourcePath.TryParse(path);
        var binding = SelectedBinding();
        if (source == null || binding == null) return;

        if (_pickNeeded > 0)
        {
            string formatted = InputSourcePath.Format(source);
            if (_pickedParts.Any(part => InputSourcePath.Format(part) == formatted))
            {
                UpdatePickerTitle($"{InputPrompts.GetName(source)} is already one of the parts: choose another one for {PartName(_pickedParts.Count, _pickNeeded)}.");
                return;
            }
            _pickedParts.Add(source);
            if (_pickedParts.Count < _pickNeeded)
            {
                // The list stays open for the next part.
                _pickerSearch.Text = string.Empty;
                UpdatePickerTitle(null);
                FillPicker(string.Empty);
                _pickerSearch.GrabFocus();
                return;
            }
            var compound = CompoundOf(_pickedParts);
            EndPickSequence();
            _picker.Hide();
            Change("Assign input", binding, ActionBinding.PropertyName.Source, compound);
            SetStatus($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(compound)}");
            return;
        }

        int part = _pickerPart;
        _picker.Hide();
        if (part >= 0)
        {
            SetCompoundPart(part, source);
            return;
        }
        _pathEdit.Text = InputSourcePath.Format(source);
        ApplyPath(_pathEdit.Text);
    }

    private void OnPickerHidden()
    {
        // Closed (Esc, a click elsewhere) before every part of a new compound input was chosen.
        if (_pickNeeded == 0) return;
        EndPickSequence();
        SetStatus("Canceled.");
    }

    private void EndPickSequence()
    {
        _pickNeeded = 0;
        _pickedParts.Clear();
    }

    /// <summary>Listen from inside the list: for the whole input, the part being changed, or the parts still to choose.</summary>
    private void ListenFromPicker()
    {
        if (_pickNeeded > 0)
        {
            var already = _pickedParts.ToList();
            int needed = _pickNeeded;
            EndPickSequence();
            _picker.Hide();
            StartCompoundListening(needed, already);
            return;
        }
        int part = _pickerPart;
        _picker.Hide();
        if (part >= 0) StartPartListening(part);
        else StartListening();
    }

    /// <summary>Compound menu: choose the parts of a new compound input from the list, one after another.</summary>
    private void StartPickingParts(int parts)
    {
        if (SelectedBinding() == null) return;
        EndPickSequence();
        _pickNeeded = parts;
        OpenInputPicker(0, _compound);
    }

    // ------------------------------------------------------------------
    //  The parts of a compound input
    // ------------------------------------------------------------------

    private static bool IsAxisCompound(InputSource source) => source != null
        && (source.Kind is SourceKind.KeyAxis1D or SourceKind.KeyAxis2D
            || (source.Kind == SourceKind.Composite && source.CompositeMode is CompositeMode.Axis1D or CompositeMode.Axis2D));

    private static int PartCount(ActionBinding binding) => IsAxisCompound(binding?.Source) ? binding.Source.GetParts().Count : 0;

    private VBoxContainer BuildPartsRow()
    {
        _partsGrid = new GridContainer { Columns = 4, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _partsGrid.AddThemeConstantOverride("h_separation", _ui.Px(6));
        _partsGrid.AddThemeConstantOverride("v_separation", _ui.Px(4));
        _partsField = _ui.Field("Parts", _partsGrid);
        _partsField.TooltipText = "Each part of the compound input: click one to choose another input for it, from the list or by listening.";
        _partsField.Visible = false;
        return _partsField;
    }

    /// <summary>Shows the parts of a compound input under the Input row; hidden for any other input.</summary>
    private void UpdatePartsRow(InputSource source)
    {
        if (_partsGrid == null) return;
        foreach (var child in _partsGrid.GetChildren())
        {
            _partsGrid.RemoveChild(child);
            child.QueueFree();
        }
        bool show = IsAxisCompound(source);
        _partsField.Visible = show;
        if (!show) return;
        var parts = source.GetParts();
        for (int i = 0; i < parts.Count; i++)
        {
            int index = i;
            _partsGrid.AddChild(_ui.MutedLabel(ShortPartName(i, parts.Count)));
            var button = new Button
            {
                Text = InputPrompts.GetName(parts[i]),
                TooltipText = $"{InputSourcePath.Format(parts[i])}\nClick to choose another input for {PartName(i, parts.Count)}.",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Left,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, ClipText = true,
                Icon = PartGlyph(parts[i]),
            };
            button.AddThemeConstantOverride("icon_max_width", _ui.Px(18));
            button.Pressed += () => OpenInputPicker(index, button);
            _partsGrid.AddChild(button);
        }
    }

    private Texture2D PartGlyph(InputSource part)
    {
        var style = GlyphStyle();
        if (style == null) return null;
        var paths = InputGlyphs.GetGlyphPaths(part, style.Value, GlyphOutline);
        return paths.Count == 0 ? null : InputGlyphs.RenderStrip(paths, _ui.Px(18), GlyphTone, GlyphTint, 1);
    }

    /// <summary>Replaces one part of the mapping's compound input (refused when another part already reads that input).</summary>
    private void SetCompoundPart(int index, InputSource part)
    {
        var binding = SelectedBinding();
        var source = binding?.Source;
        if (part == null) return;
        if (!IsAxisCompound(source))
        {
            // Undone or retyped while the list or Listen was waiting.
            SetStatus("The input is no longer compound: nothing changed.");
            return;
        }
        var parts = source.GetParts();
        if (index < 0 || index >= parts.Count) return;
        string path = InputSourcePath.Format(part);
        if (path == InputSourcePath.Format(parts[index])) return;
        for (int i = 0; i < parts.Count; i++)
        {
            if (i == index || InputSourcePath.Format(parts[i]) != path) continue;
            SetStatus($"{InputPrompts.GetName(part)} is already {PartName(i, parts.Count)}: choose another input for {PartName(index, parts.Count)}.");
            return;
        }
        parts[index] = part;
        var compound = BindingEditing.KeepSettings(CompoundOf(parts), source);
        Change("Set input part", binding, ActionBinding.PropertyName.Source, compound);
        SetStatus($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(compound)}");
    }

    private void StartPartListening(int part)
    {
        var binding = SelectedBinding();
        int count = PartCount(binding);
        if (part < 0 || part >= count) return;
        StartListening();
        _listenPart = part;
        string name = PartName(part, count);
        SetStatus($"Listening for {name}… press a key, button or stick direction (Esc cancels).");
        ShowInputHint($"Press the key, button or stick direction for {name}. Esc cancels.");
    }
}
#endif
