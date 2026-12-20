#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Enhanced Input editor dock (bottom panel): a top bar (config shown, project counts, problem counters, help), a
/// workspace strip, and per workspace a toolbar and panes built from <see cref="DockUi"/>.
/// <list type="bullet">
/// <item><b>Mappings</b>: every input mapping context in the project (or one config's), searchable, with
/// device icons; a side panel edits the selected mapping — action (or a new one), input path with live
/// validation, listen-to-assign, groups, rebind id, modifiers and triggers — all with undo, saved at
/// once. Mappings are dragged to reorder them or to move them to another mapping context; action files
/// (or rows of the Actions tab) dropped on a mapping set its action, on a mapping context add a mapping.</item>
/// <item><b>Actions</b>: the action library; the inspector edits an action's settings and lists where it is mapped.</item>
/// <item><b>Problems</b>: what <see cref="BindingValidator"/> finds, by severity; jump to the binding, or mark an issue intentional.</item>
/// <item><b>Devices</b>: hardware identification, what the hardware has next to what the driver lets Godot use, a
/// live drawing of the device (<see cref="DeviceVisualizer"/>), measured drift, circularity and resolution,
/// output testing, every control of its layout with measurements, and the diagnostics report.</item>
/// <item><b>Live input</b>: real-time readings of every channel and raw event inspection (<see cref="InputScopeView"/>).</item>
/// <item><b>Calibration</b>: the guided <see cref="CalibrationWizard"/>; results are written into a <see cref="DeviceProfile"/>.</item>
/// <item><b>Profiler</b>: the pipeline — raw source, device calibration, each modifier, triggers, context arbitration,
/// the action — for live input through chosen mapping contexts.</item>
/// <item><b>Sequences</b>: macros (<see cref="InputSequence"/>) as graphs, with recording and live testing.</item>
/// <item><b>Recordings</b>: inspect a captured <see cref="InputRecording"/> and replay it through chosen mapping
/// contexts step by step, with the pipeline of every tick profiled.</item>
/// </list>
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class EnhancedInputDock : VBoxContainer
{
    private const double ListenGraceSeconds = 0.3;

    private EditorPlugin _plugin;
    private Theme _theme;

    // Shell
    private DockUi _ui;
    private WorkspaceTabs _tabs;
    private LineEdit _search;
    private OptionButton _configFilter;
    private Button _generate, _errorsButton, _warningsButton;
    private Label _status, _counts;
    private ColorPickerButton _lightColor;

    // Workspace tab order.
    private const int TabMappings = 0, TabActions = 1, TabProblems = 2;

    // Data
    private readonly List<(string Path, EnhancedInputMappingContext Context)> _contexts = new();
    private readonly List<(string Path, EnhancedInputAction Action)> _actionFiles = new();
    private readonly List<(string Path, EnhancedInputConfig Config)> _configs = new();
    private EnhancedInputConfig _shownConfig;
    private bool _revalidateQueued;
    private readonly List<BindingIssue> _issues = new();
    private string _selectedPath;
    private int _selectedIndex = -1;
    private bool _groupSelected;
    private EnhancedInputAction _selectedGroupAction;
    private readonly HashSet<string> _collapsed = new();
    private bool _selfEdit;
    private int _selectedPad = -1;
    private bool _listening;
    private ulong _listenStartedMs;
    private bool _updatingDetail;

    /// <summary>Builds the dock's interface; called once by the plugin.</summary>
    public void Setup(EditorPlugin plugin)
    {
        _plugin = plugin;
        Name = "Enhanced Input";
        CustomMinimumSize = new Vector2(0, 260);
        _theme = EditorInterface.Singleton.GetEditorTheme();
        // First in every frame, so that after a C# reload the plugin replaces the dock before other parts process.
        ProcessPriority = int.MinValue;
        BuildUi();
    }

    /// <inheritdoc/>
    public override void _Ready()
    {
        Listen(Input.Singleton, Input.SignalName.JoyConnectionChanged, MethodName.OnJoyConnectionChanged);
        Listen(EditorInterface.Singleton.GetResourceFilesystem(), EditorFileSystem.SignalName.FilesystemChanged, MethodName.OnFilesystemChanged);
        Listen(EditorInterface.Singleton.GetInspector(), EditorInspector.SignalName.PropertyEdited, MethodName.OnInspectorPropertyEdited);
        Listen(_plugin, EditorPlugin.SignalName.ResourceSaved, MethodName.OnResourceSaved);
        // Long tooltips break into lines: the ones built already, and those of every control added later.
        DockUi.WrapTooltips(this);
        Listen(GetTree(), SceneTree.SignalName.NodeAdded, MethodName.OnNodeAdded);
        Refresh();
    }

    // A control added under the dock (a card, a graph block…): its tooltip wraps once it is set up.
    private void OnNodeAdded(Node node)
    {
        if (node is Control control && IsAncestorOf(control))
            Callable.From(() => { if (IsInstanceValid(control)) DockUi.WrapTooltips(control); }).CallDeferred();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        Unlisten(Input.Singleton, Input.SignalName.JoyConnectionChanged, MethodName.OnJoyConnectionChanged);
        if (IsInsideTree()) Unlisten(GetTree(), SceneTree.SignalName.NodeAdded, MethodName.OnNodeAdded);
        Unlisten(EditorInterface.Singleton.GetResourceFilesystem(), EditorFileSystem.SignalName.FilesystemChanged, MethodName.OnFilesystemChanged);
        Unlisten(EditorInterface.Singleton.GetInspector(), EditorInspector.SignalName.PropertyEdited, MethodName.OnInspectorPropertyEdited);
        Unlisten(_plugin, EditorPlugin.SignalName.ResourceSaved, MethodName.OnResourceSaved);
        ExitTools();
    }

    // The dock listens to editor-wide signals by method name, not with C# delegates: when the editor reloads the C#
    // assembly (a rebuild) it keeps this dock until the plugin replaces it, and a delegate connection would come
    // back broken, failing on every emission and on disconnect, where a connection by name keeps working (#172).
    private void Listen(GodotObject source, StringName signal, StringName method)
    {
        var callable = new Callable(this, method);
        if (source != null && !source.IsConnected(signal, callable)) source.Connect(signal, callable);
    }

    private void Unlisten(GodotObject source, StringName signal, StringName method)
    {
        var callable = new Callable(this, method);
        if (source != null && IsInstanceValid(source) && source.IsConnected(signal, callable)) source.Disconnect(signal, callable);
    }

    // After a C# reload the editor keeps this dock without its C# state until the plugin replaces it on its next
    // frame (#172); signals, deferred calls and input that reach it before then are ignored.
    private bool Stale => _ui == null;

    private static bool IsOurs(GodotObject o)
        => o is EnhancedInputAction or EnhancedInputMappingContext or EnhancedInputConfig or ActionBinding or InputSource or InputModifier or InputTrigger
            or InputCondition or InputSequence or SequenceNode;

    // Edits made in the Inspector show up here at once.
    private void OnInspectorPropertyEdited(string property)
    {
        if (Stale) return;
        var edited = EditorInterface.Singleton.GetInspector().GetEditedObject();
        if (ConfigOwningLayoutPart(edited) is { } config)
        {
            SaveLayouts(config);
            QueueRevalidate();
            return;
        }
        if (IsOurs(edited)) QueueRevalidate();
    }

    private void OnResourceSaved(Resource resource)
    {
        if (Stale) return;
        if (resource is EnhancedInputAction action && _actionFiles.All(a => a.Action != action)
            || resource is EnhancedInputMappingContext context && _contexts.All(c => c.Context != context)
            || resource is EnhancedInputConfig config && _configs.All(c => c.Config != config))
            OnFilesystemChanged();
        else if (IsOurs(resource)) QueueRevalidate();
    }

    private void QueueRevalidate()
    {
        if (_revalidateQueued) return;
        _revalidateQueued = true;
        CallDeferred(MethodName.DeferredRevalidate);
    }

    private void DeferredRevalidate()
    {
        if (Stale) return;
        _revalidateQueued = false;
        Revalidate();
    }

    private void OnJoyConnectionChanged(long device, bool connected)
    {
        if (Stale) return;
        RefreshPads();
        if (GlyphChoice == GlyphsAuto) RebuildBindings();   // the glyphs follow the connected pad
    }

    private bool _refreshQueued;
    private void OnFilesystemChanged()
    {
        InputGlyphs.ClearCache();   // a custom glyph or flair may have changed
        if (_refreshQueued) return;
        _refreshQueued = true;
        CallDeferred(MethodName.DeferredRefresh);
    }

    private void DeferredRefresh()
    {
        if (Stale) return;
        _refreshQueued = false;
        Refresh();
    }

    // ------------------------------------------------------------------
    //  Look
    // ------------------------------------------------------------------

    // Icons, colours and headings come from _ui (DockUi). This one stays here: the status line's idle colour is the
    // theme's disabled font colour as it is, not DockUi.Muted (which lowers its alpha to 0.75).
    private Color DimColor => _ui.EditorColor("font_disabled_color", new Color(1, 1, 1, 0.45f));

    // ------------------------------------------------------------------
    //  Layout
    // ------------------------------------------------------------------

    private void BuildUi()
    {
        _ui = new DockUi(_theme);
        AddThemeConstantOverride("separation", 0);
        AddChild(BuildTopBar());

        _tabs = new WorkspaceTabs(_ui) { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(_tabs);
        _tabs.AddWorkspace(BuildMappingsWorkspace(), "Mappings", _ui.Icon("InputEventKey"));
        _tabs.AddWorkspace(BuildActionsWorkspace(), "Actions & Layouts", _ui.Icon("InputEventAction"));
        _tabs.AddWorkspace(BuildProblemsWorkspace(), "Problems", _ui.Icon("StatusWarning"));
        _tabs.AddWorkspace(BuildDevicesTab(), "Devices", _ui.Icon("JoyButton") ?? _ui.Icon("InputEventJoypadButton"));
        _tabs.AddWorkspace(BuildLiveTab(), "Live Input", _ui.Icon("Signals") ?? _ui.Icon("Signal"));
        _tabs.AddWorkspace(BuildCalibrationTab(), "Calibration", _ui.Icon("JoyAxis") ?? _ui.Icon("InputEventJoypadMotion"));
        _tabs.AddWorkspace(BuildProfilerTab(), "Profiler", _ui.Icon("Profiler") ?? _ui.Icon("Time"));
        _tabs.AddWorkspace(BuildRecordingsTab(), "Recordings", _ui.Icon("Animation"));
        _tabs.AddWorkspace(BuildSequencesTab(), "Graph", _ui.Icon("GraphEdit") ?? _ui.Icon("VisualShader"));
    }

    /// <summary>The bar above the workspaces: the plugin, the config shown, project counts, problem counters, help.</summary>
    private Control BuildTopBar()
    {
        var panel = new PanelContainer();
        var box = _ui.Box(_ui.Pane, radius: 0, padX: 13, padY: 7);
        box.BorderColor = _ui.Line;
        box.BorderWidthBottom = 1;
        panel.AddThemeStyleboxOverride("panel", box);
        var row = _ui.Row(8);
        panel.AddChild(row);

        var logo = AssetIcon("res://addons/godot_enhanced_input/project-icon.png", "InputEventAction");
        if (logo != null)
            row.AddChild(new TextureRect { Texture = logo, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(_ui.Px(18), _ui.Px(18)) });
        var brand = new Label { Text = "Enhanced Input" };
        brand.AddThemeColorOverride("font_color", _ui.Accent);
        if (_ui.BoldFont != null) brand.AddThemeFontOverride("font", _ui.BoldFont);
        row.AddChild(brand);
        row.AddChild(new VSeparator());

        _configFilter = new OptionButton { Flat = true, FitToLongestItem = false, TooltipText = "Show every mapping context, or only those of one input config." };
        _configFilter.ItemSelected += i =>
        {
            _shownConfig = i <= 0 ? null : _configFilter.GetItemMetadata((int)i).AsGodotObject() as EnhancedInputConfig;
            _generate.Visible = _shownConfig != null;
            RebuildContextFilter();
            RebuildBindings();
            RebuildActions();
        };
        row.AddChild(_configFilter);
        _generate = _ui.Button("C#", () =>
        {
            if (_shownConfig != null) SetStatus(EnhancedInputInspector.WriteGeneratedClass(_shownConfig));
        }, "CSharpScript", "Write a typed C# class for this config (input.Gameplay.Jump instead of strings).");
        _generate.Flat = true;
        _generate.Visible = false;
        row.AddChild(_generate);
        row.AddChild(BuildLayoutSelector());

        row.AddChild(DockUi.Spacer());
        _status = _ui.MutedLabel(string.Empty, small: true);
        _status.ClipText = true;
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(_status);
        row.AddChild(new VSeparator());
        _counts = _ui.MutedLabel(string.Empty, small: true);
        row.AddChild(_counts);
        row.AddChild(new VSeparator());
        _errorsButton = new Button { Text = "0", Icon = _ui.Icon("StatusError"), Flat = true, TooltipText = "Errors: open Problems" };
        _errorsButton.Pressed += () => ShowProblems(ProblemFilter.Errors);
        row.AddChild(_errorsButton);
        _warningsButton = new Button { Text = "0", Icon = _ui.Icon("StatusWarning"), Flat = true, TooltipText = "Warnings: open Problems" };
        _warningsButton.Pressed += () => ShowProblems(ProblemFilter.Warnings);
        row.AddChild(_warningsButton);
        var reload = new Button { Icon = _ui.Icon("Reload"), Flat = true, TooltipText = "Rescan the project for actions, mapping contexts and configs." };
        reload.Pressed += Refresh;
        row.AddChild(reload);
        var help = new Button { Text = "Help", Icon = _ui.Icon("Help"), Flat = true };
        help.Pressed += ShowHelp;
        row.AddChild(help);
        return panel;
    }

    private void ShowProblems(ProblemFilter filter)
    {
        _problemFilter = filter;
        _problemFilters[(int)filter].ButtonPressed = true;
        _tabs.CurrentTab = TabProblems;
        RebuildProblems();
    }

    private void ShowHelp()
    {
        var dialog = new AcceptDialog
        {
            Title = "Enhanced Input",
            DialogText =
                "Mappings: every mapping context, its actions and their inputs; the inspector edits the selected mapping.\n" +
                "Actions & Layouts: the action library, its inputs in the base bindings and in each alternate layout (+ Layout), and each action's settings.\n" +
                "Problems: what the validator finds; mark an issue intentional to keep it out of the way.\n" +
                "Devices: connected hardware, its layout, capabilities and output testing.\n" +
                "Live Input: every channel as it arrives.\n" +
                "Calibration: guided calibration into a device profile.\n" +
                "Profiler: the pipeline from raw input to the action, tick by tick.\n" +
                "Recordings: inspect and replay a recorded session.\n" +
                "Graph: an action's mappings, modifiers and triggers as nodes, edited in place; macros as graphs of steps, recorded and tested.\n\n" +
                "Every edit is undoable (Ctrl+Z) and saved at once. The documentation is in the plugin's docs folder.",
            DialogAutowrap = true,
        };
        Popup(dialog, new Vector2I(_ui.Px(560), 0));
    }

    /// <summary>
    /// Opens a one-shot dialog centred at <paramref name="size"/> (0: its own size). It is a child of the dock while it
    /// is open, and is freed when it is cancelled or once <paramref name="confirmed"/>, when given, has run.
    /// </summary>
    private void Popup(AcceptDialog dialog, Vector2I size = default, Action confirmed = null)
    {
        dialog.Confirmed += () =>
        {
            confirmed?.Invoke();
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(size);
    }

    private Button ToolButton(string icon, string tooltip, Action pressed, string text = null)
    {
        var button = new Button { Icon = _ui.Icon(icon), TooltipText = tooltip, Flat = true, Text = text ?? string.Empty };
        button.Pressed += pressed;
        return button;
    }

    // ------------------------------------------------------------------
    //  Data
    // ------------------------------------------------------------------

    private void Refresh()
    {
        StopListening(null);
        if (_compoundNeeded > 0) StopCompound(null);
        BindingEditing.Rescan();
        _contexts.Clear();
        _actionFiles.Clear();
        _configs.Clear();
        foreach (var (path, _) in EnhancedInputAssets.All())
        {
            var resource = ResourceLoader.Load(path);
            if (resource is EnhancedInputMappingContext context) _contexts.Add((path, context));
            else if (resource is EnhancedInputAction action) _actionFiles.Add((path, action));
            else if (resource is EnhancedInputConfig config) _configs.Add((path, config));
        }
        if (_shownConfig != null && _configs.All(c => c.Config != _shownConfig)) _shownConfig = null;
        RebuildConfigFilter();
        RebuildContextFilter();
        Revalidate();
        RefreshPads();
        RefreshReplayContexts();
        RefreshLiveContexts();
        _counts.Text = $"{Plural(_contexts.Count, "context")} · {Plural(AllActions().Count, "action")} · {Plural(_configs.Count, "config")}";
    }

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    private void RebuildConfigFilter()
    {
        _configFilter.Clear();
        _configFilter.AddItem("All configs");
        foreach (var (path, config) in _configs)
        {
            int i = _configFilter.ItemCount;
            _configFilter.AddItem(string.IsNullOrEmpty(config.Name) ? path.GetFile().GetBaseName() : config.Name);
            _configFilter.SetItemMetadata(i, config);
            _configFilter.SetItemTooltip(i, path);
            if (config == _shownConfig) _configFilter.Selected = i;
        }
        if (_shownConfig == null) _configFilter.Selected = 0;
        _configFilter.Visible = _configs.Count > 0;
        if (_generate != null) _generate.Visible = _shownConfig != null;
    }

    /// <summary>The mapping contexts shown: all, or those of the chosen config.</summary>
    private IEnumerable<(string Path, EnhancedInputMappingContext Context)> ShownContexts()
        => _shownConfig == null ? _contexts : _contexts.Where(c => _shownConfig.Contexts.Contains(c.Context) || _shownConfig.StartupContexts.Contains(c.Context));

    /// <summary>Every action: the action files, and actions only found inside mapping contexts.</summary>
    private List<EnhancedInputAction> AllActions()
    {
        var list = _actionFiles.Select(a => a.Action).ToList();
        foreach (var action in BindingEditing.ActionsIn(_contexts.Select(c => c.Context)))
            if (!list.Contains(action)) list.Add(action);
        return list.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private EnhancedInputMappingContext ContextAt(string path) => _contexts.FirstOrDefault(c => c.Path == path).Context;

    /// <summary>
    /// Shows an asset in the dock (double-clicked in the FileSystem dock, or opened in the Inspector):
    /// a mapping context or mapping is selected in the Mappings tab, an action in the Actions tab, a
    /// config becomes the filter. Returns false for objects the dock does not show.
    /// </summary>
    public bool Reveal(GodotObject target)
    {
        if (_selfEdit) return false;
        switch (target)
        {
            case EnhancedInputMappingContext context:
            {
                if (_contexts.All(c => c.Context != context)) Refresh();
                var entry = _contexts.FirstOrDefault(c => c.Context == context);
                if (entry.Context == null) return false;
                if (_shownConfig != null && !ShownContexts().Any(c => c.Context == context)) _shownConfig = null;
                SelectMapping(entry.Path, -1);
                return true;
            }
            case ActionBinding binding:
            {
                var entry = _contexts.FirstOrDefault(c => c.Context.Bindings.Contains(binding));
                if (entry.Context == null) return false;
                if (_shownConfig != null && !ShownContexts().Any(c => c.Context == entry.Context)) _shownConfig = null;
                SelectMapping(entry.Path, entry.Context.Bindings.IndexOf(binding));
                return true;
            }
            case EnhancedInputAction action:
            {
                if (!AllActions().Contains(action)) Refresh();
                _tabs.CurrentTab = TabActions;
                _onlyContextPath = null;
                RebuildContextFilter();
                _selectedAction = action;
                RebuildActions();
                for (var item = _actions.GetRoot()?.GetFirstChild(); item != null; item = item.GetNext())
                    if (item.GetMetadata(0).AsGodotObject() == action) _actions.ScrollToItem(item);
                return true;
            }
            case EnhancedInputConfig config:
            {
                if (_configs.All(c => c.Config != config)) Refresh();
                if (_configs.All(c => c.Config != config)) return false;
                _shownConfig = config;
                RebuildConfigFilter();
                RebuildContextFilter();
                _tabs.CurrentTab = TabMappings;
                RebuildBindings();
                RebuildActions();
                return true;
            }
            default:
                return false;
        }
    }

    private void SelectMapping(string path, int index)
    {
        RebuildConfigFilter();
        _selectedPath = path;
        _selectedIndex = index;
        _groupSelected = false;
        _search.Text = string.Empty;
        if (_onlyContextPath != null && _onlyContextPath != path) { _onlyContextPath = null; RebuildContextFilter(); }
        _tabs.CurrentTab = TabMappings;
        RebuildBindings();
        if (index < 0)
            for (var item = _bindings.GetRoot()?.GetFirstChild(); item != null; item = item.GetNext())
                if (item.GetMetadata(0).AsString() == path)
                {
                    _updatingDetail = true;
                    item.Select(0);
                    _updatingDetail = false;
                    _bindings.ScrollToItem(item);
                }
        UpdateDetail();
    }

    private void Revalidate()
    {
        _issues.Clear();
        _issues.AddRange(BindingValidator.Validate(_contexts.Select(c => c.Context)));
        _issues.AddRange(LayoutIssues());
        int errors = _issues.Count(i => i.Severity == IssueSeverity.Error && !i.IsIntentional);
        int warnings = _issues.Count(i => i.Severity == IssueSeverity.Warning && !i.IsIntentional);
        _errorsButton.Text = errors.ToString();
        _errorsButton.AddThemeColorOverride("font_color", errors > 0 ? _ui.Error : _ui.Muted);
        _warningsButton.Text = warnings.ToString();
        _warningsButton.AddThemeColorOverride("font_color", warnings > 0 ? _ui.Warning : _ui.Muted);
        _tabs.SetTabTitle(TabProblems, errors + warnings == 0 ? "Problems" : $"Problems ({errors + warnings})");
        RebuildBindings();
        RebuildActions();
        RebuildProblems();
        Sequences?.Refresh();
    }

    private const string ActionIconPath = "res://addons/godot_enhanced_input/Icons/EnhancedInputAction.svg";
    private const string ContextIconPath = "res://addons/godot_enhanced_input/Icons/EnhancedInputMappingContext.svg";

    private Texture2D AssetIcon(string path, string fallback)
        => ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : _ui.Icon(fallback);

    // ------------------------------------------------------------------
    //  Selection and the detail panel
    // ------------------------------------------------------------------

    private EnhancedInputMappingContext SelectedContext() => _contexts.FirstOrDefault(c => c.Path == _selectedPath).Context;

    private ActionBinding SelectedBinding()
    {
        var context = SelectedContext();
        return context != null && _selectedIndex >= 0 && _selectedIndex < context.Bindings.Count ? context.Bindings[_selectedIndex] : null;
    }

    private void OnBindingSelected()
    {
        if (_updatingDetail) return;
        var item = _bindings.GetSelected();
        _selectedPath = item?.GetMetadata(0).AsString();
        int kind = RowKind(item);
        _groupSelected = item != null && kind == RowGroup;
        _selectedGroupAction = _groupSelected ? item.GetMetadata(2).AsGodotObject() as EnhancedInputAction : null;
        _selectedIndex = kind >= 0 ? kind : -1;
        UpdateDetail();
    }

    // ------------------------------------------------------------------
    //  Edits (all undoable, saved at once)
    // ------------------------------------------------------------------

    private void Change(string label, GodotObject target, StringName property, Variant value)
        => Commit(label, undo => undo.SetProperty(target, property, value), MethodName.SaveContext, _selectedPath);

    // An undo step runs the dock's method (a save) through the plugin, never on this dock: every C# rebuild frees the
    // dock and the plugin builds another (#172), and Godot's UndoRedo skips a method of an object that is gone, so
    // undoing or redoing an edit made before a rebuild set the value back but saved nothing.
    // EnhancedInputPlugin.RunOnDock passes the call to whichever dock is current when the step runs.

    /// <summary>One undo step named <paramref name="label"/>: <paramref name="fill"/> adds its changes, then this dock's
    /// <paramref name="method"/> runs after doing and after undoing it.</summary>
    private void Commit(string label, Action<EditorUndoRedoManager> fill, StringName method, params Variant[] args)
    {
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        fill(undo);
        CallAfter(undo, method, args);
        undo.CommitAction();
    }

    private void CallAfter(EditorUndoRedoManager undo, StringName method, params Variant[] args)
    {
        AddDo(undo, method, args);
        AddUndo(undo, method, args);
    }

    private void AddDo(EditorUndoRedoManager undo, StringName method, params Variant[] args)
        => undo.AddDoMethod(_plugin, EnhancedInputPlugin.MethodName.RunOnDock, method, new Godot.Collections.Array(args));

    private void AddUndo(EditorUndoRedoManager undo, StringName method, params Variant[] args)
        => undo.AddUndoMethod(_plugin, EnhancedInputPlugin.MethodName.RunOnDock, method, new Godot.Collections.Array(args));

    /// <summary>
    /// Runs the dock <paramref name="method"/> of an undo step (see <see cref="Commit"/>). A dock the plugin has just
    /// built outside the tree (a closed dock) has not read the project yet; it reads it first.
    /// </summary>
    internal void RunUndoStep(StringName method, Godot.Collections.Array args)
    {
        if (Stale) return;
        if (!IsNodeReady()) Refresh();
        Callv(method, args);
    }

    private void OnActionPicked(long index)
    {
        if (_updatingDetail) return;
        var binding = SelectedBinding();
        if (binding == null) return;
        var action = index <= 0 ? null : _actionPicker.GetItemMetadata((int)index).AsGodotObject() as EnhancedInputAction;
        Change("Set binding action", binding, ActionBinding.PropertyName.Action, action);
    }

    private void CreateAction()
    {
        var binding = SelectedBinding();
        var name = _newActionName.Text.Trim();
        if (binding == null || string.IsNullOrEmpty(name)) { SetStatus("Type a name for the new action."); return; }
        var kind = (ActionValueKind)_newActionKind.GetSelectedId();
        var action = EnhancedInputAction.Create(name, kind);
        var folder = _selectedPath.GetBaseDir();
        var path = $"{folder}/{name.ToLowerInvariant().Replace(' ', '_')}.tres";
        if (FileAccess.FileExists(path)) { SetStatus($"{path} already exists."); return; }
        var error = SafeResourceSave.Save(action, path);
        if (error != Error.Ok) { SetStatus(SafeResourceSave.Failure(path, error, edit: false)); return; }
        var saved = ResourceLoader.Load<EnhancedInputAction>(path);
        _newActionName.Text = string.Empty;
        Change("Create action", binding, ActionBinding.PropertyName.Action, saved);
        SetStatus($"Created {path}");
    }

    private void ValidatePath(string text)
    {
        BindingEditing.TryParsePath(text, out var error);
        _pathError.Text = error ?? string.Empty;
        _pathError.Visible = error != null;
    }

    private void ApplyPath(string text)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        var source = BindingEditing.KeepSettings(BindingEditing.TryParsePath(text, out var error), binding.Source);
        if (error != null) { _pathError.Text = error; _pathError.Visible = true; return; }
        if (source != null && binding.Source != null && InputSourceJson.SameInput(source, binding.Source)) return;
        Change("Set binding input", binding, ActionBinding.PropertyName.Source, source);
    }

    private void ApplyGroups(string text)
    {
        if (_updatingDetail) return;
        var binding = SelectedBinding();
        if (binding == null) return;
        var groups = BindingEditing.ParseGroups(text);
        if (groups.SequenceEqual(binding.Groups ?? Array.Empty<string>())) return;
        Change("Set binding groups", binding, ActionBinding.PropertyName.Groups, groups);
    }

    private void ApplyRebindId(string text)
    {
        if (_updatingDetail) return;
        var binding = SelectedBinding();
        if (binding == null || (text ?? string.Empty).Trim() == binding.RebindId) return;
        Change("Set rebind id", binding, ActionBinding.PropertyName.RebindId, (text ?? string.Empty).Trim());
    }

    private void AddStackItem(bool modifiers, string typeName)
    {
        var binding = SelectedBinding();
        // From the list it was chosen in: a name both lists have (a project's own types can share one) is that list's.
        Resource item = modifiers ? BindingEditing.CreateModifier(typeName) : BindingEditing.CreateTrigger(typeName);
        if (binding == null || item == null) return;
        EditStack(binding, modifiers, $"Add {typeName}", list => list.Add(item));
    }

    private void RemoveStackItem(bool modifiers, int index)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        int count = modifiers ? binding.Modifiers.Count : binding.Triggers.Count;
        if (index < 0 || index >= count) return;
        EditStack(binding, modifiers, modifiers ? "Remove modifier" : "Remove trigger", list => list.RemoveAt(index));
    }

    private void MoveStackItem(bool modifiers, int from, int direction)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        int to = from + direction;
        int count = modifiers ? binding.Modifiers.Count : binding.Triggers.Count;
        if (from < 0 || to < 0 || to >= count) return;
        EditStack(binding, modifiers, modifiers ? "Reorder modifiers" : "Reorder triggers", list => ArrayEdit.Swap(list, from, to));
    }

    // Changes a copy of the mapping's modifiers or triggers (the list keeps its element type) and sets it, with undo.
    private void EditStack(ActionBinding binding, bool modifiers, string label, Action<Godot.Collections.Array> change)
    {
        if (modifiers) Change(label, binding, ActionBinding.PropertyName.Modifiers, ArrayEdit.Edited(binding.Modifiers, list => change((Godot.Collections.Array)list)));
        else Change(label, binding, ActionBinding.PropertyName.Triggers, ArrayEdit.Edited(binding.Triggers, list => change((Godot.Collections.Array)list)));
    }

    private void AddBinding(EnhancedInputAction action = null)
    {
        var context = SelectedContext();
        if (context == null) { SetStatus("Select a mapping context first."); return; }
        var chosen = action ?? SelectedBinding()?.Action ?? (_groupSelected ? _selectedGroupAction : null);
        var list = new Godot.Collections.Array<ActionBinding>(context.Bindings);
        int at = InsertAfterGroup(list, chosen);
        list.Insert(at, ActionBinding.Create(chosen, null));
        _selectedIndex = at;
        _groupSelected = false;
        Change("Add mapping", context, EnhancedInputMappingContext.PropertyName.Bindings, list);
    }

    /// <summary>Where a new mapping for an action goes: after that action's last mapping, else at the end.</summary>
    private static int InsertAfterGroup(Godot.Collections.Array<ActionBinding> list, EnhancedInputAction action)
    {
        if (action == null) return list.Count;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i]?.Action == action) return i + 1;
        return list.Count;
    }

    /// <summary>
    /// Opens a resource in Godot's Inspector and brings the Inspector into view: editing a resource does not by itself
    /// show the Inspector when another tab (Signals, Groups, a plugin's dock) is in front of it.
    /// </summary>
    private void EditInInspector(Resource resource)
    {
        if (resource == null) return;
        _selfEdit = true;
        try { EditorInterface.Singleton.EditResource(resource); }
        finally { _selfEdit = false; }
        ShowInspector();
        var name = resource switch
        {
            EnhancedInputAction action => action.Name,
            EnhancedInputMappingContext context => context.Name,
            ActionBinding binding => $"the {binding.Action?.Name ?? "unassigned"} mapping",
            _ => string.IsNullOrEmpty(resource.ResourceName) ? resource.GetType().Name : resource.ResourceName,
        };
        SetStatus($"Opened {name} in the Inspector.");
    }

    /// <summary>Brings the Inspector's dock to the front: its tab is selected, and a dock that is closed or folded is shown.</summary>
    private static void ShowInspector()
    {
        for (Node node = EditorInterface.Singleton.GetInspector(); node != null; node = node.GetParent())
        {
            if (node is EditorDock dock)
            {
                dock.MakeVisible();
                return;
            }
            if (node.GetParent() is TabContainer tabs && node is Control page) tabs.CurrentTab = page.GetIndex();
        }
    }

    private void OnMappingActivated()
    {
        var item = _bindings.GetSelected();
        if (item == null) return;
        switch (RowKind(item))
        {
            case RowContext: EditInInspector(ContextAt(item.GetMetadata(0).AsString())); break;
            case RowGroup: EditInInspector(item.GetMetadata(2).AsGodotObject() as EnhancedInputAction); break;
            default: StartListening(); break;
        }
    }

    // ------------------------------------------------------------------
    //  Drag and drop
    // ------------------------------------------------------------------

    private Variant GetMappingDragData(Vector2 at)
    {
        var item = _bindings.GetItemAtPosition(at);
        if (item == null || RowKind(item) is RowContext or RowLayoutAdded) return default;
        var path = item.GetMetadata(0).AsString();
        var context = ContextAt(path);
        if (context == null) return default;
        int[] indices;
        bool group = RowKind(item) == RowGroup;
        if (group)
        {
            var action = item.GetMetadata(2).AsGodotObject() as EnhancedInputAction;
            indices = Enumerable.Range(0, context.Bindings.Count).Where(i => context.Bindings[i]?.Action == action).ToArray();
            _bindings.SetDragPreview(new Label { Text = $"{item.GetText(0)}  ({indices.Length} inputs)" });
        }
        else
        {
            indices = new[] { RowKind(item) };
            _bindings.SetDragPreview(new Label { Text = $"{item.GetParent()?.GetText(0)}   {item.GetText(1)}" });
        }
        return new Godot.Collections.Dictionary { ["type"] = "gei_mappings", ["path"] = path, ["indices"] = indices, ["group"] = group };
    }

    /// <summary>The actions a drop carries: an Actions row, a dragged resource, or action files.</summary>
    private static List<EnhancedInputAction> DroppedActions(Godot.Collections.Dictionary data)
    {
        var actions = new List<EnhancedInputAction>();
        var type = data.TryGetValue("type", out var t) ? t.AsString() : string.Empty;
        if (type == "gei_action" && data["action"].AsGodotObject() is EnhancedInputAction a) actions.Add(a);
        else if (type == "resource" && data["resource"].AsGodotObject() is EnhancedInputAction r) actions.Add(r);
        else if (type == "files")
            foreach (var path in data["files"].AsStringArray())
                if (EnhancedInputAssets.ClassOf(path) == nameof(EnhancedInputAction) && ResourceLoader.Load(path) is EnhancedInputAction f) actions.Add(f);
        return actions;
    }

    private bool CanDropOnMappings(Vector2 at, Variant data)
    {
        if (data.VariantType != Variant.Type.Dictionary || _bindings.GetItemAtPosition(at) is not { } over) return false;
        if (RowKind(over) == RowLayoutAdded) return false;   // a layout's own binding: edited in Actions & Layouts
        var dict = data.AsGodotDictionary();
        return dict.TryGetValue("type", out var t) && t.AsString() == "gei_mappings" || DroppedActions(dict).Count > 0;
    }

    private void DropOnMappings(Vector2 at, Variant data)
    {
        var target = _bindings.GetItemAtPosition(at);
        if (target == null || data.VariantType != Variant.Type.Dictionary) return;
        var dict = data.AsGodotDictionary();
        if (dict.TryGetValue("type", out var t) && t.AsString() == "gei_mappings")
        {
            MoveMappings(dict["path"].AsString(), dict["indices"].AsInt32Array(), target, _bindings.GetDropSectionAtPosition(at), joinGroup: !dict["group"].AsBool());
            return;
        }
        var actions = DroppedActions(dict);
        if (actions.Count == 0) return;
        string targetPath = target.GetMetadata(0).AsString();
        var context = ContextAt(targetPath);
        if (context == null) return;
        _selectedPath = targetPath;
        _groupSelected = false;
        if (RowKind(target) >= 0)
        {
            _selectedIndex = RowKind(target);
            var binding = SelectedBinding();
            if (binding != null) Change("Set mapping action", binding, ActionBinding.PropertyName.Action, actions[0]);
            SetStatus($"The mapping now triggers {actions[0].Name}.");
        }
        else
        {
            var list = new Godot.Collections.Array<ActionBinding>(context.Bindings);
            foreach (var action in actions)
            {
                _selectedIndex = InsertAfterGroup(list, action);
                list.Insert(_selectedIndex, ActionBinding.Create(action, null));
            }
            Change(actions.Count == 1 ? "Add mapping" : "Add mappings", context, EnhancedInputMappingContext.PropertyName.Bindings, list);
            SetStatus($"Added {actions.Count} mapping(s) to {context.Name}; set the input with Listen or a path.");
        }
    }

    /// <summary>
    /// Moves mappings (one, or an action's whole group) to where they were dropped: onto a mapping
    /// context (its end), onto or next to an action's group, or before / after a mapping — in the same
    /// mapping context or another. A single mapping dropped into another action's group takes that
    /// action (that is the group it then shows in); a dragged group keeps its action and only moves.
    /// One undo step; both files are saved.
    /// </summary>
    private void MoveMappings(string fromPath, int[] indices, TreeItem target, int section, bool joinGroup)
    {
        var from = ContextAt(fromPath);
        string toPath = target.GetMetadata(0).AsString();
        var to = ContextAt(toPath);
        if (from == null || to == null) return;
        var moving = indices.Where(i => i >= 0 && i < from.Bindings.Count).Select(i => from.Bindings[i]).ToList();
        if (moving.Count == 0) return;

        int kind = RowKind(target);
        var targetBinding = kind >= 0 && kind < to.Bindings.Count ? to.Bindings[kind] : null;
        if (targetBinding != null && moving.Contains(targetBinding)) return;
        var targetAction = kind == RowGroup ? target.GetMetadata(2).AsGodotObject() as EnhancedInputAction : targetBinding?.Action;

        var source = new Godot.Collections.Array<ActionBinding>(from.Bindings);
        foreach (var m in moving) source.Remove(m);
        var dest = from == to ? source : new Godot.Collections.Array<ActionBinding>(to.Bindings);
        int insert;
        if (kind == RowContext) insert = dest.Count;
        else if (targetBinding != null && joinGroup) insert = dest.IndexOf(targetBinding) + (section < 0 ? 0 : 1);
        else
        {
            var members = Enumerable.Range(0, dest.Count).Where(i => dest[i]?.Action == targetAction).ToList();
            insert = members.Count == 0 ? dest.Count : section < 0 ? members[0] : members[^1] + 1;
        }
        insert = Math.Clamp(insert, 0, dest.Count);
        for (int k = 0; k < moving.Count; k++) dest.Insert(insert + k, moving[k]);

        bool retarget = joinGroup && kind != RowContext && moving.Any(m => m?.Action != targetAction);
        if (from == to && !retarget && dest.SequenceEqual(from.Bindings)) return;

        var undo = _plugin.GetUndoRedo();
        string what = moving.Count == 1 ? "mapping" : $"{moving[0]?.Action?.Name ?? "unassigned"} mappings";
        undo.CreateAction(from == to ? (retarget ? $"Move {what} to {targetAction?.Name ?? "no action"}" : $"Reorder {what}") : $"Move {what} to {to.Name}");
        undo.SetProperty(from, EnhancedInputMappingContext.PropertyName.Bindings, source, from.Bindings);
        if (from != to) undo.SetProperty(to, EnhancedInputMappingContext.PropertyName.Bindings, dest, to.Bindings);
        if (retarget)
            foreach (var m in moving)
                if (m != null && m.Action != targetAction)
                    undo.SetProperty(m, ActionBinding.PropertyName.Action, targetAction, m.Action);
        if (from != to) CallAfter(undo, MethodName.SaveContext, toPath);
        CallAfter(undo, MethodName.SaveContext, fromPath);

        _selectedPath = toPath;
        _groupSelected = !joinGroup;
        _selectedGroupAction = joinGroup ? null : moving[0]?.Action;
        _selectedIndex = joinGroup ? insert : -1;
        undo.CommitAction();
        SetStatus(retarget ? $"Mapping now triggers {targetAction?.Name ?? "nothing"}." : from == to ? "Moved." : $"Moved to {to.Name}.");
    }

    private void RemoveBinding()
    {
        var context = SelectedContext();
        if (context == null || _selectedIndex < 0 || _selectedIndex >= context.Bindings.Count) return;
        var list = new Godot.Collections.Array<ActionBinding>(context.Bindings);
        list.RemoveAt(_selectedIndex);
        // Before Change: it rebuilds the tree with the selection as it stands.
        _selectedIndex = Math.Min(_selectedIndex, list.Count - 1);
        Change("Remove mapping", context, EnhancedInputMappingContext.PropertyName.Bindings, list);
    }

    /// <summary>
    /// Asks where to save a file: a save dialog titled <paramref name="title"/> that offers <paramref name="file"/> and
    /// the <paramref name="filters"/> (pattern and description), inside the project (<see cref="FileDialog.AccessEnum.Resources"/>)
    /// or anywhere on disk (<see cref="FileDialog.AccessEnum.Filesystem"/>). <paramref name="setUp"/>, when given,
    /// adds to the dialog before its filters are set and it opens. The dialog is a child of the dock while it is open,
    /// and is freed when it is cancelled or once <paramref name="onPicked"/> has run with the chosen path. It opens
    /// centred at <paramref name="size"/>, or at 800 × 500 pixels (not scaled with the editor) when none is given.
    /// </summary>
    private void SaveDialog(string title, string file, EditorFileDialog.AccessEnum access, (string Pattern, string Description)[] filters,
        Action<string> onPicked, Action<EditorFileDialog> setUp = null, Vector2I? size = null)
        => OpenFileDialog(EditorFileDialog.FileModeEnum.SaveFile, access, title, filters, onPicked, size, dialog =>
        {
            dialog.CurrentFile = file;
            setUp?.Invoke(dialog);
        });

    /// <summary>
    /// A file dialog (<paramref name="mode"/>, <paramref name="access"/>, <paramref name="title"/>): <paramref name="setUp"/>,
    /// when given, adds to it before the <paramref name="filters"/> (pattern and description) are set.
    /// </summary>
    private static EditorFileDialog NewFileDialog(EditorFileDialog.FileModeEnum mode, EditorFileDialog.AccessEnum access, string title,
        (string Pattern, string Description)[] filters, Action<EditorFileDialog> setUp = null)
    {
        var dialog = new EditorFileDialog { FileMode = mode, Access = access, Title = title };
        setUp?.Invoke(dialog);
        foreach (var (pattern, description) in filters) dialog.AddFilter(pattern, description);
        return dialog;
    }

    /// <summary>
    /// Asks for a file or (<see cref="FileDialog.FileModeEnum.OpenDir"/>) a folder with a dialog made by
    /// <see cref="NewFileDialog"/>. The dialog is a child of the dock while it is open, and is freed when it is cancelled
    /// or once <paramref name="onPicked"/> has run with the chosen path. It opens centred at <paramref name="size"/>, or
    /// at 800 × 500 pixels (not scaled with the editor) when none is given.
    /// </summary>
    private void OpenFileDialog(EditorFileDialog.FileModeEnum mode, EditorFileDialog.AccessEnum access, string title,
        (string Pattern, string Description)[] filters, Action<string> onPicked, Vector2I? size = null, Action<EditorFileDialog> setUp = null)
    {
        var dialog = NewFileDialog(mode, access, title, filters, setUp);
        void Picked(string path)
        {
            onPicked(path);
            dialog.QueueFree();
        }
        if (mode == FileDialog.FileModeEnum.OpenDir) dialog.DirSelected += Picked;
        else dialog.FileSelected += Picked;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(size ?? new Vector2I(800, 500));
    }

    private void NewContext()
        => SaveDialog("New input mapping context", "new_mapping_context.tres", FileDialog.AccessEnum.Resources,
            new[] { ("*.tres", "Input mapping context") }, path =>
            {
                var context = EnhancedInputMappingContext.Create(path.GetFile().GetBaseName());
                var error = SafeResourceSave.Save(context, path);
                SetStatus(error == Error.Ok ? $"Created {path}" : SafeResourceSave.Failure(path, error, edit: false));
                EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
                _selectedPath = path;
                _selectedIndex = -1;
                Refresh();
            });

    private void ImportInputMap()
        => OpenFileDialog(FileDialog.FileModeEnum.OpenDir, FileDialog.AccessEnum.Resources, "Import the Input Map into a folder",
            System.Array.Empty<(string, string)>(), dir =>
            {
                SetStatus(SaveImportedInputMap(dir));
                EditorInterface.Singleton.GetResourceFilesystem().Scan();
                Refresh();
            });

    /// <summary>
    /// Saves the project's Input Map as action files and one mapping context in a folder. Every file is planned before
    /// anything is written (<see cref="InputMapImportFiles"/>): an action file already there that holds the action of
    /// exactly the same name is used as it is, never written; every other action gets a file name nothing in the folder
    /// and no other action has (<c>jump.tres</c>, else <c>jump_2.tres</c>…), so no action is merged with another and no
    /// file that is there is overwritten. Only an action found in more than one file stops the import, with nothing
    /// written. A save that fails part way stops it there: the files it created are kept and named, and no file that was
    /// there before is changed or removed; importing again uses them. Returns what happened.
    /// </summary>
    internal static string SaveImportedInputMap(string dir) => SaveImportedInputMap(dir, SafeResourceSave.Save);

    /// <summary>
    /// <see cref="SaveImportedInputMap(string)"/> with the save step given: the tests pass one that fails the ways a full
    /// disk does. The plugin always saves with <see cref="SafeResourceSave.Save(Resource, string)"/>.
    /// </summary>
    internal static string SaveImportedInputMap(string dir, Func<Resource, string, Error> save)
        => SaveImportedInputMap(dir, save, InputMapImportFiles.Reader.Editor);

    /// <summary>
    /// <see cref="SaveImportedInputMap(string, Func{Resource, string, Error})"/> with the way files are read given: the
    /// tests pass one whose cache gives nothing back for a file, as after a collection (<see cref="InputMapImportFiles.At(string, InputMapImportFiles.Reader)"/>).
    /// </summary>
    internal static string SaveImportedInputMap(string dir, Func<Resource, string, Error> save, InputMapImportFiles.Reader reader)
    {
        var imported = InputMapImporter.FromProjectSettings();
        if (imported.Actions.Count == 0) return "The Input Map has no actions of its own (Godot's built-in ui_* actions are left out).";
        if (!DirAccess.DirExistsAbsolute(dir))
        {
            var made = DirAccess.MakeDirRecursiveAbsolute(dir);
            if (made != Error.Ok) return $"Nothing was imported: the folder {dir} could not be made ({made}).";
        }
        string[] entries;
        using (var folder = DirAccess.Open(dir))
        {
            if (folder == null) return $"Nothing was imported: the folder {dir} could not be read ({DirAccess.GetOpenError()}).";
            folder.IncludeHidden = true;
            entries = folder.GetFiles().Concat(folder.GetDirectories()).ToArray();
        }
        var plan = InputMapImportFiles.Make(imported.Actions.Select(a => a.Name).ToList(), entries, file => InputMapImportFiles.At(dir.PathJoin(file), reader));
        if (plan.Unidentified.Count > 0)
            return $"Nothing was imported, and no file was written or changed: Godot gave nothing back for "
                + $"{string.Join(", ", plan.Unidentified.Select(dir.PathJoin))}, a file it still holds, so the import cannot tell "
                + "which action it holds. This is a Godot 4.8 resource-lifetime defect, and the editor may close unexpectedly "
                + "soon after it. Save your work, restart the editor, and import again.";
        if (plan.Ambiguities.Count > 0)
            return $"Nothing was imported into {dir}: {string.Join("; ", plan.Ambiguities)}. Each action is used from one file: "
                + "delete or move the extra files, or rename the action they hold, and import again.";

        var saved = new Dictionary<EnhancedInputAction, EnhancedInputAction>();
        var created = new List<string>();
        int reused = 0;
        string Stopped(string failure, int from)
        {
            int unsaved = Enumerable.Range(from, imported.Actions.Count - from).Count(n => plan.Reused[n] == null);
            var text = $"{failure} The import stopped there. "
                + (created.Count == 0 ? "No file was created" : $"Created and kept: {string.Join(", ", created)}")
                + (reused > 0 ? $"; {reused} existing action file(s) used as they were" : "")
                + $". Not saved: {(unsaved > 0 ? $"{unsaved} action(s) and " : "")}the mapping context. No file that was there before was changed or removed; "
                + "importing again uses the files created.";
            GD.PushError($"[GodotEnhancedInput] Import InputMap: {text}");
            return text;
        }
        for (int i = 0; i < imported.Actions.Count; i++)
        {
            var action = imported.Actions[i];
            if (plan.Reused[i] is { } existing)
            {
                saved[action] = existing;
                reused++;
                continue;
            }
            var path = dir.PathJoin(plan.Files[i]);
            if (InputMapImportFiles.Exists(path)) return Stopped($"{path} appeared during the import and was left as it is.", i);
            var error = save(action, path);
            if (error != Error.Ok) return Stopped(SafeResourceSave.Failure(path, error, edit: false), i);
            created.Add(path);
            // The editor may still hold another resource for a path whose file was deleted: then the mappings cannot
            // point at the new file, so the import stops (a cast here threw before, part way through).
            if (ResourceLoader.Load(path) is not EnhancedInputAction loaded)
                return Stopped($"{path} was saved, but the editor holds another resource for that path.", i + 1);
            saved[action] = loaded;
        }
        foreach (var binding in imported.Context.Bindings) binding.Action = saved[binding.Action];
        var contextPath = dir.PathJoin(plan.ContextFile);
        if (InputMapImportFiles.Exists(contextPath)) return Stopped($"{contextPath} appeared during the import and was left as it is.", imported.Actions.Count);
        var contextError = save(imported.Context, contextPath);
        if (contextError != Error.Ok) return Stopped(SafeResourceSave.Failure(contextPath, contextError, edit: false), imported.Actions.Count);
        var report = $"Imported {imported.Actions.Count} action(s) ({created.Count} new, {reused} existing) and {imported.Context.Bindings.Count} mapping(s) into {contextPath}.";
        if (plan.Resolved.Count > 0)
            report += $" {plan.Resolved.Count} file name conflict(s) resolved: {string.Join("; ", plan.Resolved.Select(r => $"\"{r.Action}\" → {r.File}"))}.";
        if (plan.Preserved.Count > 0)
            report += $" {plan.Preserved.Count} file(s) at those names kept as they are: "
                + (plan.Preserved.Count <= 5 ? string.Join("; ", plan.Preserved) : string.Join("; ", plan.Preserved.Take(5)) + $"; and {plan.Preserved.Count - 5} more") + ".";
        if (imported.Skipped.Count > 0) report += $" Skipped {imported.Skipped.Count} event(s) without an equivalent: {string.Join("; ", imported.Skipped)}.";
        if (imported.Approximated.Count > 0) report += $" Approximated {imported.Approximated.Count}: {string.Join("; ", imported.Approximated)}.";
        return report;
    }

    private void NewAction()
        => SaveDialog("New input action", "new_action.tres", FileDialog.AccessEnum.Resources,
            new[] { ("*.tres", "Input action") }, path =>
            {
                var action = EnhancedInputAction.Create(path.GetFile().GetBaseName(), ActionValueKind.Digital);
                var error = SafeResourceSave.Save(action, path);
                SetStatus(error == Error.Ok ? $"Created {path}. Drag it from the Actions tab onto a mapping context." : SafeResourceSave.Failure(path, error, edit: false));
                EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
                Refresh();
                if (error == Error.Ok && ResourceLoader.Load(path) is EnhancedInputAction saved)
                {
                    Reveal(saved);
                    EditorInterface.Singleton.EditResource(saved);
                }
            },
            dialog => { if (!string.IsNullOrEmpty(_selectedPath)) dialog.CurrentDir = _selectedPath.GetBaseDir(); });

    private void SaveContext(string path)
    {
        var entry = _contexts.FirstOrDefault(c => c.Path == path);
        if (entry.Context == null) return;
        entry.Context.NotifyBindingsChanged();
        var error = SafeResourceSave.Save(entry.Context, path);
        if (error != Error.Ok) SetStatus(SafeResourceSave.Failure(path, error, edit: true));
        Revalidate();
    }

    // ------------------------------------------------------------------
    //  Listening
    // ------------------------------------------------------------------

    private void StartListening()
    {
        if (SelectedBinding() == null) return;
        if (_compoundNeeded > 0) StopCompound(null);
        _listening = true;
        _listenPart = -1;
        _listenStartedMs = Time.GetTicksMsec();
        SetStatus("Listening… press a key or button, or move a stick (Esc cancels).");
        _status.AddThemeColorOverride("font_color", _ui.Accent);
        ShowInputHint("Press a key or button, or move a stick. Esc cancels.");
        if (_listen != null) _listen.Text = "Listening…";
    }

    private void StopListening(string message)
    {
        _listening = false;
        _listenPart = -1;
        _status?.AddThemeColorOverride("font_color", DimColor);
        ShowInputHint(null);
        if (_listen != null) _listen.Text = "Listen";
        if (message != null) SetStatus(message);
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (Stale) return;
        ObserveForDiagnostics(@event);
        FeedLiveProfiler(@event);
        if (_compoundNeeded > 0)
        {
            HandleCompoundKey(@event);
            return;
        }
        bool actuated = @event switch
        {
            InputEventKey { Pressed: true, Echo: false } => true,
            InputEventMouseButton { Pressed: true } => true,
            InputEventJoypadButton { Pressed: true } => true,
            InputEventJoypadMotion motion => Mathf.Abs(motion.AxisValue) >= 0.5f,
            _ => false,
        };
        if (!actuated || !_listening) return;
        if (@event is InputEventKey { Keycode: Key.Escape })
        {
            StopListening("Canceled.");
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event is InputEventMouseButton && Time.GetTicksMsec() - _listenStartedMs < ListenGraceSeconds * 1000) return;
        var source = InputSource.FromEvent(@event);
        if (source == null) return;
        GetViewport().SetInputAsHandled();
        var binding = SelectedBinding();
        if (binding == null) { StopListening("The mapping is gone."); return; }
        string note = ListenNote(binding, @event);
        if (_listenPart >= 0)
        {
            // One part of the compound input (a Parts button, then Listen in the list).
            int part = _listenPart;
            StopListening(null);
            SetCompoundPart(part, source);
            if (note.Length > 0) SetStatus(_status.Text + note);
            return;
        }
        Change("Assign input", binding, ActionBinding.PropertyName.Source, source);
        StopListening($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(source)}{note}");
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        // After a C# reload the plugin replaces this dock here (#172).
        if ((_plugin as EnhancedInputPlugin)?.EnsureBuilt() == true || Stale) return;
        ProcessTools(delta);
    }

    private void SetStatus(string text)
    {
        if (_status != null) _status.Text = text;
    }

    /// <summary>Shows what to press under the mapping's Input row while Listen or Compound waits; null hides it.</summary>
    private void ShowInputHint(string text)
    {
        if (_inputHint == null) return;
        _inputHint.Text = text ?? string.Empty;
        _inputHint.Visible = text != null;
    }
}

