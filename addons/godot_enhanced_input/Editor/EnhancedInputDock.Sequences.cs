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

    DockUi ISequenceHost.SequenceUi => _ui;

    IEnumerable<(string Path, EnhancedInputMappingContext Context)> ISequenceHost.SequenceContexts() => ShownContexts();

    IReadOnlyList<EnhancedInputAction> ISequenceHost.SequenceActions() => AllActions();

    string ISequenceHost.SelectedContextPath => _selectedPath;

    InputBindingLayout ISequenceHost.EditingLayout => EditingLayout;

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
