#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Mappings workspace: a toolbar (search, context filter, expand / collapse, new action, Input Map import, new
/// context, new mapping); the mapping contexts as a tree — context, action, then each mapping with its input path,
/// its prompt glyphs and its modifiers and triggers as tags; and the mapping inspector, which edits the selected
/// mapping (action, action and control type, binding name, input with a list and listen, groups, rebind id, triggers, modifiers, glyphs).
/// Every edit is undoable and saved at once.
/// </summary>
public partial class EnhancedInputDock
{
    private Tree _bindings;
    private OptionButton _contextFilter;
    private string _onlyContextPath;
    private Button _addBinding, _removeBinding, _listen, _clearInput;

    // Inspector
    private Label _detailTitle, _detailPath;
    private VBoxContainer _mappingFields, _selectionSummary;
    private OptionButton _actionPicker, _newActionKind, _actionTypePicker, _controlTypePicker;
    private HBoxContainer _newActionRow;
    private LineEdit _pathEdit, _groupsEdit, _rebindEdit, _newActionName, _bindingName;
    private Label _pathError, _inputHint;
    private VBoxContainer _modifierCards, _triggerCards;
    private PanelContainer _modifierCount, _triggerCount;
    private Button _addModifier, _addTrigger;

    // What custom-drawn cells show, per row (rebuilt with the tree).
    private readonly Dictionary<TreeItem, Texture2D> _rowStrips = new();
    private readonly Dictionary<TreeItem, string> _rowPaths = new();
    private readonly Dictionary<TreeItem, (string Text, Color Colour)[]> _rowTags = new();

    private Control BuildMappingsWorkspace()
    {
        var page = _ui.Column(0);
        page.Name = "Mappings";
        page.AddChild(MappingsToolbar());

        var center = _ui.Column(10);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, _ui.Px(14));
        margin.AddChild(center);
        var titleRow = _ui.Row(8);
        titleRow.AddChild(_ui.Title("Mapping contexts"));
        titleRow.AddChild(_ui.MutedLabel("Select a binding to edit its processing chain and prompt glyphs.", small: true));
        center.AddChild(titleRow);

        _bindings = new Tree
        {
            Columns = 3, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
            DropModeFlags = (int)(Tree.DropModeFlagsEnum.OnItem | Tree.DropModeFlagsEnum.Inbetween),
            TooltipText = "Mappings are grouped by action. Drag an input into another action's group to give it that action, or onto a mapping context to move it there; drag an action's row to move all its inputs. Drop an action file (or an Actions row) on a mapping to set its action, or on a mapping context or action to add a mapping. Delete removes the selected mapping.",
        };
        _bindings.SetDragForwarding(
            Callable.From<Vector2, Variant>(GetMappingDragData),
            Callable.From<Vector2, Variant, bool>(CanDropOnMappings),
            Callable.From<Vector2, Variant>(DropOnMappings));
        _bindings.SetColumnTitle(0, "Context / Action / Binding");
        _bindings.SetColumnTitle(1, "Input path & prompt preview");
        _bindings.SetColumnTitle(2, "Modifiers & triggers");
        for (int c = 0; c < 3; c++) _bindings.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
        _bindings.SetColumnExpandRatio(0, 2);
        _bindings.SetColumnExpandRatio(1, 3);
        _bindings.SetColumnExpandRatio(2, 2);
        _bindings.AddThemeConstantOverride("icon_max_width", 0);
        _bindings.AddThemeStyleboxOverride("panel", _ui.Box(_ui.Surface, _ui.Line, radius: 5));
        _bindings.AddThemeStyleboxOverride("selected", _ui.Box(_ui.Selection, radius: 0));
        _bindings.AddThemeStyleboxOverride("selected_focus", _ui.Box(_ui.Selection, _ui.Accent with { A = 0.5f }, radius: 0));
        _bindings.ItemSelected += OnBindingSelected;
        _bindings.ItemActivated += OnMappingActivated;
        _bindings.ItemCollapsed += item =>
        {
            var key = CollapseKey(item);
            if (key == null) return;
            if (item.Collapsed) _collapsed.Add(key); else _collapsed.Remove(key);
        };
        _bindings.GuiInput += e =>
        {
            if (e is InputEventKey { Pressed: true, Keycode: Key.Delete } && SelectedBinding() != null) { RemoveBinding(); _bindings.AcceptEvent(); }
        };
        center.AddChild(_bindings);