/// <summary>
/// Which files the dock's <i>Import InputMap</i> writes, decided before it writes one. An action's identity is its Godot
/// name, kept exactly as it is (<see cref="EnhancedInputAction.Name"/>); its file name is only where it is kept.
/// <para>
/// <b>File names.</b> An action's file names are <c>&lt;base&gt;.tres</c>, <c>&lt;base&gt;_2.tres</c>,
/// <c>&lt;base&gt;_3.tres</c>…, where the base is the action's name with every character other than a letter, a digit,
/// <c>_</c> or <c>-</c> turned into <c>_</c>, cut to <see cref="MaxBaseBytes"/> bytes of UTF-8, <c>action</c> when empty,
/// and with <c>_</c> added to a name Windows reserves for a device (<c>CON</c>, <c>NUL</c>, <c>COM1</c>…). Two names are
/// one file when they differ only by case (compared after Unicode normalization to form C): Windows and macOS keep them
/// as one file and a project moves between systems, so the plan is the same on every file system.
/// </para>
/// <para>
/// <b>Reuse.</b> A file among an action's names (under any case) that loads as an <see cref="EnhancedInputAction"/> whose
/// name is exactly the Godot action's is that action, from an earlier import: it is used as it is, so what the user
/// changed in it stays. An action found in more than one such file is an ambiguity the import does not decide: nothing
/// is written, and each file is named.
/// </para>
/// <para>
/// <b>New files.</b> Every other action gets its first name that nothing in the folder has (a file of any kind, loading
/// or not, or a folder) and that no other action of the import takes. Whatever is at an action's names and is not used is
/// left as it is and reported. Names are given in a fixed order, whatever order the Input Map lists the actions in:
/// first every action that can have its unsuffixed name takes it, then the rest take suffixed names; within each round,
/// actions whose name is already a file name go first, then the rest, each by ordinal name. So <c>move_left</c> gets
/// <c>move_left.tres</c>, an action <c>move_left_2</c> keeps <c>move_left_2.tres</c>, and <c>move left</c> gets
/// <c>move_left_3.tres</c>. The mapping context then gets the first of <c>input_map.tres</c>, <c>input_map_2.tres</c>…
/// that nothing has.
/// </para>
/// </summary>
internal static class InputMapImportFiles
{
    /// <summary>The longest file name base, in UTF-8 bytes: with a suffix and <c>.tres</c>, well inside the 255 every system allows.</summary>
    internal const int MaxBaseBytes = 96;

