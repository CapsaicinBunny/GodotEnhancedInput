#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Choosing an input from a list. The ▾ button next to the mapping's Input opens every input
/// <see cref="InputControlCatalog"/> knows, grouped by device, with a search field and Listen at the top; a path
/// typed into the search that the list lacks (<c>pad2:a</c>, <c>key:ctrl + key:s</c>) is offered too. The parts of
/// the action's control type (<see cref="CompoundLayout"/>: −X, +X… for axes, pitch, yaw and roll for rotations, a
/// pose's or ray's fields) show under the Input row: each part opens the same list, limited to inputs that fit it, or
/// listens for one. <b>Choose each part from the list</b> in the Compound menu picks them one after another.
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
    private Label _partsNote;
    private Button _pickerListen, _pickerClear;

    // What the open picker sets: the whole input (-1) or one part of the mapping's compound input.
    private int _pickerPart = -1;
    // Choosing a new compound input part by part: the parts so far and the layout they fill (null: not doing that).
    private readonly List<InputSource> _pickedParts = new();
    private CompoundLayout _pickLayout;
    // The controllers of the first part chosen under a make, for a mapping not limited yet.
    private ControllerTypes? _pickedLimit;
    private int _pickNeeded => _pickLayout?.Slots.Count ?? 0;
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
        _pickerListen = _ui.Button("Listen", ListenFromPicker, "InputEventKey", "Close the list and press the input instead (Esc cancels).");
        head.AddChild(_pickerListen);
        // Changing a part that is set: it can be left unset instead (undoable, so it needs no warning).
        _pickerClear = _ui.Button("Clear", () => PickPath("none"), null);
        _pickerClear.Icon = Icon("Clear") ?? Icon("Remove");
        head.AddChild(_pickerClear);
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
        LayoutPick.End();   // for the mapping now, not a layout
        if (_listening) StopListening(null);
        if (_compoundNeeded > 0) StopCompound(null);
        EnsurePicker();
        _pickerPart = part;
        _pickerEntries = PickerEntries();
        // A pose's or ray's fields come from tracked devices: there is nothing to press for them.
        var slot = PickerSlot();
        _pickerListen.Disabled = slot != null && !slot.IsAxisPart;
        _pickerListen.TooltipText = _pickerListen.Disabled ? $"Choose {slot.Name} from the list: Listen takes keys, buttons and stick directions."
            : "Close the list and press the input instead (Esc cancels).";
        _pickerClear.Visible = _pickNeeded == 0 && slot != null && CurrentPickerPath() != null;
        if (slot != null) _pickerClear.TooltipText = $"Leave {slot.Name} not set: it reads nothing until you choose an input for it. Ctrl+Z undoes it.";
        _pickerSearch.Text = string.Empty;
        UpdatePickerTitle(null);
        FillPicker(string.Empty);
        PopupPicker(anchor ?? _pathRow);
    }

    /// <summary>Shows the list under <paramref name="anchor"/>, kept on screen, with the search focused.</summary>
    private void PopupPicker(Control anchor)
    {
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
        if (LayoutPick.Active)
        {
            _pickerTitle.Text = warning ?? LayoutPick.Title;
            _pickerTitle.AddThemeColorOverride("font_color", warning != null ? _ui.Warning : _ui.Muted);
            return;
        }
        var binding = SelectedBinding();
        string action = binding?.Action?.Name ?? "this mapping";
        string text;
        var slot = PickerSlot();
        if (_pickNeeded > 0 && slot != null)
        {
            int index = _pickedParts.Count;
            text = $"Choose {slot.Name} ({index + 1} of {_pickNeeded}) for {action}.";
            if (index > 0) text += $" So far: {string.Join(", ", _pickedParts.Select(p => InputPrompts.GetName(p)))}.";
        }
        else if (slot != null) text = $"Choose {slot.Name} for {action}.";
        else text = $"Choose the input for {action}.";
        _pickerTitle.Text = warning ?? text;
        _pickerTitle.AddThemeColorOverride("font_color", warning != null ? _ui.Warning : _ui.Muted);
    }

    /// <summary>The path the list marks as chosen now: the input, or the part being changed.</summary>
    private string CurrentPickerPath()
    {
        if (LayoutPick.Active) return LayoutPick.CurrentPath;
        if (_pickNeeded > 0) return null;
        var binding = SelectedBinding();
        if (_pickerPart < 0) return BindingEditing.PathOf(binding?.Source);
        var layout = PartsLayout(binding);
        if (layout == null || _pickerPart >= layout.Slots.Count) return null;
        var part = layout.Place(binding.Source, out _)[_pickerPart];
        return part == null ? null : InputSourcePath.Format(part);
    }

    private void FillPicker(string search)
    {
        if (_pickerTree == null) return;
        _pickerTree.Clear();
        var root = _pickerTree.CreateItem();
        // Choosing a part: only the inputs that fit it (a button or one axis for −X; a position for a pose's Position).
        var slot = PickerSlot();
        bool partsOnly = slot != null;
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

        // Sections open while searching, and when only a few inputs fit (a pose's Orientation): else they start folded.
        bool open = searching || (partsOnly && _pickerEntries.Count(e => slot.CanTake(e)) <= 12);
        var groups = new Dictionary<string, TreeItem>();
        // Controls by section and path: one input can sit in several sections (axis 0 is roll and steering).
        var controls = new Dictionary<string, TreeItem>();
        foreach (var entry in _pickerEntries)
        {
            if (partsOnly && !slot.CanTake(entry)) continue;
            if (!entry.Matches(search)) continue;
            // A part (a stick's "Up") sits under its control; the control is shown for it even when it is not a choice here.
            var parent = entry.Parent.Length == 0 ? GroupItem(root, groups, entry.Group, open)
                : controls.TryGetValue($"{entry.Group}|{entry.Parent}", out var whole) ? whole
                : ControlHeading(root, groups, controls, InputControlCatalog.ParentOf(entry), searching || partsOnly);
            var item = _pickerTree.CreateItem(parent);
            controls[$"{entry.Group}|{entry.Path}"] = item;
            item.SetText(0, entry.Label);
            item.SetText(1, entry.Path);
            item.SetCustomColor(1, _ui.Muted);
            if (_ui.MonoFont != null) item.SetCustomFont(1, _ui.MonoFont);
            item.SetMetadata(0, entry.Path);
            item.SetMetadata(1, (int)entry.Controllers);
            string full = entry.Parent.Length > 0 ? entry.Keywords : entry.Label;
            string tip = $"{full}\n{entry.Path}  ·  gives {entry.Kind}";
            item.SetTooltipText(0, tip);
            item.SetTooltipText(1, tip);
            // Its parts start folded (open while searching); the arrow opens them, a click chooses the control.
            item.Collapsed = !searching;
            // The current input, where the mapping's controllers put it (a PlayStation mapping under PlayStation).
            if (current != null && string.Equals(entry.Path, current, StringComparison.OrdinalIgnoreCase)
                && (partsOnly || LayoutPick.Active || entry.Controllers == (SelectedBinding()?.Controllers ?? ControllerTypes.None)))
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
        else if (source.Kind == SourceKind.Composite && InputSource.EnterParts())   // not into a composite holding itself
        {
            try
            {
                foreach (var part in source.Parts)
                    if (part != null) CollectVirtual(part, ActionValueKind.Axis1D, into);
            }
            finally { InputSource.LeaveParts(); }
        }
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

    private static string DeviceIconName(string device) => InputDeviceIcons.IconName(device);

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
        if (IsChoice(item))
            PickPath(item.GetMetadata(0).AsString(), item.GetMetadata(1).VariantType == Variant.Type.Int ? (ControllerTypes)item.GetMetadata(1).AsInt32() : null);
        else if (item.GetChildCount() > 0) item.Collapsed = !item.Collapsed;
    }

    /// <summary>
    /// Sets what the open list was for to <paramref name="path"/>. An entry of the list also gives the mapping its
    /// controllers (<paramref name="controllers"/>: a make's for the entries under it, any for the rest); a typed path
    /// leaves them. A part chosen under a make limits a mapping that is not limited yet.
    /// </summary>
    private void PickPath(string path, ControllerTypes? controllers = null)
    {
        if (LayoutPick.Active)
        {
            // Chosen for a layout override: the input goes there, the mapping is not touched.
            var picked = InputSourcePath.TryParse(path);
            if (picked == null) return;
            LayoutPick.Deliver(picked);
            _picker.Hide();
            return;
        }
        var source = InputSourcePath.TryParse(path);
        var binding = SelectedBinding();
        if (source == null || binding == null) return;

        if (_pickNeeded > 0)
        {
            string formatted = InputSourcePath.Format(source);
            if (_pickedParts.Any(part => InputSourcePath.Format(part) == formatted))
            {
                UpdatePickerTitle($"{InputPrompts.GetName(source)} is already one of the parts: choose another one for {PickerSlot()?.Name}.");
                return;
            }
            _pickedParts.Add(source);
            if (controllers is { } made && made != ControllerTypes.None) _pickedLimit ??= made;
            if (_pickedParts.Count < _pickNeeded)
            {
                // The list stays open for the next part.
                _pickerSearch.Text = string.Empty;
                UpdatePickerTitle(null);
                FillPicker(string.Empty);
                _pickerSearch.GrabFocus();
                return;
            }
            var layout = _pickLayout;
            var compound = layout.Build(_pickedParts, binding.Source);
            var limit = binding.Controllers == ControllerTypes.None ? _pickedLimit : null;
            EndPickSequence();
            _picker.Hide();
            AssignParts("Assign input", binding, layout, compound, limit: limit);
            return;
        }

        int part = _pickerPart;
        _picker.Hide();
        if (part >= 0)
        {
            SetCompoundPart(part, source, controllers is { } made && made != ControllerTypes.None && binding.Controllers == ControllerTypes.None ? made : null);
            return;
        }
        if (controllers == null)
        {
            _pathEdit.Text = InputSourcePath.Format(source);
            ApplyPath(_pathEdit.Text);
            return;
        }
        // From the list: the input and the mapping's controllers in one undo step.
        source = BindingEditing.KeepSettings(source, binding.Source);
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction("Set binding input");
        undo.AddDoProperty(binding, ActionBinding.PropertyName.Source, source);
        undo.AddUndoProperty(binding, ActionBinding.PropertyName.Source, binding.Source);
        if (controllers.Value != binding.Controllers)
        {
            undo.AddDoProperty(binding, ActionBinding.PropertyName.Controllers, (int)controllers.Value);
            undo.AddUndoProperty(binding, ActionBinding.PropertyName.Controllers, (int)binding.Controllers);
        }
        undo.AddDoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.AddUndoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.CommitAction();
        SetStatus($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(source)}  ·  {ControllerTypeSets.Describe(binding.Controllers)}");
    }

    private void OnPickerHidden()
    {
        LayoutPick.End();
        // Closed (Esc, a click elsewhere) before every part of a new compound input was chosen.
        if (_pickNeeded == 0) return;
        EndPickSequence();
        SetStatus("Canceled.");
    }

    private void EndPickSequence()
    {
        _pickLayout = null;
        _pickedLimit = null;
        _pickedParts.Clear();
    }

    /// <summary>Listen from inside the list: for the whole input, the part being changed, or the parts still to choose.</summary>
    private void ListenFromPicker()
    {
        if (_pickNeeded > 0)
        {
            var already = _pickedParts.ToList();
            var layout = _pickLayout;
            EndPickSequence();
            _picker.Hide();
            StartCompoundListening(layout, already);
            return;
        }
        int part = _pickerPart;
        _picker.Hide();
        if (part >= 0) StartPartListening(part);
        else StartListening();
    }

    /// <summary>Compound menu: choose the parts of a new compound input from the list, one after another.</summary>
    private void StartPickingParts(CompoundLayout layout)
    {
        if (SelectedBinding() == null || layout == null) return;
        EndPickSequence();
        _pickLayout = layout;
        OpenInputPicker(0, _compound);
    }

    // ------------------------------------------------------------------
    //  The parts of a compound input
    // ------------------------------------------------------------------

    /// <summary>
    /// The parts the mapping's input is shown and built from: those of its action's control type (−X, +X… for axes,
    /// pitch, yaw and roll for rotations, a pose's or ray's fields), else the input's own when it is compound.
    /// </summary>
    private static CompoundLayout PartsLayout(ActionBinding binding)
    {
        if (binding == null) return null;
        var kind = binding.Action?.ValueKind ?? ActionValueKind.Digital;
        return CompoundLayout.For(kind) ?? CompoundLayout.Of(binding.Source);
    }

    /// <summary>The part the open list fills: the next one of a sequence, the one clicked, or null for the whole input.</summary>
    private CompoundSlot PickerSlot()
    {
        if (_pickLayout != null) return _pickedParts.Count < _pickLayout.Slots.Count ? _pickLayout.Slots[_pickedParts.Count] : null;
        if (_pickerPart < 0) return null;
        var layout = PartsLayout(SelectedBinding());
        return layout != null && _pickerPart < layout.Slots.Count ? layout.Slots[_pickerPart] : null;
    }

    private VBoxContainer BuildPartsRow()
    {
        _partsGrid = new GridContainer { Columns = 4, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _partsGrid.AddThemeConstantOverride("h_separation", _ui.Px(6));
        _partsGrid.AddThemeConstantOverride("v_separation", _ui.Px(4));
        _partsField = _ui.Field("Parts", _partsGrid);
        _partsField.TooltipText = "The inputs this one is built from, one per part of the control type: click a part to choose its input, from the list or by listening.";
        _partsNote = _ui.MutedLabel(string.Empty, small: true, wrap: true);
        _partsField.AddChild(_partsNote);
        _partsField.Visible = false;
        return _partsField;
    }

    /// <summary>
    /// Shows the parts of the mapping's control type under the Input row, each with its input or "Not set": two for
    /// one axis up to eight for four, six for a rotation, a pose's or ray's fields. Hidden when the control type is
    /// given whole by one input (a button, an integer, a touch contact…) and the input is not compound.
    /// </summary>
    private void UpdatePartsRow(ActionBinding binding)
    {
        if (_partsGrid == null) return;
        foreach (var child in _partsGrid.GetChildren())
        {
            _partsGrid.RemoveChild(child);
            child.QueueFree();
        }
        var layout = PartsLayout(binding);
        _partsField.Visible = layout != null;
        if (layout == null) return;
        var placed = layout.Place(binding.Source, out int left);
        // Axis parts pair up on a row (−X beside +X); a pose's or ray's fields take a row each.
        _partsGrid.Columns = layout.IsAxes ? 4 : 2;
        for (int i = 0; i < placed.Length; i++)
        {
            int index = i;
            var slot = layout.Slots[i];
            var part = placed[i];
            var tag = _ui.Tag(slot.Label, SlotColour(slot));
            tag.TooltipText = slot.Name;
            tag.MouseFilter = Control.MouseFilterEnum.Pass;
            _partsGrid.AddChild(tag);
            var button = new Button
            {
                Text = part == null ? "Not set" : InputPrompts.GetName(part),
                TooltipText = part == null ? $"{slot.Name}: not set.\nClick to choose its input." : $"{slot.Name}: {InputSourcePath.Format(part)}\nClick to choose another input for it.",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Left,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, ClipText = true,
                Icon = part == null ? null : PartGlyph(part),
            };
            if (part == null) button.AddThemeColorOverride("font_color", _ui.Muted);
            button.AddThemeConstantOverride("icon_max_width", _ui.Px(18));
            button.Pressed += () => OpenInputPicker(index, button);
            _partsGrid.AddChild(button);
        }
        _partsNote.Text = PartsNote(binding, layout, left);
        _partsNote.Visible = _partsNote.Text.Length > 0;
    }

    /// <summary>What the parts row says besides the parts: the input is whole, some parts have no place, a quaternion's conversion.</summary>
    private static string PartsNote(ActionBinding binding, CompoundLayout layout, int left)
    {
        var notes = new List<string>();
        var source = binding.Source;
        if (CompoundLayout.Of(source) == null && source != null && source.Kind != SourceKind.None)
            notes.Add($"{InputPrompts.GetName(source)} gives the whole value. Setting a part builds the input from parts instead.");
        if (left > 0)
            notes.Add($"{left} of the input's parts {(left == 1 ? "has" : "have")} no place in {binding.Action?.ValueKind.ToString() ?? "this shape"}: setting a part drops {(left == 1 ? "it" : "them")}.");
        if (layout.NeedsEulerToQuaternion)
            notes.Add(HasEulerToQuaternion(binding)
                ? "Pitch, yaw and roll become the rotation through the Rotation Convert modifier (Euler → quaternion)."
                : "The parts give pitch, yaw and roll: setting one adds a Rotation Convert modifier (Euler → quaternion) to make them the rotation.");
        return string.Join(" ", notes);
    }

    private Color SlotColour(CompoundSlot slot) => slot.IsAxisPart ? _ui.AxisColour(slot.Axis) : _ui.FieldColour(slot.Axis);

    private Texture2D PartGlyph(InputSource part)
    {
        var style = GlyphStyleFor(SelectedBinding());
        if (style == null) return null;
        var paths = InputGlyphs.GetGlyphPaths(part, style.Value, GlyphOutline);
        return paths.Count == 0 ? null : InputGlyphs.RenderStrip(paths, _ui.Px(18), GlyphTone, GlyphTint, 1);
    }

    /// <summary>Sets one part of the mapping's input (refused when another part already reads that input); the others stay.</summary>
    private void SetCompoundPart(int index, InputSource part, ControllerTypes? limit = null)
    {
        var binding = SelectedBinding();
        if (part == null || binding == null) return;
        var layout = PartsLayout(binding);
        if (layout == null || index < 0 || index >= layout.Slots.Count)
        {
            // The control type changed (or was undone) while the list or Listen was waiting.
            SetStatus("This mapping's input has no such part now: nothing changed.");
            return;
        }
        var placed = layout.Place(binding.Source, out int left);
        string path = InputSourcePath.Format(part);
        if (placed[index] != null && path == InputSourcePath.Format(placed[index])) return;
        for (int i = 0; i < placed.Length; i++)
        {
            if (i == index || placed[i] == null || InputSourcePath.Format(placed[i]) != path) continue;
            SetStatus($"{InputPrompts.GetName(part)} is already {layout.Slots[i].Name}: choose another input for {layout.Slots[index].Name}.");
            return;
        }
        placed[index] = part;
        AssignParts("Set input part", binding, layout, layout.Build(placed, binding.Source), left, limit);
    }

    /// <summary>
    /// Sets the mapping's input to one built from parts, as one undo step: a quaternion action's parts also get the
    /// Rotation Convert modifier (Euler → quaternion) when the mapping has none.
    /// </summary>
    private void AssignParts(string label, ActionBinding binding, CompoundLayout layout, InputSource source, int dropped = 0, ControllerTypes? limit = null)
    {
        bool convert = layout?.NeedsEulerToQuaternion == true && !HasEulerToQuaternion(binding);
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        undo.AddDoProperty(binding, ActionBinding.PropertyName.Source, source);
        undo.AddUndoProperty(binding, ActionBinding.PropertyName.Source, binding.Source);
        if (limit is { } controllers && controllers != binding.Controllers)
        {
            undo.AddDoProperty(binding, ActionBinding.PropertyName.Controllers, (int)controllers);
            undo.AddUndoProperty(binding, ActionBinding.PropertyName.Controllers, (int)binding.Controllers);
        }
        if (convert)
        {
            var modifiers = new Godot.Collections.Array<InputModifier>(binding.Modifiers)
            {
                new RotationConvertModifier { Conversion = RotationConversion.EulerToQuaternion },
            };
            undo.AddDoProperty(binding, ActionBinding.PropertyName.Modifiers, modifiers);
            undo.AddUndoProperty(binding, ActionBinding.PropertyName.Modifiers, binding.Modifiers);
        }
        undo.AddDoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.AddUndoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.CommitAction();
        string status = $"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(source)}";
        if (convert) status += "  ·  added Rotation Convert (Euler → quaternion)";
        if (dropped > 0) status += $"  ·  dropped {dropped} part{(dropped == 1 ? "" : "s")} the control type has no place for";
        if (limit is { } set && set != ControllerTypes.None) status += $"  ·  {ControllerTypeSets.Describe(set)} only";
        SetStatus(status);
    }

    private static bool HasEulerToQuaternion(ActionBinding binding)
    {
        foreach (var modifier in binding.Modifiers)
            if (modifier is RotationConvertModifier { Conversion: RotationConversion.EulerToQuaternion }) return true;
        return false;
    }

    private void StartPartListening(int part)
    {
        var layout = PartsLayout(SelectedBinding());
        if (layout == null || part < 0 || part >= layout.Slots.Count || !layout.Slots[part].IsAxisPart) return;
        StartListening();
        _listenPart = part;
        string name = layout.Slots[part].Name;
        SetStatus($"Listening for {name}… press a key, button or stick direction (Esc cancels).");
        ShowInputHint($"Press the key, button or stick direction for {name}. Esc cancels.");
    }
}
#endif
