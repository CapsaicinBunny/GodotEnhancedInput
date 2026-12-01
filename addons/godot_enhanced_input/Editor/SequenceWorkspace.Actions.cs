#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The action graph: everything that makes an action's value, as nodes — each mapping's input (keys, sticks, touch,
/// macros…), its modifiers in order and its triggers, then the action with its own modifiers and triggers, then the
/// output. It is drawn from the same resources the Mappings tab edits, after every change on either side, and the
/// selected node is edited in the panel on the right (in place of the Inspector).
/// </summary>
public partial class SequenceWorkspace
{
    private const int ActionMode = 0, SequenceMode = 1;

    // Kept as plain values, which survive the editor reloading the assembly.
    private int _mode = ActionMode;
    private string _actionName = string.Empty;
    private string _selectedKey = string.Empty;

    private Resource _selectAfterBuild;
    private readonly Dictionary<string, GraphItem> _items = new();
    private readonly List<EnhancedInputAction> _actionEntries = new();

    /// <summary>What a node of the action graph stands for.</summary>
    private sealed record GraphItem(string Key, GraphKind Kind, string Path, ActionBinding Binding, int Index, Resource Target, int Stage = -1, int Alt = -1);

    private enum GraphKind { Input, Modifier, Trigger, Action, ActionModifier, ActionTrigger, Output, Step }

    private EnhancedInputAction CurrentAction
        => Host?.SequenceActions().FirstOrDefault(a => a.Name == _actionName || a.Id == _actionName);

    /// <summary>Shows an action's graph, with the node for <paramref name="select"/> (a mapping, modifier or trigger) selected.</summary>
    public void ShowAction(EnhancedInputAction action, Resource select = null)
    {
        if (action == null) return;
        StopTest();
        StopRecord(apply: false);
        _mode = ActionMode;
        _actionName = string.IsNullOrEmpty(action.Name) ? action.Id : action.Name;
        _selectedKey = string.Empty;
        _selectAfterBuild = select;
        Refresh();
    }

    // Every mapping of the action in the shown contexts.
    private List<(string Path, EnhancedInputMappingContext Context, ActionBinding Binding)> MappingsOf(EnhancedInputAction action)
    {
        var list = new List<(string, EnhancedInputMappingContext, ActionBinding)>();
        var host = Host;
        if (host == null || action == null) return list;
        foreach (var (path, context) in host.SequenceContexts())
            foreach (var binding in context.Bindings)
                if (binding?.Action == action) list.Add((path, context, binding));
        return list;
    }

    private void FillActionList()
    {
        _actionEntries.Clear();
        _list.Clear();
        var host = Host;
        if (host == null) return;
        foreach (var action in host.SequenceActions())
        {
            var mappings = MappingsOf(action);
            bool macro = mappings.Any(m => m.Binding.Triggers?.Any(t => t is SequenceTrigger) == true);
            _actionEntries.Add(action);
            int index = _list.AddItem($"{action.GetDisplayName()}   {mappings.Count}{(macro ? " · macro" : string.Empty)}");
            _list.SetItemTooltip(index, $"{action.GetDisplayName()}: {mappings.Count} mapping(s) in the shown contexts{(macro ? ", with a macro" : string.Empty)}");
            if (action == CurrentAction) _list.Select(index);
        }
    }

    // ------------------------------------------------------------------
    //  Drawing: a master node for the action, fed by one container per mapping (framed by context)
    // ------------------------------------------------------------------

    private readonly Dictionary<string, PanelContainer> _blocks = new();
    private readonly Dictionary<string, (Color Colour, bool Wide)> _blockLooks = new();
    private readonly Dictionary<StringName, string> _nodeKeys = new();

    private static string RoleOf(InputTrigger trigger) => trigger.Role switch
    {
        TriggerRole.Implicit => "required",
        TriggerRole.Blocker => "blocks",
        _ => "fires",
    };

    private static string MappingTitle(ActionBinding binding, bool macro)
    {
        if (macro) return "Macro";
        if (binding.Source == null || binding.Source.Kind == SourceKind.None) return "(no input)";
        if (!string.IsNullOrEmpty(binding.RebindDisplayName)) return binding.RebindDisplayName;
        return InputSourcePath.Format(binding.Source);
    }

    private StyleBoxFlat BlockStyle(Color colour, bool selected)
    {
        var box = new StyleBoxFlat
        {
            BgColor = selected ? colour.Darkened(0.55f) : new Color(1, 1, 1, 0.05f),
            BorderColor = colour,
            BorderWidthLeft = 3,
            BorderWidthTop = selected ? 1 : 0, BorderWidthRight = selected ? 1 : 0, BorderWidthBottom = selected ? 1 : 0,
            ContentMarginLeft = 8, ContentMarginRight = 4, ContentMarginTop = 3, ContentMarginBottom = 3,
        };
        box.SetCornerRadiusAll(3);
        return box;
    }