    /// <summary>
    /// What is at a path: a folder, or a file and the resource it loads as (null when it does not load).
    /// <paramref name="Unidentified"/>: the file is in Godot's cache but loaded as nothing, so what it holds is not known
    /// (see <see cref="At(string, Reader)"/>); the import then writes nothing.
    /// </summary>
    internal readonly record struct Found(bool IsFolder, Resource Resource, bool Unidentified = false);

    /// <summary>How <see cref="At(string, Reader)"/> reads a file, and whether Godot's cache holds a resource for the path.</summary>
    internal sealed record Reader(Func<string, Resource> Load, Func<string, bool> Cached)
    {
        /// <summary>The editor's own: <see cref="ResourceLoader.Load"/> and <see cref="ResourceLoader.HasCached"/>.</summary>
        internal static readonly Reader Editor = new(path => ResourceLoader.Load(path), ResourceLoader.HasCached);
    }

    /// <summary>The files of one import, or why it cannot be done.</summary>
    internal sealed class Plan
    {
        /// <summary>Each action's file name, in the order of the actions (null for an ambiguous action).</summary>
        internal List<string> Files { get; } = new();

        /// <summary>Each action's existing action to use as it is, or null when its file is to be created.</summary>
        internal List<EnhancedInputAction> Reused { get; } = new();

