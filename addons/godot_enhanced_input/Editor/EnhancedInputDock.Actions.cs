#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Actions &amp; Layouts workspace: the action library as a layout comparison matrix (every action with its type
/// and its inputs in the base bindings and in each alternate layout of the config, overrides marked), the selected
/// cell's bindings in that layout (see <c>EnhancedInputDock.Layouts.cs</c>), and the action inspector, which edits
/// the selected action's own settings and lists where it is mapped. Edits are undoable and saved to the action's
/// file (or its mapping context, for an action kept inside one), and layouts into their config.
/// </summary>
public partial class EnhancedInputDock
{
    private Tree _actions;
    private LineEdit _actionSearch;
    private OptionButton _actionContextFilter;
    private Label _actionCount, _actionTitle;
    private VBoxContainer _actionFields, _actionUsage, _actionKindSettings;
    private LineEdit _actionDisplayName, _actionId;
    private OptionButton _actionType, _actionControlType, _actionEvaluation, _actionOwnership;
    private Control _actionOwnershipField;
    private CheckBox _actionConsume, _actionPaused;
    private EnhancedInputAction _selectedAction;

    private Control BuildActionsWorkspace()
    {
        var page = _ui.Column(0);
        page.Name = "Actions";
        var (bar, row) = _ui.Toolbar();
        _actionSearch = new LineEdit { PlaceholderText = "Search actions, inputs, groups…", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(_ui.Px(250), 0), RightIcon = _ui.Icon("Search") };
        _actionSearch.TextChanged += text => { if (_search.Text != text) _search.Text = text; RebuildBindings(); RebuildActions(); };
        row.AddChild(_actionSearch);
        _actionContextFilter = new OptionButton { TooltipText = "Show the actions of every mapping context, or of one.", FitToLongestItem = false, CustomMinimumSize = new Vector2(_ui.Px(130), 0) };
        _actionContextFilter.ItemSelected += i =>
        {
            _onlyContextPath = i <= 0 ? null : _actionContextFilter.GetItemMetadata((int)i).AsString();
            if (i < _contextFilter.ItemCount) _contextFilter.Selected = (int)i;
            RebuildBindings();
            RebuildActions();
        };
        row.AddChild(_actionContextFilter);
        row.AddChild(DockUi.Spacer());
        row.AddChild(_ui.PrimaryButton("Action", NewAction, "Add", "New input action…"));
        row.AddChild(_ui.Button("Import InputMap", ImportInputMap, "Load", "Import the project's Input Map as actions and a mapping context…"));
        row.AddChild(_ui.Button("Context", NewContext, "Add", "New input mapping context…"));
        row.AddChild(_ui.Button("Mapping", AddMappingForAction, "Add", "Map the selected action in the chosen mapping context (or the first one)."));
        page.AddChild(bar);

        var center = _ui.Column(10);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, _ui.Px(14));
        margin.AddChild(center);
        var titleRow = _ui.Row(8);
        titleRow.AddChild(_ui.Title("Action library"));
        _actionCount = _ui.MutedLabel(string.Empty, small: true);
        titleRow.AddChild(_actionCount);
        titleRow.AddChild(DockUi.Spacer());
        titleRow.AddChild(BuildLayoutBar());
        center.AddChild(titleRow);
        var issues = _ui.MutedLabel(string.Empty, small: true);
        issues.Name = LayoutIssuesName;
        issues.ClipText = true;
        issues.MouseFilter = MouseFilterEnum.Pass;
        issues.Visible = false;
        center.AddChild(issues);

