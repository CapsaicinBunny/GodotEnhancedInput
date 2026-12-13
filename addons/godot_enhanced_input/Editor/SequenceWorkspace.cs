#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The <b>Graph</b> workspace. Pick an action on the left: its whole processing shows as a graph (each mapping's input,
/// modifiers and triggers, then the action's own, then the output), edited in the panel on the right. A macro mapping
/// opens into its steps: a sequence as a graph (steps as nodes, what follows what as connections, alternatives as
/// several connections out of one step), the selected step's settings on the right. Steps are added from the searchable list (the toolbar, a right-click, or
/// dragging a connection into empty space). <b>Record</b> turns a performed combination into steps; <b>Test</b> runs
/// the macro on live input and lights the steps it waits for. Every edit is undoable and saves the context.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class SequenceWorkspace : VBoxContainer
{
    // What is open: the context file, the mapping and the trigger in it (kept as plain values, which survive reloads).
    private string _path = string.Empty;
    private int _binding = -1, _trigger = -1, _selectedId = -1;

    private ItemList _list;
    private GraphEdit _graph;
    private VBoxContainer _form;
    private Label _status, _title;
    private Button _record, _test, _back, _addStep, _layOut;
    private MenuButton _addMapping;
    private TypeListPicker _picker;

    // Test and record.
    private InputPlayer _testPlayer;
    private SequenceRun _testRun;
    private InputSequence _observed;
    private int _completions;
    private bool _recording;
    private readonly List<RecordedPress> _presses = new();
    private ulong _recordStartUs;
    private readonly Dictionary<(int Device, JoyStickSide Side), Vector2> _sticks = new();
    private readonly Dictionary<(int Device, JoyStickSide Side), Vector2> _stickDirections = new();

    private ISequenceHost Host
    {
        get
        {
            for (Node node = GetParent(); node != null; node = node.GetParent())
                if (node is ISequenceHost host) return host;
            return null;
        }
    }

    private DockUi Ui => Host?.SequenceUi ?? new DockUi(EditorInterface.Singleton.GetEditorTheme());

    /// <inheritdoc/>
    public override void _Ready()
    {
        if (GetChildCount() > 0) { Recover(); return; }
        Build();
    }

    // ------------------------------------------------------------------
    //  Layout
    // ------------------------------------------------------------------

    private void Build()
    {
        var ui = Ui;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        // Left: the macros.
        var left = ui.Column(6);
        left.AddChild(ui.Subheading("Actions"));
        _list = new ItemList { Name = "SeqList", SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, ui.Px(160)) };
        _list.ItemSelected += index => { if (index >= 0 && index < _actionEntries.Count) ShowAction(_actionEntries[(int)index]); };
        left.AddChild(_list);
        var newMacro = new MenuButton { Name = "SeqNew", Text = "New macro…", Flat = false, TooltipText = "Make a macro for an action: a mapping with no input that fires when the sequence is performed." };
        newMacro.AboutToPopup += () => FillNewMacroMenu(newMacro.GetPopup());
        newMacro.GetPopup().IdPressed += id => NewMacro((int)id);
        left.AddChild(newMacro);
        left.AddChild(ui.MutedLabel("An action's graph: its mappings, modifiers and triggers. A macro is a mapping with no input whose steps fire the action.", small: true, wrap: true));

        // Middle: the graph.
        var center = ui.Column(6);
        var (bar, row) = ui.Toolbar();
        _back = ui.Button("Back", BackToAction, "Back", "Back to the action's graph");
        _back.Name = "SeqBack";
        row.AddChild(_back);
        _title = new Label { Name = "SeqTitle", Text = "Pick an action", ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(_title);
        _addMapping = new MenuButton { Name = "SeqAddMapping", Text = "Add mapping…", Flat = false, TooltipText = "Map this action in a context (then set its input on the right)." };
        _addMapping.AboutToPopup += () => FillAddMappingMenu(_addMapping.GetPopup());
        _addMapping.GetPopup().IndexPressed += index => AddMapping(_addMapping.GetPopup().GetItemMetadata((int)index).AsString());
        row.AddChild(_addMapping);
        AddChangedOnlyToggle(row);
        _addStep = ui.Button("Add step…", () => OpenStepList(_addStep, null, -1), "Add", "Add a step: a press, a chord, a stick motion, a wait, a condition or an event.");
        _addStep.Name = "SeqAdd";
        row.AddChild(_addStep);
        _record = ui.Button("Record", ToggleRecord, "Record", "Perform the combination: presses and stick directions become steps, with windows around your timing.");
        _record.Name = "SeqRecord";
        row.AddChild(_record);
        _test = ui.Button("Test", ToggleTest, "Play", "Perform the macro: the steps it waits for light up, and you see when it fires or why it broke.");
        _test.Name = "SeqTest";
        row.AddChild(_test);
        _layOut = ui.Button("Lay out", LayOut, "GridLayout", "Place the blocks so none overlaps, then fit the view.");
        _layOut.Name = "SeqLayOut";
        row.AddChild(_layOut);
        center.AddChild(bar);
        _graph = new ActionGraphEdit
        {
            Name = "SeqGraph", SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            RightDisconnects = true, ShowArrangeButton = false, MinimapEnabled = false,
        };
        _graph.ConnectionRequest += (a, b, c, d) => { if (_mode == SequenceMode) OnConnect(a, b, c, d); else _status.Text = "The order is set on the right (Earlier, Later): connections here follow it."; };
        _graph.DisconnectionRequest += (a, b, c, d) => { if (_mode == SequenceMode) OnDisconnect(a, b, c, d); };
        _graph.DeleteNodesRequest += names => { if (_mode == SequenceMode) OnDelete(names); else OnActionDelete(names); };
        _graph.NodeSelected += node => { if (_mode == SequenceMode) Select(IdOf(node.Name)); else SelectItem(node.Name); };
        _graph.NodeDeselected += _ => { };
        _graph.EndNodeMove += () => { if (_mode == SequenceMode) OnMoved(); };
        _graph.ConnectionToEmpty += (from, port, at) =>
        {
            if (_mode == ActionMode) return;
            if (Sequence?.Find(IdOf(from)) is ModifierNode modifier) { OpenModifierList(_graph.GetScreenPosition() + at, -1, feedFrom: modifier.Id); return; }
            OpenStepList(null, _graph.GetScreenPosition() + at, IdOf(from));
        };
        _graph.PopupRequest += at => { if (_mode == SequenceMode) OpenStepList(null, _graph.GetScreenPosition() + at, -1); };
        _graph.ConnectionFromEmpty += (to, port, at) =>
        {
            if (_mode == ActionMode) return;
            // From a value port (a step's, or a modifier's input): a modifier that feeds it. From a flow input: nothing.
            if (Sequence?.Find(IdOf(to)) is { } node && (node is ModifierNode || (node.TakesValue && port == ValueInPort(node))))
                OpenModifierList(_graph.GetScreenPosition() + at, node.Id);
        };
        center.AddChild(_graph);
        UseSharpText();
        _status = new Label { Name = "SeqStatus", ClipText = true };
        center.AddChild(_status);

        // Right: the selected step, or the sequence.
        var (scroll, body) = ui.ScrollPane();
        _form = body;
        _form.Name = "SeqForm";

        AddChild(ui.ThreePane(left, center, scroll, "sequences", leftWidth: 220, rightWidth: 320));
        Refresh();
    }

    // After the editor reloads the C# assembly: find the controls again by name.
    private void Recover()
    {
        _list = FindChild("SeqList", true, false) as ItemList;
        _graph = FindChild("SeqGraph", true, false) as GraphEdit;
        _form = FindChild("SeqForm", true, false) as VBoxContainer;
        _status = FindChild("SeqStatus", true, false) as Label;
        _title = FindChild("SeqTitle", true, false) as Label;
        _record = FindChild("SeqRecord", true, false) as Button;
        _test = FindChild("SeqTest", true, false) as Button;
        _back = FindChild("SeqBack", true, false) as Button;
        _addStep = FindChild("SeqAdd", true, false) as Button;
        _layOut = FindChild("SeqLayOut", true, false) as Button;
        _addMapping = FindChild("SeqAddMapping", true, false) as MenuButton;
        if (ChangedOnlyToggle == null && _addMapping?.GetParent() is Control row) AddChangedOnlyToggle(row);
        UseSharpText();
    }

    // The graph zooms by scaling its nodes, which stretches text drawn at its normal size (blurry when zoomed in).
    // A distance-field copy of the editor's font draws sharp at any zoom; it is the graph's theme (kept on the node).
    private void UseSharpText()
    {
        if (_graph == null || _graph.Theme != null) return;
        var font = EditorInterface.Singleton?.GetEditorTheme()?.DefaultFont ?? GetThemeDefaultFont();
        if (SharpFont(font) is { } sharp) _graph.Theme = new Theme { DefaultFont = sharp };
    }

    private static Font SharpFont(Font font)
    {
        switch (font)
        {
            case FontFile file:
            {
                var copy = (FontFile)file.Duplicate();
                copy.MultichannelSignedDistanceField = true;
                copy.MsdfPixelRange = 8;
                copy.MsdfSize = 48;
                return copy;
            }
            case FontVariation variation when SharpFont(variation.BaseFont) is { } sharpBase:
            {
                var copy = (FontVariation)variation.Duplicate();
                copy.BaseFont = sharpBase;
                return copy;
            }
            default:
                return null;
        }
    }

    // "Changed only": while a layout is edited, the graph shows only the bindings it changes. Found by name (no field).
    private CheckButton ChangedOnlyToggle => FindChild("SeqChangedOnly", true, false) as CheckButton;

    private bool ChangedOnly => Host?.EditingLayout != null && ChangedOnlyToggle?.ButtonPressed == true;

    private void AddChangedOnlyToggle(Control row)
    {
        var toggle = new CheckButton
        {
            Name = "SeqChangedOnly", Text = "Changed only", FocusMode = FocusModeEnum.None, Visible = false,
            TooltipText = "Show only the bindings the editing layout changes: overridden, disabled, or added by a layout.",
        };
        toggle.Toggled += _ => Refresh();
        row.AddChild(toggle);
        if (_addMapping != null && _addMapping.GetParent() == row) row.MoveChild(toggle, _addMapping.GetIndex());
    }

    private void UpdateToolbar()
    {
        bool steps = _mode == SequenceMode;
        if (_back != null) { _back.Visible = steps; _back.Text = $"◂ {CurrentAction?.GetDisplayName() ?? "Back"}"; }
        if (_addMapping != null) _addMapping.Visible = !steps;
        if (ChangedOnlyToggle is { } changedOnly) changedOnly.Visible = !steps && Host?.EditingLayout != null;
        if (_addStep != null) _addStep.Visible = steps;
        if (_record != null) _record.Visible = steps;
        if (_test != null) _test.Visible = steps;
        if (_layOut != null)
        {
            _layOut.Visible = true;   // the action's graph and a macro's steps alike
            _layOut.TooltipText = steps
                ? "Place the steps left to right by their order, then fit the view."
                : "Put the blocks back in place — the bindings in a row under the action, none overlapping — then fit the view.";
        }
    }

    private void BackToAction()
    {
        var action = Binding?.Action ?? CurrentAction;
        if (action != null) ShowAction(action, Trigger);
    }

    // ------------------------------------------------------------------
    //  What is open
    // ------------------------------------------------------------------

    private EnhancedInputMappingContext Context
        => Host?.SequenceContexts().FirstOrDefault(c => c.Path == _path).Context;

    // The layout the open macro belongs to (null: the base), kept as an id in the node's metadata: the macro was
    // opened in it, and its edits are saved into that layout's config.
    private const string MacroLayoutMeta = "macro_layout";

    private InputBindingLayout MacroLayout
    {
        get
        {
            string id = HasMeta(MacroLayoutMeta) ? GetMeta(MacroLayoutMeta).AsString() : string.Empty;
            return string.IsNullOrEmpty(id) ? null : Host?.SequenceLayouts().FirstOrDefault(l => l.Id == id);
        }
    }

    private ActionBinding Binding
    {
        get
        {
            if (Context is not { } context) return null;
            if (_binding >= 0) return _binding < context.Bindings.Count ? context.Bindings[_binding] : null;
            // A binding the layout added: -100 - its place among the layout's bindings.
            var added = MacroLayout?.AddedBindings(context);
            int at = -100 - _binding;
            return added != null && at >= 0 && at < added.Count ? added[at] : null;
        }
    }

    // The macro's trigger: in a layout, among the binding's triggers as the layout has them (its own copies).
    private SequenceTrigger Trigger
    {
        get
        {
            if (Binding is not { } binding) return null;
            var triggers = MacroLayout is { } layout && Context is { } context ? layout.Resolve(context, binding).Triggers : binding.Triggers;
            return _trigger >= 0 && _trigger < triggers.Count ? triggers[_trigger] as SequenceTrigger : null;
        }
    }

    // One undoable edit of the open macro, saved where it lives: the layout's config, or the mapping context.
    private void EditMacro(string label, Action<EditorUndoRedoManager> fill)
    {
        if (MacroLayout != null) Host?.EditLayout(label, fill);
        else Host?.EditContext(_path, label, fill);
    }

    private InputSequence Sequence => Trigger?.Sequence;

    /// <summary>Opens a mapping's Sequence trigger (made with a new sequence when it has none).</summary>
    public void Open(string path, int binding, int trigger)
    {
        StopTest();
        StopRecord(apply: false);
        _path = path;
        _binding = binding;
        _trigger = trigger;
        _selectedId = -1;
        _mode = SequenceMode;
        SetMeta(MacroLayoutMeta, Host?.EditingLayout?.Id ?? string.Empty);
        if (Binding?.Action is { } owner) _actionName = string.IsNullOrEmpty(owner.Name) ? owner.Id : owner.Name;
        if (Trigger is { Sequence: null } empty)
            EditMacro("New sequence", u =>
            {
                u.SetProperty(empty, SequenceTrigger.PropertyName.Sequence, InputSequence.Chain(), default(Variant));
            });
        Refresh();
    }

    /// <summary>Builds the list, the graph and the form again (after any change, undo and redo included).</summary>
    public void Refresh()
    {
        if (_list == null) return;
        if (_mode == SequenceMode && Sequence == null) _mode = ActionMode;   // the macro is gone (undo, removed)
        // Another layout picked: the open macro is the previous layout's; back to the action's graph.
        if (_mode == SequenceMode && (Host?.EditingLayout?.Id ?? string.Empty) != (HasMeta(MacroLayoutMeta) ? GetMeta(MacroLayoutMeta).AsString() : string.Empty))
            _mode = ActionMode;
        FillActionList();
        UpdateToolbar();
        BuildGraph();
        if (_mode == ActionMode) BuildActionForm();
        else BuildForm();
    }

    private void FillNewMacroMenu(PopupMenu menu)
    {
        menu.Clear();
        var actions = Host?.SequenceActions() ?? Array.Empty<EnhancedInputAction>();
        if (TargetContextPath() == null) { menu.AddItem("Open a mapping context first", 0); menu.SetItemDisabled(0, true); return; }
        for (int i = 0; i < actions.Count; i++) menu.AddItem(actions[i].GetDisplayName(), i);
    }

    private string TargetContextPath()
    {
        var host = Host;
        if (host == null) return null;
        if (!string.IsNullOrEmpty(host.SelectedContextPath)) return host.SelectedContextPath;
        return host.SequenceContexts().Select(c => c.Path).FirstOrDefault();
    }

    /// <summary>Makes a macro for an action in the selected context and opens it.</summary>
    public void NewMacro(EnhancedInputAction action, string path = null)
    {
        var host = Host;
        path ??= TargetContextPath();
        var context = host?.SequenceContexts().FirstOrDefault(c => c.Path == path).Context;
        if (action == null || context == null) return;
        var binding = ActionBinding.Create(action, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain() });
        if (host.EditingLayout != null)
        {
            host.AddInLayout(path, binding);   // in a layout: a binding of the layout only
            ShowAction(action, binding);
            return;
        }
        var bindings = new Godot.Collections.Array<ActionBinding>(context.Bindings) { binding };
        host.EditContext(path, $"New macro for {action.GetDisplayName()}", u =>
        {
            u.SetProperty(context, EnhancedInputMappingContext.PropertyName.Bindings, bindings, context.Bindings);
        });
        ShowAction(action, binding);   // its node in the action's graph: + Step adds its steps
    }

    private void NewMacro(int index)
    {
        var actions = Host?.SequenceActions();
        if (actions != null && index >= 0 && index < actions.Count) NewMacro(actions[index]);
    }

    // ------------------------------------------------------------------
    //  The graph
    // ------------------------------------------------------------------

    private static string NodeName(int id) => $"n{id}";

    private static int IdOf(StringName name) => int.TryParse(name.ToString().TrimStart('n'), out int id) ? id : -1;

    private Color ColourOf(SequenceNode node)
    {
        var ui = Ui;
        return node switch
        {
            StartNode => ui.Muted,
            EndNode => ui.Trigger,
            EventNode => ui.Trigger,
            WaitNode => ui.Muted,
            ConditionNode => ui.Condition,
            TriggerNode => ui.Trigger,
            ModifierNode => ui.Modifier,
            _ => ui.Accent,
        };
    }

    private void BuildGraph()
    {
        if (_graph == null) return;
        _graph.ClearConnections();
        foreach (var child in _graph.GetChildren())
            if (child is GraphElement)
            {
                _graph.RemoveChild(child);
                child.QueueFree();
            }
        if (_graph is ActionGraphEdit wires) wires.VerticalWires = _mode == ActionMode;
        if (_mode == ActionMode)
        {
            BuildActionGraph();
            return;
        }
        var sequence = Sequence;
        _title.Text = sequence == null ? "No macro open" : $"Macro steps  ·  {Binding?.Action?.GetDisplayName() ?? "(no action)"}  ·  {Context?.Name}"
            + (MacroLayout is { } inLayout ? $"  ·  {inLayout.Name}'s own copy" : string.Empty);
        if (sequence == null)
        {
            _status.Text = "Pick a macro on the left, or make one with New macro….";
            return;
        }
        var ui = Ui;
        foreach (var node in sequence.Nodes)
        {
            if (node == null) continue;
            var colour = ColourOf(node);
            var graphNode = new GraphNode
            {
                Name = NodeName(node.Id), Title = TitleOf(node, suffix: false), PositionOffset = node.GraphPosition,
                TooltipText = node switch
                {
                    TriggerNode { Triggers: [{ } trigger, ..] } => StackEntryInfo.SummaryOf(trigger.GetType()),
                    ModifierNode { Modifier: { } modifier } => StackEntryInfo.SummaryOf(modifier.GetType()),
                    _ => StackEntryInfo.SummaryOf(node.GetType()),
                },
            };
            // The action graph's node style: dark body, outlined in the step's colour, a badge saying what it is.
            StyleNode(graphNode, colour, badge: BadgeOf(node));
            graphNode.AddThemeConstantOverride("separation", 6);
            graphNode.AddChild(InfoRow(node.Describe(), colour));
            if (node.HasWindow && (node.MinSeconds > 0f || node.MaxSeconds > 0f))
                graphNode.AddChild(InfoRow(node.MaxSeconds > 0f ? "within" : "after", ui.Muted, node.MaxSeconds > 0f ? $"{Fmt.Num(node.MinSeconds, Fmt.Brief2)}–{Fmt.Num(node.MaxSeconds, Fmt.Brief2)} s" : $"{Fmt.Num(node.MinSeconds, Fmt.Brief2)} s", faint: true));
            if (node.Only != null) graphNode.AddChild(InfoRow("only if", ui.Condition, node.Only.Describe(), faint: true));
            if (node is ModifierNode)
                graphNode.SetSlot(0, true, ValuePort, ui.Modifier, true, ValuePort, ui.Modifier);   // value in, value out
            else
            {
                graphNode.SetSlot(0, node is not StartNode, FlowPort, colour, node is not EndNode, FlowPort, colour);
                if (node.TakesValue)
                {
                    // The value port: modifier nodes wire in here.
                    var value = InfoRow("value", ui.Modifier, "◂ modifiers", faint: true);
                    value.TooltipText = "Wire modifier nodes in here: they change what this step reads.";
                    graphNode.AddChild(value);
                    graphNode.SetSlot(graphNode.GetChildCount() - 1, true, ValuePort, ui.Modifier, false, ValuePort, ui.Modifier);
                }
            }
            _graph.AddChild(graphNode);
            if (node.Id == _selectedId) graphNode.Selected = true;
        }
        foreach (var link in sequence.Links)
            if (link != null && sequence.Find(link.From) is { IsStep: true } && sequence.Find(link.To) is { IsStep: true })
                _graph.ConnectNode(NodeName(link.From), 0, NodeName(link.To), 0);
        foreach (var link in sequence.ValueLinks)
            if (link != null && sequence.Find(link.From) is ModifierNode && sequence.Find(link.To) is { } into)
                _graph.ConnectNode(NodeName(link.From), 0, NodeName(link.To), into is ModifierNode ? 0 : ValueInPort(into));
        if (!_recording && _testPlayer == null)
            _status.Text = "Right-click or drag a connection into empty space to add a step. Several connections out of a step: the first done wins.";
    }

    private static string InspectorName(Type type) => EnhancedInputInspector.FriendlyName(type);

    private const int FlowPort = 0, ValuePort = 1;   // port types: what follows what, and values

    // The value input's port index on a step: after the flow input (the start has none, but takes no value either).
    private static int ValueInPort(SequenceNode step) => step is StartNode ? 0 : 1;

    private static string TitleOf(SequenceNode node, bool suffix = true) => node switch
    {
        TriggerNode { Triggers: [{ } trigger, ..] } => suffix ? $"{InspectorName(trigger.GetType())} (trigger)" : InspectorName(trigger.GetType()),
        ModifierNode { Modifier: { } modifier } => suffix ? $"{InspectorName(modifier.GetType())} (modifier)" : InspectorName(modifier.GetType()),
        _ => InspectorName(node.GetType()),
    };

    // What a macro node is, for its badge.
    private static string BadgeOf(SequenceNode node) => node switch
    {
        StartNode => "start",
        EndNode => "end",
        TriggerNode => "trigger",
        ModifierNode => "modifier",
        EventNode => "event",
        WaitNode => "wait",
        ConditionNode => "condition",
        _ => "step",
    };

    // What the Add list offers: the steps, every trigger (as a trigger step) and every modifier (as a modifier node).
    private static List<Type> AddableTypes(bool modifiersOnly)
    {
        var types = new List<Type>();
        if (!modifiersOnly)
        {
            types.AddRange(EnhancedInputInspector.ConcreteTypes(typeof(SequenceNode)).Where(t => t != typeof(StartNode) && t != typeof(TriggerNode) && t != typeof(ModifierNode)));
            types.AddRange(StepTriggerTypes);
        }
        types.AddRange(BindingEditing.ModifierTypes);
        return types;
    }

    // The triggers a step can wait for: every trigger but a sequence (a macro holds no macro).
    private static IEnumerable<Type> StepTriggerTypes => BindingEditing.TriggerTypes.Where(t => t != typeof(SequenceTrigger));

    // The step a picked type adds: a trigger becomes a trigger step, any other type is a step itself.
    private static SequenceNode NewStep(Type type) => typeof(InputTrigger).IsAssignableFrom(type)
        ? new TriggerNode { Triggers = { (InputTrigger)Activator.CreateInstance(type) } }
        : (SequenceNode)Activator.CreateInstance(type);

    private static string AddCategoryOf(Type type)
    {
        if (typeof(InputTrigger).IsAssignableFrom(type)) return "Triggers: " + StackEntryInfo.CategoryOf(type);
        if (typeof(InputModifier).IsAssignableFrom(type)) return "Modifiers: " + StackEntryInfo.CategoryOf(type);
        return StackEntryInfo.CategoryOf(type);
    }

    private static List<string> AddCategories(bool modifiersOnly)
    {
        var categories = new List<string>();
        if (!modifiersOnly)
        {
            categories.AddRange(StackEntryInfo.SequenceNodeCategories);
            categories.AddRange(StackEntryInfo.TriggerCategories.Select(c => "Triggers: " + c));
        }
        categories.AddRange(StackEntryInfo.ModifierCategories.Select(c => "Modifiers: " + c));
        return categories;
    }

    private TypeListPicker Picker
    {
        get
        {
            if (_picker == null || !IsInstanceValid(_picker))
            {
                _picker = new TypeListPicker(Ui);
                AddChild(_picker);
            }
            return _picker;
        }
    }

    private void OpenStepList(Control anchor, Vector2? screen, int linkFrom)
    {
        var sequence = Sequence;
        if (sequence == null) { Host?.SequenceStatus("Open a macro first."); return; }
        // Where the new node goes: at the click, or right of the step it is linked from.
        Vector2 place = screen.HasValue
            ? GraphPoint(screen.Value)
            : (linkFrom >= 0 && sequence.Find(linkFrom) is { } from ? from.GraphPosition + new Vector2(240, 0) : (_graph.ScrollOffset + _graph.Size / 2) / _graph.Zoom);
        void Picked(Type type)
        {
            if (typeof(InputModifier).IsAssignableFrom(type))
            {
                // A modifier feeds the selected step's value (or stands alone until wired).
                var step = sequence.Find(linkFrom >= 0 ? linkFrom : _selectedId);
                AddModifier((InputModifier)Activator.CreateInstance(type), place, step is { TakesValue: true } ? step.Id : -1, -1);
                return;
            }
            AddStep(NewStep(type), place, linkFrom);
        }
        const string title = "Add a step (what the player does next, a wait, a condition, an event), a trigger as a step, or a modifier for the selected step's value.";
        var types = AddableTypes(false);
        var categories = AddCategories(false);
        OpenAddList(screen, anchor ?? _graph, title, types, categories, Picked);
    }

    // Opens the Add list at a point on the screen when there is one (a right-click, a connection dropped in empty
    // space), else under `anchor`.
    private void OpenAddList(Vector2? screen, Control anchor, string title, IReadOnlyList<Type> types, IReadOnlyList<string> categories, Action<Type> picked)
    {
        if (screen.HasValue) Picker.OpenAt(screen.Value, GetWindow(), title, types, categories, Ui.Accent, picked, AddCategoryOf);
        else Picker.Open(anchor, title, types, categories, Ui.Accent, picked, AddCategoryOf);
    }

    // A modifier for a value port: wired into the step (or modifier) at `into`, or fed by the modifier `feedFrom`.
    private void OpenModifierList(Vector2 screen, int into, int feedFrom = -1)
    {
        if (Sequence == null) return;
        var at = GraphPoint(screen);
        Picker.OpenAt(screen, GetWindow(), "Add a modifier: it changes the value this step reads.", AddableTypes(true), AddCategories(true), Ui.Modifier,
            type => AddModifier((InputModifier)Activator.CreateInstance(type), at, into, feedFrom), AddCategoryOf);
    }

    private Vector2 GraphPoint(Vector2 screen) => (screen - _graph.GetScreenPosition() + _graph.ScrollOffset) / _graph.Zoom;

    // Adds a modifier node. Wired into a node: it runs last before that node (after the ones already wired there).
    private void AddModifier(InputModifier modifier, Vector2 at, int into, int feedFrom)
    {
        var sequence = Sequence;
        if (sequence == null) return;
        var node = ModifierNode.Of(modifier);
        node.Id = sequence.NextId();
        node.GraphPosition = at;
        _selectedId = node.Id;
        EditShape($"Add {InspectorName(modifier.GetType())}", (nodes, links, values) =>
        {
            nodes.Add(node);
            if (into >= 0)
            {
                for (int i = values.Count - 1; i >= 0; i--)
                    if (values[i] != null && values[i].To == into)
                    {
                        values.Add(SequenceLink.Create(values[i].From, node.Id));   // what fed the node now feeds the new one
                        values.RemoveAt(i);
                    }
                values.Add(SequenceLink.Create(node.Id, into));
            }
            if (feedFrom >= 0)
            {
                for (int i = values.Count - 1; i >= 0; i--)
                    if (values[i] != null && values[i].From == feedFrom)
                    {
                        values.Add(SequenceLink.Create(node.Id, values[i].To));
                        values.RemoveAt(i);
                    }
                values.Add(SequenceLink.Create(feedFrom, node.Id));
            }
        });
    }

    // Structural edits replace the node, link and value-link lists (undo puts the old lists back).
    private void EditShape(string label, Action<Godot.Collections.Array<SequenceNode>, Godot.Collections.Array<SequenceLink>, Godot.Collections.Array<SequenceLink>> change)
    {
        var sequence = Sequence;
        if (sequence == null) return;
        var nodes = new Godot.Collections.Array<SequenceNode>(sequence.Nodes);
        var links = new Godot.Collections.Array<SequenceLink>(sequence.Links);
        var values = new Godot.Collections.Array<SequenceLink>(sequence.ValueLinks);
        change(nodes, links, values);
        EditMacro(label, u => AddSequenceUndo(u, sequence, nodes, links, values));
    }

    /// <summary>
    /// Adds a structural edit of <paramref name="sequence"/> to the undo action being built: do sets its node, link and
    /// value-link lists to <paramref name="nodes"/>, <paramref name="links"/> and <paramref name="values"/>; undo puts
    /// back the lists it holds now. The lists are used as given (the callers pass new ones, never the sequence's own).
    /// </summary>
    private static void AddSequenceUndo(EditorUndoRedoManager u, InputSequence sequence, Godot.Collections.Array<SequenceNode> nodes,
        Godot.Collections.Array<SequenceLink> links, Godot.Collections.Array<SequenceLink> values)
    {
        u.SetProperty(sequence, InputSequence.PropertyName.Nodes, nodes, sequence.Nodes);
        u.SetProperty(sequence, InputSequence.PropertyName.Links, links, sequence.Links);
        u.SetProperty(sequence, InputSequence.PropertyName.ValueLinks, values, sequence.ValueLinks);
    }

    private void EditShape(string label, Action<Godot.Collections.Array<SequenceNode>, Godot.Collections.Array<SequenceLink>> change)
        => EditShape(label, (nodes, links, _) => change(nodes, links));

    private void AddStep(SequenceNode node, Vector2 at, int linkFrom)
    {
        var sequence = Sequence;
        if (sequence == null) return;
        node.Id = sequence.NextId();
        node.GraphPosition = at;
        _selectedId = node.Id;
        EditShape($"Add {InspectorName(node.GetType())}", (nodes, links) =>
        {
            nodes.Add(node);
            if (linkFrom >= 0) links.Add(SequenceLink.Create(linkFrom, node.Id));
        });
    }

    private void OnConnect(StringName from, long fromPort, StringName to, long toPort)
    {
        var sequence = Sequence;
        int a = IdOf(from), b = IdOf(to);
        if (sequence == null || a < 0 || b < 0 || a == b) return;
        if (sequence.Find(a) is ModifierNode)
        {
            // A value wire: one into each port, so it replaces what fed it.
            EditShape("Wire modifier", (_, _, values) =>
            {
                for (int i = values.Count - 1; i >= 0; i--)
                    if (values[i] != null && (values[i].To == b || values[i].From == a)) values.RemoveAt(i);
                values.Add(SequenceLink.Create(a, b));
            });
            return;
        }
        if (sequence.Links.Any(l => l != null && l.From == a && l.To == b)) return;
        EditShape("Connect steps", (_, links) => links.Add(SequenceLink.Create(a, b)));
    }

    private void OnDisconnect(StringName from, long fromPort, StringName to, long toPort)
    {
        int a = IdOf(from), b = IdOf(to);
        bool value = Sequence?.Find(a) is ModifierNode;
        EditShape(value ? "Unwire modifier" : "Disconnect steps", (_, links, values) =>
        {
            var list = value ? values : links;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && list[i].From == a && list[i].To == b) list.RemoveAt(i);
        });
    }

    private void OnDelete(Godot.Collections.Array<StringName> names)
    {
        var ids = names.Select(IdOf).Where(id => id >= 0 && Sequence?.Find(id) is not StartNode).ToHashSet();
        if (ids.Count == 0) return;
        if (ids.Contains(_selectedId)) _selectedId = -1;
        EditShape(ids.Count == 1 ? "Delete node" : "Delete nodes", (nodes, links, values) =>
        {
            for (int i = nodes.Count - 1; i >= 0; i--)
                if (nodes[i] != null && ids.Contains(nodes[i].Id)) nodes.RemoveAt(i);
            for (int i = links.Count - 1; i >= 0; i--)
                if (links[i] != null && (ids.Contains(links[i].From) || ids.Contains(links[i].To))) links.RemoveAt(i);
            for (int i = values.Count - 1; i >= 0; i--)
                if (values[i] != null && (ids.Contains(values[i].From) || ids.Contains(values[i].To))) values.RemoveAt(i);
        });
    }

    private void OnMoved()
    {
        var sequence = Sequence;
        if (sequence == null) return;
        var moved = new List<(SequenceNode Node, Vector2 To)>();
        foreach (var child in _graph.GetChildren())
            if (child is GraphNode graphNode && sequence.Find(IdOf(graphNode.Name)) is { } node && node.GraphPosition != graphNode.PositionOffset)
                moved.Add((node, graphNode.PositionOffset));
        if (moved.Count == 0) return;
        EditMacro("Move steps", u =>
        {
            foreach (var (node, to) in moved)
            {
                u.SetProperty(node, SequenceNode.PropertyName.GraphPosition, to, node.GraphPosition);
            }
        });
    }

    private void LayOut()
    {
        if (_mode == ActionMode)
        {
            LayOutActionGraph();
            return;
        }
        var sequence = Sequence;
        if (sequence == null) return;
        var before = sequence.Nodes.Where(n => n != null).Select(n => (n, n.GraphPosition)).ToList();
        // The nodes' drawn sizes, so none overlaps whatever it shows.
        sequence.LayOut(node => _graph?.GetNodeOrNull<GraphNode>(NodeName(node.Id)) is { } drawn
            ? new Vector2(Math.Max(drawn.Size.X, drawn.GetCombinedMinimumSize().X), Math.Max(drawn.Size.Y, drawn.GetCombinedMinimumSize().Y))
            : Vector2.Zero);
        var after = before.Select(b => b.n.GraphPosition).ToList();
        for (int i = 0; i < before.Count; i++) before[i].n.GraphPosition = before[i].GraphPosition;
        EditMacro("Lay out steps", u =>
        {
            for (int i = 0; i < before.Count; i++)
            {
                u.SetProperty(before[i].n, SequenceNode.PropertyName.GraphPosition, after[i], before[i].GraphPosition);
            }
        });
        Callable.From(FitView).CallDeferred();   // once the moved steps are drawn
    }

    // ------------------------------------------------------------------
    //  The form
    // ------------------------------------------------------------------

    private void Select(int id)
    {
        _selectedId = id;
        BuildForm();
    }

    private FormContext Form => NewForm((target, property, value, label) => EditMacro(label, u =>
    {
        u.SetProperty(target, property, value);
    }));

    // The settings forms' context: the host's actions and contexts, Listen, the type list and the Inspector. `set` makes
    // each change, undoably.
    private FormContext NewForm(Action<GodotObject, StringName, Variant, string> set) => new()
    {
        Ui = Ui,
        Actions = () => Host?.SequenceActions() ?? Array.Empty<EnhancedInputAction>(),
        Contexts = () => Host?.SequenceContexts().Select(c => c.Context).ToList() ?? new List<EnhancedInputMappingContext>(),
        Set = set,
        Listen = Listen,
        OpenTypeList = (anchor, baseType, picked) => EnhancedInputInspector.OpenTypeList(anchor, baseType, EnhancedInputInspector.ConcreteTypes(baseType), picked),
        Inspect = resource => Host?.InspectResource(resource),
        Changed = null,   // saving the context refreshes the workspace
    };

    private void BuildForm()
    {
        if (_form == null) return;
        _form.QueueFreeChildren();
        var ui = Ui;
        var sequence = Sequence;
        if (sequence == null)
        {
            _form.AddChild(ui.MutedLabel("Open a macro to edit its steps.", wrap: true));
            return;
        }
        var node = sequence.Find(_selectedId);
        if (node == null || node is StartNode)
        {
            _form.AddChild(ui.Subheading("Macro"));
            _form.AddChild(ui.MutedLabel("Select a step to edit it. Settings of the whole macro:", small: true, wrap: true));
            _form.AddChild(PropertyForm.Build(sequence, Form));
            _form.AddChild(ui.Button("Open the mapping in the Inspector", () => { if (Binding != null) Host?.InspectResource(Binding); }, "Edit"));
            return;
        }
        _form.AddChild(ui.Subheading(TitleOf(node)));
        var inner = node switch { TriggerNode { Triggers.Count: > 0 } t => (Resource)t.Triggers[0], ModifierNode m => m.Modifier, _ => null };
        string summary = StackEntryInfo.SummaryOf(inner?.GetType() ?? node.GetType());
        if (summary.Length > 0) _form.AddChild(ui.MutedLabel(summary, small: true, wrap: true));
        _form.AddChild(PropertyForm.Build(node, Form, new[] { nameof(ModifierNode.Modifier) }));
        if (node is TriggerNode or ModifierNode)
        {
            // The trigger's or modifier's own settings, then a way to swap it for another kind.
            var kindRow = ui.Row(6);
            kindRow.AddChild(ui.Subheading(inner == null ? (node is TriggerNode ? "No trigger" : "No modifier") : InspectorName(inner.GetType())));
            Button change = null;
            change = ui.Button("Change…", () =>
            {
                bool trigger = node is TriggerNode;
                var types = trigger ? StepTriggerTypes.ToList() : BindingEditing.ModifierTypes.ToList();
                Picker.Open(change, trigger ? "Pick the trigger this step waits for." : "Pick the modifier.", types,
                    trigger ? StackEntryInfo.TriggerCategories : StackEntryInfo.ModifierCategories, trigger ? ui.Trigger : ui.Modifier, type =>
                    {
                        var made = (Resource)Activator.CreateInstance(type);
                        if (trigger) Form.Set(node, TriggerNode.PropertyName.Triggers, new Godot.Collections.Array<InputTrigger> { (InputTrigger)made }, "Change trigger");
                        else Form.Set(node, ModifierNode.PropertyName.Modifier, made, "Change modifier");
                    });
            }, "Reload", "Swap it for another kind");
            kindRow.AddChild(change);
            _form.AddChild(kindRow);
            if (inner != null) _form.AddChild(PropertyForm.Build(inner, Form));
        }
        if (node is not EndNode and not ModifierNode)
        {
            Button next = null;
            next = ui.Button("Add the next step…", () => OpenStepList(next, null, node.Id), "Add", "Add a step after this one (another one makes an alternative).");
            _form.AddChild(next);
        }
    }

    // ------------------------------------------------------------------
    //  Listen, record and test
    // ------------------------------------------------------------------

    private Action<InputSource> _listening;
    private ulong _listenStartMs;

    private void Listen(Action<InputSource> done)
    {
        _listening = done;
        _listenStartMs = Time.GetTicksMsec();
        _status.Text = "Listening… press a key or button, or push a stick (Esc cancels).";
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (_listening != null) { HandleListen(@event); return; }
        if (_recording) { HandleRecord(@event); return; }
        if (_testPlayer != null)
        {
            if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true }) { StopTest(); GetViewport().SetInputAsHandled(); return; }
            if (@event is InputEventKey or InputEventJoypadButton or InputEventJoypadMotion)
            {
                _testPlayer.FeedEvent(@event);
                if (@event is InputEventKey) GetViewport().SetInputAsHandled();   // keep editor shortcuts out of the test
            }
        }
    }

    private void HandleListen(InputEvent @event)
    {
        bool actuated = @event switch
        {
            InputEventKey { Pressed: true, Echo: false } => true,
            InputEventJoypadButton { Pressed: true } => true,
            InputEventJoypadMotion motion => Mathf.Abs(motion.AxisValue) >= 0.5f,
            InputEventMouseButton { Pressed: true } => Time.GetTicksMsec() - _listenStartMs > 300,
            _ => false,
        };
        if (!actuated) return;
        GetViewport().SetInputAsHandled();
        var done = _listening;
        _listening = null;
        if (@event is InputEventKey { Keycode: Key.Escape }) { _status.Text = "Canceled."; done(null); return; }
        // A stick axis means the whole stick (motions read both axes); everything else as it is.
        var source = @event is InputEventJoypadMotion { Axis: JoyAxis.LeftX or JoyAxis.LeftY or JoyAxis.RightX or JoyAxis.RightY } stick
            ? InputSource.ForJoyStick(stick.Axis is JoyAxis.RightX or JoyAxis.RightY ? JoyStickSide.Right : JoyStickSide.Left)
            : InputSource.FromEvent(@event);
        _status.Text = source == null ? "That input can't be used." : $"Captured {InputSourcePath.Format(source)}.";
        done(source);
    }

    private void ToggleRecord()
    {
        if (_recording) { StopRecord(apply: true); return; }
        if (Sequence == null) { Host?.SequenceStatus("Open a macro first."); return; }
        StopTest();
        _recording = true;
        _presses.Clear();
        _sticks.Clear();
        _stickDirections.Clear();
        _recordStartUs = 0;
        _record.Text = "Stop";
        _status.Text = "Recording… perform the combination, then press Stop (Esc cancels). Presses and stick directions become steps.";
    }

    private void HandleRecord(InputEvent @event)
    {
        if (@event is InputEventKey { Keycode: Key.Escape, Pressed: true })
        {
            StopRecord(apply: false);
            GetViewport().SetInputAsHandled();
            return;
        }
        ulong now = Time.GetTicksUsec();
        double At() { if (_recordStartUs == 0) _recordStartUs = now; return (now - _recordStartUs) / 1_000_000.0; }
        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } or InputEventJoypadButton { Pressed: true }:
                if (InputSource.FromEvent(@event) is { } source) _presses.Add(new RecordedPress(source, At()));
                GetViewport().SetInputAsHandled();
                break;
            case InputEventJoypadMotion motion when motion.Axis is JoyAxis.LeftX or JoyAxis.LeftY or JoyAxis.RightX or JoyAxis.RightY:
            {
                var side = motion.Axis is JoyAxis.LeftX or JoyAxis.LeftY ? JoyStickSide.Left : JoyStickSide.Right;
                var key = (motion.Device, side);
                _sticks.TryGetValue(key, out var v);
                v = motion.Axis is JoyAxis.LeftX or JoyAxis.RightX ? new Vector2(motion.AxisValue, v.Y) : new Vector2(v.X, motion.AxisValue);
                _sticks[key] = v;
                if (v.Length() < 0.7f) { _stickDirections.Remove(key); break; }
                // One of eight directions, recorded when it changes.
                var direction = Vector2.Right.Rotated(Mathf.Round(v.Angle() / (Mathf.Pi / 4f)) * (Mathf.Pi / 4f));
                if (_stickDirections.TryGetValue(key, out var last) && last.IsEqualApprox(direction)) break;
                _stickDirections[key] = direction;
                _presses.Add(new RecordedPress(InputSource.ForJoyStick(side), At(), direction));
                break;
            }
        }
        _status.Text = $"Recording… {_presses.Count} step(s). Press Stop when done (Esc cancels).";
    }

    private void StopRecord(bool apply)
    {
        if (!_recording) return;
        _recording = false;
        if (_record != null) _record.Text = "Record";
        if (!apply || _presses.Count == 0)
        {
            if (_status != null) _status.Text = apply ? "Nothing was recorded." : "Recording canceled.";
            return;
        }
        var recorded = SequenceBuilder.FromRecording(_presses.ToList());
        var sequence = Sequence;
        if (sequence == null) return;
        EditMacro("Record sequence", u =>
        {
            u.SetProperty(sequence, InputSequence.PropertyName.Nodes, recorded.Nodes, sequence.Nodes);
            u.SetProperty(sequence, InputSequence.PropertyName.Links, recorded.Links, sequence.Links);
        });
        _status.Text = $"Recorded {_presses.Count} step(s), each within a window around your timing. Undo puts the old steps back.";
    }

    private void ToggleTest()
    {
        if (_testPlayer != null) { StopTest(); return; }
        var sequence = Sequence;
        if (sequence == null || Context == null) { Host?.SequenceStatus("Open a macro first."); return; }
        StopRecord(apply: false);
        _testPlayer = new InputPlayer { AutoSwitchModes = false };
        foreach (var (_, context) in Host.SequenceContexts()) _testPlayer.AddContext(context);
        _observed = sequence;
        _observed.SteppedOnRuntime += OnTestStepped;
        _testPlayer.SequenceEventRaised += e => _status.Text = $"⚡ {e.Name}";
        _completions = 0;
        _test.Text = "Stop test";
        SetProcess(true);
        _status.Text = "Testing… perform the macro (keys and gamepads; Esc stops). The steps it waits for light up.";
    }

    private void StopTest()
    {
        if (_testPlayer == null) return;
        if (_observed != null) _observed.SteppedOnRuntime -= OnTestStepped;
        _observed = null;
        _testPlayer.Free();
        _testPlayer = null;
        _testRun = null;
        if (_test != null) _test.Text = "Test";
        Highlight(null);
        if (_status != null) _status.Text = "Test stopped.";
    }

    private void OnTestStepped(InputPlayer player, SequenceRun run)
    {
        if (player == _testPlayer) _testRun = run;
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_testPlayer == null) return;
        _testPlayer.Tick(delta);
        var run = _testRun;
        if (run == null || _observed == null) return;
        var waiting = new HashSet<int>();
        foreach (int index in run.Frontier)
            if (index < _observed.Nodes.Count && _observed.Nodes[index] != null) waiting.Add(_observed.Nodes[index].Id);
        Highlight(waiting);
        if (run.Completions != _completions)
        {
            _completions = run.Completions;
            _status.Text = $"✓ Fired ({_completions}). Do it again, or press Esc to stop.";
        }
        else if (run.LastBreak != SequenceBreak.None)
        {
            // Shown whether or not a new run began at once (a step out of turn, or a late press, may start one).
            string where = _observed.Find(run.LastBreakNode)?.Describe() ?? "a step";
            _status.Text = run.LastBreak switch
            {
                SequenceBreak.Canceled => "Broke: Cancel When held.",
                SequenceBreak.OutOfTurn => "Broke: a step's action out of turn (Strict Order).",
                _ => $"Broke: too late for {where}.",
            };
            run.LastBreak = SequenceBreak.None;
        }
    }

    private HashSet<int> _lit = new();

    private void Highlight(HashSet<int> ids)
    {
        ids ??= new HashSet<int>();
        if (ids.SetEquals(_lit) || _graph == null) return;
        _lit = ids;
        foreach (var child in _graph.GetChildren())
            if (child is GraphNode graphNode)
                graphNode.SelfModulate = ids.Contains(IdOf(graphNode.Name)) ? new Color(1.6f, 1.6f, 0.8f) : Colors.White;
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        StopTest();
        _listening = null;
    }
}
#endif