        /// <summary>The mapping context's file name: one that is not in the folder and that no action uses.</summary>
        internal string ContextFile { get; set; }

        /// <summary>The actions given a file other than their first name, with that file, in the order names were given.</summary>
        internal List<(string Action, string File)> Resolved { get; } = new();

        /// <summary>What is at the names passed over, kept as it is (file name and what it holds), by ordinal name.</summary>
        internal List<string> Preserved { get; } = new();

        /// <summary>Each action found in more than one file, with the files; the import writes nothing while there is one.</summary>
        internal List<string> Ambiguities { get; } = new();

        /// <summary>The files the plan looked at that are cached but loaded as nothing, by ordinal name; the import writes nothing while there is one.</summary>
        internal List<string> Unidentified { get; } = new();
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>The base of the file names (without suffix or <c>.tres</c>) of a Godot action of that name.</summary>
    internal static string FileNameFor(string name)
    {
        var chars = (name ?? string.Empty).ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';   // surrogates too: no pair is split
        var text = new System.Text.StringBuilder(chars.Length);
        int bytes = 0;
        foreach (var c in chars)
        {
            bytes += System.Text.Encoding.UTF8.GetByteCount(new[] { c });
            if (bytes > MaxBaseBytes) break;
            text.Append(c);
        }
        var fileBase = text.Length == 0 ? "action" : text.ToString();
        return Reserved.Contains(fileBase.ToUpperInvariant()) ? fileBase + "_" : fileBase;
    }