        page.AddChild(_ui.ThreePane(null, margin, BuildMappingInspector(), "mappings", rightWidth: 330));
        page.GetChild<Control>(1).SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
    }

    private Control MappingsToolbar()
    {
        var (bar, row) = _ui.Toolbar();
        _search = new LineEdit { PlaceholderText = "Search actions, inputs, groups…", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(_ui.Px(250), 0), RightIcon = _ui.Icon("Search") };
        _search.TextChanged += text =>
        {
            if (_actionSearch != null && _actionSearch.Text != text) _actionSearch.Text = text;
            RebuildBindings();
            RebuildActions();
        };
        row.AddChild(_search);
        _contextFilter = new OptionButton { TooltipText = "Show every mapping context, or one.", FitToLongestItem = false, CustomMinimumSize = new Vector2(_ui.Px(130), 0) };
        _contextFilter.ItemSelected += i =>
        {
            _onlyContextPath = i <= 0 ? null : _contextFilter.GetItemMetadata((int)i).AsString();
            if (_actionContextFilter != null && i < _actionContextFilter.ItemCount) _actionContextFilter.Selected = (int)i;
            RebuildBindings();
            RebuildActions();
        };
        row.AddChild(_contextFilter);
        row.AddChild(_ui.Button("Expand all", () => SetAllCollapsed(false)));
        row.AddChild(_ui.Button("Collapse", () => SetAllCollapsed(true), tooltip: "Collapse every action (contexts stay open)."));
        row.AddChild(DockUi.Spacer());
        row.AddChild(_ui.PrimaryButton("Action", NewAction, "Add", "New input action…"));
        row.AddChild(_ui.Button("Import InputMap", ImportInputMap, "Load", "Import the project's Input Map (Project Settings → Input Map) as actions and a mapping context…"));
        row.AddChild(_ui.Button("Context", NewContext, "Add", "New input mapping context…"));
        _addBinding = _ui.Button("Mapping", () => AddBinding(), "Add", "Add a mapping to the selected mapping context (for the selected action).");
        row.AddChild(_addBinding);
        return bar;
    }

    private void RebuildContextFilter()
    {
        if (_contextFilter == null) return;
        _contextFilter.Clear();
        _contextFilter.AddItem("All contexts");
        foreach (var (path, context) in ShownContexts())
        {
            int i = _contextFilter.ItemCount;
            _contextFilter.AddItem(context.Name);
            _contextFilter.SetItemMetadata(i, path);
            _contextFilter.SetItemTooltip(i, path);
            if (path == _onlyContextPath) _contextFilter.Selected = i;
        }
        if (_onlyContextPath == null || ShownContexts().All(c => c.Path != _onlyContextPath))
        {
            _onlyContextPath = null;
            _contextFilter.Selected = 0;
        }
        // The Actions workspace has the same filter.
        if (_actionContextFilter == null) return;
        _actionContextFilter.Clear();
        for (int i = 0; i < _contextFilter.ItemCount; i++)
        {
            _actionContextFilter.AddItem(_contextFilter.GetItemText(i));
            _actionContextFilter.SetItemMetadata(i, _contextFilter.GetItemMetadata(i));
        }
        _actionContextFilter.Selected = _contextFilter.Selected;
    }

    /// <summary>The contexts the Mappings and Actions workspaces show: the config's (or all), narrowed by the context filter.</summary>
    private IEnumerable<(string Path, EnhancedInputMappingContext Context)> FilteredContexts()
        => _onlyContextPath == null ? ShownContexts() : ShownContexts().Where(c => c.Path == _onlyContextPath);

    private void SetAllCollapsed(bool collapsed)
    {
        for (var context = _bindings.GetRoot()?.GetFirstChild(); context != null; context = context.GetNext())
        {
            context.Collapsed = false;
            _collapsed.Remove(CollapseKey(context));
            for (var group = context.GetFirstChild(); group != null; group = group.GetNext())
            {
                group.Collapsed = collapsed;
                var key = CollapseKey(group);
                if (collapsed) _collapsed.Add(key); else _collapsed.Remove(key);
            }
        }
    }

    // ------------------------------------------------------------------
    //  The tree
    // ------------------------------------------------------------------

    // Rows of the Mappings tree. Column 0 metadata: the mapping context's path; column 1: what the row
    // is (RowContext, RowGroup, or the mapping's index); column 2 (groups): the action.
    private const int RowContext = -1;
    private const int RowGroup = -2;

    private static int RowKind(TreeItem item) => item == null ? RowContext : item.GetMetadata(1).AsInt32();

    private static string GroupKey(string path, EnhancedInputAction action) => $"{path}|{(action == null ? "none" : action.GetInstanceId().ToString())}";

    private string CollapseKey(TreeItem item) => RowKind(item) switch
    {
        RowContext => "ctx|" + item.GetMetadata(0).AsString(),
        RowGroup => GroupKey(item.GetMetadata(0).AsString(), item.GetMetadata(2).AsGodotObject() as EnhancedInputAction),
        _ => null,
    };

    /// <summary>
    /// Builds the Mappings tree: each mapping context, then one row per action (in the order the action
    /// first appears) with that action's mappings — its inputs — under it.
    /// </summary>
    private void RebuildBindings()
    {
        if (_bindings == null) return;
        _bindings.Clear();
        _rowStrips.Clear();
        _rowPaths.Clear();
        _rowTags.Clear();
        var root = _bindings.CreateItem();
        TreeItem reselect = null;
        var contextIcon = AssetIcon(ContextIconPath, "Object");
        var actionIcon = AssetIcon(ActionIconPath, "InputEventAction");
        var glyphStyle = GlyphStyle();
        var mono = _ui.MonoFont;
        var bold = _ui.BoldFont;
        var tagsDraw = Callable.From<TreeItem, Rect2>(DrawTagsCell);
        var pathDraw = Callable.From<TreeItem, Rect2>(DrawPathCell);
        var layout = EditingLayout;   // the mappings as this layout has them (null: the base)
        foreach (var (path, context) in FilteredContexts())
        {
            var contextItem = _bindings.CreateItem(root);
            contextItem.SetText(0, context.Name);
            contextItem.SetIcon(0, contextIcon);
            LimitIcon(contextItem, 0);
            if (bold != null) contextItem.SetCustomFont(0, bold);
            contextItem.SetTooltipText(0, path);
            contextItem.SetMetadata(0, path);
            contextItem.SetMetadata(1, RowContext);
            for (int c = 0; c < 3; c++) contextItem.SetCustomBgColor(c, _ui.Raised);
            contextItem.CustomMinimumHeight = _ui.Px(30);
            contextItem.Collapsed = _collapsed.Contains(CollapseKey(contextItem));
            if (path == _selectedPath && _selectedIndex < 0 && !_groupSelected) reselect = contextItem;

            var bindings = context.Bindings;
            var groups = new List<(EnhancedInputAction Action, List<int> Indices)>();
            for (int i = 0; i < bindings.Count; i++)
            {
                if (!BindingEditing.Matches(bindings[i], _search.Text)) continue;
                var action = bindings[i]?.Action;
                int g = groups.FindIndex(x => x.Action == action);
                if (g < 0) groups.Add((action, new List<int> { i }));
                else groups[g].Indices.Add(i);
            }
            // Actions only the layout binds here get a row too.
            var added = layout?.AddedBindings(context) ?? new List<ActionBinding>();
            foreach (var binding in added)
                if (BindingEditing.Matches(binding, _search.Text) && !groups.Any(x => x.Action == binding.Action)) groups.Add((binding.Action, new List<int>()));
            if (groups.Count == 0 && !string.IsNullOrWhiteSpace(_search.Text)) { contextItem.Free(); continue; }
            contextItem.SetText(1, groups.Count == 1 ? "1 action" : $"{groups.Count} actions");
            if (bold != null) contextItem.SetCustomFont(1, bold);
            contextItem.SetText(2, context.BlockLowerPriority ? "Blocks lower contexts" : $"Priority {context.DefaultPriority}");
            if (bold != null) contextItem.SetCustomFont(2, bold);

            foreach (var (action, indices) in groups)
            {
                var group = _bindings.CreateItem(contextItem);
                group.SetText(0, action?.Name ?? "(no action)");
                group.SetIcon(0, actionIcon);
                group.SetIconModulate(0, _ui.Warning);
                LimitIcon(group, 0);
                group.SetText(1, indices.Count == 1 ? "1 mapping" : $"{indices.Count} mappings");
                group.SetCustomColor(1, _ui.Muted);
                group.SetCellMode(2, TreeItem.TreeCellMode.Custom);
                group.SetCustomDrawCallback(2, tagsDraw);
                _rowTags[group] = new[] { action == null ? ("drop an action here", _ui.Muted) : (action.ValueKind.ToString(), _ui.Kind) };
                group.SetTooltipText(0, action == null ? "Mappings without an action" : $"{action.Name} ({action.ValueKind}). Double-click to open the action; drop a mapping here to give it this action.");
                group.SetMetadata(0, path);
                group.SetMetadata(1, RowGroup);
                group.SetMetadata(2, action);
                group.CustomMinimumHeight = _ui.Px(28);
                group.Collapsed = _collapsed.Contains(CollapseKey(group));
                if (path == _selectedPath && _groupSelected && _selectedIndex < 0 && action == _selectedGroupAction) reselect = group;
                var groupWorst = IssueSeverity.Info;

                foreach (int i in indices)
                {
                    var binding = bindings[i];
                    var item = _bindings.CreateItem(group);
                    // Named as its controllers name it ("Cross" for a PlayStation mapping), else by position ("South").
                    var ownStyle = ControllerTypeSets.StyleOf(binding?.Controllers ?? ControllerTypes.None) ?? JoypadStyle.Generic;
                    bool macro = BindingEditing.IsMacro(binding);
                    item.SetText(0, macro ? BindingEditing.MacroType(binding) : binding?.Source == null ? "(no input)" : InputPrompts.GetName(binding.Source, ownStyle));
                    item.SetCustomColor(0, _ui.Muted);
                    _rowPaths[item] = BindingEditing.PathOf(binding?.Source);
                    item.SetCellMode(1, TreeItem.TreeCellMode.Custom);
                    item.SetCustomDrawCallback(1, pathDraw);
                    item.SetTooltipText(1, binding?.Source == null ? "no input" : InputPrompts.GetName(binding.Source, ownStyle));
                    // A mapping for one make of controller shows that make's glyphs, whatever the preview's family.
                    var strip = GlyphStripFor(binding, glyphStyle == null ? null : ControllerTypeSets.StyleOf(binding.Controllers) ?? glyphStyle, GlyphHeight);
                    if (strip != null) _rowStrips[item] = strip;
                    item.CustomMinimumHeight = Math.Max(_ui.Px(28), (strip?.GetHeight() ?? 0) + _ui.Px(8));
                    item.SetCellMode(2, TreeItem.TreeCellMode.Custom);
                    item.SetCustomDrawCallback(2, tagsDraw);
                    _rowTags[item] = StackTags(binding);
                    item.SetTooltipText(2, BindingEditing.Summary(binding));
                    item.SetMetadata(0, path);
                    item.SetMetadata(1, i);
                    var mine = _issues.Where(x => x.Context == context && x.BindingIndex == i && !x.IsIntentional).ToList();
                    var worst = mine.Select(x => x.Severity).DefaultIfEmpty(IssueSeverity.Info).Max();
                    if (worst >= IssueSeverity.Warning)
                    {
                        item.SetCustomColor(0, worst == IssueSeverity.Error ? _ui.Error : _ui.Warning);
                        item.SetTooltipText(0, string.Join("\n", mine.Select(x => x.Message)));
                        if (worst > groupWorst) groupWorst = worst;
                    }
                    if (layout != null) MarkLayoutRow(item, layout, context, binding);
                    if (path == _selectedPath && i == _selectedIndex) reselect = item;
                }
                foreach (var binding in added)
                    if (binding.Action == action && BindingEditing.Matches(binding, _search.Text)) AddLayoutRow(group, layout, context, path, binding);
                if (groupWorst >= IssueSeverity.Warning) group.SetCustomColor(0, groupWorst == IssueSeverity.Error ? _ui.Error : _ui.Warning);
            }
        }
        if (reselect != null)
        {
            _updatingDetail = true;
            for (var parent = reselect.GetParent(); parent != null; parent = parent.GetParent()) parent.Collapsed = false;
            reselect.Select(0);
            _bindings.ScrollToItem(reselect);
            _updatingDetail = false;
        }
        UpdateDetail();
    }

    /// <summary>A mapping's controllers (orange), modifiers (pink) and triggers (green) as tags; value kinds are blue.</summary>
    private (string, Color)[] StackTags(ActionBinding binding)
    {
        if (binding == null) return Array.Empty<(string, Color)>();
        var tags = new List<(string, Color)>();
        if (ControllersTag(binding) is { } controllers) tags.Add((controllers, _ui.Controller));
        foreach (var m in binding.Modifiers) if (m != null) tags.Add((BindingEditing.ShortName(m), _ui.Modifier));
        // A macro (a Sequence trigger) gets an orange Macro tag; other triggers are green.
        foreach (var t in binding.Triggers)
            if (t is SequenceTrigger) tags.Add(("Macro", _ui.Macro));
            else if (t != null) tags.Add((BindingEditing.ShortName(t), _ui.Trigger));
        if (binding.Groups is { Length: > 0 }) tags.Add((string.Join(", ", binding.Groups), _ui.Muted));
        return tags.ToArray();
    }

    private StyleBoxFlat _tagBox;

    // Column 2: tags, drawn as small rounded boxes.
    private void DrawTagsCell(TreeItem item, Rect2 rect)
    {
        if (!_rowTags.TryGetValue(item, out var tags) || tags.Length == 0) return;
        var font = _bindings.GetThemeFont("font");
        int size = Mathf.RoundToInt(_bindings.GetThemeFontSize("font_size") * 0.82f);
        float x = rect.Position.X + _ui.Px(4);
        float height = font.GetHeight(size) + _ui.Px(4);
        float y = rect.Position.Y + (rect.Size.Y - height) / 2f;
        _tagBox ??= _ui.Box(Colors.White, radius: 3);
        foreach (var (text, colour) in tags)
        {
            float width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X + _ui.Px(12);
            if (x + width > rect.End.X) break;
            _tagBox.BgColor = colour with { A = 0.18f };
            _tagBox.BorderColor = colour with { A = 0.5f };
            _tagBox.SetBorderWidthAll(1);
            _bindings.DrawStyleBox(_tagBox, new Rect2(x, y, width, height));
            // The text in the tag's own colour, so kinds, modifiers and triggers tell apart at a glance.
            _bindings.DrawString(font, new Vector2(x + _ui.Px(6), y + _ui.Px(2) + font.GetAscent(size)), text, HorizontalAlignment.Left, -1, size, colour);
            x += width + _ui.Px(5);
        }
    }

    // Column 1: the input path in the code font, then the glyph strip after it.
    private void DrawPathCell(TreeItem item, Rect2 rect)
    {
        _rowPaths.TryGetValue(item, out var path);
        var font = _ui.MonoFont ?? _bindings.GetThemeFont("font");
        int size = Mathf.RoundToInt(_bindings.GetThemeFontSize("font_size") * 0.95f);
        float x = rect.Position.X + _ui.Px(4);
        if (!string.IsNullOrEmpty(path))
        {
            float baseline = rect.Position.Y + (rect.Size.Y - font.GetHeight(size)) / 2f + font.GetAscent(size);
            _bindings.DrawString(font, new Vector2(x, baseline), path, HorizontalAlignment.Left, rect.Size.X - _ui.Px(8), size, _ui.Text);
            x += font.GetStringSize(path, HorizontalAlignment.Left, -1, size).X + _ui.Px(10);
        }
        if (!_rowStrips.TryGetValue(item, out var strip) || strip == null) return;
        var stripSize = strip.GetSize();
        if (x + stripSize.X > rect.End.X) return;
        _bindings.DrawTexture(strip, new Vector2(x, rect.Position.Y + (rect.Size.Y - stripSize.Y) / 2f));
    }

    // ------------------------------------------------------------------
    //  The mapping inspector
    // ------------------------------------------------------------------

    private Control BuildMappingInspector()
    {
        var (scroll, body) = _ui.ScrollPane(_ui.Pane);
        var head = _ui.Row(6);
        head.AddChild(_ui.Subheading("Mapping inspector"));
        head.AddChild(DockUi.Spacer());
        var graph = _ui.Button("Graph", () => ShowInGraph(SelectedBinding()?.Action, SelectedBinding()), "GraphEdit",
            "Open this action's graph: every binding, trigger, modifier and macro, edited as nodes.");
        graph.Name = "MappingGraphButton";
        head.AddChild(graph);
        _removeBinding = _ui.Button(string.Empty, RemoveBinding, "Remove", "Remove this mapping (Delete).");
        head.AddChild(_removeBinding);
        body.AddChild(head);
        _detailTitle = _ui.Heading("Select a mapping");
        body.AddChild(_detailTitle);
        _detailPath = _ui.Mono(string.Empty, muted: true);
        body.AddChild(_detailPath);
        body.AddChild(_ui.Rule());
        // The selected mapping in the editing layout (shown while a layout is edited).
        var layoutCard = _ui.Column(6);
        layoutCard.Name = "MappingLayoutCard";
        layoutCard.Visible = false;
        body.AddChild(layoutCard);

        _selectionSummary = _ui.Column(10);
        body.AddChild(_selectionSummary);

        _mappingFields = _ui.Column(10);
        body.AddChild(_mappingFields);

        // Action, or a new one.
        var actionRow = _ui.Row(6);
        _actionPicker = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _actionPicker.ItemSelected += OnActionPicked;
        actionRow.AddChild(_actionPicker);
        actionRow.AddChild(_ui.Button(string.Empty, () => _newActionRow.Visible = !_newActionRow.Visible, "Add", "Create a new action for this mapping"));
        _mappingFields.AddChild(_ui.Field("Action", actionRow));
        _newActionRow = _ui.Row(6);
        _newActionRow.Visible = false;
        _newActionName = new LineEdit { PlaceholderText = "new action name", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _newActionName.TextSubmitted += _ => CreateAction();
        _newActionKind = new OptionButton { FitToLongestItem = false };
        ValueKindProperty.Fill(_newActionKind);   // grouped: discrete, numerical, rotation, spatial, contact
        _newActionKind.Selected = _newActionKind.GetItemIndex((int)ActionValueKind.Digital);
        _newActionRow.AddChild(_newActionName);
        _newActionRow.AddChild(_newActionKind);
        _newActionRow.AddChild(_ui.Button("Create", CreateAction));
        _mappingFields.AddChild(_newActionRow);

        // The action's type: Button, Value or Pass-through, and the shape of its value.
        (_actionTypePicker, _controlTypePicker) = BuildTypePickers(() => SelectedBinding()?.Action);
        _mappingFields.AddChild(_ui.Pair(_ui.Field("Action type", _actionTypePicker), _ui.Field("Control type", _controlTypePicker)));

        _bindingName = new LineEdit { PlaceholderText = "shown in rebinding menus" };
        _bindingName.TextSubmitted += ApplyBindingName;
        _bindingName.FocusExited += () => ApplyBindingName(_bindingName.Text);
        _mappingFields.AddChild(_ui.Field("Binding name", _bindingName));

        // Input: Listen, Compound and Clear beside the label, so the path and its list button get the whole width.
        var inputHead = _ui.Row(6);
        inputHead.AddChild(_ui.MutedLabel("Input", small: true));
        var inputIcon = new TextureRect { Name = "MappingInputIcon", StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = MouseFilterEnum.Pass };
        inputHead.AddChild(inputIcon);
        var inputName = new Label { Name = "MappingInputName", ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "The input's name, as prompts and the graph show it" };
        if (_ui.BoldFont != null) inputName.AddThemeFontOverride("font", _ui.BoldFont);
        inputHead.AddChild(inputName);
        // Compound (an icon) and Listen as one two-part button: square inner corners, a thin seam between.
        var split = new HBoxContainer();
        split.AddThemeConstantOverride("separation", 1);
        var compound = BuildCompoundMenu();
        _listen = _ui.Button("Listen", StartListening, "InputEventKey", "Assign the next key, button or stick movement to this mapping (Esc cancels). Double-clicking a mapping does the same.");
        JoinButtons(compound, _listen);
        split.AddChild(compound);
        split.AddChild(_listen);
        inputHead.AddChild(split);
        _clearInput = _ui.Button(string.Empty, ConfirmClearInput, null,
            "Remove this mapping's input (asks first; Ctrl+Z undoes it). The mapping stays, with no input; its triggers and modifiers can go too.");
        _clearInput.Icon = _ui.Icon("Clear") ?? _ui.Icon("Remove");
        inputHead.AddChild(_clearInput);
        _pathRow = _ui.Row(6);
        _pathEdit = new LineEdit { PlaceholderText = "key:space · pad:a · pad:left_stick · @xr:trigger", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        if (_ui.MonoFont != null) _pathEdit.AddThemeFontOverride("font", _ui.MonoFont);
        _pathEdit.TextChanged += ValidatePath;
        _pathEdit.TextSubmitted += ApplyPath;
        _pathRow.AddChild(_pathEdit);
        _pathRow.AddChild(BuildPickerButton());
        var inputField = _ui.Column(4);
        inputField.AddChild(inputHead);
        inputField.AddChild(_pathRow);
        inputField.AddChild(BuildLimitRow());
        _mappingFields.AddChild(inputField);
        _pathError = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Visible = false };
        _pathError.AddThemeColorOverride("font_color", _ui.Error);
        _mappingFields.AddChild(_pathError);
        // What to press while Listen or Compound waits for input: shown here, where the user is looking.
        _inputHint = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Visible = false };
        _inputHint.AddThemeColorOverride("font_color", _ui.Accent);
        _mappingFields.AddChild(_inputHint);
        _mappingFields.AddChild(BuildPartsRow());

        _groupsEdit = new LineEdit { PlaceholderText = "kbm, pad" };
        _groupsEdit.TextSubmitted += ApplyGroups;
        _groupsEdit.FocusExited += () => ApplyGroups(_groupsEdit.Text);
        _rebindEdit = new LineEdit { PlaceholderText = "empty: not rebindable" };
        _rebindEdit.TextSubmitted += ApplyRebindId;
        _rebindEdit.FocusExited += () => ApplyRebindId(_rebindEdit.Text);
        _mappingFields.AddChild(_ui.Pair(_ui.Field("Groups", _groupsEdit), _ui.Field("Rebind id", _rebindEdit)));

        // Triggers, modifiers, then glyphs: what the mapping does before how it is shown. All start folded.
        _mappingFields.AddChild(StackSection(false));
        _mappingFields.AddChild(StackSection(true));
        _mappingFields.AddChild(BuildGlyphSection());


        return scroll;
    }

    private PanelContainer StackSection(bool modifiers)
    {
        var count = _ui.Tag("0", modifiers ? _ui.Modifier : _ui.Trigger);
        var section = _ui.Section(modifiers ? "Modifiers" : "Triggers", out var body, count, foldKey: modifiers ? "modifiers" : "triggers");
        var cards = _ui.Column(6);
        body.AddChild(cards);
        var add = BuildStackAddButton(modifiers);
        body.AddChild(add);
        if (modifiers) { _modifierCards = cards; _modifierCount = count; _addModifier = add; }
        else { _triggerCards = cards; _triggerCount = count; _addTrigger = add; }
        return section;
    }

    /// <summary>One card per modifier or trigger: its position, name and settings, with move and remove buttons.</summary>
    private void RebuildStackCards(bool modifiers, ActionBinding binding)
    {
        var cards = modifiers ? _modifierCards : _triggerCards;
        foreach (var child in cards.GetChildren()) child.QueueFree();
        int total = binding == null ? 0 : modifiers ? binding.Modifiers.Count : binding.Triggers.Count;
        ((Label)(modifiers ? _modifierCount : _triggerCount).GetChild(0)).Text = total.ToString();
        if (binding == null) return;
        if (total == 0)
        {
            cards.AddChild(_ui.MutedLabel(modifiers ? "No modifiers: the input's value as it is." : "No triggers: the action fires while the input is actuated.", small: true, wrap: true));
            return;
        }
        for (int i = 0; i < total; i++)
        {
            int index = i;
            Resource item = modifiers ? binding.Modifiers[i] : binding.Triggers[i];
            var card = new PanelContainer { TooltipText = "Click to edit it in the Inspector." };
            card.AddThemeStyleboxOverride("panel", _ui.Box(_ui.Raised, _ui.Line, radius: 4, padX: 9, padY: 7));
            var row = _ui.Row(8);
            row.AddChild(_ui.Tag((i + 1).ToString(), modifiers ? _ui.Modifier : _ui.Trigger));
            var text = _ui.Column(1);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var name = new Label { Text = item == null ? "(empty slot)" : BindingEditing.ShortName(item) };
            if (_ui.BoldFont != null) name.AddThemeFontOverride("font", _ui.BoldFont);
            text.AddChild(name);
            var summary = item == null ? string.Empty : Describe(item);
            if (summary.Length > 0) text.AddChild(_ui.MutedLabel(summary, small: true, wrap: true));
            if (!modifiers && item is ComboTrigger)
            {
                // Under the summary, not beside it: beside it, the summary would be squeezed to a word a line.
                var convert = new Button
                {
                    Text = "Convert to macro", SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
                    TooltipText = "Replace this combo with the macro it stands for, and open it in the Graph tab (undo puts the combo back). Combos are converted only when asked: here, or for the whole project with Convert combos to macros… in the Problems tab.",
                };
                convert.Pressed += () => ConvertToSequence(index);
                text.AddChild(convert);
            }
            row.AddChild(text);
            var up = new Button { Icon = _ui.Icon("MoveUp"), Flat = true, TooltipText = "Move up", Disabled = i == 0 };
            up.Pressed += () => MoveStackItem(modifiers, index, -1);
            var down = new Button { Icon = _ui.Icon("MoveDown"), Flat = true, TooltipText = "Move down", Disabled = i == total - 1 };
            down.Pressed += () => MoveStackItem(modifiers, index, 1);
            var remove = new Button { Icon = _ui.Icon("Remove"), Flat = true, TooltipText = "Remove" };
            remove.Pressed += () => RemoveStackItem(modifiers, index);
            row.AddChild(up);
            row.AddChild(down);
            row.AddChild(remove);
            card.AddChild(row);
            card.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && item != null) ShowInGraph(binding.Action, item);
            };
            cards.AddChild(card);
        }
    }

    /// <summary>
    /// A modifier's or trigger's settings in a line: the ones changed from a fresh one first, then its other settings,
    /// up to three ("Lower threshold 0.15 · Upper threshold 1 · Type Radial"). Empty values and an untargeted field are left out.
    /// </summary>
    private static string Describe(Resource item)
    {
        // A condition trigger by what it does with which condition: "Require: shift triggered".
        if (item is ConditionTrigger condition)
        {
            string mode = condition.Role switch { TriggerRole.Blocker => "Block", TriggerRole.Explicit => "Fire", _ => "Require" };
            string text = $"{mode}: {condition.ActiveCondition?.Describe() ?? "(no condition)"}";
            return condition.CheckAt == ConditionCheck.AtPress ? text + " · checked at press" : text;
        }
        Resource fresh = null;
        try { fresh = Activator.CreateInstance(item.GetType()) as Resource; }
        catch (Exception) { /* a type that cannot be created fresh: every setting counts as its own */ }
        var changed = new List<string>();
        var others = new List<string>();
        foreach (var property in item.GetPropertyList())
        {
            var usage = (PropertyUsageFlags)property["usage"].AsInt64();
            if ((usage & PropertyUsageFlags.Editor) == 0 || (usage & PropertyUsageFlags.ScriptVariable) == 0) continue;
            var name = property["name"].AsString();
            var value = item.Get(name);
            if (value.VariantType is Variant.Type.Nil || (value.VariantType is Variant.Type.String or Variant.Type.StringName && value.AsString().Length == 0)) continue;
            bool isDefault = fresh != null && fresh.Get(name).Equals(value);
            if (isDefault && name == "Field") continue;   // the primary field: nothing to say
            string shown = Format(value);
            // An enum setting by its name, not its number.
            if ((PropertyHint)property["hint"].AsInt64() == PropertyHint.Enum && value.VariantType == Variant.Type.Int)
            {
                var names = property["hint_string"].AsString().Split(',');
                long number = value.AsInt64();
                foreach (var entry in names)
                {
                    var parts = entry.Split(':');
                    long id = parts.Length > 1 && long.TryParse(parts[1], out var explicitId) ? explicitId : System.Array.IndexOf(names, entry);
                    if (id == number) { shown = parts[0].Trim(); break; }
                }
            }
            (isDefault ? others : changed).Add($"{Humanize(name)} {shown}");
        }
        return string.Join(" · ", changed.Concat(others).Take(3));
    }

    private static string Humanize(string name)
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c)) text.Append(' ').Append(char.ToLowerInvariant(c));
            else text.Append(i == 0 ? char.ToUpperInvariant(c) : c);
        }
        return text.ToString();
    }

    private static string Format(Variant value) => value.VariantType switch
    {
        Variant.Type.Float => value.AsSingle().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        Variant.Type.Object => value.AsGodotObject() switch
        {
            EnhancedInputAction a => a.Name,
            InputCondition c when string.IsNullOrEmpty(c.ResourceName) => c.Describe(),   // a condition made in place: what it asks
            Resource r => r.ResourceName,
            _ => "…",
        },
        Variant.Type.Array => $"[{value.AsGodotArray().Count}]",
        _ => value.ToString(),
    };

    // A context's few settings, edited in place: its name, id, priority, whether it blocks lower ones, and its description.
    private Control ContextForm(EnhancedInputMappingContext context)
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 6);
        void Field(string label, string help, Control editor)
        {
            grid.AddChild(new Label { Text = label, TooltipText = help, MouseFilter = MouseFilterEnum.Pass, VerticalAlignment = VerticalAlignment.Center });
            editor.TooltipText = help;
            editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            grid.AddChild(editor);
        }
        void Text(string label, string help, StringName property, string value, Action after = null)
        {
            var edit = new LineEdit { Text = value ?? string.Empty, SelectAllOnFocus = true };
            void Commit()
            {
                if (edit.Text == (value ?? string.Empty)) return;
                Change($"Set context {label.ToLowerInvariant()}", context, property, edit.Text);
                after?.Invoke();
            }
            edit.TextSubmitted += _ => Commit();
            edit.FocusExited += Commit;
            Field(label, help, edit);
        }
        Text("Name", "What the dock and the tools call it.", EnhancedInputMappingContext.PropertyName.Name, context.Name, RebuildContextFilter);
        var id = new LineEdit { Text = context.Id, SelectAllOnFocus = true };
        void CommitId()
        {
            string old = context.Id, now = id.Text.Trim();
            if (now.Length == 0 || now == old) return;
            // The old id stays findable: saved settings, recordings and configurations made with it still load.
            var former = (context.FormerIds ?? System.Array.Empty<string>()).Where(f => f != now).ToList();
            if (!former.Contains(old)) former.Add(old);
            var undo = _plugin.GetUndoRedo();
            undo.CreateAction("Set context id");
            undo.AddDoProperty(context, EnhancedInputMappingContext.PropertyName.Id, now);
            undo.AddUndoProperty(context, EnhancedInputMappingContext.PropertyName.Id, context.Get(EnhancedInputMappingContext.PropertyName.Id));
            undo.AddDoProperty(context, EnhancedInputMappingContext.PropertyName.FormerIds, former.ToArray());
            undo.AddUndoProperty(context, EnhancedInputMappingContext.PropertyName.FormerIds, context.Get(EnhancedInputMappingContext.PropertyName.FormerIds));
            undo.AddDoMethod(this, MethodName.SaveContext, _selectedPath);
            undo.AddUndoMethod(this, MethodName.SaveContext, _selectedPath);
            undo.CommitAction();
        }
        id.TextSubmitted += _ => CommitId();
        id.FocusExited += CommitId;
        Field("Id", "What saves, rebinds and code use to find it. Changing it keeps the old one in Former Ids, so what was saved with it still loads.", id);
        var priority = new SpinBox { MinValue = -1000, MaxValue = 1000, Step = 1, Value = context.DefaultPriority };
        priority.ValueChanged += v => { if ((int)v != context.DefaultPriority) Change("Set context priority", context, EnhancedInputMappingContext.PropertyName.DefaultPriority, (int)v); };
        Field("Priority", "Higher priorities are evaluated first, when added without one of their own.", priority);
        var blocks = new CheckBox { Text = "On", ButtonPressed = context.BlockLowerPriority };
        blocks.Toggled += on => Change(on ? "Block lower contexts" : "Stop blocking lower contexts", context, EnhancedInputMappingContext.PropertyName.BlockLowerPriority, on);
        Field("Blocks lower", "While it is active, contexts with lower priority get no input.", blocks);
        var mappings = new Label { Text = context.Bindings.Count.ToString(), VerticalAlignment = VerticalAlignment.Center };
        mappings.AddThemeColorOverride("font_color", _ui.Muted);
        Field("Mappings", "Its bindings: the rows under it in the tree.", mappings);

        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 6);
        column.AddChild(grid);
        column.AddChild(new Label { Text = "Description" });
        var description = new TextEdit
        {
            Text = context.Description ?? string.Empty, WrapMode = TextEdit.LineWrappingMode.Boundary,
            CustomMinimumSize = new Vector2(0, _ui.Px(72)), PlaceholderText = "What it is for (shown in tools and docs).",
        };
        description.FocusExited += () =>
        {
            if (description.Text != (context.Description ?? string.Empty))
                Change("Set context description", context, EnhancedInputMappingContext.PropertyName.Description, description.Text);
        };
        column.AddChild(description);
        return column;
    }

    private void SetDetailEnabled(bool enabled)
    {
        _mappingFields.Visible = enabled;
        _selectionSummary.Visible = !enabled;
        if (_removeBinding != null) _removeBinding.Disabled = !enabled;
        // An action's or a context's summary has its own buttons; the header's Graph is for a mapping.
        if (Named<Button>("MappingGraphButton") is { } graph) graph.Visible = enabled;
    }

    private void UpdateDetail()
    {
        if (_detailTitle == null) return;
        var binding = SelectedBinding();
        var context = SelectedContext();
        _addBinding.Disabled = context == null;
        ShowMappingLayoutCard(binding, context);
        SetDetailEnabled(binding != null);
        _updatingDetail = true;
        try
        {
            foreach (var child in _selectionSummary.GetChildren()) child.QueueFree();
            if (binding == null)
            {
                UpdateGlyphPanel(null);
                RebuildStackCards(true, null);
                RebuildStackCards(false, null);
                if (context == null)
                {
                    _detailTitle.Text = "Select a mapping";
                    _detailPath.Text = string.Empty;
                    _selectionSummary.AddChild(_ui.MutedLabel("Pick a mapping in the tree to edit its input, glyphs, modifiers and triggers.", wrap: true));
                }
                else if (_groupSelected)
                {
                    var action = _selectedGroupAction;
                    _detailTitle.Text = action?.Name ?? "(no action)";
                    _detailPath.Text = $"{context.Name} · {context.Bindings.Count(b => b?.Action == action)} mapping(s)";
                    if (action != null)
                    {
                        var grid = _ui.KeyValues();
                        _ui.AddKeyValue(grid, "Type", TypeText(action));
                        _ui.AddKeyValue(grid, "Evaluation", action.Evaluation.ToString());
                        _ui.AddKeyValue(grid, "Mapped in", string.Join(", ", _contexts.Where(c => c.Context.Bindings.Any(b => b?.Action == action)).Select(c => c.Context.Name)));
                        _selectionSummary.AddChild(grid);
                    }
                    var row = _ui.Row(6);
                    row.AddChild(_ui.Button("Mapping", () => AddBinding(), "Add", "Add another input for this action"));
                    if (action != null) row.AddChild(_ui.Button("Open in graph", () => ShowInGraph(action, null), "GraphEdit",
                        "Open this action's graph: the action and every binding, trigger, modifier and macro, edited as nodes."));
                    _selectionSummary.AddChild(row);
                }
                else
                {
                    _detailTitle.Text = context.Name;
                    _detailPath.Text = _selectedPath;
                    _selectionSummary.AddChild(ContextForm(context));
                    var row = _ui.Row(6);
                    row.AddChild(_ui.Button("Mapping", () => AddBinding(), "Add", "Add a mapping to this context"));
                    _selectionSummary.AddChild(row);
                }
                _pathEdit.Text = _groupsEdit.Text = _rebindEdit.Text = _bindingName.Text = string.Empty;
                ShowInputName(null);
                ShowLimit(null);
                UpdatePartsRow(null);
                return;
            }

            _detailTitle.Text = binding.Action?.Name ?? "(no action)";
            _detailPath.Text = $"{BindingEditing.PathOf(binding.Source)}   ·   {context.Name} #{_selectedIndex}";
            ShowInputName(binding);
            var actions = AllActions();
            _actionPicker.Clear();
            _actionPicker.AddItem("(no action)");
            for (int i = 0; i < actions.Count; i++)
            {
                _actionPicker.AddIconItem(AssetIcon(ActionIconPath, "InputEventAction"), actions[i].Name);
                _actionPicker.SetItemMetadata(i + 1, actions[i]);
                if (actions[i] == binding.Action) _actionPicker.Selected = i + 1;
            }
            if (binding.Action == null) _actionPicker.Selected = 0;
            ShowTypes(_actionTypePicker, _controlTypePicker, binding.Action);
            _bindingName.Text = binding.RebindDisplayName;
            _pathEdit.Text = BindingEditing.PathOf(binding.Source);
            _pathError.Visible = false;
            UpdatePartsRow(binding);
            _clearInput.Disabled = !HasInput(binding);
            _clearInput.TooltipText = _clearInput.Disabled ? "This mapping has no input."
                : "Remove this mapping's input (asks first; Ctrl+Z undoes it). The mapping stays, with no input; its triggers and modifiers can go too.";
            _groupsEdit.Text = BindingEditing.GroupsText(binding);
            ShowLimit(binding);
            _rebindEdit.Text = binding.RebindId;
            RebuildStackCards(true, binding);
            RebuildStackCards(false, binding);
            UpdateGlyphPanel(binding);
        }
        finally
        {
            _updatingDetail = false;
        }
    }

    // Two buttons drawn as one: the left keeps its left corners, the right its right corners.
    private void JoinButtons(Button left, Button right)
    {
        foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus", "hover_pressed" })
        {
            if (left.GetThemeStylebox(state, "Button") is StyleBoxFlat l)
            {
                var box = (StyleBoxFlat)l.Duplicate();
                box.CornerRadiusTopRight = box.CornerRadiusBottomRight = 0;
                left.AddThemeStyleboxOverride(state, box);
            }
            if (right.GetThemeStylebox(state, "Button") is StyleBoxFlat r)
            {
                var box = (StyleBoxFlat)r.Duplicate();
                box.CornerRadiusTopLeft = box.CornerRadiusBottomLeft = 0;
                right.AddThemeStyleboxOverride(state, box);
            }
        }
    }

    // The input's name as prompts and the graph show it ("Wheel Down"), with its device's icon (the input menu's).
    private void ShowInputName(ActionBinding binding)
    {
        bool none = binding?.Source == null || binding.Source.Kind == SourceKind.None;
        if (Named<Label>("MappingInputName") is { } name) name.Text = none ? (binding == null ? string.Empty : "none") : InputPrompts.GetName(binding.Source);
        if (Named<TextureRect>("MappingInputIcon") is { } icon)
            icon.Texture = none ? null : _ui.Icon(InputDeviceIcons.IconName(InputDeviceIcons.GroupOf(binding.Source)));
    }

    private void ApplyBindingName(string text)
    {
        if (_updatingDetail) return;
        var binding = SelectedBinding();
        var name = (text ?? string.Empty).Trim();
        if (binding == null || name == binding.RebindDisplayName) return;
        Change("Set binding name", binding, ActionBinding.PropertyName.RebindDisplayName, name);
    }

    // ------------------------------------------------------------------
    //  Clearing the input
    // ------------------------------------------------------------------

    private static bool HasInput(ActionBinding binding) => binding?.Source != null && binding.Source.Kind != SourceKind.None;

    /// <summary>
    /// Clear, beside Listen: asks first (what goes, that the mapping stays, that Ctrl+Z undoes it), with a choice to
    /// remove the mapping's triggers and modifiers too.
    /// </summary>
    private void ConfirmClearInput()
    {
        var binding = SelectedBinding();
        if (!HasInput(binding)) return;
        if (_listening) StopListening(null);
        if (_compoundNeeded > 0) StopCompound(null);
        int triggers = binding.Triggers.Count(t => t != null);
        int modifiers = binding.Modifiers.Count(m => m != null);

        var dialog = new ConfirmationDialog { Title = "Clear input", OkButtonText = "Clear" };
        var box = _ui.Column(8);
        // Wrapped text needs a width before the first layout, else the dialog grows to fit one word per line.
        var width = new Vector2(_ui.Px(400), 0);
        var warning = new Label
        {
            Text = $"Clear {BindingEditing.PathOf(binding.Source)} from this mapping of {binding.Action?.Name ?? "no action"}?",
            AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = width,
        };
        warning.AddThemeColorOverride("font_color", _ui.Warning);
        box.AddChild(warning);
        var note = _ui.MutedLabel("The mapping stays, with no input, until you choose another. Ctrl+Z undoes it.", wrap: true);
        note.CustomMinimumSize = width;
        box.AddChild(note);
        CheckBox alsoStack = null;
        if (triggers + modifiers > 0)
        {
            var what = new List<string>();
            if (triggers > 0) what.Add(triggers == 1 ? "1 trigger" : $"{triggers} triggers");
            if (modifiers > 0) what.Add(modifiers == 1 ? "1 modifier" : $"{modifiers} modifiers");
            alsoStack = new CheckBox { Text = $"Also remove its {string.Join(" and ", what)}" };
            box.AddChild(alsoStack);
        }
        dialog.AddChild(box);
        dialog.Confirmed += () =>
        {
            ClearInput(binding, alsoStack?.ButtonPressed == true);
            dialog.QueueFree();
        };
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCentered();
    }

    /// <summary>Sets the mapping's input to none (and empties its triggers and modifiers when asked), as one undo step.</summary>
    private void ClearInput(ActionBinding binding, bool stack)
    {
        if (binding == null) return;
        string old = BindingEditing.PathOf(binding.Source);
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(stack ? "Clear input, triggers and modifiers" : "Clear input");
        undo.AddDoProperty(binding, ActionBinding.PropertyName.Source, InputSource.Nothing());
        undo.AddUndoProperty(binding, ActionBinding.PropertyName.Source, binding.Source);
        if (stack)
        {
            undo.AddDoProperty(binding, ActionBinding.PropertyName.Triggers, new Godot.Collections.Array<InputTrigger>());
            undo.AddUndoProperty(binding, ActionBinding.PropertyName.Triggers, binding.Triggers);
            undo.AddDoProperty(binding, ActionBinding.PropertyName.Modifiers, new Godot.Collections.Array<InputModifier>());
            undo.AddUndoProperty(binding, ActionBinding.PropertyName.Modifiers, binding.Modifiers);
        }
        undo.AddDoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.AddUndoMethod(this, MethodName.SaveContext, _selectedPath);
        undo.CommitAction();
        SetStatus($"{binding.Action?.Name ?? "binding"}  ←  none{(stack ? ", no triggers or modifiers" : "")}  ·  Ctrl+Z brings back {old}");
    }
}
#endif
