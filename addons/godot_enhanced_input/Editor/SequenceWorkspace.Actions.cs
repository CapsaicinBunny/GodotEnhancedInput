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
    private sealed record GraphItem(string Key, GraphKind Kind, string Path, ActionBinding Binding, int Index, Resource Target);

    private enum GraphKind { Input, Modifier, Trigger, Action, ActionModifier, ActionTrigger, Output }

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
                string key = $"{path}|{bindingIndex}";
                var triggers = binding.Triggers ?? new Godot.Collections.Array<InputTrigger>();
                var modifiers = binding.Modifiers ?? new Godot.Collections.Array<InputModifier>();
                bool macro = triggers.Any(t => t is SequenceTrigger) && (binding.Source == null || binding.Source.Kind == SourceKind.None);
                string title = MappingTitle(binding, macro);
                var inputItem = new GraphItem("i" + key, GraphKind.Input, path, binding, bindingIndex, binding);
                var node = Container($"c{containers.Count}", title, macro ? ui.Trigger : ui.Accent, new Vector2(0, y), inputItem.Key);

                // The input, then the modifiers in order, then the triggers.
                string input = binding.Source == null || binding.Source.Kind == SourceKind.None ? (macro ? "performed steps" : "none yet") : InputSourcePath.Format(binding.Source);
                Control edit = null;
                if (macro)
                {
                    int sequenceIndex = triggers.ToList().FindIndex(t => t is SequenceTrigger);
                    var open = new Button { Text = "Edit steps", Flat = true, FocusMode = FocusModeEnum.None };
                    open.Pressed += () => Open(path, bindingIndex, sequenceIndex);
                    edit = open;
                }
                node.AddChild(Block(inputItem, macro ? "Macro" : "Input", input, macro ? ui.Trigger : ui.Accent, extra: edit));
                for (int m = 0; m < modifiers.Count; m++)
                {
                    var modifier = modifiers[m];
                    var item = new GraphItem($"m{key}|{m}", GraphKind.Modifier, path, binding, m, modifier);
                    int index = m;
                    node.AddChild(Block(item, modifier == null ? "(empty)" : InspectorName(modifier.GetType()), modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifier.GetType()), ui.Modifier,
                        () => { _selectedKey = string.Empty; EditList(item, false, "Remove modifier", l => l.RemoveAt(index)); }));
                }
                for (int t = 0; t < triggers.Count; t++)
                {
                    var trigger = triggers[t];
                    var item = new GraphItem($"t{key}|{t}", GraphKind.Trigger, path, binding, t, trigger);
                    int index = t;
                    string summary = trigger == null ? string.Empty : trigger is SequenceTrigger sequence
                        ? $"{sequence.Sequence?.Nodes.Count(n => n is { IsStep: true } and not StartNode and not EndNode) ?? 0} step(s)"
                        : RoleOf(trigger);
                    node.AddChild(Block(item, trigger == null ? "(empty)" : InspectorName(trigger.GetType()), summary, ui.Trigger,
                        () => { _selectedKey = string.Empty; EditList(item, true, "Remove trigger", l => l.RemoveAt(index)); }));
                }
                node.AddChild(AddButtons(inputItem, modifiers.Count));
                node.SetSlot(0, false, ValuePort, ui.Accent, true, ValuePort, macro ? ui.Trigger : ui.Accent);   // the input row feeds the action
                _graph.AddChild(node);
                _graph.AttachGraphElementToFrame(node.Name, frame.Name);
                containers.Add((node, title));
                y += 90 + 36 * (1 + modifiers.Count + triggers.Count);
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
        master.AddChild(AddButtons(actionItem, ownModifiers.Count));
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
                row.AddChild(addModifier);
                row.AddChild(addTrigger);
                _form.AddChild(row);
                for (int t = 0; t < (binding.Triggers?.Count ?? 0); t++)
                {
                    int index = t;
                    if (binding.Triggers[t] is SequenceTrigger)
                        _form.AddChild(ui.Button("Edit the macro's steps…", () => Open(item.Path, item.Index, index), "GraphEdit"));
                }
                var more = ui.Row(6);
                more.AddChild(ui.Button("Remove mapping", () => RemoveMappings(item.Path, new List<ActionBinding> { binding }), "Remove"));
                more.AddChild(ui.Button("Inspector", () => Host?.InspectResource(binding), "Edit", "Open the mapping in Godot's Inspector"));
                _form.AddChild(more);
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