        // The comparison matrix: one row per action, a column for the base bindings and one per layout.
        _actions = new Tree
        {
            Columns = MatrixBaseColumn + 1, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Single,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
            TooltipText = "A layout's cell: that action's inputs in the layout (blue: changed by the layout; +: added; off: disabled). Click a cell to edit the action in that layout; double-click an action to open it in the Inspector; drag it onto a mapping or a mapping context.",
        };
        _actions.AddThemeStyleboxOverride("panel", _ui.Box(_ui.Surface, _ui.Line, radius: 5));
        _actions.AddThemeStyleboxOverride("selected", _ui.Box(_ui.Selection, radius: 0));
        _actions.AddThemeStyleboxOverride("selected_focus", _ui.Box(_ui.Selection, _ui.Accent with { A = 0.5f }, radius: 0));
        _actions.ItemSelected += OnMatrixCellSelected;
        _actions.CellSelected += OnMatrixCellSelected;
        _actions.ItemActivated += () => { if (_selectedAction != null) EditInInspector(_selectedAction); };
        _actions.SetDragForwarding(
            Callable.From<Vector2, Variant>(at =>
            {
                if (_actions.GetItemAtPosition(at)?.GetMetadata(0).AsGodotObject() is not EnhancedInputAction action) return default;
                _actions.SetDragPreview(new Label { Text = action.Name });
                return new Godot.Collections.Dictionary { ["type"] = "gei_action", ["action"] = action };
            }),
            Callable.From<Vector2, Variant, bool>((_, _) => false),
            Callable.From<Vector2, Variant>((_, _) => { }));
        // The matrix over the selected cell's bindings, in a split the user can drag: the detail scrolls on its own, so
        // a long one (a layout's binding cards) never squeezes the matrix down to its header.
        var split = new VSplitContainer { Name = "LayoutSplit", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _actions.CustomMinimumSize = new Vector2(0, _ui.Px(150));
        split.AddChild(_actions);
        var detailScroll = new ScrollContainer
        {
            Name = LayoutDetailScrollName, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, Visible = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, _ui.Px(160)),
        };
        var detail = BuildLayoutDetail();
        detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        detailScroll.AddChild(detail);
        split.AddChild(detailScroll);
        center.AddChild(split);

