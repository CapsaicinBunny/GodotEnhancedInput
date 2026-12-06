#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Alternate binding layouts in the Actions &amp; Layouts workspace: which layout is being edited (kept per config in
/// the editor settings), the comparison matrix's cells, the selected cell's bindings in that layout with their
/// overrides, creating, editing, duplicating, exporting, importing and deleting layouts. Every edit is undoable and
/// saved into the config file the layouts belong to. The parts are found by name (no state is kept on the dock).
/// </summary>
public partial class EnhancedInputDock
{
    // The layout row's parts.
    private const string LayoutPickerName = "LayoutPicker", LayoutManageName = "LayoutManage", LayoutAddName = "LayoutAdd",
        LayoutDeviceName = "LayoutDeviceFilter", LayoutChangedOnlyName = "LayoutChangedOnly", LayoutIssuesName = "LayoutIssues",
        LayoutDetailName = "LayoutDetail", LayoutDetailBodyName = "LayoutDetailBody", LayoutDetailScrollName = "LayoutDetailScroll";

    // The matrix's columns before the layouts: action, type, base bindings.
    private const int MatrixBaseColumn = 2;

    private enum LayoutMenu { Properties, Duplicate, Compare, ResetAll, Import, Export, Delete, SeparateIds }

    // ------------------------------------------------------------------
    //  Which config, which layout
    // ------------------------------------------------------------------

    /// <summary>The config whose layouts are shown: the one chosen in the top bar, else the only one.</summary>
    private EnhancedInputConfig LayoutConfig => _shownConfig ?? (_configs.Count == 1 ? _configs[0].Config : null);

    private string ConfigPathOf(EnhancedInputConfig config) => config == null ? null : _configs.FirstOrDefault(c => c.Config == config).Path;

    private List<InputBindingLayout> ConfigLayouts() => LayoutConfig?.Layouts.Where(l => l != null).ToList() ?? new List<InputBindingLayout>();