    /// <summary>The <paramref name="n"/>th file name for a base: <c>base.tres</c>, then <c>base_2.tres</c>…</summary>
    internal static string Candidate(string fileBase, int n) => n == 1 ? fileBase + ".tres" : $"{fileBase}_{n}.tres";

    /// <summary>The same for two file names that are one file on Windows or macOS.</summary>
    internal static string Key(string file) => file.Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();

    /// <summary>Whether a file or a folder is at <paramref name="path"/>.</summary>
    internal static bool Exists(string path) => FileAccess.FileExists(path) || DirAccess.DirExistsAbsolute(path);

    /// <summary>What is at <paramref name="path"/>, loaded as the editor would load it; null when nothing is.</summary>
    internal static Found? At(string path) => At(path, Reader.Editor);

    /// <summary>
    /// What is at <paramref name="path"/>, read once with <paramref name="reader"/>; null when nothing is. A file that loads
    /// as nothing while Godot's cache still holds a resource for it is <see cref="Found.Unidentified"/>: in Godot 4.8 that
    /// happens when the resource's C# object was collected and not yet released (a resource-lifetime defect in the
    /// engine), and the file is not read again. The import then stops before writing, so it cannot make a second file
    /// for an action that file holds. That is all it can do: the load that came back as nothing may already have set up
    /// the engine's later crash, which nothing here can undo or prevent. A file that does not load and is not in the
    /// cache (a damaged file) is passed over, as before.
    /// </summary>
    internal static Found? At(string path, Reader reader)
    {
        if (DirAccess.DirExistsAbsolute(path)) return new Found(true, null);
        if (!FileAccess.FileExists(path)) return null;
        var resource = reader.Load(path);
        return new Found(false, resource, Unidentified: resource == null && reader.Cached(path));
    }

