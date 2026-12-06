#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// <b>Sequences</b>: macros as graphs (<see cref="SequenceWorkspace"/>). The dock is its host: it lists the contexts and
/// actions, makes edits undoable and saves the context after them.
/// </summary>
public partial class EnhancedInputDock : ISequenceHost
{
    private const int TabSequences = 8;

    private Control BuildSequencesTab() => new SequenceWorkspace { Name = "SequenceWorkspace" };

    private SequenceWorkspace Sequences => Named<SequenceWorkspace>("SequenceWorkspace");

    /// <summary>Shows a mapping's Sequence trigger in the Graph tab.</summary>
    private void OpenSequence(string path, int binding, int trigger)
    {
        _tabs.CurrentTab = TabSequences;
        Sequences?.Open(path, binding, trigger);
    }

    /// <summary>Replaces a combo with the sequence it stands for, and opens it.</summary>
    private void ConvertToSequence(int triggerIndex)
    {
        var binding = SelectedBinding();
        if (binding?.Triggers == null || triggerIndex >= binding.Triggers.Count || binding.Triggers[triggerIndex] is not ComboTrigger combo) return;
        var triggers = new Godot.Collections.Array<InputTrigger>(binding.Triggers);
        triggers[triggerIndex] = new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(combo) };
        Change("Convert combo to sequence", binding, ActionBinding.PropertyName.Triggers, triggers);
        OpenSequence(_selectedPath, _selectedIndex, triggerIndex);
    }

    // ------------------------------------------------------------------
    //  Combos become macros
    // ------------------------------------------------------------------

    /// <summary>
    /// Every combo trigger in the project's mapping contexts, actions and layouts becomes the macro it stands for
    /// (<see cref="SequenceBuilder.FromCombo"/>: its steps in order with their time limits, its cancel actions as Cancel
    /// When), so it shows and is edited in the Graph like any macro: one undoable step, and the files are saved. Only when
    /// asked (the Problems tab's *Convert combos to macros…*, after a confirmation saying what a macro cannot keep): a
    /// combo's tolerance (steps in either order) and its restarting on a step out of turn have no macro form. With
    /// <paramref name="apply"/> off it only counts: the combos, those with a tolerance, and incomplete ones (their macro
    /// keeps the empty step, so it does not fire either).
    /// </summary>
    private int ConvertCombosToMacros(bool apply, out int tolerant, out int incomplete)
    {
        int withTolerance = 0, unfinished = 0;
        var changes = new List<(GodotObject Owner, StringName Property, Godot.Collections.Array<InputTrigger> Before, Godot.Collections.Array<InputTrigger> After)>();
        var contextPaths = new List<string>();
        var actionPaths = new List<string>();
        var configPaths = new List<string>();
        int combos = 0;

        Godot.Collections.Array<InputTrigger> Converted(Godot.Collections.Array<InputTrigger> triggers)
        {
            if (triggers == null || !triggers.Any(t => t != null && t.GetType() == typeof(ComboTrigger))) return null;
            var after = new Godot.Collections.Array<InputTrigger>();
            foreach (var trigger in triggers)
            {
                if (trigger is ComboTrigger combo && trigger.GetType() == typeof(ComboTrigger))
                {
                    after.Add(new SequenceTrigger { Sequence = SequenceBuilder.FromCombo(combo) });
                    combos++;
                    if (combo.ToleranceSeconds > 0f) withTolerance++;
                    if (combo.Steps.Count == 0 || combo.Steps.Any(step => step?.Action == null)) unfinished++;
                }
                else after.Add(trigger);
            }
            return after;
        }
        void Note(List<string> paths, string path)
        {
            if (!string.IsNullOrEmpty(path) && !paths.Contains(path)) paths.Add(path);
        }

        foreach (var (path, context) in _contexts)
            foreach (var binding in context.Bindings)
                if (binding != null && Converted(binding.Triggers) is { } after)
                {
                    changes.Add((binding, ActionBinding.PropertyName.Triggers, binding.Triggers, after));
                    Note(contextPaths, path);
                }
        foreach (var (path, action) in _actionFiles)
            if (Converted(action.Triggers) is { } after)
            {
                changes.Add((action, EnhancedInputAction.PropertyName.Triggers, action.Triggers, after));
                Note(actionPaths, path);
            }
        foreach (var (path, config) in _configs)
            foreach (var layout in config.Layouts)
            {
                if (layout == null) continue;
                foreach (var own in layout.Overrides)
                {
                    if (own == null) continue;
                    foreach (var o in own.Bindings)
                        if (o != null && Converted(o.Triggers) is { } after)
                        {
                            changes.Add((o, BindingLayoutOverride.PropertyName.Triggers, o.Triggers, after));
                            Note(configPaths, path);
                        }
                    foreach (var added in own.Added)
                        if (added != null && Converted(added.Triggers) is { } after)
                        {
                            changes.Add((added, ActionBinding.PropertyName.Triggers, added.Triggers, after));
                            Note(configPaths, path);
                        }
                }
                foreach (var o in layout.Actions)
                    if (o != null && Converted(o.Triggers) is { } after)
                    {
                        changes.Add((o, ActionLayoutOverride.PropertyName.Triggers, o.Triggers, after));
                        Note(configPaths, path);
                    }
            }
        tolerant = withTolerance;
        incomplete = unfinished;
        if (!apply || changes.Count == 0) return combos;

        string label = $"Convert {Plural(combos, "combo")} to macros";
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        foreach (var (owner, property, before, after) in changes)
        {
            undo.AddDoProperty(owner, property, after);
            undo.AddUndoProperty(owner, property, before);
        }
        var files = new string[][] { contextPaths.ToArray(), actionPaths.ToArray(), configPaths.ToArray() };
        undo.AddDoMethod(this, MethodName.SaveConvertedFiles, files[0], files[1], files[2]);
        undo.AddUndoMethod(this, MethodName.SaveConvertedFiles, files[0], files[1], files[2]);
        undo.CommitAction();
        SetStatus($"{label}: edit them in the Graph tab. Ctrl+Z puts the combos back. (A combo's tolerance and its restart on a step out of turn have no macro form.)");
        return combos;
    }

    /// <summary>The Problems tab's *Convert combos to macros…*: says what changes and what a macro cannot keep, then converts.</summary>
    private void ConfirmConvertCombos()
    {
        int combos = ConvertCombosToMacros(apply: false, out int tolerant, out int incomplete);
        if (combos == 0)
        {
            SetStatus("No combos to convert.");
            return;
        }
        var text = $"{Plural(combos, "combo")} in the project's mapping contexts, actions and layouts become macros, edited in the Graph tab. The files are saved; Ctrl+Z puts the combos back.\n\n"
            + "A macro has no tolerance (steps in either order) and ignores a stray press instead of starting over.";
        if (tolerant > 0) text += $" {Plural(tolerant, "combo")} {(tolerant == 1 ? "uses" : "use")} a tolerance and will need the steps in order.";
        if (incomplete > 0) text += $" {Plural(incomplete, "combo")} {(incomplete == 1 ? "has" : "have")} an empty step: the macro keeps it empty, so it does not fire until it is filled in.";
        Confirm("Convert combos to macros?", text, () => ConvertCombosToMacros(apply: true, out _, out _));
    }

    /// <summary>Shows *Convert combos to macros…* in the Problems tab only while the project has combos.</summary>
    private void UpdateConvertCombosButton()
    {
        if (FindChild(ConvertCombosName, true, false) is Button button)
            button.Visible = ConvertCombosToMacros(apply: false, out _, out _) > 0;
    }

    private const string ConvertCombosName = "ConvertCombos";

    // Saves what a combo conversion (or its undo) changed: contexts, action files and configs (layouts).
    private void SaveConvertedFiles(string[] contexts, string[] actions, string[] configs)
    {
        foreach (var path in contexts) SaveContext(path);
        foreach (var path in actions)
            if (_actionFiles.FirstOrDefault(a => a.Path == path).Action is { } action)
            {
                var error = ResourceSaver.Save(action, path);
                if (error != Error.Ok) SetStatus($"Could not save {path}: {error}");
            }
        foreach (var path in configs)
            if (_configs.FirstOrDefault(c => c.Path == path).Config is { } config) SaveLayouts(config);
        RebuildBindings();
        Sequences?.Refresh();
    }

    DockUi ISequenceHost.SequenceUi => _ui;

    IEnumerable<(string Path, EnhancedInputMappingContext Context)> ISequenceHost.SequenceContexts() => ShownContexts();

    IReadOnlyList<EnhancedInputAction> ISequenceHost.SequenceActions() => AllActions();

    string ISequenceHost.SelectedContextPath => _selectedPath;

    InputBindingLayout ISequenceHost.EditingLayout => EditingLayout;

    GodotObject ISequenceHost.LayoutOwner(string path, ActionBinding binding, BindingOverrideFields field, Dictionary<Resource, Resource> copies)
        => LayoutOwnerOf(ContextAt(path), binding, field, copies);

    ActionLayoutOverride ISequenceHost.ActionLayoutOwner(EnhancedInputAction action, ActionOverrideFields field, Dictionary<Resource, Resource> copies)
        => ActionLayoutOwnerOf(action, field, copies);

    Control ISequenceHost.ActionLayoutCard(EnhancedInputAction action)
        => EditingLayout is { } layout && action != null ? ActionLayoutCard(layout, action) : null;

    Control ISequenceHost.LayoutBindingCard(string path, ActionBinding binding)
    {
        var layout = EditingLayout;
        var context = ContextAt(path);
        if (layout == null || context == null || binding == null) return null;
        return LayoutBindingSettings(layout, context, binding, layout.Resolve(context, binding));
    }

    IReadOnlyList<LayoutIssue> ISequenceHost.SequenceLayoutIssues()
        => EditingLayout is { } layout ? InputBindingLayout.Validate(ConfigOfLayout(layout)) : System.Array.Empty<LayoutIssue>();

    void ISequenceHost.EditLayout(string label, Action<EditorUndoRedoManager> fill)
    {
        if (EditingLayout is not { } layout || ConfigOfLayout(layout) is not { } config) return;
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        fill(undo);
        undo.AddDoMethod(this, MethodName.SaveLayouts, config);
        undo.AddUndoMethod(this, MethodName.SaveLayouts, config);
        undo.CommitAction();
    }

    void ISequenceHost.RemoveInLayout(string path, IReadOnlyList<ActionBinding> bindings)
    {
        var layout = EditingLayout;
        var context = ContextAt(path);
        if (layout == null || context == null || bindings.Count == 0) return;
        foreach (var binding in bindings) PinBindingId(binding);
        EditLayouts(layout, bindings.Count == 1 ? $"Remove mapping in {layout.Name}" : $"Remove mappings in {layout.Name}", () =>
        {
            foreach (var binding in bindings)
            {
                if (layout.RemoveAddedBinding(context, binding)) continue;
                layout.SetEnabled(context, binding, false);
            }
        });
    }

    void ISequenceHost.AddInLayout(string path, ActionBinding binding)
    {
        var layout = EditingLayout;
        var context = ContextAt(path);
        if (layout == null || context == null || binding == null) return;
        EditLayouts(layout, $"Map {binding.Action?.GetDisplayName()} in {layout.Name}", () => layout.AddBinding(context, binding));
    }

    void ISequenceHost.EditContext(string path, string label, Action<EditorUndoRedoManager> fill)
    {
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        fill(undo);
        undo.AddDoMethod(this, MethodName.SaveContext, path);
        undo.AddUndoMethod(this, MethodName.SaveContext, path);
        undo.CommitAction();
    }

    void ISequenceHost.EditAction(EnhancedInputAction action, string label, Action<EditorUndoRedoManager> fill)
    {
        if (action == null) return;
        var undo = _plugin.GetUndoRedo();
        undo.CreateAction(label);
        fill(undo);
        undo.AddDoMethod(this, MethodName.SaveAction, action);
        undo.AddUndoMethod(this, MethodName.SaveAction, action);
        undo.CommitAction();
    }

    /// <summary>Shows an action's graph with a mapping, modifier or trigger selected (instead of the Inspector).</summary>
    private void ShowInGraph(EnhancedInputAction action, Resource select)
    {
        if (action == null) return;
        _tabs.CurrentTab = TabSequences;
        Sequences?.ShowAction(action, select);
    }

    void ISequenceHost.PickInput(string path, ActionBinding binding, Control anchor)
    {
        // In a layout, the input goes to the layout (the binding itself when the layout added it).
        if (EditingLayout is { } layout && ContextAt(path) is { } inLayout && binding != null)
        {
            var resolved = layout.Resolve(inLayout, binding);
            OpenLayoutInputPicker($"Choose the input of {binding.Action?.Name} in {layout.Name} ({inLayout.Name}).", resolved.Source, source =>
            {
                if (source == null) return;
                if (resolved.AddedBy == layout) EditLayouts(layout, $"Set input of {binding.Action?.Name} in {layout.Name}", () => binding.Source = source);
                else EditLayouts(layout, $"Override input of {binding.Action?.Name} in {layout.Name}", () => layout.SetSource(inLayout, binding, source), pin: binding);
            }, anchor);
            return;
        }
        // The input menu works on the selected binding: select it (without leaving the Graph tab), then open the menu.
        var context = ContextAt(path);
        if (context == null || binding == null) return;
        _selectedPath = path;
        _selectedIndex = context.Bindings.IndexOf(binding);
        _groupSelected = false;
        OpenInputPicker(-1, anchor);
    }

    void ISequenceHost.ShowGlyphs(string path, ActionBinding binding)
    {
        var context = ContextAt(path);
        if (context == null || binding == null) return;
        SelectMapping(path, context.Bindings.IndexOf(binding));
        // Open the Glyph selection section and bring it into view.
        if (Named<Control>("GlyphSection") is { } section)
        {
            foreach (var child in section.FindChildren("*", "MarginContainer", true, false))
                if (child is Control content) content.Visible = true;
            for (Node node = section.GetParent(); node != null; node = node.GetParent())
                if (node is ScrollContainer scroll) { scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, section); break; }
        }
        SetStatus("Glyph selection: this binding's prompt glyph is under \u201cSaved on this mapping\u201d.");
    }

    void ISequenceHost.InspectResource(Resource resource)
    {
        if (resource != null) EditInInspector(resource);
    }

    void ISequenceHost.SequenceStatus(string text) => SetStatus(text);
}
#endif