    /// <summary>The layout being edited (null: the base bindings), remembered per config in the editor settings.</summary>
    private InputBindingLayout EditingLayout
    {
        get
        {
            var config = LayoutConfig;
            if (config == null) return null;
            string id = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, "editing_layout:" + ConfigPathOf(config), string.Empty).AsString();
            return string.IsNullOrEmpty(id) ? null : config.Layouts.FirstOrDefault(l => l != null && l.Id == id);
        }
    }

    /// <summary>Edits another layout: Actions &amp; Layouts, Mappings and Graph all follow it.</summary>
    private void SetEditingLayout(InputBindingLayout layout)
    {
        var config = LayoutConfig;
        if (config == null) return;
        EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, "editing_layout:" + ConfigPathOf(config), layout?.Id ?? string.Empty);
        RebuildActions();
        RebuildBindings();
        Sequences?.Refresh();
        RefreshLiveLayouts();
        ApplyLiveLayout();   // the Profiler's player follows when it profiles the editing layout
    }

    /// <summary>Opens Actions &amp; Layouts on a layout (by id), showing its config when another one is shown.</summary>
    private void GoToLayout(string id)
    {
        var config = LayoutConfig?.FindLayout(id) != null ? LayoutConfig : _configs.Select(c => c.Config).FirstOrDefault(c => c.FindLayout(id) != null);
        if (config == null) return;
        if (config != LayoutConfig)
        {
            _shownConfig = config;
            RebuildConfigFilter();
            RebuildContextFilter();
        }
        SetEditingLayout(config.FindLayout(id));
        _tabs.CurrentTab = TabActions;
    }

    /// <summary>The layouts' problems (every config's) as issues for the Problems tab.</summary>
    private List<BindingIssue> LayoutIssues()
    {
        var issues = new List<BindingIssue>();
        foreach (var (_, config) in _configs)
            foreach (var found in InputBindingLayout.Validate(config))
            {
                var context = string.IsNullOrEmpty(found.ContextId) ? null : config.FindContext(found.ContextId);
                int index = context == null || string.IsNullOrEmpty(found.BindingId) ? -1 : context.Bindings.ToList().FindIndex(b => b?.Id == found.BindingId);
                var binding = index >= 0 ? context.Bindings[index] : null;
                var issue = new BindingIssue
                {
                    Severity = found.IsError ? IssueSeverity.Error : IssueSeverity.Warning, Rule = IssueRules.Layout, Message = found.Message,
                    Context = context, Binding = binding, BindingIndex = index, Action = binding?.Action, Subject = found.Layout?.Id ?? string.Empty,
                };
                issue.IsIntentional = context != null && (context.IntentionalIssues ?? System.Array.Empty<string>()).Contains(issue.Key);
                issues.Add(issue);
            }
        return issues;
    }

    /// <summary>
    /// The config a layout's own resource belongs to — a layout, its overrides, an override's source, modifiers or
    /// triggers, a binding it adds — or null: what the Inspector edits there is saved into that config.
    /// </summary>
    private EnhancedInputConfig ConfigOwningLayoutPart(GodotObject part)
    {
        if (part is not Resource || part is EnhancedInputResource) return null;
        bool In(ActionBinding b) => b == part || b.Source == part || b.Modifiers.Contains(part as InputModifier) || b.Triggers.Contains(part as InputTrigger);
        foreach (var (_, config) in _configs)
            foreach (var layout in config.Layouts)
            {
                if (layout == null) continue;
                if (layout == part) return config;
                foreach (var context in layout.Overrides)
                {
                    if (context == null) continue;
                    if (context == part) return config;
                    foreach (var o in context.Bindings)
                        if (o != null && (o == part || o.Source == part || o.Modifiers.Contains(part as InputModifier) || o.Triggers.Contains(part as InputTrigger))) return config;
                    foreach (var added in context.Added)
                        if (added != null && In(added)) return config;
                }
                foreach (var a in layout.Actions)
                    if (a != null && (a == part || a.Modifiers.Contains(part as InputModifier) || a.Triggers.Contains(part as InputTrigger) || a.Events.Contains(part as ActionEvent)))
                        return config;
            }
        return null;
    }

    private static string LayoutName(InputBindingLayout layout) => layout == null ? "Base" : layout.Name;

    // ------------------------------------------------------------------
    //  The layout row
    // ------------------------------------------------------------------

    /// <summary>
    /// The editing layout, in the top bar: Actions &amp; Layouts, Mappings and Graph all show and edit it. Its menu and
    /// + Layout sit next to it.
    /// </summary>
    private Control BuildLayoutSelector()
    {
        var row = _ui.Row(4);
        row.AddChild(_ui.MutedLabel("Layout", small: true));
        var picker = new OptionButton { Name = LayoutPickerName, Flat = true, FitToLongestItem = false, ClipText = true, CustomMinimumSize = new Vector2(_ui.Px(150), 0), TooltipText = "The layout Actions & Layouts, Mappings and Graph edit. Base: the bindings themselves, which every layout inherits." };
        picker.ItemSelected += i =>
        {
            var layouts = ConfigLayouts();
            SetEditingLayout(i <= 0 || i - 1 >= layouts.Count ? null : layouts[(int)i - 1]);
        };
        row.AddChild(picker);
        var manage = new MenuButton { Name = LayoutManageName, Icon = Icon("GuiTabMenuHl") ?? Icon("Tools"), Flat = true, TooltipText = "Manage the layout: properties, duplicate, compare, reset, import, export, delete." };
        var popup = manage.GetPopup();
        popup.AddItem("Rename / edit properties…", (int)LayoutMenu.Properties);
        popup.AddItem("Duplicate layout", (int)LayoutMenu.Duplicate);
        popup.AddItem("Compare with parent", (int)LayoutMenu.Compare);
        popup.AddItem("Reset all overrides…", (int)LayoutMenu.ResetAll);
        popup.AddSeparator();
        popup.AddItem("Import overrides…", (int)LayoutMenu.Import);
        popup.AddItem("Export layout…", (int)LayoutMenu.Export);
        popup.AddSeparator();
        popup.AddItem("Delete layout…", (int)LayoutMenu.Delete);
        popup.AddSeparator();
        popup.AddItem("Separate shared binding ids…", (int)LayoutMenu.SeparateIds);
        popup.SetItemTooltip(popup.ItemCount - 1, "Bindings of one context that share an id (two actions on one rebind slot) get ids of their own, so a layout can change each alone. Overrides that applied to both are copied, so nothing plays differently.");
        popup.IdPressed += id => OnLayoutMenu((LayoutMenu)(int)id);
        row.AddChild(manage);
        var add = _ui.Button("Layout", () => ShowLayoutDialog(null), "Add", "Create an alternate layout of this config's bindings.");
        add.Name = LayoutAddName;
        add.Flat = true;
        row.AddChild(add);
        return row;
    }

    /// <summary>The matrix's filters: the kind of input shown, and only what the editing layout changes.</summary>
    private Control BuildLayoutBar()
    {
        var row = _ui.Row(8);
        var devices = new OptionButton { Name = LayoutDeviceName, FitToLongestItem = false, TooltipText = "Show the inputs of one kind of device." };
        devices.AddItem("All inputs", -1);
        devices.AddItem("Keyboard & mouse", (int)InputDeviceKind.KeyboardMouse);
        devices.AddItem("Gamepad", (int)InputDeviceKind.Joypad);
        devices.AddItem("Touch", (int)InputDeviceKind.Touch);
        devices.AddItem("Pen", (int)InputDeviceKind.Pen);
        devices.AddItem("Other", (int)InputDeviceKind.Other);
        devices.ItemSelected += _ => RebuildActions();
        row.AddChild(devices);
        var changed = new CheckBox { Name = LayoutChangedOnlyName, Text = "Overridden only", TooltipText = "Show only the actions the editing layout changes (overrides, disables or adds bindings of)." };
        changed.Toggled += _ => RebuildActions();
        row.AddChild(changed);
        return row;
    }

    /// <summary>The layout row's state: the picker's items, what can be used without a config.</summary>
    private void RefreshLayoutBar()
    {
        var picker = Named<OptionButton>(LayoutPickerName);
        if (picker == null) return;
        var config = LayoutConfig;
        var layouts = ConfigLayouts();
        var editing = EditingLayout;
        picker.Clear();
        picker.AddItem("Base");
        picker.SetItemTooltip(0, "The bindings themselves: every layout inherits them.");
        for (int i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i];
            picker.AddItem(layout.Parent == null ? layout.Name : $"{layout.Name}  ·  inherits {layout.Parent.Name}");
            picker.SetItemTooltip(i + 1, string.IsNullOrEmpty(layout.Description) ? $"id: {layout.Id}" : $"{layout.Description}\nid: {layout.Id}");
            if (layout == editing) picker.Selected = i + 1;
        }
        if (editing == null) picker.Selected = 0;
        picker.Disabled = config == null;
        string noConfig = _configs.Count == 0
            ? "Layouts belong to an input config: create one (EnhancedInputConfig) to add layouts."
            : "Choose the config whose layouts to edit in the top bar.";
        picker.TooltipText = config == null ? noConfig : "The layout Actions & Layouts, Mappings and Graph edit. Base: the bindings themselves, which every layout inherits.";
        if (Named<Button>(LayoutAddName) is { } add)
        {
            add.Disabled = config == null;
            add.TooltipText = config == null ? noConfig : "Create an alternate layout of this config's bindings.";
        }
        if (Named<MenuButton>(LayoutManageName) is { } manage) manage.Disabled = editing == null;
        if (Named<Label>(LayoutIssuesName) is { } issues)
        {
            var found = config == null ? new List<LayoutIssue>() : InputBindingLayout.Validate(config);
            issues.Visible = found.Count > 0;
            issues.Text = found.Count == 0 ? string.Empty : $"{Plural(found.Count, "layout problem")}: {found[0].Message}";
            issues.TooltipText = DockUi.Wrap(string.Join("\n", found.Select(f => f.ToString())));
            issues.AddThemeColorOverride("font_color", found.Any(f => f.IsError) ? _ui.Error : _ui.Warning);
        }
    }

    // ------------------------------------------------------------------
    //  The matrix
    // ------------------------------------------------------------------

    private bool FitsDeviceFilter(InputSource source)
    {
        var filter = Named<OptionButton>(LayoutDeviceName);
        if (filter == null || filter.Selected <= 0) return true;
        if (source == null || source.Kind == SourceKind.None) return false;
        var kind = (InputDeviceKind)filter.GetItemId(filter.Selected);
        var actual = InputPrompts.DeviceKindOf(source);
        return kind == InputDeviceKind.Other ? actual is InputDeviceKind.Other or InputDeviceKind.Custom : actual == kind;
    }

    private static string InputName(InputSource source) => source == null || source.Kind == SourceKind.None ? "none" : InputPrompts.GetName(source);

    /// <summary>Whether the editing layout itself changes one of the action's bindings (for "Overridden only").</summary>
    private bool LayoutChangesAction(InputBindingLayout layout, EnhancedInputAction action, List<(string Path, EnhancedInputMappingContext Context)> contexts)
    {
        foreach (var (_, context) in contexts)
            foreach (var binding in InputBindingLayout.BindingsOf(layout, context))
            {
                if (binding.Action != action) continue;
                var resolved = layout.Resolve(context, binding);
                if (resolved.Overridden != BindingOverrideFields.None || resolved.AddedBy == layout) return true;
            }
        return layout.FindActionOverride(action) is { IsEmpty: false };
    }

    /// <summary>Sets up the matrix's columns: action, type, base, then each layout (the edited one marked).</summary>
    private void SetMatrixColumns(List<InputBindingLayout> layouts, InputBindingLayout editing)
    {
        int columns = MatrixBaseColumn + 1 + layouts.Count;
        if (_actions.Columns != columns) _actions.Columns = columns;
        _actions.SetColumnTitle(0, "Action");
        _actions.SetColumnTitle(1, "Type");
        for (int c = MatrixBaseColumn; c < columns; c++)
        {
            var layout = c == MatrixBaseColumn ? null : layouts[c - MatrixBaseColumn - 1];
            _actions.SetColumnTitle(c, (layout == editing ? "● " : string.Empty) + LayoutName(layout));
            _actions.SetColumnTitleTooltipText(c, layout == null ? "The bindings themselves" : $"{layout.Name}{(layout.Parent != null ? $" · inherits {layout.Parent.Name}" : string.Empty)} · {Plural(layout.OverrideCount, "override")}");
        }
        for (int c = 0; c < columns; c++)
        {
            _actions.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
            _actions.SetColumnExpand(c, c != 1);
            _actions.SetColumnExpandRatio(c, c == 0 ? 2 : 1);
            _actions.SetColumnClipContent(c, c >= MatrixBaseColumn);
        }
    }

    /// <summary>One cell: the action's inputs in a layout (null: the base), coloured by where they come from.</summary>
    private void FillMatrixCell(TreeItem item, int column, EnhancedInputAction action, InputBindingLayout layout, List<(string Path, EnhancedInputMappingContext Context)> contexts)
    {
        var parts = new List<string>();
        var tips = new List<string>();
        bool here = false, inherited = false;
        foreach (var (_, context) in contexts)
            foreach (var binding in InputBindingLayout.BindingsOf(layout, context))
            {
                if (binding.Action != action) continue;
                var resolved = InputBindingLayout.Resolve(layout, context, binding);
                if (!FitsDeviceFilter(resolved.Source) && !FitsDeviceFilter(binding.Source)) continue;
                bool added = resolved.AddedBy != null;
                bool ownChange = layout != null && (resolved.Overridden != BindingOverrideFields.None || resolved.AddedBy == layout);
                bool inheritedChange = layout != null && !ownChange && (resolved.Inherited != BindingOverrideFields.None || added);
                here |= ownChange;
                inherited |= inheritedChange;
                string text = InputName(resolved.Source);
                if (added) text = "+" + text;
                if (!resolved.Enabled) text = $"({text} off)";
                parts.Add(text);
                string state = layout == null ? "base"
                    : !resolved.Enabled ? "disabled in this layout"
                    : resolved.AddedBy == layout ? "added in this layout"
                    : added ? $"added in {resolved.AddedBy.Name}"
                    : resolved.Overridden != BindingOverrideFields.None ? $"overridden ({resolved.Overridden})"
                    : resolved.Inherited != BindingOverrideFields.None ? "inherited from a parent layout"
                    : "inherited from the base";
                tips.Add($"{context.Name}: {InputName(binding.Source)} → {InputName(resolved.Source)}  ({state})");
            }
        item.SetText(column, parts.Count == 0 ? "—" : string.Join("  ·  ", parts));
        item.SetTooltipText(column, tips.Count == 0 ? "Not bound here" : string.Join("\n", tips));
        if (parts.Count == 0) item.SetCustomColor(column, _ui.Muted);
        else if (here)
        {
            item.SetCustomColor(column, _ui.Accent);
            item.SetCustomBgColor(column, _ui.Accent with { A = 0.16f });
        }
        else if (inherited) item.SetCustomColor(column, _ui.Accent with { A = 0.7f });
    }

    private void OnMatrixCellSelected()
    {
        var item = _actions.GetSelected();
        _selectedAction = item?.GetMetadata(0).AsGodotObject() as EnhancedInputAction;
        int column = _actions.GetSelectedColumn();
        if (column >= MatrixBaseColumn && LayoutConfig != null)
        {
            var layouts = ConfigLayouts();
            var layout = column == MatrixBaseColumn ? null : column - MatrixBaseColumn - 1 < layouts.Count ? layouts[column - MatrixBaseColumn - 1] : null;
            if (layout != EditingLayout)
            {
                // Choosing a layout's cell edits that layout (the matrix is rebuilt and the cell selected again).
                SetEditingLayout(layout);
                return;
            }
        }
        UpdateActionInspector();
        ShowLayoutDetail();
    }

    // ------------------------------------------------------------------
    //  The selected cell: the action's bindings in the editing layout
    // ------------------------------------------------------------------

    private Control BuildLayoutDetail()
    {
        var section = _ui.Section("Bindings in the layout", out var body);
        section.Name = LayoutDetailName;
        body.Name = LayoutDetailBodyName;
        section.Visible = false;
        return section;
    }

    private void ShowLayoutDetail()
    {
        var section = Named<Control>(LayoutDetailName);
        var body = Named<VBoxContainer>(LayoutDetailBodyName);
        if (section == null || body == null) return;
        foreach (var child in body.GetChildren()) child.QueueFree();
        var action = _selectedAction;
        var config = LayoutConfig;
        section.Visible = action != null && config != null;
        // Its scroll area goes with it, so the matrix has the whole height when nothing is selected.
        if (Named<Control>(LayoutDetailScrollName) is { } scroll) scroll.Visible = section.Visible;
        if (!section.Visible) return;
        var layout = EditingLayout;
        var contexts = FilteredContexts().ToList();

        var head = _ui.Row(8);
        head.AddChild(_ui.Title($"{action.Name}  ·  {LayoutName(layout)}"));
        head.AddChild(DockUi.Spacer());
        head.AddChild(_ui.MutedLabel(layout == null ? "Base bindings" : layout.Parent == null ? "Inherits the base" : $"Inherits {layout.Parent.Name}", small: true));
        body.AddChild(head);

        if (layout == null)
        {
            body.AddChild(_ui.MutedLabel("The base bindings are edited in Mappings and Graph; every layout inherits them. Choose a layout's column (or + Layout) to override them.", small: true, wrap: true));
            foreach (var (path, context) in contexts)
                for (int i = 0; i < context.Bindings.Count; i++)
                {
                    var binding = context.Bindings[i];
                    if (binding?.Action != action) continue;
                    int index = i;
                    var row = _ui.Row(8);
                    row.AddChild(_ui.MutedLabel(context.Name, small: true));
                    row.AddChild(new Label { Text = InputName(binding.Source), SizeFlagsHorizontal = SizeFlags.ExpandFill });
                    row.AddChild(_ui.Button("Open in Mappings", () => SelectMapping(path, index), "ExternalLink", "Edit this binding in the Mappings tab."));
                    body.AddChild(row);
                }
            return;
        }

        body.AddChild(ActionLayoutCard(layout, action));
        int shown = 0;
        foreach (var (path, context) in contexts)
            foreach (var binding in InputBindingLayout.BindingsOf(layout, context))
            {
                if (binding.Action != action) continue;
                body.AddChild(LayoutBindingRow(layout, path, context, binding));
                shown++;
            }
        if (shown == 0) body.AddChild(_ui.MutedLabel($"{action.Name} has no bindings in the contexts shown.", small: true, wrap: true));

        // A binding that exists only in this layout.
        var addRow = _ui.Row(8);
        var target = new OptionButton { FitToLongestItem = false, TooltipText = "The context the new binding goes into." };
        foreach (var (path, context) in contexts)
        {
            target.AddItem(context.Name);
            target.SetItemMetadata(target.ItemCount - 1, path);
        }
        int preferred = contexts.FindIndex(c => c.Context.Bindings.Any(b => b?.Action == action));
        if (preferred >= 0) target.Selected = preferred;
        Button add = null;
        add = _ui.Button($"Add binding in {layout.Name}", () =>
        {
            var context = target.Selected < 0 ? null : ContextAt(target.GetItemMetadata(target.Selected).AsString());
            if (context == null) return;
            OpenLayoutInputPicker($"Choose the input of a new {action.Name} binding in {layout.Name} ({context.Name}).", null, source =>
            {
                if (source == null) return;
                var binding = ActionBinding.Create(action, source);
                EditLayouts(layout, $"Add {action.Name} binding in {layout.Name}", () => layout.AddBinding(context, binding));
            }, add);
        }, "Add", "A binding that exists only in this layout (and the layouts inheriting from it); the context itself is not changed.");
        add.Disabled = contexts.Count == 0;
        addRow.AddChild(add);
        if (contexts.Count > 1) addRow.AddChild(target);
        body.AddChild(addRow);
    }

    /// <summary>One binding in the editing layout: inherited and effective input, where it comes from, and what can be done to it.</summary>
    private Control LayoutBindingRow(InputBindingLayout layout, string path, EnhancedInputMappingContext context, ActionBinding binding)
    {
        var resolved = layout.Resolve(context, binding);
        var parent = InputBindingLayout.Resolve(layout.Parent, context, binding);
        var box = _ui.Column(4);

        string state = !resolved.Enabled && (resolved.Overridden & BindingOverrideFields.Enabled) != 0 ? "Disabled in this layout"
            : !resolved.Enabled ? "Disabled by a parent layout"
            : resolved.AddedBy == layout ? "Added in this layout"
            : resolved.AddedBy != null ? $"Added in {resolved.AddedBy.Name}"
            : resolved.Overridden != BindingOverrideFields.None ? "Overridden"
            : resolved.Inherited != BindingOverrideFields.None ? "Inherited (changed by a parent layout)"
            : "Inherited";
        var stateColour = resolved.Overridden != BindingOverrideFields.None || resolved.AddedBy == layout ? _ui.Accent
            : !resolved.Enabled ? _ui.Warning : _ui.Muted;
        var head = _ui.Row(8);
        head.AddChild(_ui.MutedLabel(context.Name, small: true));
        head.AddChild(DockUi.Spacer());
        head.AddChild(_ui.Tag(state, stateColour));
        box.AddChild(head);

        var grid = _ui.KeyValues();
        _ui.AddKeyValue(grid, resolved.AddedBy == layout ? "Base" : "Inherited", resolved.AddedBy == layout ? "(not in the base)" : InputName(parent.Source) + (parent.Enabled ? string.Empty : "  (off)"));
        var effective = _ui.AddKeyValue(grid, "Effective", InputName(resolved.Source) + (resolved.Enabled ? string.Empty : "  (off)"));
        if (resolved.Overridden != BindingOverrideFields.None) effective.AddThemeColorOverride("font_color", _ui.Accent);
        box.AddChild(grid);

        // Its modifiers and triggers: overridden with the buttons below, edited in Graph or the Inspector.
        var other = new List<string>();
        foreach (var field in new[] { BindingOverrideFields.Modifiers, BindingOverrideFields.Triggers })
        {
            if ((resolved.Overridden & field) != 0) other.Add($"{field}: overridden here");
            else if ((resolved.Inherited & field) != 0) other.Add($"{field}: from a parent layout");
        }
        if (other.Count > 0) box.AddChild(_ui.MutedLabel(string.Join("  ·  ", other), small: true, wrap: true));

        // The glyph its prompts show in the layout (presentation only).
        var glyphRow = _ui.Row(6);
        glyphRow.AddChild(_ui.MutedLabel("Glyph", small: true));
        var glyph = new EditorResourcePicker { BaseType = "Texture2D", EditedResource = resolved.PromptGlyph, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = $"The glyph prompts show for this binding in {layout.Name} (empty: automatic, from its input)." };
        glyph.ResourceChanged += picked =>
        {
            var texture = picked as Texture2D;
            if (resolved.AddedBy == layout)
                EditAddedBinding(layout, binding, $"Set glyph of {binding.Action?.Name} in {layout.Name}", ActionBinding.PropertyName.PromptGlyph, texture);
            else
                EditLayouts(layout, $"Override glyph of {binding.Action?.Name} in {layout.Name}", () => { layout.SetGlyph(context, binding, texture); }, pin: binding);
        };
        glyphRow.AddChild(glyph);
        if ((resolved.Overridden & BindingOverrideFields.Glyph) != 0)
            glyphRow.AddChild(_ui.Button(string.Empty, () => EditLayouts(layout, $"Inherit glyph of {binding.Action?.Name} in {layout.Name}", () => layout.Reset(context, binding, BindingOverrideFields.Glyph)),
                "Reload", "Inherit the glyph again (from the parent layout or the base)."));
        box.AddChild(glyphRow);
        box.AddChild(LayoutBindingSettings(layout, context, binding, resolved));

        var buttons = new HFlowContainer();
        buttons.AddThemeConstantOverride("h_separation", _ui.Px(6));
        Button pick = null;
        pick = _ui.Button("Change input", () => OpenLayoutInputPicker($"Choose the input of {binding.Action?.Name} in {layout.Name} ({context.Name}).", resolved.Source, source =>
        {
            if (source == null) return;
            if (resolved.AddedBy == layout)
                EditAddedBinding(layout, binding, $"Set input of {binding.Action?.Name} in {layout.Name}", ActionBinding.PropertyName.Source, source);
            else
                EditLayouts(layout, $"Override input of {binding.Action?.Name} in {layout.Name}", () => { layout.SetSource(context, binding, source); }, pin: binding);
        }, pick), "Edit", resolved.AddedBy == layout ? "Change this layout's own binding." : "Override what this binding reads in this layout (the base binding is not changed).");
        buttons.AddChild(pick);
        if (resolved.Enabled)
            buttons.AddChild(_ui.Button("Disable in layout", () => EditLayouts(layout, $"Disable {binding.Action?.Name} binding in {layout.Name}", () => { layout.SetEnabled(context, binding, false); }, pin: binding),
                "GuiVisibilityHidden", "Stop using this binding in this layout (it stays in the base and in other layouts)."));
        else
            buttons.AddChild(_ui.Button("Enable in layout", () => EditLayouts(layout, $"Enable {binding.Action?.Name} binding in {layout.Name}", () => { layout.SetEnabled(context, binding, true); }, pin: binding),
                "GuiVisibilityVisible", "Use this binding again in this layout."));
        if (resolved.AddedBy == layout)
            buttons.AddChild(_ui.Button("Edit in Inspector", () => EditInInspector(binding), "Edit",
                "Edit this layout's own binding (modifiers, triggers, glyphs) in the Inspector; it is saved into the config."));
        else
        {
            foreach (var (field, name) in new[] { (BindingOverrideFields.Modifiers, "modifiers"), (BindingOverrideFields.Triggers, "triggers") })
            {
                if ((resolved.Overridden & field) != 0) continue;
                var f = field;
                buttons.AddChild(_ui.Button($"Override {name}", () =>
                {
                    // Copy on write: the layout gets copies of the chain, so editing them never touches the base's.
                    EditLayouts(layout, $"Override {name} of {binding.Action?.Name} in {layout.Name}", () =>
                    {
                        if (f == BindingOverrideFields.Modifiers) layout.SetModifiers(context, binding, resolved.Modifiers.Select(m => LayoutCopy.Of(m)));
                        else layout.SetTriggers(context, binding, resolved.Triggers.Select(t => LayoutCopy.Of(t)));
                    }, pin: binding);
                    if (layout.FindOverride(context, binding) is { } made) EditInInspector(made);
                }, "Duplicate", $"Give this layout its own copy of the binding's {name} and edit it in the Inspector (the base and other layouts keep theirs)."));
            }
            if (layout.FindOverride(context, binding) is { } own)
                buttons.AddChild(_ui.Button("Edit override in Inspector", () => EditInInspector(own), "Edit",
                    "Edit this layout's override of the binding (its input, modifiers, triggers, glyph and which of them it overrides) in the Inspector; it is saved into the config."));
        }
        var reset = _ui.Button("Reset to inherited", () => EditLayouts(layout, $"Reset {binding.Action?.Name} binding in {layout.Name}", () => layout.Reset(context, binding)),
            "Reload", "Remove this layout's overrides of the binding: it follows the parent layout (or the base) again.");
        reset.Disabled = resolved.Overridden == BindingOverrideFields.None;
        buttons.AddChild(reset);
        if (resolved.AddedBy == layout)
        {
            var delete = _ui.Button("Delete local binding", () => EditLayouts(layout, $"Delete {binding.Action?.Name} binding of {layout.Name}", () => layout.RemoveAddedBinding(context, binding)),
                "Remove", "Delete this binding, which exists only in this layout. Bindings of the base are never deleted here.");
            delete.AddThemeColorOverride("font_color", _ui.Error);
            buttons.AddChild(delete);
        }
        box.AddChild(buttons);
        box.AddChild(_ui.Rule());
        return box;
    }

    /// <summary>
    /// A binding's input modes, controllers and rebind slot in the layout: each one overridden by editing it here and
    /// inherited again by its reset button. A binding the layout adds is changed itself.
    /// </summary>
    private Control LayoutBindingSettings(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding, ResolvedBinding resolved)
    {
        bool local = resolved.AddedBy == layout;
        string name = binding.Action?.Name ?? "binding";
        var grid = SettingsGrid();
        Control ResetButton(BindingOverrideFields field, string what)
            => ResetSlot(!local && (resolved.Overridden & field) != 0, $"Inherit the {what} again (from the parent layout or the base).",
                () => EditLayouts(layout, $"Inherit {what} of {name} in {layout.Name}", () => layout.Reset(context, binding, field)));
        Label Key(string text, BindingOverrideFields field) => SettingKey(text, (resolved.Overridden & field) != 0, (resolved.Inherited & field) != 0);
        // A line edit applied on Enter and when it loses focus, once per text.
        LineEdit Edit(string text, string placeholder, string tooltip, Action<string> apply)
        {
            var edit = new LineEdit { Text = text, PlaceholderText = placeholder, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tooltip };
            string last = text;
            void Apply(string value)
            {
                if (value == last) return;
                last = value;
                apply(value);
            }
            edit.TextSubmitted += Apply;
            edit.FocusExited += () => Apply(edit.Text);
            return edit;
        }

        // Input modes.
        var groups = resolved.Groups ?? System.Array.Empty<string>();
        grid.AddChild(Key("Modes", BindingOverrideFields.Groups));
        grid.AddChild(Edit(string.Join(", ", groups), "every mode", $"The input modes {name} belongs to in {layout.Name}, comma separated (empty: every mode).", text =>
        {
            var parsed = BindingEditing.ParseGroups(text);
            if (parsed.SequenceEqual(groups)) return;
            if (local) EditAddedBinding(layout, binding, $"Set modes of {name} in {layout.Name}", ActionBinding.PropertyName.Groups, parsed);
            else EditLayouts(layout, $"Override modes of {name} in {layout.Name}", () => { layout.SetGroups(context, binding, parsed); }, pin: binding);
        }));
        grid.AddChild(ResetButton(BindingOverrideFields.Groups, "modes"));

        // Controllers: a check per make.
        grid.AddChild(Key("Controllers", BindingOverrideFields.Controllers));
        var controllers = new MenuButton
        {
            Text = resolved.Controllers == ControllerTypes.None ? "Any controller" : ControllerTypeSets.Describe(resolved.Controllers),
            Flat = false, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Left,
            TooltipText = $"The controllers {name} works on in {layout.Name} (any controller: not limited).",
        };
        var popup = controllers.GetPopup();
        popup.HideOnCheckableItemSelection = false;
        popup.AddRadioCheckItem("Any controller", 0);
        popup.SetItemChecked(0, resolved.Controllers == ControllerTypes.None);
        var families = ControllerTypeSets.Families;
        for (int f = 0; f < families.Count; f++)
        {
            popup.AddCheckItem(families[f].Name, f + 1);
            popup.SetItemChecked(popup.ItemCount - 1, (resolved.Controllers & families[f].Set) != 0);
        }
        popup.IdPressed += id =>
        {
            var set = id == 0 ? ControllerTypes.None
                : (resolved.Controllers & families[(int)id - 1].Set) != 0 ? resolved.Controllers & ~families[(int)id - 1].Set
                : resolved.Controllers | families[(int)id - 1].Set;
            if (set == resolved.Controllers) return;
            popup.Hide();
            if (local) EditAddedBinding(layout, binding, $"Set controllers of {name} in {layout.Name}", ActionBinding.PropertyName.Controllers, (int)set);
            else EditLayouts(layout, $"Override controllers of {name} in {layout.Name}", () => { layout.SetControllers(context, binding, set); }, pin: binding);
        };
        grid.AddChild(controllers);
        grid.AddChild(ResetButton(BindingOverrideFields.Controllers, "controllers"));

        // The rebind slot: a layout's own keeps its players' rebinds apart from the base's.
        grid.AddChild(Key("Rebind ID", BindingOverrideFields.RebindId));
        var rebind = Edit(resolved.RebindId ?? string.Empty, "not rebindable",
            $"The slot players rebind {name} by in {layout.Name}. Give the layout an id of its own to keep its rebinds apart from the base's; empty: not rebindable here.", text =>
        {
            var id = (text ?? string.Empty).Trim();
            if (id == (resolved.RebindId ?? string.Empty)) return;
            if (local) EditAddedBinding(layout, binding, $"Set rebind id of {name} in {layout.Name}", ActionBinding.PropertyName.RebindId, id);
            else EditLayouts(layout, $"Override rebind id of {name} in {layout.Name}", () => { layout.SetRebindId(context, binding, id); }, pin: binding);
        });
        if (_ui.MonoFont != null) rebind.AddThemeFontOverride("font", _ui.MonoFont);
        grid.AddChild(rebind);
        grid.AddChild(ResetButton(BindingOverrideFields.RebindId, "rebind id"));
        return grid;
    }

    // A layout card's settings: name, editor and reset button on each row.
    private GridContainer SettingsGrid()
    {
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", _ui.Px(6));
        grid.AddThemeConstantOverride("v_separation", _ui.Px(4));
        return grid;
    }

    // A setting's name: in the accent colour when the layout overrides it, with a note when a parent layout does.
    private Label SettingKey(string text, bool overridden, bool inherited)
    {
        var label = _ui.MutedLabel(text, small: true);
        if (overridden) label.AddThemeColorOverride("font_color", _ui.Accent);
        else if (inherited) label.TooltipText = "Changed by a parent layout.";
        return label;
    }

    // A setting's reset button (inherit it again), or an empty slot of the same width when there is nothing to reset.
    private Control ResetSlot(bool show, string tooltip, Action reset)
        => show ? _ui.Button(string.Empty, reset, "Reload", tooltip) : new Control { CustomMinimumSize = new Vector2(_ui.Px(24), 0) };

    /// <summary>One undoable change of a binding a layout adds (its own property), saved into the layout's config.</summary>
    private void EditAddedBinding(InputBindingLayout layout, ActionBinding binding, string label, StringName property, Variant value)
    {
        var config = ConfigOfLayout(layout);
        if (config == null || binding == null) return;
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        undo.AddDoProperty(binding, property, value);
        undo.AddUndoProperty(binding, property, binding.Get(property));
        undo.AddDoMethod(this, MethodName.SaveLayouts, config);
        undo.AddUndoMethod(this, MethodName.SaveLayouts, config);
        undo.CommitAction();
        SetStatus(label);
    }

    private EnhancedInputConfig ConfigOfLayout(InputBindingLayout layout)
        => _configs.Select(c => c.Config).FirstOrDefault(c => c.Layouts.Contains(layout)) ?? LayoutConfig;

    // ------------------------------------------------------------------
    //  The action, in the editing layout
    // ------------------------------------------------------------------

    /// <summary>
    /// The action's own settings in the editing layout: how its bindings add up, and its own modifiers, triggers and
    /// events, each inherited until overridden here (copy on write) and inherited again by its reset button.
    /// </summary>
    private Control ActionLayoutCard(InputBindingLayout layout, EnhancedInputAction action)
    {
        var resolved = layout.ResolveAction(action);
        var box = _ui.Column(4);
        var head = _ui.Row(8);
        head.AddChild(_ui.MutedLabel("The action itself", small: true));
        head.AddChild(DockUi.Spacer());
        head.AddChild(_ui.Tag(resolved.Overridden != ActionOverrideFields.None ? "Changed in this layout"
            : resolved.Inherited != ActionOverrideFields.None ? "Changed by a parent layout" : "As in the base",
            resolved.Overridden != ActionOverrideFields.None ? _ui.Accent : _ui.Muted));
        box.AddChild(head);

        var grid = SettingsGrid();
        Label Key(string text, ActionOverrideFields field) => SettingKey(text, (resolved.Overridden & field) != 0, (resolved.Inherited & field) != 0);
        Control ResetButton(ActionOverrideFields field, string what)
            => ResetSlot((resolved.Overridden & field) != 0, $"Inherit the action's {what} again (from the parent layout or the action).",
                () => EditLayouts(layout, $"Inherit {what} of {action.Name} in {layout.Name}", () => layout.ResetAction(action, field)));

        grid.AddChild(Key("Adds up", ActionOverrideFields.Accumulation));
        var accumulation = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = $"How {action.Name}'s bindings add up in {layout.Name}: the strongest wins, or they are summed (opposite inputs cancel)." };
        foreach (var value in Enum.GetValues<ValueAccumulation>()) accumulation.AddItem(value.ToString(), (int)value);
        accumulation.Selected = accumulation.GetItemIndex((int)resolved.Accumulation);
        accumulation.ItemSelected += index =>
        {
            var value = (ValueAccumulation)accumulation.GetItemId((int)index);
            if (value == resolved.Accumulation) return;
            EditLayouts(layout, $"Override how {action.Name} adds up in {layout.Name}", () => layout.SetActionAccumulation(action, value));
        };
        grid.AddChild(accumulation);
        grid.AddChild(ResetButton(ActionOverrideFields.Accumulation, "accumulation"));

        foreach (var (field, what, count) in new[]
                 {
                     (ActionOverrideFields.Modifiers, "modifiers", resolved.Modifiers.Count),
                     (ActionOverrideFields.Triggers, "triggers", resolved.Triggers.Count),
                     (ActionOverrideFields.Events, "events", resolved.Events.Count),
                 })
        {
            var f = field;
            grid.AddChild(Key(char.ToUpperInvariant(what[0]) + what[1..], field));
            var row = _ui.Row(6);
            row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            string summary = what switch
            {
                "modifiers" => string.Join(" → ", resolved.Modifiers.Where(m => m != null).Select(m => m.GetType().Name.Replace("Modifier", string.Empty))),
                "triggers" => string.Join(", ", resolved.Triggers.Where(t => t != null).Select(t => t.GetType().Name.Replace("Trigger", string.Empty))),
                _ => Plural(count, "event"),
            };
            row.AddChild(new Label { Text = count == 0 ? "none" : summary, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, TooltipText = count == 0 ? string.Empty : summary });
            if ((resolved.Overridden & field) != 0)
                row.AddChild(_ui.Button("Edit", () => { if (layout.FindActionOverride(action) is { } own) EditInInspector(own); }, "Edit",
                    $"Edit this layout's {what} of {action.Name} in the Inspector; they are saved into the config."));
            else
                row.AddChild(_ui.Button("Override", () =>
                {
                    ActionLayoutOwnerOf(action, f, new Dictionary<Resource, Resource>());
                    if (layout.FindActionOverride(action) is { } made) EditInInspector(made);
                }, "Duplicate", $"Give this layout its own copy of {action.Name}'s {what} and edit it in the Inspector (the action and other layouts keep theirs)."));
            grid.AddChild(row);
            grid.AddChild(ResetButton(field, what));
        }
        box.AddChild(grid);

        var reset = _ui.Button("Reset action to inherited", () => EditLayouts(layout, $"Reset {action.Name} in {layout.Name}", () => layout.ResetAction(action)),
            "Reload", "Remove this layout's changes to the action itself: it follows the parent layout (or the action) again.");
        reset.Disabled = resolved.Overridden == ActionOverrideFields.None;
        box.AddChild(reset);
        box.AddChild(_ui.Rule());
        return box;
    }

    /// <summary>
    /// What holds an action's modifiers, triggers or events in the editing layout: the layout's override when it
    /// overrides the field, else a new override with copies (copy on write; the originals and their copies go into
    /// <paramref name="copies"/>). Null without a layout.
    /// </summary>
    private ActionLayoutOverride ActionLayoutOwnerOf(EnhancedInputAction action, ActionOverrideFields field, Dictionary<Resource, Resource> copies)
    {
        var layout = EditingLayout;
        if (layout == null || action == null) return null;
        var own = layout.FindActionOverride(action);
        if (own != null && own.Overrides(field)) return own;
        var resolved = layout.ResolveAction(action);
        EditLayouts(layout, $"Override {field.ToString().ToLowerInvariant()} of {action.Name} in {layout.Name}", () =>
        {
            switch (field)
            {
                case ActionOverrideFields.Modifiers: layout.SetActionModifiers(action, resolved.Modifiers.Select(m => LayoutCopy.Of(m, copies))); break;
                case ActionOverrideFields.Triggers: layout.SetActionTriggers(action, resolved.Triggers.Select(t => LayoutCopy.Of(t, copies))); break;
                case ActionOverrideFields.Events: layout.SetActionEvents(action, resolved.Events.Select(e => LayoutCopy.Of(e, copies))); break;
                case ActionOverrideFields.Accumulation: layout.SetActionAccumulation(action, resolved.Accumulation); break;
            }
        });
        return layout.FindActionOverride(action);
    }

    // ------------------------------------------------------------------
    //  Mappings, in the editing layout
    // ------------------------------------------------------------------

    // A row of the Mappings tree for a binding the layout adds (shown, edited in Actions & Layouts).
    private const int RowLayoutAdded = -3;

    /// <summary>A mapping's row as the editing layout has it: its effective input and a tag saying what the layout does.</summary>
    private void MarkLayoutRow(TreeItem item, InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        var resolved = layout.Resolve(context, binding);
        if (!resolved.IsChanged && resolved.Enabled) return;
        item.SetText(0, (resolved.Enabled ? string.Empty : "(off) ") + InputName(resolved.Source));
        item.SetCustomColor(0, resolved.Enabled ? _ui.Accent : _ui.Muted);
        _rowPaths[item] = BindingEditing.PathOf(resolved.Source);
        _rowStrips.Remove(item);   // the base's glyphs would picture the wrong input
        string what = !resolved.Enabled ? $"off in {layout.Name}" : resolved.Overridden != BindingOverrideFields.None ? layout.Name : $"{layout.Name} (inherited)";
        var tags = _rowTags.TryGetValue(item, out var own) ? own : System.Array.Empty<(string, Color)>();
        _rowTags[item] = tags.Prepend((what, resolved.Enabled ? _ui.Accent : _ui.Muted)).ToArray();
        item.SetTooltipText(0, $"In {layout.Name}: {InputName(binding.Source)} → {InputName(resolved.Source)}{(resolved.Enabled ? string.Empty : " (disabled)")}. The inspector's layout card changes it; its fields edit the base.");
    }

    /// <summary>A row for a binding the editing layout adds to a context (not selectable: it is edited in Actions &amp; Layouts).</summary>
    private void AddLayoutRow(TreeItem group, InputBindingLayout layout, EnhancedInputMappingContext context, string path, ActionBinding binding)
    {
        var resolved = layout.Resolve(context, binding);
        var item = _bindings.CreateItem(group);
        item.SetText(0, (resolved.Enabled ? "+ " : "(off) + ") + InputName(resolved.Source));
        item.SetCustomColor(0, resolved.Enabled ? _ui.Success : _ui.Muted);
        _rowPaths[item] = BindingEditing.PathOf(resolved.Source);
        item.SetCellMode(1, TreeItem.TreeCellMode.Custom);
        item.SetCustomDrawCallback(1, Callable.From<TreeItem, Rect2>(DrawPathCell));
        item.SetCellMode(2, TreeItem.TreeCellMode.Custom);
        item.SetCustomDrawCallback(2, Callable.From<TreeItem, Rect2>(DrawTagsCell));
        _rowTags[item] = new[] { ($"added in {resolved.AddedBy?.Name ?? layout.Name}", _ui.Success) };
        item.SetTooltipText(0, $"Exists only in {resolved.AddedBy?.Name ?? layout.Name} (and the layouts inheriting from it): edit it in Actions & Layouts.");
        item.SetMetadata(0, path);
        item.SetMetadata(1, RowLayoutAdded);
        for (int c = 0; c < 3; c++) item.SetSelectable(c, false);
        item.CustomMinimumHeight = _ui.Px(28);
    }

    /// <summary>The Mappings inspector's layout card: the selected mapping in the editing layout, changed there only.</summary>
    private void ShowMappingLayoutCard(ActionBinding binding, EnhancedInputMappingContext context)
    {
        if (Named<VBoxContainer>("MappingLayoutCard") is not { } card) return;
        foreach (var child in card.GetChildren()) child.QueueFree();
        var layout = EditingLayout;
        card.Visible = layout != null && binding != null && context != null;
        if (!card.Visible) return;
        card.AddChild(_ui.Note($"Editing layout {layout.Name}: this card changes the mapping in {layout.Name} only. The fields under it edit the base mapping, which every layout inherits."));
        card.AddChild(LayoutBindingRow(layout, _selectedPath, context, binding));
    }

    /// <summary>
    /// Gives a binding an id of its own before a layout overrides it, and saves its context so the id is in the file
    /// (an override saved without it would point at nothing after a reload). Never an id another binding of its context
    /// goes by (two actions on one rebind slot stay apart); when that means a new id, every layout of every config keeps
    /// doing to it what it did by the id it shared (<see cref="InputBindingLayout.PinId"/>), and those configs are saved.
    /// </summary>
    private void PinBindingId(ActionBinding binding)
    {
        if (binding == null) return;
        var owners = _contexts.Select(c => c.Context).Where(c => c.Bindings.Contains(binding)).ToList();
        var owner = owners.FirstOrDefault(binding.SharesIdIn) ?? owners.FirstOrDefault();
        if (binding.HasOwnId && !binding.SharesIdIn(owner)) return;
        var layouts = _configs.SelectMany(c => c.Config.Layouts.Where(l => l != null).Select(l => (c.Config, Layout: l))).ToList();
        var versions = layouts.Select(l => l.Layout.Signature).ToList();
        InputBindingLayout.PinId(owner, binding, layouts.Select(l => l.Layout), _contexts.Select(c => c.Context));
        foreach (var (path, context) in _contexts)
            if (context.Bindings.Contains(binding)) SaveContext(path);
        for (int i = 0; i < layouts.Count; i++)
            if (layouts[i].Layout.Signature != versions[i]) SaveLayouts(layouts[i].Config);
    }

    // ------------------------------------------------------------------
    //  Editing (undoable, saved into the config)
    // ------------------------------------------------------------------

    /// <summary>One undoable change of a config's layouts (of <paramref name="layout"/>'s config), saved after it and after undo and redo.</summary>
    /// <remarks>
    /// <paramref name="pin"/>: a binding the change overrides. It gets an id of its own first, outside the undoable step and
    /// with every layout's override for the id it went by copied (see <see cref="PinBindingId"/>), so undoing the change
    /// leaves it as it was, not re-enabled or reset.
    /// </remarks>
    private void EditLayouts(InputBindingLayout layout, string label, Action change, ActionBinding pin = null) => EditLayouts(ConfigOfLayout(layout), label, change, pin);

    private void EditLayouts(EnhancedInputConfig config, string label, Action change, ActionBinding pin = null)
    {
        if (config == null) return;
        if (pin != null) PinBindingId(pin);
        var before = LayoutSnapshot.Capture(config);
        change();
        foreach (var layout in config.Layouts) layout?.NotifyChanged();
        var after = LayoutSnapshot.Capture(config);
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        undo.AddDoMethod(this, MethodName.RestoreLayouts, config, after);
        undo.AddUndoMethod(this, MethodName.RestoreLayouts, config, before);
        undo.CommitAction(false);
        SaveLayouts(config);
        SetStatus(label);
    }

    private void RestoreLayouts(EnhancedInputConfig config, Godot.Collections.Dictionary snapshot)
    {
        LayoutSnapshot.Restore(config, snapshot);
        SaveLayouts(config);
    }

    /// <summary>
    /// What holds a binding's input, modifiers or triggers in the editing layout: the binding when the layout added
    /// it, the layout's override when it overrides the field, else a new override with copies (copy on write; the
    /// originals and their copies go into <paramref name="copies"/>). Null without a layout or context.
    /// </summary>
    private GodotObject LayoutOwnerOf(EnhancedInputMappingContext context, ActionBinding binding, BindingOverrideFields field, Dictionary<Resource, Resource> copies)
    {
        var layout = EditingLayout;
        if (layout == null || context == null || binding == null) return null;
        var resolved = layout.Resolve(context, binding);
        if (resolved.AddedBy == layout) return binding;
        var own = layout.FindOverride(context, binding);
        if (own != null && own.Overrides(field)) return own;
        EditLayouts(layout, $"Override {field.ToString().ToLowerInvariant()} of {binding.Action?.Name} in {layout.Name}", () =>
        {
            switch (field)
            {
                case BindingOverrideFields.Modifiers: layout.SetModifiers(context, binding, resolved.Modifiers.Select(m => LayoutCopy.Of(m, copies))); break;
                case BindingOverrideFields.Triggers: layout.SetTriggers(context, binding, resolved.Triggers.Select(t => LayoutCopy.Of(t, copies))); break;
                default: layout.SetSource(context, binding, resolved.Source); break;
            }
        }, pin: binding);
        return layout.FindOverride(context, binding);
    }

    private void SaveLayouts(EnhancedInputConfig config)
    {
        foreach (var layout in config.Layouts) layout?.NotifyChanged();
        var path = ConfigPathOf(config);
        if (!string.IsNullOrEmpty(path))
        {
            var error = ResourceSaver.Save(config, path);
            if (error != Error.Ok) SetStatus($"Could not save {path}: {error}");
        }
        RebuildActions();
        RebuildBindings();
        Sequences?.Refresh();
        RefreshLiveLayouts();
    }

    // ------------------------------------------------------------------
    //  Creating and editing layouts
    // ------------------------------------------------------------------

    /// <summary>
    /// The Create Input Layout dialog (<paramref name="editing"/> null), or the same dialog editing a layout's
    /// properties: name, id, description and parent (a layout cannot inherit from itself or its descendants).
    /// </summary>
    private void ShowLayoutDialog(InputBindingLayout editing)
    {
        var config = LayoutConfig;
        if (config == null) return;
        var layouts = ConfigLayouts();
        bool create = editing == null;
        var dialog = new ConfirmationDialog { Title = create ? "Create Input Layout" : $"Edit {editing.Name}", OkButtonText = create ? "Create layout" : "Apply" };
        var box = _ui.Column(10);
        box.CustomMinimumSize = new Vector2(_ui.Px(460), 0);
        // Wrapped labels get the dialog's width to wrap against (else the dialog grows to fit them one word a line).
        Label Wrapped(string text) { var label = _ui.MutedLabel(text, small: true, wrap: true); label.CustomMinimumSize = new Vector2(_ui.Px(460), 0); return label; }
        if (create) box.AddChild(Wrapped("An alternate layout of the config's bindings: it stores only what it changes, and follows its parent for the rest."));
        var configContexts = config.Contexts.Concat(config.StartupContexts).Where(c => c != null).Distinct().ToList();
        int actionCount = config.Actions.Where(a => a != null).Concat(configContexts.SelectMany(c => c.Bindings).Where(b => b?.Action != null).Select(b => b.Action)).Distinct().Count();
        box.AddChild(_ui.Field("Configuration", new Label { Text = $"{config}   ·   {Plural(actionCount, "action")} · {Plural(configContexts.Count, "context")}" }));

        var name = new LineEdit { Text = editing?.DisplayName ?? string.Empty, PlaceholderText = "Southpaw" };
        var id = new LineEdit { Text = editing?.Id ?? string.Empty, PlaceholderText = "southpaw", TooltipText = "What code and saved settings switch to (player.SetLayout(\"southpaw\"))." };
        if (_ui.MonoFont != null) id.AddThemeFontOverride("font", _ui.MonoFont);
        bool idTyped = !create;
        name.TextChanged += text => { if (!idTyped) id.Text = LayoutIds.FromName(text); };
        id.TextChanged += _ => idTyped = true;
        box.AddChild(_ui.Pair(_ui.Field("Display name", name), _ui.Field("Layout ID", id)));

        var inherit = new CheckBox { Text = "Inherit from an existing layout", ButtonPressed = true, TooltipText = "Follow the parent layout and store only local overrides: the parent's changes reach it." };
        var duplicate = new CheckBox { Text = "Duplicate an existing layout", TooltipText = "Copy a layout's own overrides into an independent sibling (same parent)." };
        if (layouts.Count == 0)
        {
            duplicate.Disabled = true;
            duplicate.TooltipText = "There is no layout to duplicate yet: the first one inherits from the base.";
        }
        var method = new ButtonGroup();
        inherit.ButtonGroup = duplicate.ButtonGroup = method;
        if (create)
        {
            var methods = _ui.Column(2);
            methods.AddChild(inherit);
            methods.AddChild(duplicate);
            box.AddChild(_ui.Field("Creation method", methods));
        }

        // Parent (inherit, edit) or source (duplicate): the base and the layouts a layout may inherit from.
        var parent = new OptionButton { FitToLongestItem = false };
        var choices = new List<InputBindingLayout>();
        void FillParents()
        {
            parent.Clear();
            choices.Clear();
            if (!duplicate.ButtonPressed)
            {
                parent.AddItem("Base");
                choices.Add(null);
            }
            foreach (var layout in layouts)
            {
                if (editing != null && (layout == editing || layout.InheritsFrom(editing))) continue;
                parent.AddItem(layout.Name);
                choices.Add(layout);
            }
            var wanted = editing != null ? editing.Parent : EditingLayout;
            int index = choices.IndexOf(wanted);
            parent.Selected = index >= 0 ? index : 0;
        }
        FillParents();
        var parentField = _ui.Field(create ? "Parent layout" : "Inherits from", parent);
        box.AddChild(parentField);

        var description = new TextEdit { Text = editing?.Description ?? string.Empty, PlaceholderText = "Left-handed controller layout.", CustomMinimumSize = new Vector2(0, _ui.Px(56)), WrapMode = TextEdit.LineWrappingMode.Boundary };
        box.AddChild(_ui.Field("Description", description));

        var preview = Wrapped(string.Empty);
        box.AddChild(_ui.Field("Inheritance", preview));
        void UpdatePreview()
        {
            var chosen = parent.Selected < 0 || parent.Selected >= choices.Count ? null : choices[parent.Selected];
            var chain = new List<string> { config.ToString(), "Base" };
            var from = duplicate.ButtonPressed ? chosen?.Parent : chosen;
            if (from != null) chain.AddRange(from.Chain().AsEnumerable().Reverse().Select(l => l.Name));
            string self = string.IsNullOrWhiteSpace(name.Text) ? "(new layout)" : name.Text.Trim();
            chain.Add(create ? self : editing.Name);
            int local = create ? duplicate.ButtonPressed && chosen != null ? chosen.OverrideCount : 0 : editing.OverrideCount;
            preview.Text = string.Join("  →  ", chain) + $"   ·   {Plural(local, "local override")}";
            parentField.GetChild<Label>(0).Text = duplicate.ButtonPressed ? "Layout to duplicate" : create ? "Parent layout" : "Inherits from";
        }
        inherit.Toggled += _ => { FillParents(); UpdatePreview(); };
        duplicate.Toggled += _ => { FillParents(); UpdatePreview(); };
        parent.ItemSelected += _ => UpdatePreview();
        name.TextChanged += _ => UpdatePreview();
        UpdatePreview();

        var switchTo = new CheckBox { Text = "Switch the editor to the new layout", ButtonPressed = true };
        if (create) box.AddChild(switchTo);
        var error = Wrapped(string.Empty);
        error.AddThemeColorOverride("font_color", _ui.Error);
        box.AddChild(error);
        dialog.AddChild(box);
        // A problem keeps the dialog open: it closes itself once the layout is made.
        dialog.DialogHideOnOk = false;
        dialog.Confirmed += () =>
        {
            string newId = id.Text.Trim();
            string display = name.Text.Trim();
            var chosen = parent.Selected < 0 || parent.Selected >= choices.Count ? null : choices[parent.Selected];
            string problem = newId.Length == 0 ? "Give the layout an id."
                : layouts.Any(l => l != editing && l.Id == newId) ? $"A layout with the id '{newId}' exists already."
                : create && duplicate.ButtonPressed && chosen == null ? "Choose the layout to duplicate."
                : null;
            if (problem != null)
            {
                error.Text = problem;
                return;   // the dialog stays open
            }
            if (create)
            {
                InputBindingLayout made = duplicate.ButtonPressed ? chosen.DuplicateLayout(newId, display) : new InputBindingLayout { Id = newId, DisplayName = display, Parent = chosen };
                made.Description = description.Text;
                EditLayouts(config, $"Create layout {made.Name}", () => config.Layouts.Add(made));
                if (switchTo.ButtonPressed) SetEditingLayout(made);
            }
            else
            {
                bool idChanged = editing.Id != newId;
                bool wasEditing = EditingLayout == editing;
                EditLayouts(config, $"Edit layout {editing.Name}", () =>
                {
                    editing.Id = newId;
                    editing.DisplayName = display;
                    editing.Description = description.Text;
                    editing.Parent = chosen;
                });
                if (idChanged && wasEditing) SetEditingLayout(editing);
            }
            dialog.Hide();
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(500), 0));
        name.GrabFocus();
    }

    private void OnLayoutMenu(LayoutMenu choice)
    {
        var layout = EditingLayout;
        var config = LayoutConfig;
        if (choice == LayoutMenu.SeparateIds)
        {
            if (config != null) ConfirmSeparateSharedIds(config);   // the whole config's, whichever layout is edited
            return;
        }
        if (layout == null || config == null) return;
        switch (choice)
        {
            case LayoutMenu.Properties:
                ShowLayoutDialog(layout);
                break;
            case LayoutMenu.Duplicate:
            {
                string id = layout.Id + "_copy";
                for (int n = 2; config.Layouts.Any(l => l?.Id == id); n++) id = $"{layout.Id}_copy{n}";
                var copy = layout.DuplicateLayout(id, $"{layout.Name} copy");
                EditLayouts(config, $"Duplicate layout {layout.Name}", () => config.Layouts.Insert(config.Layouts.IndexOf(layout) + 1, copy));
                SetEditingLayout(copy);
                break;
            }
            case LayoutMenu.Compare:
                ShowLayoutComparison(layout, config);
                break;
            case LayoutMenu.ResetAll:
                Confirm($"Reset every override of {layout.Name}?", $"{layout.Name} then inherits everything from {(layout.Parent == null ? "the base" : layout.Parent.Name)} ({Plural(layout.OverrideCount, "local override")} removed, its own bindings deleted). Ctrl+Z undoes it.",
                    () => EditLayouts(config, $"Reset all overrides of {layout.Name}", layout.ResetAll));
                break;
            case LayoutMenu.Export:
                ExportLayout(layout);
                break;
            case LayoutMenu.Import:
                ImportLayoutOverrides(layout, config);
                break;
            case LayoutMenu.Delete:
            {
                int children = config.Layouts.Count(l => l?.Parent == layout);
                Confirm($"Delete layout {layout.Name}?", $"Its {Plural(layout.OverrideCount, "local override")} go with it" + (children > 0 ? $"; {Plural(children, "layout")} inheriting from it will inherit from {(layout.Parent == null ? "the base" : layout.Parent.Name)} instead" : string.Empty) + ". No binding of the base is touched. Ctrl+Z undoes it.",
                    () =>
                    {
                        var parent = layout.Parent;
                        EditLayouts(config, $"Delete layout {layout.Name}", () =>
                        {
                            foreach (var child in config.Layouts.Where(l => l?.Parent == layout).ToList()) child.Parent = parent;
                            config.Layouts.Remove(layout);
                        });
                        SetEditingLayout(parent);
                    });
                break;
            }
        }
    }

    /// <summary>
    /// Compare with parent: everything the layout changes, one row per property, with what its parent (or the base)
    /// has and what the layout has. Double-click a row to open its action in Actions &amp; Layouts.
    /// </summary>
    private void ShowLayoutComparison(InputBindingLayout layout, EnhancedInputConfig config)
    {
        string parentName = LayoutName(layout.Parent);
        var dialog = new AcceptDialog { Title = $"{layout.Name} compared with {parentName}", OkButtonText = "Close" };
        var box = _ui.Column(8);
        box.CustomMinimumSize = new Vector2(_ui.Px(720), _ui.Px(420));
        var tree = new Tree { Columns = 3, HideRoot = true, ColumnTitlesVisible = true, SizeFlagsVertical = SizeFlags.ExpandFill, SelectMode = Tree.SelectModeEnum.Row };
        tree.SetColumnTitle(0, "Binding or action");
        tree.SetColumnTitle(1, parentName);
        tree.SetColumnTitle(2, layout.Name);
        tree.SetColumnExpandRatio(0, 3);
        tree.SetColumnExpandRatio(1, 2);
        tree.SetColumnExpandRatio(2, 2);
        var root = tree.CreateItem();
        int rows = 0;
        void Row(TreeItem group, string what, string before, string after, EnhancedInputAction action)
        {
            var item = tree.CreateItem(group);
            item.SetText(0, what);
            item.SetText(1, before);
            item.SetText(2, after);
            item.SetCustomColor(1, _ui.Muted);
            item.SetCustomColor(2, _ui.Accent);
            item.SetTooltipText(0, what);
            if (action != null) item.SetMetadata(0, action);
            rows++;
        }
        TreeItem Group(string title)
        {
            var group = tree.CreateItem(root);
            group.SetText(0, title);
            group.SetSelectable(0, false);
            group.SetSelectable(1, false);
            group.SetSelectable(2, false);
            group.SetCustomColor(0, _ui.Muted);
            return group;
        }

        var contexts = config.Contexts.Concat(config.StartupContexts).Where(c => c != null).Distinct().ToList();
        foreach (var context in contexts)
        {
            TreeItem group = null;
            foreach (var binding in InputBindingLayout.BindingsOf(layout, context))
            {
                var here = layout.Resolve(context, binding);
                if (here.Overridden == BindingOverrideFields.None && here.AddedBy != layout) continue;
                group ??= Group(context.Name);
                string name = binding.Action?.GetDisplayName() ?? "(no action)";
                if (here.AddedBy == layout)
                {
                    Row(group, $"{name}: binding", "(not there)", "added: " + InputName(here.Source) + (here.Enabled ? string.Empty : " (off)"), binding.Action);
                    continue;
                }
                var there = InputBindingLayout.Resolve(layout.Parent, context, binding);
                foreach (var field in Enum.GetValues<BindingOverrideFields>())
                    if (field != BindingOverrideFields.None && (here.Overridden & field) != 0)
                        Row(group, $"{name}: {FieldName(field)}", Describe(there, field), Describe(here, field), binding.Action);
            }
        }
        TreeItem actions = null;
        foreach (var action in config.Actions.Where(a => a != null))
        {
            var here = layout.ResolveAction(action);
            if (here.Overridden == ActionOverrideFields.None) continue;
            actions ??= Group("Actions");
            var there = InputBindingLayout.ResolveAction(layout.Parent, action);
            foreach (var field in Enum.GetValues<ActionOverrideFields>())
                if (field != ActionOverrideFields.None && (here.Overridden & field) != 0)
                    Row(actions, $"{action.GetDisplayName()}: {field.ToString().ToLowerInvariant()}", Describe(there, field), Describe(here, field), action);
        }

        box.AddChild(_ui.MutedLabel(rows == 0 ? $"{layout.Name} changes nothing: it is the same as {parentName}."
            : $"{Plural(rows, "change")} in {layout.Name}; everything else is inherited from {parentName}. Double-click a row to open its action.", small: true, wrap: true));
        box.AddChild(tree);
        tree.ItemActivated += () =>
        {
            if (tree.GetSelected()?.GetMetadata(0).AsGodotObject() is not EnhancedInputAction action) return;
            dialog.Hide();
            Reveal(action);
        };
        dialog.AddChild(box);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(760), _ui.Px(500)));
    }

    private static string FieldName(BindingOverrideFields field) => field switch
    {
        BindingOverrideFields.Source => "input",
        BindingOverrideFields.Enabled => "on / off",
        BindingOverrideFields.Groups => "modes",
        BindingOverrideFields.RebindId => "rebind id",
        _ => field.ToString().ToLowerInvariant(),
    };

    private static string Names<T>(IEnumerable<T> items) where T : Resource
    {
        var names = items.Where(i => i != null).Select(i => i.GetType().Name).ToList();
        return names.Count == 0 ? "none" : string.Join(" → ", names);
    }

    private static string Describe(ResolvedBinding binding, BindingOverrideFields field) => field switch
    {
        BindingOverrideFields.Source => InputName(binding.Source),
        BindingOverrideFields.Modifiers => Names(binding.Modifiers),
        BindingOverrideFields.Triggers => Names(binding.Triggers),
        BindingOverrideFields.Enabled => binding.Enabled ? "on" : "off",
        BindingOverrideFields.Glyph => binding.PromptGlyph == null ? "automatic" : binding.PromptGlyph.ResourcePath.GetFile() is { Length: > 0 } file ? file : "a texture",
        BindingOverrideFields.Groups => binding.Groups is { Length: > 0 } groups ? string.Join(", ", groups) : "every mode",
        BindingOverrideFields.Controllers => binding.Controllers == ControllerTypes.None ? "any controller" : ControllerTypeSets.Describe(binding.Controllers),
        BindingOverrideFields.RebindId => binding.IsRebindable ? binding.RebindId : "not rebindable",
        _ => string.Empty,
    };

    private static string Describe(ResolvedAction action, ActionOverrideFields field) => field switch
    {
        ActionOverrideFields.Modifiers => Names(action.Modifiers),
        ActionOverrideFields.Triggers => Names(action.Triggers),
        ActionOverrideFields.Events => action.Events.Count == 0 ? "none" : string.Join(", ", action.Events.Where(e => e != null).Select(e => e.Name.ToString())),
        ActionOverrideFields.Accumulation => action.Accumulation.ToString(),
        _ => string.Empty,
    };

    // Separate shared binding ids: what it would change, then the change, undoable, with the contexts and config saved.
    private void ConfirmSeparateSharedIds(EnhancedInputConfig config)
    {
        var shared = InputBindingLayout.Validate(config).Count(i => i.Layout == null && i.Message.Contains("share the id"));
        if (shared == 0)
        {
            SetStatus("No two bindings of a context share an id.");
            return;
        }
        Confirm("Separate shared binding ids?",
            $"{Plural(shared, "binding")} share an id with another of its context. Each gets an id of its own (it keeps its rebind slot), and every layout override that applied to both is copied for it, so nothing plays differently. The contexts and the config are saved. Ctrl+Z undoes it.",
            () => SeparateSharedIds(config));
    }

    private void SeparateSharedIds(EnhancedInputConfig config)
    {
        var (bindings, idsBefore) = BindingIdsOf(config);
        var layoutsBefore = LayoutSnapshot.Capture(config);
        // Layouts of other configs that use the same contexts keep doing what they did, too.
        var others = _configs.Select(c => c.Config).Where(c => c != null && c != config).ToList();
        var othersBefore = others.Select(LayoutSnapshot.Capture).ToList();
        var changes = InputBindingLayout.SeparateSharedIds(config, others.SelectMany(c => c.Layouts), _contexts.Select(c => c.Context));
        if (changes.Count == 0) return;
        var (_, idsAfter) = BindingIdsOf(config);
        var layoutsAfter = LayoutSnapshot.Capture(config);
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction("Separate shared binding ids");
        undo.AddDoMethod(this, MethodName.RestoreBindingIds, config, bindings, idsAfter, layoutsAfter);
        undo.AddUndoMethod(this, MethodName.RestoreBindingIds, config, bindings, idsBefore, layoutsBefore);
        for (int i = 0; i < others.Count; i++)
        {
            var after = LayoutSnapshot.Capture(others[i]);
            if (after.RecursiveEqual(othersBefore[i])) continue;
            undo.AddDoMethod(this, MethodName.RestoreLayouts, others[i], after);
            undo.AddUndoMethod(this, MethodName.RestoreLayouts, others[i], othersBefore[i]);
            SaveLayouts(others[i]);
        }
        undo.CommitAction(false);
        SaveContextsOf(config);
        SaveLayouts(config);
        SetStatus(string.Join(" ", changes));
    }

    // Every binding of the config's contexts with the id it has of its own ("" when it has none).
    private static (Godot.Collections.Array Bindings, Godot.Collections.Array Ids) BindingIdsOf(EnhancedInputConfig config)
    {
        var bindings = new Godot.Collections.Array();
        var ids = new Godot.Collections.Array();
        foreach (var context in config.Contexts.Concat(config.StartupContexts).Where(c => c != null).Distinct())
            foreach (var binding in context.Bindings)
                if (binding != null && !bindings.Contains(binding))
                {
                    bindings.Add(binding);
                    ids.Add(binding.HasOwnId ? binding.Id : string.Empty);
                }
        return (bindings, ids);
    }

    private void RestoreBindingIds(EnhancedInputConfig config, Godot.Collections.Array bindings, Godot.Collections.Array ids, Godot.Collections.Dictionary layouts)
    {
        for (int i = 0; i < bindings.Count && i < ids.Count; i++)
            if (bindings[i].AsGodotObject() is ActionBinding binding) binding.Id = ids[i].AsString();
        LayoutSnapshot.Restore(config, layouts);
        SaveContextsOf(config);
        SaveLayouts(config);
    }

    // Saves the context files of a config (after changing their bindings in place).
    private void SaveContextsOf(EnhancedInputConfig config)
    {
        foreach (var (path, context) in _contexts)
            if (config.Contexts.Contains(context) || config.StartupContexts.Contains(context))
            {
                context.NotifyBindingsChanged();
                SaveContext(path);
            }
    }

    private void Confirm(string title, string text, Action confirmed)
    {
        var dialog = new ConfirmationDialog { Title = title, DialogText = text, DialogAutowrap = true };
        dialog.Confirmed += () => { confirmed(); dialog.QueueFree(); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(460), 0));
    }

    /// <summary>Saves a copy of the layout's own overrides as a resource of its own (its parent is noted, not kept).</summary>
    private void ExportLayout(InputBindingLayout layout)
    {
        var dialog = new EditorFileDialog { FileMode = EditorFileDialog.FileModeEnum.SaveFile, Access = EditorFileDialog.AccessEnum.Resources, Title = $"Export layout {layout.Name}", CurrentFile = $"{layout.Id}_layout.tres" };
        dialog.AddFilter("*.tres", "Input layout");
        dialog.FileSelected += path =>
        {
            var copy = layout.DuplicateLayout(layout.Id, layout.DisplayName);
            copy.Parent = null;
            copy.SetMeta("parent_id", layout.Parent?.Id ?? string.Empty);
            var error = ResourceSaver.Save(copy, path);
            SetStatus(error == Error.Ok ? $"Exported {layout.Name} to {path}." : $"Could not save {path}: {error}");
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(800), _ui.Px(500)));
    }

    /// <summary>Copies an exported layout's overrides and bindings into a layout (replacing its overrides of the same bindings).</summary>
    private void ImportLayoutOverrides(InputBindingLayout layout, EnhancedInputConfig config)
    {
        var dialog = new EditorFileDialog { FileMode = EditorFileDialog.FileModeEnum.OpenFile, Access = EditorFileDialog.AccessEnum.Resources, Title = $"Import overrides into {layout.Name}" };
        dialog.AddFilter("*.tres,*.res", "Input layout");
        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            if (ResourceLoader.Load(path, cacheMode: ResourceLoader.CacheMode.Ignore) is not InputBindingLayout source)
            {
                SetStatus($"{path} is not an input layout.");
                return;
            }
            var copy = source.DuplicateLayout(layout.Id);
            int count = 0;
            EditLayouts(config, $"Import overrides into {layout.Name}", () =>
            {
                foreach (var from in copy.Overrides)
                {
                    if (from == null) continue;
                    var into = layout.Overrides.FirstOrDefault(o => o != null && o.ContextId == from.ContextId);
                    if (into == null)
                    {
                        layout.Overrides.Add(from);
                        count += from.Bindings.Count + from.Added.Count;
                        continue;
                    }
                    foreach (var o in from.Bindings)
                    {
                        var existing = into.Find(o.BindingId);
                        if (existing != null) into.Bindings.Remove(existing);
                        into.Bindings.Add(o);
                        count++;
                    }
                    foreach (var binding in from.Added)
                    {
                        into.Added.Add(binding);
                        count++;
                    }
                }
                foreach (var action in copy.Actions)
                {
                    if (action == null) continue;
                    var existing = layout.Actions.FirstOrDefault(a => a != null && a.ActionId == action.ActionId);
                    if (existing != null) layout.Actions.Remove(existing);
                    layout.Actions.Add(action);
                    count++;
                }
            });
            SetStatus($"Imported {Plural(count, "override")} into {layout.Name}.");
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(800), _ui.Px(500)));
    }

    // ------------------------------------------------------------------
    //  A binding's layout menu (a binding node's right click in Graph)
    // ------------------------------------------------------------------

    private enum BindingLayoutMenu { ChangeInput, OverrideAll, ViewInherited, Inspect, Reset, ToggleEnabled, Delete, CopyTo = 100 }

    IReadOnlyList<InputBindingLayout> ISequenceHost.SequenceLayouts() => ConfigLayouts();

    void ISequenceHost.SelectLayout(InputBindingLayout layout) => SetEditingLayout(layout);

    void ISequenceHost.NewLayout() => ShowLayoutDialog(null);

    void ISequenceHost.LayoutBindingMenu(string path, ActionBinding binding, Control anchor, Vector2 screen)
    {
        var layout = EditingLayout;
        var context = ContextAt(path);
        if (layout == null || context == null || binding == null) return;
        var resolved = layout.Resolve(context, binding);
        bool own = resolved.AddedBy == layout;
        string action = binding.Action?.GetDisplayName() ?? "binding";
        var others = ConfigOfLayout(layout)?.Layouts.Where(l => l != null && l != layout).ToList() ?? new List<InputBindingLayout>();

        // A menu made for this click, freed when it closes (nothing is kept on the dock).
        var menu = new PopupMenu();
        void Add(BindingLayoutMenu id, string text, string tip, bool disabled = false)
        {
            menu.AddItem(text, (int)id);
            int index = menu.GetItemIndex((int)id);
            menu.SetItemTooltip(index, tip);
            menu.SetItemDisabled(index, disabled);
        }
        menu.AddSeparator($"{action} · {context.Name} · {layout.Name}");
        Add(BindingLayoutMenu.ChangeInput, "Change input…", own ? "Change this layout's own binding." : "Override what this binding reads in this layout (the base binding is not changed).");
        if (!own)
        {
            var all = BindingOverrideFields.Source | BindingOverrideFields.Modifiers | BindingOverrideFields.Triggers;
            Add(BindingLayoutMenu.OverrideAll, "Override entire binding", "Give this layout its own input, modifiers and triggers for the binding (copies of what it inherits), then edit them in the Inspector.",
                (resolved.Overridden & all) == all);
            Add(BindingLayoutMenu.Inspect, "Edit override in Inspector", "Edit this layout's override of the binding in the Inspector.", layout.FindOverride(context, binding) == null);
            Add(BindingLayoutMenu.ViewInherited, "View inherited binding", $"What the binding is in {LayoutName(layout.Parent)}, which this layout inherits.");
        }
        else Add(BindingLayoutMenu.Inspect, "Edit in Inspector", "Edit this layout's own binding (modifiers, triggers, glyphs) in the Inspector.");
        menu.AddSeparator();
        Add(BindingLayoutMenu.Reset, "Reset to inherited", "Remove this layout's overrides of the binding: it follows the parent layout (or the base) again.",
            resolved.Overridden == BindingOverrideFields.None);
        Add(BindingLayoutMenu.ToggleEnabled, resolved.Enabled ? "Disable in this layout" : "Enable in this layout",
            resolved.Enabled ? "Stop using this binding in this layout (it stays in the base and in other layouts)." : "Use this binding again in this layout.");

        var copyTo = new PopupMenu();
        for (int i = 0; i < others.Count; i++) copyTo.AddItem(others[i].Name, (int)BindingLayoutMenu.CopyTo + i);
        copyTo.IdPressed += id =>
        {
            int at = (int)id - (int)BindingLayoutMenu.CopyTo;
            if (at < 0 || at >= others.Count) return;
            var target = others[at];
            EditLayouts(layout, $"Copy {action} binding to {target.Name}", () => { LayoutTransfer.Copy(layout, target, context, binding); }, pin: binding);
        };
        menu.AddSubmenuNodeItem("Copy to another layout", copyTo);
        int copyIndex = menu.ItemCount - 1;
        bool nothing = !LayoutTransfer.HasChanges(layout, context, binding);
        menu.SetItemDisabled(copyIndex, others.Count == 0 || nothing);
        menu.SetItemTooltip(copyIndex, others.Count == 0 ? "There is no other layout." : nothing ? "The binding is as in the base here: nothing to copy."
            : "Make the binding the same in another layout (it gets copies of its own).");
        if (own)
        {
            menu.AddSeparator();
            Add(BindingLayoutMenu.Delete, "Delete local binding", "Delete this binding, which exists only in this layout. Bindings of the base are never deleted here.");
        }

        menu.IdPressed += id =>
        {
            switch ((BindingLayoutMenu)(int)id)
            {
                case BindingLayoutMenu.ChangeInput:
                    ((ISequenceHost)this).PickInput(path, binding, anchor);
                    break;
                case BindingLayoutMenu.OverrideAll:
                    // Copy on write: the layout gets copies of what it inherits, so editing them never touches the base.
                    EditLayouts(layout, $"Override {action} binding in {layout.Name}", () =>
                    {
                        if ((resolved.Overridden & BindingOverrideFields.Source) == 0) layout.SetSource(context, binding, resolved.Source);
                        if ((resolved.Overridden & BindingOverrideFields.Modifiers) == 0) layout.SetModifiers(context, binding, resolved.Modifiers.Select(m => LayoutCopy.Of(m)));
                        if ((resolved.Overridden & BindingOverrideFields.Triggers) == 0) layout.SetTriggers(context, binding, resolved.Triggers.Select(t => LayoutCopy.Of(t)));
                    }, pin: binding);
                    if (layout.FindOverride(context, binding) is { } made) EditInInspector(made);
                    break;
                case BindingLayoutMenu.ViewInherited:
                    ShowInheritedBinding(layout, context, binding);
                    break;
                case BindingLayoutMenu.Inspect:
                    EditInInspector(own ? binding : layout.FindOverride(context, binding));
                    break;
                case BindingLayoutMenu.Reset:
                    EditLayouts(layout, $"Reset {action} binding in {layout.Name}", () => layout.Reset(context, binding));
                    break;
                case BindingLayoutMenu.ToggleEnabled:
                    EditLayouts(layout, $"{(resolved.Enabled ? "Disable" : "Enable")} {action} binding in {layout.Name}", () => layout.SetEnabled(context, binding, !resolved.Enabled), pin: binding);
                    break;
                case BindingLayoutMenu.Delete:
                    EditLayouts(layout, $"Delete {action} binding of {layout.Name}", () => layout.RemoveAddedBinding(context, binding));
                    break;
            }
        };
        menu.PopupHide += () => menu.QueueFree();
        AddChild(menu);
        menu.ResetSize();
        var position = (Vector2I)screen;
        if (!menu.IsEmbedded())
        {
            var area = DisplayServer.ScreenGetUsableRect(GetWindow().CurrentScreen);
            position.X = Math.Clamp(position.X, area.Position.X, Math.Max(area.Position.X, area.End.X - menu.Size.X));
            position.Y = Math.Clamp(position.Y, area.Position.Y, Math.Max(area.Position.Y, area.End.Y - menu.Size.Y));
        }
        menu.Popup(new Rect2I(position, menu.Size));
    }

    // What a binding is in the layout (or base) a layout inherits it from.
    private void ShowInheritedBinding(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        var parent = InputBindingLayout.Resolve(layout.Parent, context, binding);
        static string Chain(IEnumerable<Resource> parts)
        {
            var names = parts.Select(p => p == null ? "(empty)" : EnhancedInputInspector.FriendlyName(p.GetType())).ToList();
            return names.Count == 0 ? "none" : string.Join(" → ", names);
        }
        string glyph = parent.PromptGlyph == null ? "automatic (from the input)"
            : string.IsNullOrEmpty(parent.PromptGlyph.ResourcePath) ? "a texture" : parent.PromptGlyph.ResourcePath.GetFile();
        string from = layout.Parent == null ? "the base bindings" : $"{layout.Parent.Name}{(parent.IsChanged ? string.Empty : " (as in the base)")}";
        var text = $"{binding.Action?.GetDisplayName()} in {context.Name}, as {layout.Name} inherits it from {from}:\n\n"
            + $"Input:  {InputName(parent.Source)}\n"
            + $"Modifiers:  {Chain(parent.Modifiers)}\n"
            + $"Triggers:  {Chain(parent.Triggers)}\n"
            + $"Glyph:  {glyph}\n"
            + $"In use:  {(parent.Enabled ? "yes" : "no, disabled")}";
        var dialog = new AcceptDialog { Title = "Inherited binding", DialogText = text, DialogAutowrap = true };
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(_ui.Px(460), 0));
    }

    // ------------------------------------------------------------------
    //  The input menu, for a layout
    // ------------------------------------------------------------------

    /// <summary>Opens the dock's input menu under <paramref name="anchor"/>; the input chosen goes to <paramref name="pick"/>, not to a mapping.</summary>
    private void OpenLayoutInputPicker(string title, InputSource current, Action<InputSource> pick, Control anchor)
    {
        if (_listening) StopListening(null);
        if (_compoundNeeded > 0) StopCompound(null);
        EnsurePicker();
        EndPickSequence();
        _pickerPart = -1;
        LayoutPick.Begin(title, current, pick);
        _pickerEntries = PickerEntries();
        _pickerListen.Disabled = true;
        _pickerListen.TooltipText = "Listen sets a mapping's own input: choose a layout's input from the list.";
        _pickerClear.Visible = false;
        _pickerSearch.Text = string.Empty;
        UpdatePickerTitle(null);
        FillPicker(string.Empty);
        PopupPicker(anchor);
    }
}
#endif
