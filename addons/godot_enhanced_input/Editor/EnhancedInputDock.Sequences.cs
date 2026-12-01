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

    /// <summary>Shows a mapping's Sequence trigger in the Sequences tab.</summary>
    private void OpenSequence(string path, int binding, int trigger)
    {
        _tabs.CurrentTab = TabSequences;
        Sequences?.Open(path, binding, trigger);
    }

    /// <summary>Opens the macro of an action in a context (the first one), or makes one.</summary>
    private void OpenMacroFor(EnhancedInputAction action, string path)
    {
        var context = ContextAt(path);
        if (action == null || context == null) return;
        for (int b = 0; b < context.Bindings.Count; b++)
        {
            var binding = context.Bindings[b];
            if (binding?.Action != action || binding.Triggers == null) continue;
            for (int t = 0; t < binding.Triggers.Count; t++)
                if (binding.Triggers[t] is SequenceTrigger) { OpenSequence(path, b, t); return; }
        }
        _tabs.CurrentTab = TabSequences;
        Sequences?.NewMacro(action, path);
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

    void ISequenceHost.InspectResource(Resource resource)
    {
        if (resource != null) EditInInspector(resource);
    }

    void ISequenceHost.SequenceStatus(string text) => SetStatus(text);
}
#endif