        page.AddChild(_ui.ThreePane(null, margin, BuildActionInspector(), "actions", rightWidth: 315));
        page.GetChild<Control>(1).SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
    }

    private Control BuildActionInspector()
    {
        var (scroll, body) = _ui.ScrollPane(_ui.Pane);
        body.AddChild(_ui.Subheading("Action inspector"));
        _actionTitle = _ui.Heading("Select an action");
        body.AddChild(_actionTitle);
        _actionFields = _ui.Column(10);
        body.AddChild(_actionFields);

        _actionDisplayName = new LineEdit { PlaceholderText = "the name players see (empty: the id)" };
        _actionDisplayName.TextSubmitted += _ => ApplyActionText(EnhancedInputAction.PropertyName.DisplayName, _actionDisplayName.Text);
        _actionDisplayName.FocusExited += () => ApplyActionText(EnhancedInputAction.PropertyName.DisplayName, _actionDisplayName.Text);
        _actionFields.AddChild(_ui.Field("Display name", _actionDisplayName));
        _actionId = new LineEdit { TooltipText = "The name code, recordings and saved settings look the action up by. Renaming it breaks those lookups." };
        if (_ui.MonoFont != null) _actionId.AddThemeFontOverride("font", _ui.MonoFont);
        _actionId.TextSubmitted += _ => ApplyActionText(EnhancedInputAction.PropertyName.Name, _actionId.Text);
        _actionId.FocusExited += () => ApplyActionText(EnhancedInputAction.PropertyName.Name, _actionId.Text);
        _actionFields.AddChild(_ui.Field("Stable id", _actionId));

        (_actionType, _actionControlType) = BuildTypePickers(() => _selectedAction);
        _actionFields.AddChild(_ui.Pair(_ui.Field("Action type", _actionType), _ui.Field("Control type", _actionControlType)));
        _actionEvaluation = EnumOption<ActionEvaluation>();
        _actionEvaluation.TooltipText = "When the action reports while it is held: every frame, on a change, on presses and releases, every event (pass-through), or while tracked.";
        _actionEvaluation.ItemSelected += i => ApplyActionEnum(EnhancedInputAction.PropertyName.Evaluation, _actionEvaluation.GetItemId((int)i));
        _actionFields.AddChild(_ui.Field("Evaluation", _actionEvaluation));

        _actionConsume = new CheckBox { Text = "Consume input", TooltipText = "While this action's context is active, its sources are hidden from lower-priority contexts." };
        _actionConsume.Toggled += on => ApplyActionValue(EnhancedInputAction.PropertyName.ConsumeInput, on);
        _actionPaused = new CheckBox { Text = "Trigger when paused", TooltipText = "Keep receiving input while the scene tree is paused." };
        _actionPaused.Toggled += on => ApplyActionValue(EnhancedInputAction.PropertyName.TriggerWhenPaused, on);
        _actionFields.AddChild(_actionConsume);
        _actionFields.AddChild(_actionPaused);

        // Settings only some value types have.
        _actionKindSettings = _ui.Column(8);
        _actionOwnership = EnumOption<BindingOwnership>();
        _actionOwnership.TooltipText = "Which binding gives a structured action its value when several have one.";
        _actionOwnership.ItemSelected += i => ApplyActionEnum(EnhancedInputAction.PropertyName.Ownership, _actionOwnership.GetItemId((int)i));
        _actionOwnershipField = _ui.Field("Ownership", _actionOwnership);
        _actionFields.AddChild(_actionOwnershipField);
        _actionFields.AddChild(_actionKindSettings);

        _actionFields.AddChild(_ui.Rule());
        _actionFields.AddChild(_ui.Section("Used in mappings", out _actionUsage));
        _actionFields.AddChild(_ui.Button("Open in Inspector", () => EditInInspector(_selectedAction), "Edit", "Every setting of the action, including its modifiers, triggers and options."));
        _actionFields.Visible = false;
        return scroll;
    }

    private static OptionButton EnumOption<T>() where T : struct, System.Enum
    {
        var option = new OptionButton { FitToLongestItem = false };
        foreach (var value in System.Enum.GetValues<T>()) option.AddItem(value.ToString(), System.Convert.ToInt32(value));
        return option;
    }

    private void RebuildActions()
    {
        if (_actions == null) return;
        _actions.Clear();
        var root = _actions.CreateItem();
        var shown = FilteredContexts().ToList();
        var actions = AllActions();
        if (_shownConfig != null || _onlyContextPath != null)
            actions = actions.Where(a => (_shownConfig != null && _shownConfig.Actions.Contains(a) && _onlyContextPath == null) || shown.Any(c => c.Context.Bindings.Any(b => b?.Action == a))).ToList();
        var filter = _actionSearch?.Text.Trim() ?? string.Empty;
        if (filter.Length > 0) actions = actions.Where(a => a.Name.Contains(filter, System.StringComparison.OrdinalIgnoreCase) || a.GetDisplayName().Contains(filter, System.StringComparison.OrdinalIgnoreCase)).ToList();
        RefreshLayoutBar();
        var layouts = ConfigLayouts();
        var editing = EditingLayout;
        if (editing != null && Named<CheckBox>(LayoutChangedOnlyName) is { ButtonPressed: true })
            actions = actions.Where(a => LayoutChangesAction(editing, a, shown)).ToList();
        SetMatrixColumns(layouts, editing);
        int editingColumn = editing == null ? MatrixBaseColumn : MatrixBaseColumn + 1 + layouts.IndexOf(editing);

        var icon = AssetIcon(ActionIconPath, "InputEventAction");
        TreeItem reselect = null;
        foreach (var action in actions)
        {
            var where = shown.Where(c => c.Context.Bindings.Any(b => b?.Action == action)).Select(c => c.Context.Name).ToList();
            int count = shown.Sum(c => c.Context.Bindings.Count(b => b?.Action == action));
            var item = _actions.CreateItem(root);
            item.SetText(0, action.Name);
            item.SetIcon(0, icon);
            item.SetIconModulate(0, _ui.Warning);
            LimitIcon(item, 0);
            item.SetTooltipText(0, (string.IsNullOrEmpty(action.ResourcePath) || action.ResourcePath.Contains("::") ? "(inside a mapping context)" : action.ResourcePath)
                + $"\n{Plural(count, "mapping")} in {(where.Count == 0 ? "no context yet" : string.Join(", ", where))} · evaluation {action.Evaluation}");
            item.SetText(1, TypeText(action));
            item.SetCustomColor(1, _ui.Accent);
            FillMatrixCell(item, MatrixBaseColumn, action, null, shown);
            for (int l = 0; l < layouts.Count; l++) FillMatrixCell(item, MatrixBaseColumn + 1 + l, action, layouts[l], shown);
            item.SetMetadata(0, action);
            item.CustomMinimumHeight = _ui.Px(28);
            if (action == _selectedAction) reselect = item;
        }
        _actionCount.Text = (actions.Count == 1 ? "1 resource" : $"{actions.Count} resources") + (layouts.Count > 0 ? $"  ·  {Plural(layouts.Count, "layout")}" : string.Empty);
        if (reselect != null) reselect.Select(_selectedAction != null && editingColumn >= MatrixBaseColumn ? editingColumn : 0);
        else _selectedAction = null;
        UpdateActionInspector();
        ShowLayoutDetail();
    }

    private void UpdateActionInspector()
    {
        if (_actionFields == null) return;
        var action = _selectedAction;
        _actionFields.Visible = action != null;
        _actionTitle.Text = action == null ? "Select an action" : action.Name;
        if (action == null) return;
        _updatingDetail = true;
        try
        {
            _actionDisplayName.Text = action.DisplayName;
            _actionId.Text = action.Name;
            ShowTypes(_actionType, _actionControlType, action);
            _actionEvaluation.Selected = _actionEvaluation.GetItemIndex((int)action.Evaluation);
            _actionConsume.SetPressedNoSignal(action.ConsumeInput);
            _actionPaused.SetPressedNoSignal(action.TriggerWhenPaused);

            foreach (var child in _actionKindSettings.GetChildren()) child.QueueFree();
            var kind = action.ValueKind;
            _actionOwnershipField.Visible = ValueFields.IsStructured(kind) && kind != ActionValueKind.Enum;
            if (_actionOwnershipField.Visible) _actionOwnership.Selected = _actionOwnership.GetItemIndex((int)action.Ownership);
            if (kind == ActionValueKind.Enum)
            {
                var grid = _ui.KeyValues();
                _ui.AddKeyValue(grid, "Options", (action.Options?.Count ?? 0).ToString());
                _ui.AddKeyValue(grid, "Selection", action.Selection.ToString());
                _ui.AddKeyValue(grid, "Default", string.IsNullOrEmpty(action.DefaultOptionId) ? "the first option" : action.DefaultOptionId);
                _actionKindSettings.AddChild(grid);
                _actionKindSettings.AddChild(_ui.MutedLabel("Edit the options in the Inspector.", small: true));
            }
            else if (kind == ActionValueKind.Integer)
            {
                var grid = _ui.KeyValues();
                _ui.AddKeyValue(grid, "Rounding", action.IntegerRounding.ToString());
                _ui.AddKeyValue(grid, "Range", action.ClampInteger ? $"{action.IntegerMinimum} … {action.IntegerMaximum}" : "unclamped");
                _actionKindSettings.AddChild(grid);
            }
            else if (!ValueFields.IsStructured(kind))
            {
                _actionKindSettings.AddChild(_ui.Field("Accumulation", new Label { Text = action.Accumulation.ToString() }));
            }

            foreach (var child in _actionUsage.GetChildren()) child.QueueFree();
            int uses = 0;
            foreach (var (path, context) in _contexts)
                for (int i = 0; i < context.Bindings.Count; i++)
                {
                    var binding = context.Bindings[i];
                    if (binding?.Action != action) continue;
                    uses++;
                    int index = i;
                    var button = new Button
                    {
                        Text = $"{(binding.Source == null ? "(no input)" : InputPrompts.GetName(binding.Source))}   ·   {context.Name}",
                        Alignment = HorizontalAlignment.Left, Flat = true, Icon = _ui.Icon("ExternalLink"), IconAlignment = HorizontalAlignment.Right,
                        TooltipText = $"{BindingEditing.PathOf(binding.Source)} in {path}",
                    };
                    button.Pressed += () => SelectMapping(path, index);
                    _actionUsage.AddChild(button);
                }
            if (uses == 0) _actionUsage.AddChild(_ui.MutedLabel("Not mapped yet: drag the action onto a mapping context, or use + Mapping.", small: true, wrap: true));
        }
        finally
        {
            _updatingDetail = false;
        }
    }

    private void ApplyActionText(StringName property, string text)
    {
        if (_updatingDetail || _selectedAction == null) return;
        var value = (text ?? string.Empty).Trim();
        if (value == _selectedAction.Get(property).AsString()) return;
        if (property == EnhancedInputAction.PropertyName.Name && value.Length == 0) { _actionId.Text = _selectedAction.Name; return; }
        ChangeAction($"Set {_selectedAction.Name} {property.ToString().ToLowerInvariant()}", _selectedAction, property, value);
    }

    private void ApplyActionEnum(StringName property, int value)
    {
        if (_updatingDetail || _selectedAction == null || _selectedAction.Get(property).AsInt32() == value) return;
        ChangeAction($"Set {_selectedAction.Name} {property}", _selectedAction, property, value);
    }

    private void ApplyActionValue(StringName property, bool value)
    {
        if (_updatingDetail || _selectedAction == null || _selectedAction.Get(property).AsBool() == value) return;
        ChangeAction($"Set {_selectedAction.Name} {property}", _selectedAction, property, value);
    }

    /// <summary>Changes an action's property undoably and saves the action (its file, or the contexts it lives in).</summary>
    private void ChangeAction(string label, EnhancedInputAction action, StringName property, Variant value)
        => ChangeAction(label, action, new List<(StringName Property, Variant Value)> { (property, value) });

    /// <summary>Changes several properties of an action as one undo step, then saves it.</summary>
    private void ChangeAction(string label, EnhancedInputAction action, IReadOnlyList<(StringName Property, Variant Value)> changes)
    {
        if (action == null || changes.Count == 0) return;
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        foreach (var (property, value) in changes)
        {
            undo.AddDoProperty(action, property, value);
            undo.AddUndoProperty(action, property, action.Get(property));
        }
        undo.AddDoMethod(this, MethodName.SaveAction, action);
        undo.AddUndoMethod(this, MethodName.SaveAction, action);
        undo.CommitAction();
    }

    private void SaveAction(EnhancedInputAction action)
    {
        var path = action.ResourcePath;
        if (!string.IsNullOrEmpty(path) && !path.Contains("::"))
        {
            var error = ResourceSaver.Save(action, path);
            if (error != Error.Ok) SetStatus($"Could not save {path}: {error}");
            Revalidate();
            return;
        }
        // An action kept inside a mapping context is saved with it.
        foreach (var (contextPath, context) in _contexts)
            if (context.Bindings.Any(b => b?.Action == action)) SaveContext(contextPath);
    }

    /// <summary>Maps the selected action in the chosen mapping context (else the first shown) and opens it in Mappings.</summary>
    private void AddMappingForAction()
    {
        if (_selectedAction == null) { SetStatus("Select an action first."); return; }
        var target = FilteredContexts().FirstOrDefault();
        if (target.Context == null) { SetStatus("Create a mapping context first (+ Context)."); return; }
        _selectedPath = target.Path;
        _selectedIndex = -1;   // an index into the previously selected context means nothing here
        _groupSelected = false;
        _tabs.CurrentTab = TabMappings;
        AddBinding(_selectedAction);
    }
}
#endif