    // A block inside a container: what it is, a summary, and (for modifiers and triggers) a remove button.
    private PanelContainer Block(GraphItem item, string title, string summary, Color colour, Action remove = null, Control extra = null)
    {
        var ui = Ui;
        _items[item.Key] = item;
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, TooltipText = summary, CustomMinimumSize = new Vector2(ui.Px(220), 0) };
        bool selected = item.Key == _selectedKey || (_selectAfterBuild != null && item.Target == _selectAfterBuild);
        if (selected) _selectedKey = item.Key;
        panel.AddThemeStyleboxOverride("panel", BlockStyle(colour, selected));
        var row = new HBoxContainer();
        var name = new Label { Text = title, VerticalAlignment = VerticalAlignment.Center };
        if (ui.BoldFont != null) name.AddThemeFontOverride("font", ui.BoldFont);
        name.AddThemeColorOverride("font_color", colour.Lightened(0.35f));
        row.AddChild(name);
        row.AddChild(new Label { Text = summary, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, Modulate = new Color(1, 1, 1, 0.65f), VerticalAlignment = VerticalAlignment.Center });
        if (extra != null) row.AddChild(extra);
        if (remove != null)
        {
            var x = new Button { Text = "✕", Flat = true, TooltipText = "Remove", FocusMode = FocusModeEnum.None };
            x.Pressed += remove;
            row.AddChild(x);
        }
        panel.AddChild(row);
        panel.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                SelectKey(item.Key);
                panel.AcceptEvent();
            }
        };
        _blocks[item.Key] = panel;
        _blockLooks[item.Key] = (colour, false);
        return panel;
    }

    private void SelectKey(string key)
    {
        _selectedKey = key;
        foreach (var (k, panel) in _blocks)
            if (IsInstanceValid(panel)) panel.AddThemeStyleboxOverride("panel", BlockStyle(_blockLooks[k].Colour, k == key));
        BuildActionForm();
    }

    private Control AddButtons(GraphItem chainOwner, int modifiersCount)
    {
        var row = new HBoxContainer();
        Button modifier = null, trigger = null;
        modifier = new Button { Text = "+ Modifier", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Add a modifier: it changes the value (runs after the others)" };
        modifier.Pressed += () => OpenChainList(modifier, null, chainOwner, modifiersCount, triggers: false);
        trigger = new Button { Text = "+ Trigger", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Add a trigger: it decides when this fires" };
        trigger.Pressed += () => OpenChainList(trigger, null, chainOwner, -1, modifiers: false);
        row.AddChild(modifier);
        row.AddChild(trigger);
        return row;
    }

    private GraphNode Container(string name, string title, Color colour, Vector2 at, string key)
    {
        var ui = Ui;
        var node = new GraphNode { Name = name, Title = title, PositionOffset = at };
        node.AddThemeStyleboxOverride("titlebar", ui.Box(colour.Darkened(0.55f), colour, radius: 4, padX: 8, padY: 4));
        node.AddThemeStyleboxOverride("titlebar_selected", ui.Box(colour.Darkened(0.35f), colour.Lightened(0.3f), radius: 4, padX: 8, padY: 4, borderWidth: 2));
        _nodeKeys[node.Name] = key;
        return node;
    }

    // One binding as a vertical node: its input, its modifiers, its triggers, and a macro's steps (with their timing),
    // top to bottom, then buttons to add to it.
    private GraphNode BindingContainer(string path, ActionBinding binding, int bindingIndex, string name, Vector2 at, out string title, out int rows)
    {
        var ui = Ui;
        string key = $"{path}|{bindingIndex}";
        var triggers = binding.Triggers ?? new Godot.Collections.Array<InputTrigger>();
        var modifiers = binding.Modifiers ?? new Godot.Collections.Array<InputModifier>();
        bool noInput = binding.Source == null || binding.Source.Kind == SourceKind.None;
        bool macro = noInput && triggers.Any(t => t is SequenceTrigger);
        title = MappingTitle(binding, macro);
        var inputItem = new GraphItem("i" + key, GraphKind.Input, path, binding, bindingIndex, binding);
        var node = Container(name, title, macro ? ui.Trigger : ui.Accent, at, inputItem.Key);
        rows = 2;

        node.AddChild(Block(inputItem, "Input", noInput ? (macro ? "none: the steps fire it" : "none yet: set it on the right") : InputSourcePath.Format(binding.Source), ui.Accent));
        for (int m = 0; m < modifiers.Count; m++)
        {
            var modifier = modifiers[m];
            var item = new GraphItem($"m{key}|{m}", GraphKind.Modifier, path, binding, m, modifier);
            int index = m;
            node.AddChild(Block(item, modifier == null ? "(empty)" : InspectorName(modifier.GetType()), modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifier.GetType()), ui.Modifier,
                () => { _selectedKey = string.Empty; EditList(item, false, "Remove modifier", l => l.RemoveAt(index)); }));
            rows++;
        }
        for (int t = 0; t < triggers.Count; t++)
        {
            var trigger = triggers[t];
            var item = new GraphItem($"t{key}|{t}", GraphKind.Trigger, path, binding, t, trigger);
            int index = t;
            if (trigger is SequenceTrigger sequence)
            {
                rows += AddSteps(node, item, sequence, key);
                continue;
            }
            node.AddChild(Block(item, trigger == null ? "(empty)" : InspectorName(trigger.GetType()), trigger == null ? string.Empty : RoleOf(trigger), ui.Trigger,
                () => { _selectedKey = string.Empty; EditList(item, true, "Remove trigger", l => l.RemoveAt(index)); }));
            rows++;
        }

        var add = new HBoxContainer();
        Button addModifier = null, triggerButton = null, step = null;
        addModifier = new Button { Text = "+ Modifier", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "A modifier: changes the value (runs after the others)" };
        addModifier.Pressed += () => OpenChainList(addModifier, null, inputItem, modifiers.Count, triggers: false);
        triggerButton = new Button { Text = "+ Trigger", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "A trigger: decides when this binding fires" };
        triggerButton.Pressed += () => OpenChainList(triggerButton, null, inputItem, -1, modifiers: false);
        step = new Button { Text = "+ Step", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "A macro step: a press, a chord, a stick motion, a wait, a condition, an event, or any trigger as a step" };
        step.Pressed += () => OpenStepPicker(step, inputItem, -1);
        add.AddChild(addModifier);
        add.AddChild(triggerButton);
        add.AddChild(step);
        node.AddChild(add);
        node.SetSlot(0, false, ValuePort, ui.Accent, true, ValuePort, macro ? ui.Trigger : ui.Accent);   // the input row feeds the action
        return node;
    }

    // A macro's steps, stage by stage: each a block with its timing; alternatives ("or") under the step they stand beside.
    private int AddSteps(GraphNode node, GraphItem sequenceItem, SequenceTrigger trigger, string key)
    {
        var ui = Ui;
        var sequence = trigger.Sequence;
        var stages = sequence == null ? new List<List<SequenceNode>>() : SequenceStages.Of(sequence);
        var openGraph = new Button { Text = "As graph", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Edit the steps as a free graph (merges, skips, loops)" };
        int bindingIndex = sequenceItem.Binding.Context(Host)?.Bindings.IndexOf(sequenceItem.Binding) ?? -1;
        openGraph.Pressed += () => Open(sequenceItem.Path, bindingIndex, sequenceItem.Index);
        int count = stages?.Sum(st => st.Count) ?? 0;
        node.AddChild(Block(sequenceItem, "Macro", stages == null ? "a free graph" : count == 0 ? "no steps yet: + Step" : $"{count} step(s), in order", ui.Trigger,
            () => { _selectedKey = string.Empty; EditList(sequenceItem, true, "Remove macro", l => l.RemoveAt(sequenceItem.Index)); }, openGraph));
        if (stages == null) return 1;
        int rows = 1;
        for (int st = 0; st < stages.Count; st++)
            for (int a = 0; a < stages[st].Count; a++)
            {
                var step = stages[st][a];
                var item = new GraphItem($"s{key}|{sequenceItem.Index}|{st}|{a}", GraphKind.Step, sequenceItem.Path, sequenceItem.Binding, sequenceItem.Index, step, st, a);
                var label = new HBoxContainer();
                string prefix = a == 0 ? $"{st + 1}." : "or";
                string timing = !step.HasWindow || (step.MinSeconds <= 0f && step.MaxSeconds <= 0f) ? string.Empty
                    : step.MaxSeconds > 0f ? $"  ·  within {step.MinSeconds:0.##}–{step.MaxSeconds:0.##} s" : $"  ·  after {step.MinSeconds:0.##} s";
                var margin = new MarginContainer();
                margin.AddThemeConstantOverride("margin_left", a == 0 ? 10 : 26);
                margin.AddChild(Block(item, $"{prefix} {StepTitle(step)}", step.Describe() + timing, ColourOfStep(step),
                    () => EditStages(sequenceItem, trigger, list => list[item.Stage].RemoveAt(item.Alt), "Remove step")));
                node.AddChild(margin);
                rows++;
            }
        return rows;
    }

    private static string StepTitle(SequenceNode step) => step switch
    {
        TriggerNode { Trigger: { } trigger } => InspectorName(trigger.GetType()),
        _ => InspectorName(step.GetType()),
    };

    private Color ColourOfStep(SequenceNode step)
    {
        var ui = Ui;
        return step switch
        {
            EventNode => ui.Trigger,
            WaitNode => ui.Muted,
            ConditionNode => ui.Condition,
            TriggerNode => ui.Trigger,
            _ => ui.Accent,
        };
    }

    // Changes a macro's steps as stages (with undo); empty stages drop out, and wires to removed steps go.
    private void EditStages(GraphItem sequenceItem, SequenceTrigger trigger, Action<List<List<SequenceNode>>> change, string label)
    {
        var sequence = trigger.Sequence;
        var stages = sequence == null ? null : SequenceStages.Of(sequence);
        if (stages == null) { _status.Text = "These steps form a free graph: edit them As graph."; return; }
        change(stages);
        stages.RemoveAll(st => st.Count == 0);
        var (nodes, links) = SequenceStages.Write(sequence, stages);
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var values = new Godot.Collections.Array<SequenceLink>(sequence.ValueLinks.Where(l => l != null && ids.Contains(l.From) && ids.Contains(l.To)));
        Host?.EditContext(sequenceItem.Path, label, u =>
        {
            u.AddDoProperty(sequence, InputSequence.PropertyName.Nodes, nodes);
            u.AddDoProperty(sequence, InputSequence.PropertyName.Links, links);
            u.AddDoProperty(sequence, InputSequence.PropertyName.ValueLinks, values);
            u.AddUndoProperty(sequence, InputSequence.PropertyName.Nodes, sequence.Nodes);
            u.AddUndoProperty(sequence, InputSequence.PropertyName.Links, sequence.Links);
            u.AddUndoProperty(sequence, InputSequence.PropertyName.ValueLinks, sequence.ValueLinks);
        });
    }

    // The step list: steps and triggers (as trigger steps). From a binding: a new last step (making the macro if
    // needed). From a step (`alternativeTo`): an alternative beside it.
    private void OpenStepPicker(Control anchor, GraphItem item, int alternativeTo)
    {
        var types = EnhancedInputInspector.ConcreteTypes(typeof(SequenceNode))
            .Where(t => t != typeof(StartNode) && t != typeof(EndNode) && t != typeof(TriggerNode) && t != typeof(ModifierNode)).ToList();
        types.AddRange(BindingEditing.TriggerTypes.Where(t => t != typeof(SequenceTrigger)));
        var categories = new List<string>(StackEntryInfo.SequenceNodeCategories);
        categories.AddRange(StackEntryInfo.TriggerCategories.Select(c => "Triggers: " + c));
        Picker.Open(anchor, alternativeTo >= 0 ? "Add an alternative: either this or the step beside it, the first done wins." : "Add a step: it comes after the others.",
            types, categories, Ui.Trigger, type =>
            {
                SequenceNode made = typeof(InputTrigger).IsAssignableFrom(type)
                    ? new TriggerNode { Trigger = (InputTrigger)Activator.CreateInstance(type) }
                    : (SequenceNode)Activator.CreateInstance(type);
                made.Id = 0;
                _selectAfterBuild = made;
                AddStepTo(item, made, alternativeTo);
            }, AddCategoryOf);
    }

    private void AddStepTo(GraphItem item, SequenceNode step, int alternativeStage)
    {
        var binding = item.Binding;
        int index = binding.Triggers?.ToList().FindIndex(t => t is SequenceTrigger) ?? -1;
        if (index < 0)
        {
            // The binding's first step makes it a macro.
            var trigger = new SequenceTrigger { Sequence = InputSequence.Chain(step) };
            EditList(item, true, "Add macro step", l => l.Add(trigger));
            return;
        }
        var sequenceTrigger = (SequenceTrigger)binding.Triggers[index];
        if (sequenceTrigger.Sequence == null)
        {
            SetOn(item, sequenceTrigger, SequenceTrigger.PropertyName.Sequence, InputSequence.Chain(step), "Add macro step");
            return;
        }
        var owner = new GraphItem($"t{item.Path}|{index}", GraphKind.Trigger, item.Path, binding, index, sequenceTrigger);
        EditStages(owner, sequenceTrigger, stages =>
        {
            if (alternativeStage >= 0 && alternativeStage < stages.Count) stages[alternativeStage].Add(step);
            else stages.Add(new List<SequenceNode> { step });
        }, alternativeStage >= 0 ? "Add alternative step" : "Add step");
    }

    private void MoveStage(GraphItem item, int by)
    {
        if (item.Binding.Triggers[item.Index] is not SequenceTrigger trigger) return;
        _selectAfterBuild = item.Target;
        EditStages(item, trigger, stages =>
        {
            int to = item.Stage + by;
            if (to < 0 || to >= stages.Count) return;
            (stages[item.Stage], stages[to]) = (stages[to], stages[item.Stage]);
        }, by < 0 ? "Move step earlier" : "Move step later");
    }

    private void BuildActionGraph()
    {
        _items.Clear();
        _blocks.Clear();
        _blockLooks.Clear();
        _nodeKeys.Clear();
        var action = CurrentAction;
        _title.Text = action == null ? "Pick an action" : $"{action.GetDisplayName()}  ·  {action.ValueKind}";
        if (action == null)
        {
            _status.Text = "Pick an action on the left: its mappings, modifiers and triggers show as a graph.";
            return;
        }
        var ui = Ui;
        var mappings = MappingsOf(action);
        var containers = new List<(GraphNode Node, string Title)>();
        float y = 0;
        int frameIndex = 0;
        foreach (var group in mappings.GroupBy(m => m.Path))
        {
            var context = group.First().Context;
            var frame = new GraphFrame { Name = $"f{frameIndex++}", Title = context.Name, TintColorEnabled = true, TintColor = ui.Accent with { A = 0.08f }, PositionOffset = new Vector2(-20, y - 40) };
            _graph.AddChild(frame);
            foreach (var (path, _, binding) in group)
            {
                int bindingIndex = context.Bindings.IndexOf(binding);
                var node = BindingContainer(path, binding, bindingIndex, $"c{containers.Count}", new Vector2(0, y), out string title, out int rows);
                _graph.AddChild(node);
                _graph.AttachGraphElementToFrame(node.Name, frame.Name);
                containers.Add((node, title));
                y += 90 + 34 * rows;
            }
            y += 70;
        }

        // The master node: one port per mapping, then the action's own modifiers and triggers, then what the game reads.
        var actionItem = new GraphItem("a", GraphKind.Action, null, null, -1, action);
        var master = Container("master", $"{action.GetDisplayName()}  ·  {action.ValueKind}", ui.Accent, new Vector2(ui.Px(420), Math.Max(0, y / 2 - 120)), actionItem.Key);
        _items[actionItem.Key] = actionItem;
        foreach (var (_, title) in containers)
        {
            var port = new Label { Text = title, ClipText = true, CustomMinimumSize = new Vector2(ui.Px(220), 0) };
            port.AddThemeColorOverride("font_color", ui.Text);
            master.AddChild(port);
            master.SetSlot(master.GetChildCount() - 1, true, ValuePort, ui.Accent, false, ValuePort, ui.Accent);
        }
        if (containers.Count == 0) master.AddChild(ui.MutedLabel("No mappings yet: Add mapping…", small: true));
        master.AddChild(Block(actionItem, "Action", $"adds up: {action.Accumulation}", ui.Accent));
        var ownModifiers = action.Modifiers ?? new Godot.Collections.Array<InputModifier>();
        for (int m = 0; m < ownModifiers.Count; m++)
        {
            var modifier = ownModifiers[m];
            var item = new GraphItem($"am{m}", GraphKind.ActionModifier, null, null, m, modifier);
            int index = m;
            master.AddChild(Block(item, modifier == null ? "(empty)" : InspectorName(modifier.GetType()), modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifier.GetType()), ui.Modifier,
                () => { _selectedKey = string.Empty; EditList(item, false, "Remove modifier", l => l.RemoveAt(index)); }));
        }
        var ownTriggers = action.Triggers ?? new Godot.Collections.Array<InputTrigger>();
        for (int t = 0; t < ownTriggers.Count; t++)
        {
            var trigger = ownTriggers[t];
            var item = new GraphItem($"at{t}", GraphKind.ActionTrigger, null, null, t, trigger);
            int index = t;
            master.AddChild(Block(item, trigger == null ? "(empty)" : InspectorName(trigger.GetType()), trigger == null ? string.Empty : RoleOf(trigger), ui.Trigger,
                () => { _selectedKey = string.Empty; EditList(item, true, "Remove trigger", l => l.RemoveAt(index)); }));
        }
        var masterButtons = (HBoxContainer)AddButtons(actionItem, ownModifiers.Count);
        var addBinding = new MenuButton { Text = "+ Binding", Flat = true, TooltipText = "A new binding for this action, in a context: a node you give an input, modifiers, triggers or macro steps" };
        addBinding.AboutToPopup += () => FillAddMappingMenu(addBinding.GetPopup());
        addBinding.GetPopup().IndexPressed += index => AddMapping(addBinding.GetPopup().GetItemMetadata((int)index).AsString());
        masterButtons.AddChild(addBinding);
        master.AddChild(masterButtons);
        var output = new GraphItem("o", GraphKind.Output, null, null, -1, null);
        master.AddChild(Block(output, "Output", $"{action.ValueKind} · {action.Evaluation}", ui.Muted));
        _graph.AddChild(master);
        for (int i = 0; i < containers.Count; i++) _graph.ConnectNode(containers[i].Node.Name, 0, master.Name, i);

        if (_selectAfterBuild != null && !_items.Values.Any(i => i.Key == _selectedKey)) _selectedKey = string.Empty;
        _selectAfterBuild = null;
        _status.Text = mappings.Count == 0
            ? "No mappings in the shown contexts: add one with Add mapping…."
            : "Click a block to edit it on the right. + Modifier and + Trigger add to that mapping (or, on the action, to the action). Delete removes a selected mapping.";
    }

    // ------------------------------------------------------------------
    //  Editing
    // ------------------------------------------------------------------

    private GraphItem SelectedItem => _items.TryGetValue(_selectedKey ?? string.Empty, out var item) ? item : null;

    // A container or the master node selected by its title: its input, or the action.
    private void SelectItem(StringName name)
    {
        if (_nodeKeys.TryGetValue(name, out var key) && key != _selectedKey) SelectKey(key);
    }

    // Edits a list property (a mapping's or the action's modifiers or triggers) as a copy, with undo.
    private void EditList(GraphItem item, bool triggers, string label, Action<Godot.Collections.Array> change)
    {
        bool onAction = item.Kind is GraphKind.Action or GraphKind.ActionModifier or GraphKind.ActionTrigger;
        GodotObject owner = onAction ? CurrentAction : item.Binding;
        if (owner == null) return;
        StringName property = triggers ? ActionBinding.PropertyName.Triggers : ActionBinding.PropertyName.Modifiers;
        var current = owner.Get(property).AsGodotArray();
        var copy = current.Duplicate();
        change(copy);
        void Fill(EditorUndoRedoManager u)
        {
            u.AddDoProperty(owner, property, copy);
            u.AddUndoProperty(owner, property, current);
        }
        if (onAction) Host?.EditAction(CurrentAction, label, Fill);
        else Host?.EditContext(item.Path, label, Fill);
    }

    private void SetOn(GraphItem item, GodotObject target, StringName property, Variant value, string label)
    {
        void Fill(EditorUndoRedoManager u)
        {
            u.AddDoProperty(target, property, value);
            u.AddUndoProperty(target, property, target.Get(property));
        }
        if (item.Path == null) Host?.EditAction(CurrentAction, label, Fill);
        else Host?.EditContext(item.Path, label, Fill);
    }

    private FormContext FormFor(GraphItem item) => new()
    {
        Ui = Ui,
        Actions = () => Host?.SequenceActions() ?? Array.Empty<EnhancedInputAction>(),
        Contexts = () => Host?.SequenceContexts().Select(c => c.Context).ToList() ?? new List<EnhancedInputMappingContext>(),
        Set = (target, property, value, label) => SetOn(item, target, property, value, label),
        Listen = Listen,
        OpenTypeList = (anchor, baseType, picked) => EnhancedInputInspector.OpenTypeList(anchor, baseType, EnhancedInputInspector.ConcreteTypes(baseType), picked),
        Inspect = resource => Host?.InspectResource(resource),
    };

    // Adds a modifier (right after `after`'s place in the chain) or a trigger to the chain an item belongs to.
    private void AddToChain(GraphItem item, Type type, int modifierAt)
    {
        bool trigger = typeof(InputTrigger).IsAssignableFrom(type);
        var made = (Resource)Activator.CreateInstance(type);
        _selectAfterBuild = made;
        EditList(item, trigger, $"Add {InspectorName(type)}", list =>
        {
            if (trigger || modifierAt < 0 || modifierAt > list.Count) list.Add(made);
            else list.Insert(modifierAt, made);
        });
    }

    private void OpenChainList(Control anchor, Vector2? screen, GraphItem item, int modifierAt, bool modifiers = true, bool triggers = true)
    {
        var types = new List<Type>();
        var kind = item.Binding?.Action?.ValueKind ?? CurrentAction?.ValueKind ?? ActionValueKind.Digital;
        if (modifiers) types.AddRange(BindingEditing.ModifierTypesFor(kind));
        if (triggers) types.AddRange(BindingEditing.TriggerTypes);
        var categories = new List<string>();
        if (modifiers) categories.AddRange(StackEntryInfo.ModifierCategories.Select(c => "Modifiers: " + c));
        if (triggers) categories.AddRange(StackEntryInfo.TriggerCategories.Select(c => "Triggers: " + c));
        string title = modifiers && triggers ? "Add a modifier (changes the value) or a trigger (decides when it fires)." : modifiers ? "Add a modifier." : "Add a trigger.";
        void Picked(Type type) => AddToChain(item, type, modifierAt);
        if (screen.HasValue) Picker.OpenAt(screen.Value, GetWindow(), title, types, categories, Ui.Accent, Picked, AddCategoryOf);
        else Picker.Open(anchor, title, types, categories, Ui.Accent, Picked, AddCategoryOf);
    }

    private void OnActionDelete(Godot.Collections.Array<StringName> names)
    {
        // A mapping's container removes the mapping; the action's node stays.
        var items = names.Select(n => _nodeKeys.TryGetValue(n, out var key) && _items.TryGetValue(key, out var i) ? i : null).Where(i => i != null).ToList();
        foreach (var context in items.Where(i => i.Kind == GraphKind.Input).GroupBy(i => i.Path))
            RemoveMappings(context.Key, context.Select(i => i.Binding).ToList());
        _selectedKey = string.Empty;
    }

    private void RemoveMappings(string path, List<ActionBinding> bindings)
    {
        var context = Host?.SequenceContexts().FirstOrDefault(c => c.Path == path).Context;
        if (context == null) return;
        var copy = new Godot.Collections.Array<ActionBinding>(context.Bindings.Where(b => !bindings.Contains(b)));
        Host.EditContext(path, bindings.Count == 1 ? "Remove mapping" : "Remove mappings", u =>
        {
            u.AddDoProperty(context, EnhancedInputMappingContext.PropertyName.Bindings, copy);
            u.AddUndoProperty(context, EnhancedInputMappingContext.PropertyName.Bindings, context.Bindings);
        });
    }

    private void AddMapping(string path)
    {
        var action = CurrentAction;
        var context = Host?.SequenceContexts().FirstOrDefault(c => c.Path == path).Context;
        if (action == null || context == null) return;
        var binding = ActionBinding.Create(action, InputSource.Nothing());
        var bindings = new Godot.Collections.Array<ActionBinding>(context.Bindings) { binding };
        _selectAfterBuild = binding;
        Host.EditContext(path, $"Map {action.GetDisplayName()}", u =>
        {
            u.AddDoProperty(context, EnhancedInputMappingContext.PropertyName.Bindings, bindings);
            u.AddUndoProperty(context, EnhancedInputMappingContext.PropertyName.Bindings, context.Bindings);
        });
    }

    private void FillAddMappingMenu(PopupMenu menu)
    {
        menu.Clear();
        int i = 0;
        foreach (var (path, context) in Host?.SequenceContexts() ?? Enumerable.Empty<(string, EnhancedInputMappingContext)>())
        {
            menu.AddItem($"In {context.Name}", i);
            menu.SetItemMetadata(menu.GetItemIndex(i), path);
            i++;
        }
        if (CurrentAction == null) for (int k = 0; k < menu.ItemCount; k++) menu.SetItemDisabled(k, true);
    }

    // ------------------------------------------------------------------
    //  The panel
    // ------------------------------------------------------------------

    private void BuildActionForm()
    {
        if (_form == null) return;
        foreach (var child in _form.GetChildren()) child.QueueFree();
        var ui = Ui;
        var action = CurrentAction;
        if (action == null)
        {
            _form.AddChild(ui.MutedLabel("Pick an action on the left.", wrap: true));
            return;
        }
        var item = SelectedItem ?? new GraphItem("a", GraphKind.Action, null, null, -1, action);
        var form = FormFor(item);
        switch (item.Kind)
        {
            case GraphKind.Input:
            {
                var binding = item.Binding;
                var context = Host?.SequenceContexts().FirstOrDefault(c => c.Path == item.Path).Context;
                _form.AddChild(ui.Subheading($"Mapping in {context?.Name}"));
                _form.AddChild(PropertyForm.Build(binding, form, new[] { nameof(ActionBinding.Action), nameof(ActionBinding.Modifiers), nameof(ActionBinding.Triggers) }));
                var row = ui.Row(6);
                Button addModifier = null, addTrigger = null;
                addModifier = ui.Button("Add modifier…", () => OpenChainList(addModifier, null, item, binding.Modifiers?.Count ?? 0, triggers: false), "Add");
                addTrigger = ui.Button("Add trigger…", () => OpenChainList(addTrigger, null, item, -1, modifiers: false), "Add");
                Button addStep = null;
                addStep = ui.Button("Add step…", () => OpenStepPicker(addStep, item, -1), "Add", "A macro step: the binding fires when its steps are performed");
                row.AddChild(addModifier);
                row.AddChild(addTrigger);
                row.AddChild(addStep);
                _form.AddChild(row);
                var more = ui.Row(6);
                more.AddChild(ui.Button("Remove mapping", () => RemoveMappings(item.Path, new List<ActionBinding> { binding }), "Remove"));
                more.AddChild(ui.Button("Inspector", () => Host?.InspectResource(binding), "Edit", "Open the mapping in Godot's Inspector"));
                _form.AddChild(more);
                break;
            }
            case GraphKind.Trigger when item.Target is SequenceTrigger macro:
            {
                _form.AddChild(ui.Subheading("Macro"));
                _form.AddChild(ui.MutedLabel("The binding fires when these steps are performed, top to bottom. Steps marked \u201cor\u201d are alternatives: the first done wins.", small: true, wrap: true));
                if (macro.Sequence != null) _form.AddChild(PropertyForm.Build(macro.Sequence, form));
                var row = ui.Row(6);
                Button add = null;
                add = ui.Button("Add step…", () => OpenStepPicker(add, item, -1), "Add");
                row.AddChild(add);
                int bindingIndex = item.Binding.Context(Host)?.Bindings.IndexOf(item.Binding) ?? -1;
                row.AddChild(ui.Button("As graph", () => Open(item.Path, bindingIndex, item.Index), "GraphEdit", "Edit the steps as a free graph"));
                _form.AddChild(row);
                _form.AddChild(ui.Button("Remove macro", () => { _selectedKey = string.Empty; EditList(item, true, "Remove macro", l => l.RemoveAt(item.Index)); }, "Remove"));
                break;
            }
            case GraphKind.Step:
            {
                var step = (SequenceNode)item.Target;
                var macroTrigger = item.Binding.Triggers[item.Index] as SequenceTrigger;
                _form.AddChild(ui.Subheading($"Step {item.Stage + 1}{(item.Alt > 0 ? " (alternative)" : string.Empty)}: {StepTitle(step)}"));
                var inner = step switch { TriggerNode t => (Resource)t.Trigger, _ => null };
                string summary = StackEntryInfo.SummaryOf(inner?.GetType() ?? step.GetType());
                if (summary.Length > 0) _form.AddChild(ui.MutedLabel(summary, small: true, wrap: true));
                _form.AddChild(PropertyForm.Build(step, form, new[] { nameof(TriggerNode.Trigger) }));
                if (inner != null) _form.AddChild(PropertyForm.Build(inner, form));
                var stages = macroTrigger?.Sequence == null ? null : SequenceStages.Of(macroTrigger.Sequence);
                var row = ui.Row(6);
                var earlier = ui.Button("Earlier", () => MoveStage(item, -1), "MoveUp", "Swap with the step before");
                earlier.Disabled = item.Stage == 0;
                var later = ui.Button("Later", () => MoveStage(item, 1), "MoveDown", "Swap with the step after");
                later.Disabled = stages == null || item.Stage >= stages.Count - 1;
                Button or = null;
                or = ui.Button("Or…", () => OpenStepPicker(or, item, item.Stage), "Add", "Add an alternative to this step: the first done wins");
                row.AddChild(earlier);
                row.AddChild(later);
                row.AddChild(or);
                _form.AddChild(row);
                if (macroTrigger != null)
                    _form.AddChild(ui.Button("Remove step", () =>
                    {
                        _selectedKey = string.Empty;
                        EditStages(item, macroTrigger, list => list[item.Stage].RemoveAt(item.Alt), "Remove step");
                    }, "Remove"));
                break;
            }
            case GraphKind.Modifier or GraphKind.Trigger or GraphKind.ActionModifier or GraphKind.ActionTrigger:
            {
                bool trigger = item.Kind is GraphKind.Trigger or GraphKind.ActionTrigger;
                var target = item.Target;
                _form.AddChild(ui.Subheading(target == null ? "(empty slot)" : InspectorName(target.GetType())));
                if (target != null)
                {
                    string summary = StackEntryInfo.SummaryOf(target.GetType());
                    if (summary.Length > 0) _form.AddChild(ui.MutedLabel(summary, small: true, wrap: true));
                    _form.AddChild(PropertyForm.Build(target, form));
                }
                if (target is SequenceTrigger && item.Kind == GraphKind.Trigger)
                    _form.AddChild(ui.Button("Edit the macro's steps…", () => Open(item.Path, item.Binding.Context(Host)?.Bindings.IndexOf(item.Binding) ?? -1, item.Index), "GraphEdit"));
                var list = (item.Kind is GraphKind.ActionModifier or GraphKind.ActionTrigger ? (GodotObject)action : item.Binding)
                    .Get(trigger ? ActionBinding.PropertyName.Triggers : ActionBinding.PropertyName.Modifiers).AsGodotArray();
                var row = ui.Row(6);
                var earlier = ui.Button("Earlier", () => Move(item, trigger, -1), "MoveLeft", "Run it before the one before it");
                earlier.Disabled = item.Index == 0;
                var later = ui.Button("Later", () => Move(item, trigger, 1), "MoveRight", "Run it after the one after it");
                later.Disabled = item.Index >= list.Count - 1;
                Button change = null;
                change = ui.Button("Change…", () =>
                {
                    var kind = item.Binding?.Action?.ValueKind ?? action.ValueKind;
                    var types = trigger ? BindingEditing.TriggerTypes.ToList() : BindingEditing.ModifierTypesFor(kind);
                    Picker.Open(change, trigger ? "Pick another trigger." : "Pick another modifier.", types,
                        trigger ? StackEntryInfo.TriggerCategories : StackEntryInfo.ModifierCategories, trigger ? ui.Trigger : ui.Modifier, type =>
                        {
                            var made = (Resource)Activator.CreateInstance(type);
                            _selectAfterBuild = made;
                            EditList(item, trigger, $"Change to {InspectorName(type)}", l => l[item.Index] = made);
                        });
                }, "Reload", "Swap it for another kind");
                row.AddChild(earlier);
                row.AddChild(later);
                row.AddChild(change);
                _form.AddChild(row);
                _form.AddChild(ui.Button("Remove", () => { _selectedKey = string.Empty; EditList(item, trigger, "Remove", l => l.RemoveAt(item.Index)); }, "Remove"));
                break;
            }
            case GraphKind.Output:
                _form.AddChild(ui.Subheading("Output"));
                _form.AddChild(ui.MutedLabel($"What the game reads: {action.GetDisplayName()}'s value ({action.ValueKind}) and its phase, evaluated {action.Evaluation}.", wrap: true));
                break;
            default:
            {
                _form.AddChild(ui.Subheading(action.GetDisplayName()));
                _form.AddChild(ui.MutedLabel("The action. Its mappings' values add up here; its own modifiers and triggers run after.", small: true, wrap: true));
                _form.AddChild(PropertyForm.Build(action, form, new[] { nameof(EnhancedInputAction.Modifiers), nameof(EnhancedInputAction.Triggers) }));
                var row = ui.Row(6);
                Button addModifier = null, addTrigger = null;
                addModifier = ui.Button("Add modifier…", () => OpenChainList(addModifier, null, item, action.Modifiers?.Count ?? 0, triggers: false), "Add");
                addTrigger = ui.Button("Add trigger…", () => OpenChainList(addTrigger, null, item, -1, modifiers: false), "Add");
                row.AddChild(addModifier);
                row.AddChild(addTrigger);
                _form.AddChild(row);
                break;
            }
        }
    }

    private void Move(GraphItem item, bool trigger, int by)
    {
        _selectAfterBuild = item.Target;
        EditList(item, trigger, by < 0 ? "Move earlier" : "Move later", list =>
        {
            int to = item.Index + by;
            if (to < 0 || to >= list.Count) return;
            (list[item.Index], list[to]) = (list[to], list[item.Index]);
        });
    }
}

internal static class BindingContextLookup
{
    /// <summary>The context (of the shown ones) a mapping is in.</summary>
    public static EnhancedInputMappingContext Context(this ActionBinding binding, ISequenceHost host)
        => host?.SequenceContexts().Select(c => c.Context).FirstOrDefault(c => c.Bindings.Contains(binding));
}
#endif
