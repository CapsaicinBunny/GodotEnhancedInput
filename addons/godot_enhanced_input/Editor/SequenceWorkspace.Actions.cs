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
    private List<LayoutIssue> _layoutIssues = new();   // the editing layout's problems, for the graph being built
    private readonly List<EnhancedInputAction> _actionEntries = new();

    /// <summary>What a node of the action graph stands for.</summary>
    private sealed record GraphItem(string Key, GraphKind Kind, string Path, ActionBinding Binding, int Index, Resource Target, int Stage = -1, int Alt = -1, int Sub = -1);

    private enum GraphKind { Input, Modifier, Trigger, Action, ActionModifier, ActionTrigger, Output, Step, StepTrigger, StepModifier, ActionEvent }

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

    // A trigger's block caption: its name, marked when disabled; a group says how its triggers combine and lists them
    // (a group inside one in brackets, a group met again inside itself as "…"), each child with its role when it is not
    // explicit: All and Any combine only the explicit ones, so "All of Hold, Cooldown (blocks)" differs from "All of
    // Hold, Cooldown". The block's own role is shown beside the caption.
    internal static string TriggerLabel(InputTrigger trigger) => TriggerLabel(trigger, new HashSet<TriggerGroup>());

    // open: the groups being named on the way here (one met again inside itself is "…"); deep nesting is cut short too.
    private static string TriggerLabel(InputTrigger trigger, HashSet<TriggerGroup> open)
    {
        if (trigger == null) return "(empty)";
        string name = InspectorName(trigger.GetType());
        if (trigger is TriggerGroup group)
        {
            string parts;
            if (group.Triggers.Count == 0) parts = "nothing";
            else if (open.Count > 3 || !open.Add(group)) parts = "…";
            else
            {
                parts = string.Join(", ", group.Triggers.Select(t => ChildLabel(t, open)));
                open.Remove(group);
            }
            name = $"{(group.Mode == TriggerGroupMode.All ? "All" : "Any")} of {parts}";
        }
        return trigger.Enabled ? name : name + " (off)";
    }

    // A trigger inside a group: its caption (a group in brackets), then its role when it is not explicit.
    private static string ChildLabel(InputTrigger trigger, HashSet<TriggerGroup> open)
    {
        if (trigger == null) return "(empty)";
        string caption = trigger is TriggerGroup ? $"[{TriggerLabel(trigger, open)}]" : TriggerLabel(trigger, open);
        return trigger.Role == TriggerRole.Explicit ? caption : $"{caption} ({RoleOf(trigger)})";
    }

    private static string RoleOf(InputTrigger trigger) => trigger.Role switch
    {
        TriggerRole.Implicit => "required",
        TriggerRole.Blocker => "blocks",
        _ => "fires",
    };

    private static string MappingTitle(ActionBinding binding, bool macro)
    {
        if (macro) return MacroType(binding);
        if (binding.Source == null || binding.Source.Kind == SourceKind.None) return "(no input)";
        return InputPrompts.GetName(binding.Source);
    }

    private static string MacroType(ActionBinding binding) => BindingEditing.MacroType(binding);

    // What the editing layout does to an action's bindings, for the graph's title.
    private string LayoutSummary(InputBindingLayout layout, EnhancedInputAction action)
    {
        if (action == null) return string.Empty;
        var host = Host;
        if (layout == null)
        {
            // The base: which layouts change this action's bindings.
            var layouts = host?.SequenceLayouts() ?? Array.Empty<InputBindingLayout>();
            if (layouts.Count == 0) return "  ·  Base bindings (no layouts yet: + Layout)";
            int changed = 0;
            foreach (var (_, context) in host.SequenceContexts())
                foreach (var binding in context.Bindings)
                    if (binding?.Action == action && layouts.Any(l => l.FindOverride(context, binding) != null)) changed++;
            return $"  ·  Base bindings: {changed} overridden in layouts  ·  edits go to every layout that inherits them";
        }
        int overridden = 0, disabled = 0, added = 0;
        foreach (var (_, context) in host.SequenceContexts())
        {
            foreach (var binding in context.Bindings)
            {
                if (binding?.Action != action) continue;
                var resolved = layout.Resolve(context, binding);
                if (!resolved.Enabled) disabled++;
                else if (resolved.Overridden != BindingOverrideFields.None) overridden++;
            }
            added += layout.AddedBindings(context).Count(b => b.Action == action);
        }
        var parts = new List<string> { $"{overridden} overridden" };
        if (disabled > 0) parts.Add($"{disabled} disabled");
        if (added > 0) parts.Add($"{added} added");
        return $"  ·  {layout.Name}: {string.Join(", ", parts)}  ·  edits go to {layout.Name}";
    }

    // The device an input belongs to, as an icon in a node's title bar (the input menu's icons).
    private void AddDeviceIcon(GraphNode node, InputSource source, bool macro)
    {
        string icon = macro ? "GraphEdit" : InputDeviceIcons.IconName(InputDeviceIcons.GroupOf(source));
        var theme = EditorInterface.Singleton?.GetEditorTheme();
        if (theme == null || !theme.HasIcon(icon, "EditorIcons")) return;
        var bar = node.GetTitlebarHBox();
        var picture = new TextureRect
        {
            Texture = theme.GetIcon(icon, "EditorIcons"), StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TooltipText = macro ? "A macro" : InputDeviceIcons.GroupOf(source), MouseFilter = MouseFilterEnum.Pass,
        };
        bar.AddChild(picture);
        bar.MoveChild(picture, 0);
    }

    // The graph's palette: flat dark greys, colour only on outlines, dots and wires.
    private static readonly Color NodeBody = new(0.137f, 0.137f, 0.145f);
    private static readonly Color BlockFill = new(0.185f, 0.185f, 0.195f);
    private static readonly Color BlockFillSelected = new(0.235f, 0.235f, 0.25f);
    private static readonly Color Seam = new(0.09f, 0.09f, 0.1f);
    private static readonly Color Ink = new(0.86f, 0.86f, 0.88f);
    private static readonly Color Faint = new(0.6f, 0.6f, 0.63f);

    private StyleBoxFlat BlockStyle(Color colour, bool selected)
    {
        var box = new StyleBoxFlat
        {
            BgColor = selected ? BlockFillSelected : BlockFill,
            BorderColor = selected ? colour : Seam,
            ContentMarginLeft = 8, ContentMarginRight = 6, ContentMarginTop = 4, ContentMarginBottom = 4,
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(3);
        return box;
    }

    // A block inside a node: a coloured dot, its name, its value on the right, and (for modifiers and triggers) a remove button.
    private PanelContainer Block(GraphItem item, string title, string summary, Color colour, Action remove = null, Control extra = null, Control below = null)
    {
        var ui = Ui;
        _items[item.Key] = item;
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, TooltipText = summary, CustomMinimumSize = new Vector2(ui.Px(260), 0) };
        bool selected = item.Key == _selectedKey || (_selectAfterBuild != null && item.Target == _selectAfterBuild);
        if (selected) _selectedKey = item.Key;
        panel.AddThemeStyleboxOverride("panel", BlockStyle(colour, selected));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        var dot = new Label { Text = "●", VerticalAlignment = VerticalAlignment.Center };
        dot.AddThemeColorOverride("font_color", colour);
        dot.AddThemeFontSizeOverride("font_size", ui.Px(9));
        row.AddChild(dot);
        var name = new Label { Text = title, VerticalAlignment = VerticalAlignment.Center };
        name.AddThemeColorOverride("font_color", Ink);
        row.AddChild(name);
        // Too long for the block: cut at its end with an ellipsis (the block's tooltip has it whole), never at its start.
        var value = new Label
        {
            Text = summary, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        value.AddThemeColorOverride("font_color", Faint);
        row.AddChild(value);
        if (extra != null) row.AddChild(extra);
        if (remove != null)
        {
            var x = new Button { Text = "✕", Flat = true, TooltipText = "Remove", FocusMode = FocusModeEnum.None };
            x.AddThemeColorOverride("font_color", Faint);
            x.Pressed += remove;
            row.AddChild(x);
        }
        if (below == null) panel.AddChild(row);
        else
        {
            // A curve or another drawing under the row, like a node editor's curve field.
            var stack = new VBoxContainer();
            stack.AddThemeConstantOverride("separation", 5);
            stack.AddChild(row);
            stack.AddChild(below);
            panel.AddChild(stack);
        }
        panel.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                SelectKey(item.Key);
                panel.AcceptEvent();
            }
            else if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && OpenLayoutMenu(item, panel))
                panel.AcceptEvent();
        };
        _blocks[item.Key] = panel;
        _blockLooks[item.Key] = (colour, false);
        return panel;
    }

    // A binding's layout menu (reset, disable, copy to another layout…) while a layout is edited; false otherwise.
    private bool OpenLayoutMenu(GraphItem item, Control anchor)
    {
        if (Host?.EditingLayout == null || item.Binding == null || item.Path == null) return false;
        if (item.Key != _selectedKey) SelectKey(item.Key);
        Host.LayoutBindingMenu(item.Path, item.Binding, anchor, DisplayServer.MouseGetPosition());
        return true;
    }

    // What a shaping modifier does to its input, drawn under its block (null for modifiers without such a response).
    private Control Response(InputModifier modifier)
        => modifier == null ? null : CurveView.Preview(modifier, CurrentAction?.ValueKind ?? ActionValueKind.Axis1D, Ui.Modifier, Ui.Px(56));

    private void SelectKey(string key)
    {
        _selectedKey = key;
        foreach (var (k, panel) in _blocks)
            if (IsInstanceValid(panel)) panel.AddThemeStyleboxOverride("panel", BlockStyle(_blockLooks[k].Colour, k == key));
        BuildActionForm();
    }

    // Node style: a flat dark context outlined in its colour, its title centred with a small badge on the right.
    private GraphNode Container(string name, string title, Color colour, Vector2 at, string key, bool master = false, string badge = null)
    {
        var node = new GraphNode { Name = name, Title = title, PositionOffset = at };
        StyleNode(node, colour, master, badge);
        _nodeKeys[node.Name] = key;
        return node;
    }

    // The graph's node style (the action graph's and the macro graph's): a flat dark body outlined in its colour,
    // its title centred, a small badge on the right.
    private void StyleNode(GraphNode node, Color colour, bool master = false, string badge = null)
    {
        var ui = Ui;
        node.AddThemeConstantOverride("separation", 4);
        int edge = master ? 3 : 2;
        StyleBoxFlat Part(Color border, int width, bool top)
        {
            var box = new StyleBoxFlat { BgColor = NodeBody, BorderColor = border, ContentMarginLeft = 8, ContentMarginRight = 8 };
            box.SetBorderWidthAll(width);
            if (top)
            {
                box.CornerRadiusTopLeft = box.CornerRadiusTopRight = 5;
                box.BorderWidthBottom = 0;
                box.ContentMarginTop = 7;
                box.ContentMarginBottom = 5;
            }
            else
            {
                box.CornerRadiusBottomLeft = box.CornerRadiusBottomRight = 5;
                box.BorderWidthTop = 0;
                box.ContentMarginTop = 4;
                box.ContentMarginBottom = 8;
            }
            return box;
        }
        node.AddThemeStyleboxOverride("titlebar", Part(colour, edge, true));
        node.AddThemeStyleboxOverride("titlebar_selected", Part(colour.Lightened(0.35f), edge + 1, true));
        node.AddThemeStyleboxOverride("panel", Part(colour, edge, false));
        node.AddThemeStyleboxOverride("panel_selected", Part(colour.Lightened(0.35f), edge + 1, false));
        node.SetMeta("colour", colour);

        // Title centred, in the node's colour; a badge (its device, MACRO, the value kind) at the right.
        var bar = node.GetTitlebarHBox();
        foreach (var child in bar.GetChildren())
            if (child is Label label)
            {
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                label.AddThemeColorOverride("font_color", Ink);
                if (master) label.AddThemeFontSizeOverride("font_size", ui.Px(16));
            }
        if (!string.IsNullOrEmpty(badge))
        {
            var pill = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var box = new StyleBoxFlat { BgColor = Colors.Transparent, BorderColor = Faint, ContentMarginLeft = 5, ContentMarginRight = 5, ContentMarginTop = 0, ContentMarginBottom = 0 };
            box.SetBorderWidthAll(1);
            box.SetCornerRadiusAll(7);
            pill.AddThemeStyleboxOverride("panel", box);
            var text = new Label { Text = badge.ToUpperInvariant(), VerticalAlignment = VerticalAlignment.Center };
            text.AddThemeFontSizeOverride("font_size", ui.Px(9));
            text.AddThemeColorOverride("font_color", Faint);
            pill.AddChild(text);
            bar.AddChild(pill);
        }
    }

    // A row inside a node that only shows something (a macro step's settings): the blocks' look, a dot in its colour.
    private PanelContainer InfoRow(string text, Color colour, string value = null, bool faint = false)
    {
        var ui = Ui;
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(ui.Px(240), ui.Px(28)) };
        panel.AddThemeStyleboxOverride("panel", BlockStyle(colour, false));
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeConstantOverride("separation", 8);
        var dot = new Label { Text = "●", VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Pass };
        dot.AddThemeColorOverride("font_color", colour);
        dot.AddThemeFontSizeOverride("font_size", ui.Px(9));
        row.AddChild(dot);
        var name = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Pass };
        name.AddThemeColorOverride("font_color", faint ? Faint : Ink);
        if (faint) name.AddThemeFontSizeOverride("font_size", ui.Px(11));
        row.AddChild(name);
        if (!string.IsNullOrEmpty(value))
        {
            var right = new Label { Text = value, ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Pass };
            right.AddThemeColorOverride("font_color", Faint);
            row.AddChild(right);
        }
        panel.AddChild(row);
        return panel;
    }

    private static Color BindingColour(GraphNode node) => node.HasMeta("colour") ? node.GetMeta("colour").AsColor() : new Color(0.44f, 0.73f, 0.98f);

    private static readonly Color Orange = new(1f, 0.6f, 0.25f);

    // A section of a node (Triggers, Modifiers): a small caption with +, then its blocks — or a faint line saying it is empty.
    private Control Group(string title, Color colour, Action<Control> add, IEnumerable<Control> items)
    {
        var ui = Ui;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 3);
        var head = new HBoxContainer();
        var name = new Label { Text = title.ToUpperInvariant(), SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        name.AddThemeFontSizeOverride("font_size", ui.Px(10));
        name.AddThemeColorOverride("font_color", colour.Lerp(Faint, 0.45f));
        head.AddChild(name);
        Button plus = null;
        plus = new Button { Text = "+", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = $"Add to {title}" };
        plus.AddThemeColorOverride("font_color", Faint);
        plus.Pressed += () => add(plus);
        head.AddChild(plus);
        column.AddChild(head);
        int count = 0;
        foreach (var item in items) { column.AddChild(item); count++; }
        if (count == 0)
        {
            var empty = new Label { Text = $"No {title.ToLowerInvariant()}", HorizontalAlignment = HorizontalAlignment.Center };
            empty.AddThemeColorOverride("font_color", Faint with { A = 0.45f });
            empty.AddThemeFontSizeOverride("font_size", ui.Px(11));
            column.AddChild(empty);
        }
        return column;
    }

    // The header block of a node or a step: bigger, like the key it stands for.
    private PanelContainer Header(GraphItem item, string title, string summary, Color colour, Action remove = null, Control extra = null)
    {
        var block = Block(item, title, summary, colour, remove, extra);
        block.CustomMinimumSize = new Vector2(Ui.Px(290), Ui.Px(30));
        return block;
    }

    // One binding as a vertical node, top to bottom: its input, its triggers, its modifiers, then a macro's steps.
    private GraphNode BindingContainer(string path, ActionBinding binding, int bindingIndex, string name, Vector2 at, out string title, List<(int Row, GraphItem Item)> events,
        EnhancedInputMappingContext context = null)
    {
        var ui = Ui;
        string key = $"{path}|{bindingIndex}";
        var triggers = binding.Triggers ?? new Godot.Collections.Array<InputTrigger>();
        var modifiers = binding.Modifiers ?? new Godot.Collections.Array<InputModifier>();
        if (Host?.EditingLayout is { } shownIn && context != null)
        {
            // The layout's own copies when it overrides them: what the blocks edit.
            var lists = shownIn.Resolve(context, binding);
            triggers = lists.Triggers;
            modifiers = lists.Modifiers;
        }
        bool noInput = binding.Source == null || binding.Source.Kind == SourceKind.None;
        bool macro = noInput && triggers.Any(t => t is SequenceTrigger);
        title = MappingTitle(binding, macro);
        var inputItem = new GraphItem("i" + key, GraphKind.Input, path, binding, bindingIndex, binding);

        // In a layout: the input the layout gives it, an outline by what the layout does (grey: inherited, blue:
        // overridden, green: added by the layout, dimmed: disabled) and a badge saying so. Its edits go to the layout.
        var layout = Host?.EditingLayout;
        var colour = macro ? ui.Macro : ui.Accent;
        string badge = macro ? "macro" : noInput ? "no input" : InputDeviceIcons.GroupOf(binding.Source);
        var source = binding.Source;
        if (layout != null && context != null)
        {
            var resolved = layout.Resolve(context, binding);
            source = resolved.Source;
            var problems = InputBindingLayout.IssuesOf(_layoutIssues, layout, context, binding);
            bool overridden = resolved.Overridden != BindingOverrideFields.None;
            bool added = resolved.AddedBy != null;
            colour = !resolved.Enabled ? Faint with { A = 0.45f } : added ? ui.Success : overridden ? ui.Accent : resolved.Inherited != BindingOverrideFields.None ? ui.Accent with { A = 0.6f } : Faint;
            badge = !resolved.Enabled ? $"off in {layout.Name}" : resolved.AddedBy == layout ? $"added in {layout.Name}" : added ? $"added in {resolved.AddedBy.Name}"
                : overridden ? $"{layout.Name} override" : resolved.Inherited != BindingOverrideFields.None ? "inherited override" : "inherited";
            if (!macro) title = source == null || source.Kind == SourceKind.None ? "(no input)" : InputPrompts.GetName(source);
            if (problems.Count > 0)
            {
                // An invalid override: a red outline, and the problem under the node (in its state line).
                colour = ui.Error;
                badge = "invalid override";
            }
        }
        bool noShown = source == null || source.Kind == SourceKind.None;
        var node = Container(name, title, colour, at, inputItem.Key, badge: badge);
        AddDeviceIcon(node, source, macro);
        node.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && OpenLayoutMenu(inputItem, node)) node.AcceptEvent();
        };

        node.AddChild(Header(inputItem, "Input", noShown ? (macro ? "none: its steps fire it" : "none: pick one") : InputSourcePath.Format(source), ui.Accent));

        var triggerBlocks = new List<Control>();
        for (int t = 0; t < triggers.Count; t++)
        {
            var trigger = triggers[t];
            if (trigger is SequenceTrigger) continue;
            var item = new GraphItem($"t{key}|{t}", GraphKind.Trigger, path, binding, t, trigger);
            int index = t;
            triggerBlocks.Add(Block(item, trigger == null ? "(empty)" : TriggerLabel(trigger), trigger == null ? string.Empty : RoleOf(trigger), ui.Trigger,
                () => { _selectedKey = string.Empty; EditList(item, true, "Remove trigger", l => l.RemoveAt(index)); }));
        }
        node.AddChild(Group("Triggers", ui.Trigger, anchor => OpenChainList(anchor, null, inputItem, -1, modifiers: false), triggerBlocks));

        var modifierBlocks = new List<Control>();
        for (int m = 0; m < modifiers.Count; m++)
        {
            var modifier = modifiers[m];
            var item = new GraphItem($"m{key}|{m}", GraphKind.Modifier, path, binding, m, modifier);
            int index = m;
            modifierBlocks.Add(Block(item, modifier == null ? "(empty)" : InspectorName(modifier.GetType()), modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifier.GetType()), ui.Modifier,
                () => { _selectedKey = string.Empty; EditList(item, false, "Remove modifier", l => l.RemoveAt(index)); }, below: Response(modifier)));
        }
        node.AddChild(Group("Modifiers", ui.Modifier, anchor => OpenChainList(anchor, null, inputItem, modifiers.Count, triggers: false), modifierBlocks));

        for (int t = 0; t < triggers.Count; t++)
            if (triggers[t] is SequenceTrigger sequence)
                AddSteps(node, new GraphItem($"t{key}|{t}", GraphKind.Trigger, path, binding, t, sequence), sequence, key, events);

        node.AddChild(LayoutStateLine(layout, context, binding));

        var footer = new HBoxContainer();
        Button step = null;
        step = new Button
        {
            Text = macro || triggers.Any(t => t is SequenceTrigger) ? "+ Step" : "+ Macro step", Flat = true, FocusMode = FocusModeEnum.None,
            TooltipText = "A macro step: an input with its own triggers and modifiers, a condition, a timer or an event. The first makes this binding a macro."
        };
        step.Pressed += () => OpenStepPicker(step, inputItem, -1);
        footer.AddChild(step);
        node.AddChild(footer);
        return node;
    }

    // What the editing layout does to a binding, under its node: its local changes, what it inherits, or (in the
    // base) which layouts override it. Right-click the node for the layout's operations.
    private Label LayoutStateLine(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        var ui = Ui;
        string text;
        var colour = Faint;
        if (context == null || binding == null) text = string.Empty;
        else if (layout == null)
        {
            var changedIn = (Host?.SequenceLayouts() ?? Array.Empty<InputBindingLayout>()).Where(l => l.FindOverride(context, binding) != null).Select(l => l.Name).ToList();
            text = changedIn.Count == 0 ? "No layout changes" : $"Overridden in {string.Join(", ", changedIn)}";
            if (changedIn.Count > 0) colour = ui.Accent;
        }
        else
        {
            var resolved = layout.Resolve(context, binding);
            string parent = layout.Parent?.Name ?? "Base";
            var problems = InputBindingLayout.IssuesOf(_layoutIssues, layout, context, binding);
            if (problems.Count > 0)
            {
                text = string.Join(System.Environment.NewLine, problems.Select(p => p.Message));
                colour = ui.Error;
            }
            else if (!resolved.Enabled)
            {
                text = (resolved.Overridden & BindingOverrideFields.Enabled) != 0 ? "Disabled in this layout" : $"Disabled by {parent}";
                colour = ui.Warning;
            }
            else if (resolved.AddedBy == layout) { text = "Added in this layout"; colour = ui.Success; }
            else if (resolved.AddedBy != null) { text = $"Added in {resolved.AddedBy.Name}"; colour = ui.Success; }
            else if (resolved.Overridden != BindingOverrideFields.None)
            {
                text = "Local changes: " + FieldNames(resolved.Overridden);
                if (resolved.Inherited != BindingOverrideFields.None) text += $"  ·  {FieldNames(resolved.Inherited)} from {parent}";
                colour = ui.Accent;
            }
            else if (resolved.Inherited != BindingOverrideFields.None) text = $"No local changes  ·  {FieldNames(resolved.Inherited)} from {parent}";
            else text = "No local changes";
        }
        var label = new Label
        {
            Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(ui.Px(260), 0),
            TooltipText = layout == null ? "Layouts that override this binding. Pick one in the action's layout button to edit it there." : "Right-click the node for this layout's operations: reset, disable, copy to another layout."
        };
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeFontSizeOverride("font_size", ui.Px(11));
        return label;
    }

    private static string FieldNames(BindingOverrideFields fields)
    {
        var names = new List<string>();
        if ((fields & BindingOverrideFields.Source) != 0) names.Add("input");
        if ((fields & BindingOverrideFields.Modifiers) != 0) names.Add("modifiers");
        if ((fields & BindingOverrideFields.Triggers) != 0) names.Add("triggers");
        if ((fields & BindingOverrideFields.Enabled) != 0) names.Add("on/off");
        if ((fields & BindingOverrideFields.Glyph) != 0) names.Add("glyph");
        if ((fields & BindingOverrideFields.Groups) != 0) names.Add("modes");
        if ((fields & BindingOverrideFields.Controllers) != 0) names.Add("controllers");
        if ((fields & BindingOverrideFields.RebindId) != 0) names.Add("rebind id");
        return string.Join(", ", names);
    }

    // The action node's layout button: which layout the graph shows and edits (shared with Actions & Layouts and
    // Mappings), with every layout of the config to switch to and New layout….
    private MenuButton LayoutSwitcher(InputBindingLayout layout)
    {
        var layouts = Host?.SequenceLayouts() ?? Array.Empty<InputBindingLayout>();
        var button = new MenuButton
        {
            Text = layout == null ? "Base layout" : $"{layout.Name} layout", Flat = false,
            TooltipText = "The layout this graph shows and edits; Actions & Layouts and Mappings follow it. Base: the bindings every layout inherits.",
        };
        button.AddThemeColorOverride("font_color", Ui.Accent);
        var menu = button.GetPopup();
        menu.AddRadioCheckItem("Base", 0);
        menu.SetItemChecked(0, layout == null);
        for (int i = 0; i < layouts.Count; i++)
        {
            var each = layouts[i];
            string parent = each.Parent == null ? string.Empty : $"  (inherits {each.Parent.Name})";
            menu.AddRadioCheckItem($"{each.Name}{parent}", i + 1);
            menu.SetItemChecked(menu.GetItemIndex(i + 1), each == layout);
        }
        menu.AddSeparator();
        menu.AddItem("New layout…", 1000);
        menu.IdPressed += id =>
        {
            if (id == 1000) { Host?.NewLayout(); return; }
            Host?.SelectLayout(id <= 0 || id > layouts.Count ? null : layouts[(int)id - 1]);
        };
        return button;
    }

    // Opens a binding's macro (its trigger at item.Index) as a free graph. In a layout, the layout's own triggers
    // (copied from what it inherits, copy on write) so the graph never edits the base's macro; a binding the layout
    // added is found by its place among the layout's bindings (-100 - n).
    private void OpenAsGraph(GraphItem item)
    {
        var host = Host;
        var context = host?.SequenceContexts().FirstOrDefault(c => c.Path == item.Path).Context;
        if (context == null || item.Binding == null) return;
        int bindingIndex = context.Bindings.IndexOf(item.Binding);
        if (host.EditingLayout is { } layout)
        {
            host.LayoutOwner(item.Path, item.Binding, BindingOverrideFields.Triggers, null);
            if (bindingIndex < 0)
            {
                int added = layout.AddedBindings(context).IndexOf(item.Binding);
                if (added < 0) return;
                bindingIndex = -100 - added;
            }
        }
        Open(item.Path, bindingIndex, item.Index);
    }

    // A macro's steps, in order: an input step is a box with its input, its triggers and its modifiers; conditions,
    // timers and events are single blocks (an event's row wires out to what it does).
    private void AddSteps(GraphNode node, GraphItem sequenceItem, SequenceTrigger trigger, string key, List<(int Row, GraphItem Item)> events)
    {
        var ui = Ui;
        var sequence = trigger.Sequence;
        var stages = sequence == null ? new List<List<SequenceNode>>() : SequenceStages.Of(sequence);
        var openGraph = new Button { Text = "As graph", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Edit the steps as a free graph (merges, skips, loops)" };
        openGraph.Pressed += () => OpenAsGraph(sequenceItem);
        if (Host?.EditingLayout is { } editing)
            openGraph.TooltipText = $"Edit the steps as a free graph in {editing.Name} (it gets its own copy of the macro first; the base keeps its own).";
        int count = stages?.Sum(st => st.Count) ?? 0;
        node.AddChild(Block(sequenceItem, "Macro steps", stages == null ? "a free graph" : count == 0 ? "none yet: + Step" : $"{count}, top to bottom", ui.Macro,
            () => { _selectedKey = string.Empty; EditList(sequenceItem, true, "Remove macro", l => l.RemoveAt(sequenceItem.Index)); }, openGraph));
        if (stages == null) return;
        for (int st = 0; st < stages.Count; st++)
            for (int a = 0; a < stages[st].Count; a++)
            {
                var step = stages[st][a];
                var item = new GraphItem($"s{key}|{sequenceItem.Index}|{st}|{a}", GraphKind.Step, sequenceItem.Path, sequenceItem.Binding, sequenceItem.Index, step, st, a);
                string prefix = a == 0 ? $"{st + 1}." : "or";
                string timing = !step.HasWindow || (step.MinSeconds <= 0f && step.MaxSeconds <= 0f) ? string.Empty
                    : step.MaxSeconds > 0f ? $" · within {step.MinSeconds:0.##}–{step.MaxSeconds:0.##} s" : $" · after {step.MinSeconds:0.##} s";
                void Remove() => EditStages(sequenceItem, trigger, list => list[item.Stage].RemoveAt(item.Alt), "Remove step");
                Control row = step.TakesValue
                    ? StepBox(item, sequence, step, prefix, timing, Remove)
                    : Block(item, $"{prefix} {StepTitle(step)}", StepSummary(step) + timing, ColourOfStep(step), Remove);
                if (a > 0)
                {
                    var indent = new MarginContainer();
                    indent.AddThemeConstantOverride("margin_left", 16);
                    indent.AddChild(row);
                    row = indent;
                }
                node.AddChild(row);
                if (step is EventNode) events.Add((node.GetChildCount() - 1, item));
            }
    }

    private static string StepSummary(SequenceNode step) => step switch
    {
        WaitNode wait => $"{wait.Seconds:0.##} s",
        ConditionNode condition => condition.Condition?.Describe() ?? "(no condition)",
        EventNode marker => marker.Describe().TrimStart('⚡', ' '),
        _ => step.Describe(),
    };

    // An input step: its header (what is pressed or moved), then its triggers, then the modifiers on its value.
    private PanelContainer StepBox(GraphItem item, InputSequence sequence, SequenceNode step, string prefix, string timing, Action remove)
    {
        var ui = Ui;
        var panel = new PanelContainer();
        var frame = new StyleBoxFlat { BgColor = NodeBody.Lightened(0.03f), BorderColor = ui.Accent.Darkened(0.35f), ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 5, ContentMarginBottom = 6 };
        frame.SetBorderWidthAll(1);
        frame.SetCornerRadiusAll(4);
        panel.AddThemeStyleboxOverride("panel", frame);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 4);
        string what = step switch
        {
            TriggerNode t => t.Source == StepSource.Action ? t.Action?.GetDisplayName() ?? "(no action)" : t.Input == null || t.Input.Kind == SourceKind.None ? "(pick an input)" : InputPrompts.GetName(t.Input),
            PressNode p => p.Source == StepSource.Action ? p.Action?.GetDisplayName() ?? "(no action)" : p.Input == null || p.Input.Kind == SourceKind.None ? "(pick an input)" : InputPrompts.GetName(p.Input),
            MotionNode m => m.Source == StepSource.Action ? m.Action?.GetDisplayName() ?? "(no action)" : m.Input == null || m.Input.Kind == SourceKind.None ? "(pick a stick)" : InputPrompts.GetName(m.Input),
            _ => step.Describe(),
        };
        string how = step switch
        {
            TriggerNode => "input",
            PressNode p => (p.Source == StepSource.Action ? p.ActionMoment.ToString().Capitalize() : p.Moment.ToString()).ToLowerInvariant(),
            MotionNode m => m.Describe().Replace(m.Input == null ? string.Empty : InputSourcePath.Format(m.Input), string.Empty).Trim(),
            _ => StepTitle(step),
        };
        column.AddChild(Header(item, $"{prefix} {what}", how + timing, ui.Accent, remove));

        if (step is TriggerNode triggerStep)
        {
            var blocks = new List<Control>();
            var list = triggerStep.Triggers ?? new Godot.Collections.Array<InputTrigger>();
            for (int i = 0; i < list.Count; i++)
            {
                var trigger = list[i];
                int index = i;
                var sub = item with { Key = $"{item.Key}|t{i}", Kind = GraphKind.StepTrigger, Target = trigger, Sub = i };
                blocks.Add(Block(sub, trigger == null ? "(empty)" : TriggerLabel(trigger), trigger == null ? string.Empty : RoleOf(trigger), ui.Trigger,
                    () => SetStepTriggers(sub, triggerStep, l => l.RemoveAt(index), "Remove trigger")));
            }
            column.AddChild(Group("Triggers", ui.Trigger, anchor => PickStepTrigger(anchor, item, triggerStep), blocks));
        }

        var modifierBlocks = new List<Control>();
        var chain = sequence.ModifiersOf(step.Id);
        for (int i = 0; i < chain.Count; i++)
        {
            var modifierNode = chain[i];
            var sub = item with { Key = $"{item.Key}|m{i}", Kind = GraphKind.StepModifier, Target = modifierNode, Sub = i };
            modifierBlocks.Add(Block(sub, modifierNode.Modifier == null ? "(empty)" : InspectorName(modifierNode.Modifier.GetType()),
                modifierNode.Modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifierNode.Modifier.GetType()), ui.Modifier,
                () => RemoveStepModifier(sub, sequence, modifierNode), below: Response(modifierNode.Modifier)));
        }
        column.AddChild(Group("Modifiers", ui.Modifier, anchor => PickStepModifier(anchor, item, sequence, step), modifierBlocks));
        panel.AddChild(column);
        return panel;
    }

    private void SetStepTriggers(GraphItem item, TriggerNode step, Action<Godot.Collections.Array<InputTrigger>> change, string label)
    {
        var copy = new Godot.Collections.Array<InputTrigger>(step.Triggers ?? new Godot.Collections.Array<InputTrigger>());
        change(copy);
        SetOn(item, step, TriggerNode.PropertyName.Triggers, copy, label);
    }

    private void PickStepTrigger(Control anchor, GraphItem item, TriggerNode step)
        => Picker.Open(anchor, "Add a trigger to this step: it is done when they fire.", BindingEditing.TriggerTypes.Where(t => t != typeof(SequenceTrigger)).ToList(),
            StackEntryInfo.TriggerCategories, Ui.Trigger, type =>
            {
                var made = (InputTrigger)Activator.CreateInstance(type);
                _selectAfterBuild = made;
                SetStepTriggers(item, step, l => l.Add(made), $"Add {InspectorName(type)}");
            });

    // A modifier on a step's value: a modifier node wired in last, so it runs after the others.
    private void PickStepModifier(Control anchor, GraphItem item, InputSequence sequence, SequenceNode step)
        => Picker.Open(anchor, "Add a modifier to this step's value.", BindingEditing.ModifierTypes.ToList(), StackEntryInfo.ModifierCategories, Ui.Modifier, type =>
        {
            var node = ModifierNode.Of((InputModifier)Activator.CreateInstance(type));
            node.Id = sequence.NextId();
            node.GraphPosition = step.GraphPosition + new Vector2(-200, 110);
            _selectAfterBuild = node;
            var nodes = new Godot.Collections.Array<SequenceNode>(sequence.Nodes) { node };
            var values = new Godot.Collections.Array<SequenceLink>(sequence.ValueLinks);
            for (int i = values.Count - 1; i >= 0; i--)
                if (values[i] != null && values[i].To == step.Id)
                {
                    values.Add(SequenceLink.Create(values[i].From, node.Id));
                    values.RemoveAt(i);
                }
            values.Add(SequenceLink.Create(node.Id, step.Id));
            EditSequenceShape(item, sequence, nodes, values, $"Add {InspectorName(type)}");
        });

    private void RemoveStepModifier(GraphItem item, InputSequence sequence, ModifierNode modifier)
    {
        _selectedKey = string.Empty;
        var nodes = new Godot.Collections.Array<SequenceNode>(sequence.Nodes.Where(n => n != modifier));
        var values = new Godot.Collections.Array<SequenceLink>(sequence.ValueLinks.Where(l => l != null && l.From != modifier.Id && l.To != modifier.Id));
        // What fed it now feeds what it fed.
        var into = sequence.ValueLinks.FirstOrDefault(l => l != null && l.To == modifier.Id);
        var outOf = sequence.ValueLinks.FirstOrDefault(l => l != null && l.From == modifier.Id);
        if (into != null && outOf != null) values.Add(SequenceLink.Create(into.From, outOf.To));
        EditSequenceShape(item, sequence, nodes, values, "Remove modifier");
    }

    private void EditSequenceShape(GraphItem item, InputSequence sequence, Godot.Collections.Array<SequenceNode> nodes, Godot.Collections.Array<SequenceLink> values, string label)
    {
        if (MacroNeedsCopy(item)) return;
        EditMacro(item, label, u =>
        {
            u.AddDoProperty(sequence, InputSequence.PropertyName.Nodes, nodes);
            u.AddDoProperty(sequence, InputSequence.PropertyName.ValueLinks, values);
            u.AddUndoProperty(sequence, InputSequence.PropertyName.Nodes, sequence.Nodes);
            u.AddUndoProperty(sequence, InputSequence.PropertyName.ValueLinks, sequence.ValueLinks);
        });
    }

    // A macro's edit: saved into the layout's config while a layout is edited, else into the context.
    private void EditMacro(GraphItem item, string label, Action<EditorUndoRedoManager> fill)
    {
        if (Host?.EditingLayout != null && item.Binding != null) Host.EditLayout(label, fill);
        else Host?.EditContext(item.Path, label, fill);
    }

    /// <summary>
    /// While a layout is edited, a macro it inherits is copied into it first (copy on write), and the edit is made
    /// again on the copy: the steps an edit holds belong to the original, which the base and other layouts share.
    /// </summary>
    private bool MacroNeedsCopy(GraphItem item)
    {
        var layout = Host?.EditingLayout;
        if (layout == null || item.Binding == null) return false;
        var copies = new Dictionary<Resource, Resource>();
        Host.LayoutOwner(item.Path, item.Binding, BindingOverrideFields.Triggers, copies);
        if (copies.Count == 0) return false;   // the layout's own already
        _status.Text = $"Copied {item.Binding.Action?.GetDisplayName()}'s triggers and macro into {layout.Name}: make the change again, on the copy (the base keeps its macro).";
        return true;
    }

    private static string StepTitle(SequenceNode step) => step switch
    {
        TriggerNode { Triggers: [{ } trigger, ..] } => InspectorName(trigger.GetType()),
        _ => InspectorName(step.GetType()),
    };

    private Color ColourOfStep(SequenceNode step)
    {
        var ui = Ui;
        return step switch
        {
            EventNode => ui.Warning,
            WaitNode => ui.Error,
            ConditionNode => Orange,
            _ => ui.Accent,
        };
    }

    // Changes a macro's steps as stages (with undo); empty stages drop out, and wires to removed steps go.
    private void EditStages(GraphItem sequenceItem, SequenceTrigger trigger, Action<List<List<SequenceNode>>> change, string label)
    {
        if (MacroNeedsCopy(sequenceItem)) return;
        var sequence = trigger.Sequence;
        var stages = sequence == null ? null : SequenceStages.Of(sequence);
        if (stages == null) { _status.Text = "These steps form a free graph: edit them As graph."; return; }
        change(stages);
        stages.RemoveAll(st => st.Count == 0);
        var (nodes, links) = SequenceStages.Write(sequence, stages);
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var values = new Godot.Collections.Array<SequenceLink>(sequence.ValueLinks.Where(l => l != null && ids.Contains(l.From) && ids.Contains(l.To)));
        EditMacro(sequenceItem, label, u => AddSequenceUndo(u, sequence, nodes, links, values));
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
                    ? new TriggerNode { Triggers = { (InputTrigger)Activator.CreateInstance(type) } }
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

    /// <summary>
    /// Lay out for the action's graph: the blocks go back in place by their drawn sizes — the bindings in a row, framed by
    /// context, the action centred above them, nothing overlapping — and the view fits them. Nothing is saved: the action's
    /// graph is always placed this way when drawn; this undoes dragging.
    /// </summary>
    private void LayOutActionGraph()
    {
        if (_graph?.GetNodeOrNull<GraphNode>("master") is not { } master) return;
        static Vector2 SizeOf(Control node) => new(Math.Max(node.Size.X, node.GetCombinedMinimumSize().X), Math.Max(node.Size.Y, node.GetCombinedMinimumSize().Y));
        const float gap = 70, frameGap = 40, below = 110, frameTitle = 56, framePad = 24;
        float rowY = SizeOf(master).Y + below;
        float x = 0;
        var containers = _graph.GetChildren().OfType<GraphNode>().Where(n => n.Name.ToString().StartsWith('c')).ToList();
        for (int f = 0; _graph.GetNodeOrNull<GraphFrame>($"f{f}") is { } frame; f++)
        {
            float start = x;
            foreach (var node in containers.Where(n => _graph.GetElementFrame(n.Name) == frame))
            {
                node.PositionOffset = new Vector2(x, rowY);
                x += SizeOf(node).X + gap;
            }
            frame.PositionOffset = new Vector2(start - framePad, rowY - frameTitle);
            x += frameGap;
        }
        float row = Math.Max(0, x - gap - frameGap);
        master.PositionOffset = new Vector2(Math.Max(0, row / 2 - SizeOf(master).X / 2), 0);
        _graph.QueueRedraw();
        Callable.From(FitView).CallDeferred();
        _status.Text = "Laid out: the bindings in a row under the action.";
    }

    /// <summary>Zooms and scrolls so every block shows (zooming in no further than 100 %).</summary>
    private void FitView()
    {
        if (_graph == null || !IsInstanceValid(_graph) || _graph.Size.X <= 0 || _graph.Size.Y <= 0) return;
        Rect2? bounds = null;
        foreach (var child in _graph.GetChildren())
            if (child is GraphElement { Visible: true } element)
            {
                var rect = new Rect2(element.PositionOffset, element.Size);
                bounds = bounds?.Merge(rect) ?? rect;
            }
        if (bounds is not { } area) return;
        const float margin = 60;
        float fit = Math.Min(_graph.Size.X / (area.Size.X + margin * 2), _graph.Size.Y / (area.Size.Y + margin * 2));
        _graph.Zoom = Mathf.Clamp(fit, Math.Max(_graph.ZoomMin, 0.35f), 1f);
        _graph.ScrollOffset = area.GetCenter() * _graph.Zoom - _graph.Size / 2;
    }

    private void BuildActionGraph()
    {
        _items.Clear();
        _blocks.Clear();
        _blockLooks.Clear();
        _nodeKeys.Clear();
        var action = CurrentAction;
        var layout = Host?.EditingLayout;
        _title.Text = action == null ? "Pick an action" : $"{action.GetDisplayName()}  ·  {action.ValueKind}" + LayoutSummary(layout, action);
        if (action == null)
        {
            _status.Text = "Pick an action on the left: its bindings, triggers, modifiers and macros show as a graph.";
            return;
        }
        var ui = Ui;
        _layoutIssues = layout == null ? new List<LayoutIssue>() : Host.SequenceLayoutIssues().ToList();
        var mappings = MappingsOf(action);
        if (layout != null)
            foreach (var (path, context) in Host.SequenceContexts())
                foreach (var binding in layout.AddedBindings(context))
                    if (binding.Action == action) mappings.Add((path, context, binding));
        int hidden = 0;
        if (layout != null && ChangedOnly)
        {
            hidden = mappings.RemoveAll(m => !layout.Resolve(m.Context, m.Binding).IsChanged);
        }
        // The action's own settings as the editing layout has them (the action's, in the base).
        var inLayout = ActionInLayout(action);
        var ownModifiers = inLayout.Modifiers;
        var ownTriggers = inLayout.Triggers;
        float masterHeight = 150 + 30 * (mappings.Count + ownModifiers.Count + ownTriggers.Count + 4);
        float rowY = masterHeight + 90;
        const float width = 340, gap = 70;

        // The bindings in a row under the action, framed by context.
        var containers = new List<(GraphNode Node, string Title)>();
        var stepEvents = new List<(GraphNode Node, int Port, EventNode Step)>();
        float x = 0;
        int frameIndex = 0;
        foreach (var group in mappings.GroupBy(m => m.Path))
        {
            var context = group.First().Context;
            var frame = new GraphFrame { Name = $"f{frameIndex++}", Title = context.Name, TintColorEnabled = true, TintColor = ui.Accent with { A = 0.07f }, PositionOffset = new Vector2(x - 24, rowY - 56) };
            _graph.AddChild(frame);
            foreach (var (path, _, binding) in group)
            {
                int bindingIndex = context.Bindings.IndexOf(binding);
                if (bindingIndex < 0) bindingIndex = -100 - containers.Count;   // a layout's own binding: a key of its own
                var events = new List<(int Row, GraphItem Item)>();
                var node = BindingContainer(path, binding, bindingIndex, $"c{containers.Count}", new Vector2(x, rowY), out string title, events, context);
                // A macro's event steps wire up to the action's event they raise.
                for (int e = 0; e < events.Count; e++)
                {
                    node.SetSlot(events[e].Row, false, ValuePort, ui.Warning, true, ValuePort, ui.Warning);
                    stepEvents.Add((node, e, (EventNode)events[e].Item.Target));
                }
                _graph.AddChild(node);
                _graph.AttachGraphElementToFrame(node.Name, frame.Name);
                containers.Add((node, title));
                x += width + gap;
            }
            x += 40;
        }

        // The action on top: its events (shared by every binding), its own triggers and modifiers, + Binding, the output.
        var actionItem = new GraphItem("a", GraphKind.Action, null, null, -1, action);
        var master = Container("master", action.GetDisplayName(), ui.Accent, new Vector2(Math.Max(0, x / 2 - 170), 0), actionItem.Key, master: true, badge: action.ValueKind.ToString());
        _items[actionItem.Key] = actionItem;
        master.AddChild(Header(actionItem, "Adds up", inLayout.Accumulation.ToString(), ui.Accent));
        if (layout != null && inLayout.IsChanged)
        {
            var own = new List<string>();
            foreach (var field in new[] { ActionOverrideFields.Accumulation, ActionOverrideFields.Modifiers, ActionOverrideFields.Triggers, ActionOverrideFields.Events })
                if (((inLayout.Overridden | inLayout.Inherited) & field) != 0) own.Add(field.ToString().ToLowerInvariant());
            var changed = ui.MutedLabel($"{(inLayout.Overridden != ActionOverrideFields.None ? layout.Name : "A parent layout")}'s own {string.Join(", ", own)}", small: true);
            changed.AddThemeColorOverride("font_color", inLayout.Overridden != ActionOverrideFields.None ? ui.Accent : Faint);
            changed.TooltipText = $"The action's {string.Join(", ", own)} differ in {layout.Name}: edits here change {layout.Name}'s copy, never the action's.";
            master.AddChild(changed);
        }
        if (containers.Count == 0) master.AddChild(ui.MutedLabel(hidden > 0 ? $"{layout.Name} changes none of its bindings" : "No bindings yet: + Binding", small: true));

        var eventsHead = new HBoxContainer();
        var eventsTitle = new Label { Text = "EVENTS", SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Shared by every binding" };
        eventsTitle.AddThemeFontSizeOverride("font_size", ui.Px(10));
        eventsTitle.AddThemeColorOverride("font_color", ui.Warning.Lerp(Faint, 0.45f));
        eventsHead.AddChild(eventsTitle);
        var addEvent = new Button { Text = "+", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Add an event: when it runs, and what it does" };
        addEvent.Pressed += () => AddActionEvent(action);
        eventsHead.AddChild(addEvent);
        master.AddChild(eventsHead);
        var ownEvents = inLayout.Events;
        var eventPorts = new Dictionary<StringName, int>();
        for (int e = 0; e < ownEvents.Count; e++)
        {
            var shared = ownEvents[e];
            if (shared == null) continue;
            var item = new GraphItem($"ae{e}", GraphKind.ActionEvent, null, null, e, shared);
            int index = e;
            master.AddChild(Block(item, shared.Name.ToString(), shared.Describe(), ui.Warning,
                () => { _selectedKey = string.Empty; EditActionEvents(action, l => l.RemoveAt(index), "Remove event"); }));
            master.SetSlot(master.GetChildCount() - 1, true, ValuePort, ui.Warning, false, ValuePort, ui.Warning);
            eventPorts.TryAdd(shared.Name, eventPorts.Count);
        }

        var triggerBlocks = new List<Control>();
        for (int t = 0; t < ownTriggers.Count; t++)
        {
            var trigger = ownTriggers[t];
            var item = new GraphItem($"at{t}", GraphKind.ActionTrigger, null, null, t, trigger);
            int index = t;
            triggerBlocks.Add(Block(item, trigger == null ? "(empty)" : TriggerLabel(trigger), trigger == null ? string.Empty : RoleOf(trigger), ui.Trigger,
                () => { _selectedKey = string.Empty; EditList(item, true, "Remove trigger", l => l.RemoveAt(index)); }));
        }
        master.AddChild(Group("Triggers", ui.Trigger, anchor => OpenChainList(anchor, null, actionItem, -1, modifiers: false), triggerBlocks));
        var modifierBlocks = new List<Control>();
        for (int m = 0; m < ownModifiers.Count; m++)
        {
            var modifier = ownModifiers[m];
            var item = new GraphItem($"am{m}", GraphKind.ActionModifier, null, null, m, modifier);
            int index = m;
            modifierBlocks.Add(Block(item, modifier == null ? "(empty)" : InspectorName(modifier.GetType()), modifier == null ? string.Empty : StackEntryInfo.SummaryOf(modifier.GetType()), ui.Modifier,
                () => { _selectedKey = string.Empty; EditList(item, false, "Remove modifier", l => l.RemoveAt(index)); }, below: Response(modifier)));
        }
        master.AddChild(Group("Modifiers", ui.Modifier, anchor => OpenChainList(anchor, null, actionItem, ownModifiers.Count, triggers: false), modifierBlocks));
        var addBinding = new MenuButton { Text = "+ Binding", Flat = false, TooltipText = "A new binding for this action, in a context: a node you give an input, triggers, modifiers or macro steps" };
        addBinding.AboutToPopup += () => FillAddMappingMenu(addBinding.GetPopup());
        addBinding.GetPopup().IndexPressed += index => AddMapping(addBinding.GetPopup().GetItemMetadata((int)index).AsString());
        master.AddChild(addBinding);
        master.AddChild(Block(new GraphItem("o", GraphKind.Output, null, null, -1, null), "Output", $"{action.ValueKind} · {action.Evaluation}", ui.Muted));
        master.AddChild(LayoutSwitcher(layout));
        _graph.AddChild(master);

        var wires = _graph as ActionGraphEdit;
        wires?.DropWires.Clear();
        // The wires from the action down to its bindings are drawn by the graph (from the action's bottom to each top).
        for (int i = 0; i < containers.Count; i++)
            wires?.DropWires.Add((master, containers[i].Node, i, containers.Count, BindingColour(containers[i].Node)));
        foreach (var (node, port, step) in stepEvents)
            if (step.EventName != null && eventPorts.TryGetValue(step.EventName, out int to))
                _graph.ConnectNode(node.Name, port, master.Name, to);

        if (_selectAfterBuild != null && !_items.ContainsKey(_selectedKey)) _selectedKey = string.Empty;
        _selectAfterBuild = null;
        _status.Text = hidden > 0 && mappings.Count == 0 ? $"{layout.Name} changes none of this action's bindings ({hidden} hidden by Changed only)."
            : mappings.Count == 0 ? "No bindings in the shown contexts: + Binding on the action."
            : layout != null ? $"Click a block to edit it on the right; right-click a binding for its {layout.Name} menu (reset, disable, copy to another layout).{(hidden > 0 ? $" {hidden} unchanged hidden." : string.Empty)}"
            : "Click a block to edit it on the right. + in a group adds to it; + Step adds a macro step. Delete removes a selected binding.";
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
        if (!onAction && item.Binding != null && Host?.EditingLayout != null
            && Host.LayoutOwner(item.Path, item.Binding, triggers ? BindingOverrideFields.Triggers : BindingOverrideFields.Modifiers, null) is { } inLayout)
        {
            // In a layout: its own list (copied from what it inherits on the first edit).
            StringName name = triggers ? ActionBinding.PropertyName.Triggers : ActionBinding.PropertyName.Modifiers;
            var was = inLayout.Get(name).AsGodotArray();
            var edited = was.Duplicate();
            change(edited);
            Host.EditLayout(label, u =>
            {
                u.AddDoProperty(inLayout, name, edited);
                u.AddUndoProperty(inLayout, name, was);
            });
            return;
        }
        if (onAction && CurrentAction != null && Host?.EditingLayout != null
            && Host.ActionLayoutOwner(CurrentAction, triggers ? ActionOverrideFields.Triggers : ActionOverrideFields.Modifiers, null) is { } actionInLayout)
        {
            // In a layout: its own copy of the action's list (made on the first edit).
            StringName name = triggers ? ActionLayoutOverride.PropertyName.Triggers : ActionLayoutOverride.PropertyName.Modifiers;
            var was = actionInLayout.Get(name).AsGodotArray();
            var edited = was.Duplicate();
            change(edited);
            Host.EditLayout(label, u =>
            {
                u.AddDoProperty(actionInLayout, name, edited);
                u.AddUndoProperty(actionInLayout, name, was);
            });
            return;
        }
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

    // Which property of a binding an item belongs to: its input, its modifiers, or its triggers (a macro's steps included).
    private static BindingOverrideFields FieldOf(GraphKind kind) => kind switch
    {
        GraphKind.Input => BindingOverrideFields.Source,
        GraphKind.Modifier => BindingOverrideFields.Modifiers,
        _ => BindingOverrideFields.Triggers,
    };

    private void SetOn(GraphItem item, GodotObject target, StringName property, Variant value, string label)
    {
        bool onAction = item.Kind is GraphKind.Action or GraphKind.ActionModifier or GraphKind.ActionTrigger or GraphKind.ActionEvent;
        if (!onAction && item.Binding != null && item.Path != null && Host?.EditingLayout != null)
        {
            bool sourceOfBinding = ReferenceEquals(target, item.Binding) && property == ActionBinding.PropertyName.Source;
            if (!ReferenceEquals(target, item.Binding) || sourceOfBinding)
            {
                // In a layout: the layout's copy (made on the first edit) is changed, never what the base shares.
                var copies = new Dictionary<Resource, Resource>();
                var inLayout = Host.LayoutOwner(item.Path, item.Binding, sourceOfBinding ? BindingOverrideFields.Source : FieldOf(item.Kind), copies);
                if (inLayout != null)
                {
                    var edited = sourceOfBinding ? inLayout : target is Resource original && copies.TryGetValue(original, out var copy) ? copy : target;
                    Host.EditLayout(label, u =>
                    {
                        u.AddDoProperty(edited, property, value);
                        u.AddUndoProperty(edited, property, edited.Get(property));
                    });
                    return;
                }
            }
            // The binding's own fields in the panel edit the base; its layout card above them overrides modes, controllers and rebinding.
        }
        if (onAction && CurrentAction is { } act && Host?.EditingLayout != null)
        {
            ActionLayoutOverride own = null;
            GodotObject edited = target;
            if (ReferenceEquals(target, act))
            {
                // How the bindings add up is the layout's to change; the action's other settings are the same everywhere.
                if (property == EnhancedInputAction.PropertyName.Accumulation)
                {
                    own = Host.ActionLayoutOwner(act, ActionOverrideFields.Accumulation, null);
                    edited = own;
                    property = ActionLayoutOverride.PropertyName.Accumulation;
                }
            }
            else if (item.Kind is GraphKind.ActionModifier or GraphKind.ActionTrigger or GraphKind.ActionEvent)
            {
                var field = item.Kind switch
                {
                    GraphKind.ActionModifier => ActionOverrideFields.Modifiers,
                    GraphKind.ActionTrigger => ActionOverrideFields.Triggers,
                    _ => ActionOverrideFields.Events,
                };
                var copies = new Dictionary<Resource, Resource>();
                own = Host.ActionLayoutOwner(act, field, copies);
                if (target is Resource original && copies.TryGetValue(original, out var copy)) edited = copy;
            }
            if (own != null && edited != null)
            {
                Host.EditLayout(label, u =>
                {
                    u.AddDoProperty(edited, property, value);
                    u.AddUndoProperty(edited, property, edited.Get(property));
                });
                return;
            }
        }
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
        if (Host?.EditingLayout != null)
        {
            // In a layout: its own bindings are deleted, the others disabled there (the base keeps them).
            Host.RemoveInLayout(path, bindings);
            return;
        }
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
        _selectAfterBuild = binding;
        if (Host.EditingLayout != null)
        {
            Host.AddInLayout(path, binding);   // a binding of the layout only
            return;
        }
        var bindings = new Godot.Collections.Array<ActionBinding>(context.Bindings) { binding };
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
                _form.AddChild(ui.Subheading($"Binding in {context?.Name}"));
                var glyph = GlyphPreview(binding);
                if (glyph != null) _form.AddChild(glyph);
                var inputRow = ui.Row(6);
                Button pick = null;
                pick = ui.Button(binding.Source == null || binding.Source.Kind == SourceKind.None ? "Pick input…" : InputPrompts.GetName(binding.Source),
                    () => Host?.PickInput(item.Path, binding, pick), "Keyboard", "Pick the input from the list (keyboard, mouse, gamepad, joysticks, MIDI, touch…) or press it");
                pick.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                inputRow.AddChild(new Label { Text = "Input" });
                inputRow.AddChild(pick);
                _form.AddChild(inputRow);
                // In a layout: its modes, controllers and rebind slot there (the base's are its own fields, below in the base).
                var layoutCard = Host?.LayoutBindingCard(item.Path, binding);
                if (layoutCard != null) _form.AddChild(layoutCard);
                // As in the Mappings tab: groups and rebinding; controllers, glyphs and the rest stay there.
                _form.AddChild(PropertyForm.Build(binding, form, new[]
                {
                    layoutCard != null ? nameof(ActionBinding.Groups) : string.Empty, layoutCard != null ? nameof(ActionBinding.RebindId) : string.Empty,
                    nameof(ActionBinding.Action), nameof(ActionBinding.Modifiers), nameof(ActionBinding.Triggers), nameof(ActionBinding.Source),
                    nameof(ActionBinding.Id), nameof(ActionBinding.Controllers), nameof(ActionBinding.PromptGlyph), nameof(ActionBinding.PromptGlyphsByFamily),
                    nameof(ActionBinding.PromptTint), nameof(ActionBinding.PromptFlair), nameof(ActionBinding.RebindCategory), nameof(ActionBinding.RebindFormerIds),
                    binding.Action?.ValueKind == ActionValueKind.Enum ? string.Empty : nameof(ActionBinding.OptionId),
                }));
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
                more.AddChild(ui.Button("Glyphs…", () => Host?.ShowGlyphs(item.Path, binding), "Image", "This binding's prompt glyph and the dock's glyph preview (the Mappings tab's Glyph selection)"));
                more.AddChild(ui.Button("Remove binding", () => RemoveMappings(item.Path, new List<ActionBinding> { binding }), "Remove"));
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
                row.AddChild(ui.Button("As graph", () => OpenAsGraph(item), "GraphEdit", "Edit the steps as a free graph"));
                _form.AddChild(row);
                _form.AddChild(ui.Button("Remove macro", () => { _selectedKey = string.Empty; EditList(item, true, "Remove macro", l => l.RemoveAt(item.Index)); }, "Remove"));
                break;
            }
            case GraphKind.Step:
            {
                var step = (SequenceNode)item.Target;
                var macroTrigger = item.Binding.Triggers[item.Index] as SequenceTrigger;
                _form.AddChild(ui.Subheading($"Step {item.Stage + 1}{(item.Alt > 0 ? " (alternative)" : string.Empty)}: {StepTitle(step)}"));
                string summary = StackEntryInfo.SummaryOf(step.GetType());
                if (summary.Length > 0) _form.AddChild(ui.MutedLabel(summary, small: true, wrap: true));
                var actionEvents = ActionInLayout(action).Events;
                if (step is EventNode eventStep && actionEvents.Count > 0)
                {
                    var raises = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Raise one of the action's events (shared by every binding)" };
                    raises.AddItem("(its own)");
                    for (int e = 0; e < actionEvents.Count; e++)
                    {
                        raises.AddItem(actionEvents[e]?.Name.ToString() ?? "(empty)");
                        if (actionEvents[e] != null && actionEvents[e].Name == eventStep.EventName && eventStep.Kind == SequenceEventKind.Event) raises.Selected = e + 1;
                    }
                    raises.ItemSelected += index =>
                    {
                        if (index <= 0) return;
                        SetOn(item, eventStep, EventNode.PropertyName.EventName, actionEvents[(int)index - 1].Name, "Raise event");
                    };
                    var raiseRow = ui.Row(6);
                    raiseRow.AddChild(new Label { Text = "Raises" });
                    raiseRow.AddChild(raises);
                    _form.AddChild(raiseRow);
                }
                _form.AddChild(PropertyForm.Build(step, form, new[] { nameof(TriggerNode.Triggers) }));
                if (step.TakesValue) _form.AddChild(ui.MutedLabel("Its triggers and the modifiers on its value are in its box: + adds, click one to edit it.", small: true, wrap: true));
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
            case GraphKind.ActionEvent:
            {
                var shared = (ActionEvent)item.Target;
                _form.AddChild(ui.Subheading($"Event: {shared.Name}"));
                _form.AddChild(ui.MutedLabel("Shared by every binding of the action. It runs at its moment, or when a macro's Event step names it. "
                                             + "Your game gets it as SequenceEvent, with when it ran and, for a failed macro, why.", small: true, wrap: true));
                _form.AddChild(PropertyForm.Build(shared, form));
                int index = item.Index;
                _form.AddChild(ui.Button("Remove event", () => { _selectedKey = string.Empty; EditActionEvents(action, l => l.RemoveAt(index), "Remove event"); }, "Remove"));
                break;
            }
            case GraphKind.StepTrigger when item.Binding.Triggers[item.Index] is SequenceTrigger { Sequence: not null } owner:
            {
                var step = owner.Sequence.Find(((SequenceNode)SelectedStepOf(item, owner))?.Id ?? -1) as TriggerNode;
                var trigger = (InputTrigger)item.Target;
                _form.AddChild(ui.Subheading(trigger == null ? "(empty slot)" : InspectorName(trigger.GetType())));
                if (trigger != null)
                {
                    _form.AddChild(ui.MutedLabel(StackEntryInfo.SummaryOf(trigger.GetType()), small: true, wrap: true));
                    _form.AddChild(PropertyForm.Build(trigger, form));
                }
                if (step != null)
                {
                    var row = ui.Row(6);
                    Button change = null;
                    change = ui.Button("Change…", () => Picker.Open(change, "Pick another trigger.", BindingEditing.TriggerTypes.Where(t => t != typeof(SequenceTrigger)).ToList(),
                        StackEntryInfo.TriggerCategories, ui.Trigger, type =>
                        {
                            var made = (InputTrigger)Activator.CreateInstance(type);
                            _selectAfterBuild = made;
                            SetStepTriggers(item, step, l => l[item.Sub] = made, $"Change to {InspectorName(type)}");
                        }), "Reload");
                    row.AddChild(change);
                    row.AddChild(ui.Button("Remove", () => { _selectedKey = string.Empty; SetStepTriggers(item, step, l => l.RemoveAt(item.Sub), "Remove trigger"); }, "Remove"));
                    _form.AddChild(row);
                }
                break;
            }
            case GraphKind.StepModifier when item.Binding.Triggers[item.Index] is SequenceTrigger { Sequence: not null } owner:
            {
                var modifierNode = (ModifierNode)item.Target;
                var modifier = modifierNode.Modifier;
                _form.AddChild(ui.Subheading(modifier == null ? "(no modifier)" : InspectorName(modifier.GetType())));
                _form.AddChild(ui.MutedLabel("On the step's value: it changes what this step reads.", small: true, wrap: true));
                if (modifier != null) _form.AddChild(PropertyForm.Build(modifier, form));
                var row = ui.Row(6);
                Button change = null;
                change = ui.Button("Change…", () => Picker.Open(change, "Pick another modifier.", BindingEditing.ModifierTypes.ToList(), StackEntryInfo.ModifierCategories, ui.Modifier, type =>
                {
                    var made = (InputModifier)Activator.CreateInstance(type);
                    _selectAfterBuild = modifierNode;
                    SetOn(item, modifierNode, ModifierNode.PropertyName.Modifier, made, $"Change to {InspectorName(type)}");
                }), "Reload");
                row.AddChild(change);
                row.AddChild(ui.Button("Remove", () => RemoveStepModifier(item, owner.Sequence, modifierNode), "Remove"));
                _form.AddChild(row);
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
                    _form.AddChild(ui.Button("Edit the macro's steps…", () => OpenAsGraph(item), "GraphEdit"));
                int listCount = item.Kind is GraphKind.ActionModifier or GraphKind.ActionTrigger
                    ? (trigger ? ActionInLayout(action).Triggers.Count : ActionInLayout(action).Modifiers.Count)
                    : item.Binding.Get(trigger ? ActionBinding.PropertyName.Triggers : ActionBinding.PropertyName.Modifiers).AsGodotArray().Count;
                var row = ui.Row(6);
                var earlier = ui.Button("Earlier", () => Move(item, trigger, -1), "MoveLeft", "Run it before the one before it");
                earlier.Disabled = item.Index == 0;
                var later = ui.Button("Later", () => Move(item, trigger, 1), "MoveRight", "Run it after the one after it");
                later.Disabled = item.Index >= listCount - 1;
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
                if (Host?.ActionLayoutCard(action) is { } layoutCard)
                {
                    // In a layout: what it changes about the action; the fields under it edit the action itself (Adds up excepted).
                    _form.AddChild(ui.Subheading($"In {Host.EditingLayout.Name}"));
                    _form.AddChild(layoutCard);
                    _form.AddChild(ui.MutedLabel($"The fields below are the action's own, the same in every layout; Adds up, and the modifiers, triggers and events on the node, change {Host.EditingLayout.Name}'s copy.", small: true, wrap: true));
                }
                _form.AddChild(PropertyForm.Build(action, form, new[] { nameof(EnhancedInputAction.Modifiers), nameof(EnhancedInputAction.Triggers) }));
                var row = ui.Row(6);
                Button addModifier = null, addTrigger = null;
                addModifier = ui.Button("Add modifier…", () => OpenChainList(addModifier, null, item, ActionInLayout(action).Modifiers.Count, triggers: false), "Add");
                addTrigger = ui.Button("Add trigger…", () => OpenChainList(addTrigger, null, item, -1, modifiers: false), "Add");
                row.AddChild(addModifier);
                row.AddChild(addTrigger);
                _form.AddChild(row);
                break;
            }
        }
    }

    // The step a step-trigger item belongs to (its stage and alternative).
    private static Resource SelectedStepOf(GraphItem item, SequenceTrigger owner)
    {
        var stages = owner.Sequence == null ? null : SequenceStages.Of(owner.Sequence);
        return stages != null && item.Stage >= 0 && item.Stage < stages.Count && item.Alt >= 0 && item.Alt < stages[item.Stage].Count ? stages[item.Stage][item.Alt] : null;
    }

    private void EditActionEvents(EnhancedInputAction action, Action<Godot.Collections.Array<ActionEvent>> change, string label)
    {
        if (Host?.EditingLayout != null && Host.ActionLayoutOwner(action, ActionOverrideFields.Events, null) is { } inLayout)
        {
            // In a layout: its own copy of the events (made on the first edit).
            var was = inLayout.Events;
            var edited = new Godot.Collections.Array<ActionEvent>(was);
            change(edited);
            Host.EditLayout(label, u =>
            {
                u.AddDoProperty(inLayout, ActionLayoutOverride.PropertyName.Events, edited);
                u.AddUndoProperty(inLayout, ActionLayoutOverride.PropertyName.Events, was);
            });
            return;
        }
        var copy = new Godot.Collections.Array<ActionEvent>(action.Events ?? new Godot.Collections.Array<ActionEvent>());
        change(copy);
        Host?.EditAction(action, label, u =>
        {
            u.AddDoProperty(action, EnhancedInputAction.PropertyName.Events, copy);
            u.AddUndoProperty(action, EnhancedInputAction.PropertyName.Events, action.Events);
        });
    }

    private void AddActionEvent(EnhancedInputAction action)
    {
        int n = ActionInLayout(action).Events.Count + 1;
        var made = ActionEvent.Named($"{action.Name}_event{n}");
        _selectAfterBuild = made;
        EditActionEvents(action, l => l.Add(made), "Add event");
    }

    // An action's own settings as the editing layout has them (the action's own in the base).
    private ResolvedAction ActionInLayout(EnhancedInputAction action) => InputBindingLayout.ResolveAction(Host?.EditingLayout, action);

    // The binding's prompt glyphs as the game would show them (generic pad style), for the panel.
    private static Control GlyphPreview(ActionBinding binding)
    {
        var strip = InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 32, GlyphTone.Light, Colors.White);
        return strip == null ? null : new TextureRect { Texture = strip, StretchMode = TextureRect.StretchModeEnum.KeepAspect, CustomMinimumSize = new Vector2(0, 32), TooltipText = "Its prompt glyphs" };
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