    /// <summary>
    /// The files for <paramref name="actions"/> (the Godot action names, in the Input Map's order), given the names in
    /// the folder (<paramref name="entries"/>, files and folders as the file system spells them) and
    /// <paramref name="at"/>, which says what is at a name in the folder. Writes nothing.
    /// </summary>
    internal static Plan Make(IReadOnlyList<string> actions, IReadOnlyCollection<string> entries, Func<string, Found?> at)
    {
        var plan = new Plan();
        var seen = new Dictionary<string, Found?>(StringComparer.Ordinal);
        Found? Look(string name)
        {
            if (seen.TryGetValue(name, out var found)) return found;
            found = seen[name] = at(name);
            if (found is { Unidentified: true }) plan.Unidentified.Add(name);
            return found;
        }
        var onDisk = entries.GroupBy(Key).ToDictionary(g => g.Key, g => g.Order(StringComparer.Ordinal).ToList());
        var bases = actions.Select(FileNameFor).ToList();
        foreach (var _ in actions)
        {
            plan.Files.Add(null);
            plan.Reused.Add(null);
        }

        // Reuse: the files among an action's names that hold exactly that action.
        var used = new HashSet<string>(StringComparer.Ordinal);
        var ambiguous = new List<(string Action, List<string> Files)>();
        for (int i = 0; i < actions.Count; i++)
        {
            var family = Key(bases[i]);
            var matches = entries.Where(e => InFamily(Key(e), family))
                .Where(e => Look(e) is { IsFolder: false, Resource: EnhancedInputAction a } && a.Name == actions[i])
                .Order(StringComparer.Ordinal).ToList();
            if (matches.Count > 1) ambiguous.Add((actions[i], matches));
            else if (matches.Count == 1)
            {
                plan.Files[i] = matches[0];
                plan.Reused[i] = (EnhancedInputAction)Look(matches[0])!.Value.Resource;
                used.Add(matches[0]);
            }
        }
        foreach (var (action, files) in ambiguous.OrderBy(a => a.Action, StringComparer.Ordinal))
            plan.Ambiguities.Add($"the action \"{action}\" is in {Listed(files)}");

        // New files: in a fixed order, each action's first name that nothing has.
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var passed = new SortedSet<string>(StringComparer.Ordinal);
        bool Free(string file)
        {
            var key = Key(file);
            if (taken.Contains(key)) return false;
            if (onDisk.TryGetValue(key, out var there))
            {
                foreach (var e in there) passed.Add(e);
                return false;
            }
            if (Look(file) != null)   // not in the listing, but there
            {
                passed.Add(file);
                return false;
            }
            return true;
        }
        var order = Enumerable.Range(0, actions.Count)
            .Where(i => plan.Reused[i] == null && !ambiguous.Any(a => a.Action == actions[i]))
            .OrderBy(i => bases[i] == actions[i] ? 0 : 1).ThenBy(i => actions[i], StringComparer.Ordinal).ToList();
        // First every action that can have its own first name takes it, so that an action named move_left_2 is not
        // pushed aside by move_left's second name; then the rest take suffixed names, in the same order.
        foreach (var i in order)
            if (Free(Candidate(bases[i], 1)))
            {
                plan.Files[i] = Candidate(bases[i], 1);
                taken.Add(Key(plan.Files[i]));
            }
        foreach (var i in order.Where(i => plan.Files[i] == null))
        {
            int n = 2;
            while (!Free(Candidate(bases[i], n))) n++;
            plan.Files[i] = Candidate(bases[i], n);
            taken.Add(Key(plan.Files[i]));
            plan.Resolved.Add((actions[i], plan.Files[i]));
        }
        // Kept as they are: whatever is at an action's names (or was passed over) and is not used.
        foreach (var family in bases.Select(Key).Distinct())
            foreach (var e in entries.Where(e => InFamily(Key(e), family))) passed.Add(e);
        foreach (var e in passed)
            if (!used.Contains(e)) plan.Preserved.Add($"{e} ({Holds(Look(e))})");

        int c = 1;
        while (!FreeForContext(Candidate("input_map", c))) c++;
        plan.ContextFile = Candidate("input_map", c);
        plan.Unidentified.Sort(StringComparer.Ordinal);
        return plan;

        bool FreeForContext(string file) => !taken.Contains(Key(file)) && !onDisk.ContainsKey(Key(file)) && Look(file) == null;
    }

    // A file name key that is the family's base, or the base with a suffix the import gives (_2, _3…).
    private static bool InFamily(string key, string family)
    {
        const string Extension = ".TRES";
        if (!key.EndsWith(Extension, StringComparison.Ordinal) || !key.StartsWith(family, StringComparison.Ordinal)) return false;
        var rest = key.AsSpan(family.Length, key.Length - family.Length - Extension.Length);
        if (rest.IsEmpty) return true;
        if (rest.Length < 2 || rest[0] != '_' || rest[1] == '0') return false;
        foreach (var ch in rest[1..]) if (ch is < '0' or > '9') return false;
        return int.TryParse(rest[1..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 2;
    }

    // "a", "a and b", "a, b and c".
    private static string Listed(List<string> items)
        => items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    private static string Holds(Found? found) => found switch
    {
        null => "could not be read",
        { IsFolder: true } => "a folder",
        { Resource: null } => "does not load as a resource",
        { Resource: EnhancedInputAction other } => $"holds the action \"{other.Name}\"",
        { Resource: var resource } => $"holds a {TypeName(resource)}",
    };

    private static string TypeName(Resource resource) => resource.GetType() == typeof(Resource) ? resource.GetClass() : resource.GetType().Name;
}
#endif
