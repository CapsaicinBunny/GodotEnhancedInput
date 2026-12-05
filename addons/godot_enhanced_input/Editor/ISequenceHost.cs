#if TOOLS
using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What the Graph tab needs from the dock it lives in (found by walking up the tree).</summary>
internal interface ISequenceHost
{
    /// <summary>The dock's widgets and colours.</summary>
    DockUi SequenceUi { get; }

    /// <summary>The mapping contexts shown (by file path).</summary>
    IEnumerable<(string Path, EnhancedInputMappingContext Context)> SequenceContexts();

    /// <summary>The project's actions.</summary>
    IReadOnlyList<EnhancedInputAction> SequenceActions();

    /// <summary>The context file selected in the Mappings tab, or null.</summary>
    string SelectedContextPath { get; }

    /// <summary>One undoable edit of resources in a context file, which is saved after it (and after undo and redo).</summary>
    void EditContext(string path, string label, Action<EditorUndoRedoManager> fill);

    /// <summary>One undoable edit of an action, which is saved after it (its file, or the contexts it lives in).</summary>
    void EditAction(EnhancedInputAction action, string label, Action<EditorUndoRedoManager> fill);

    /// <summary>Opens the dock's input menu (searchable, by device) for a binding, under <paramref name="anchor"/>.</summary>
    void PickInput(string path, ActionBinding binding, Control anchor);

    /// <summary>Shows a binding's glyph settings (the Mappings tab's Glyph selection).</summary>
    void ShowGlyphs(string path, ActionBinding binding);

    /// <summary>Opens a resource in the Inspector.</summary>
    void InspectResource(Resource resource);

    /// <summary>Shows a line in the dock's status bar.</summary>
    void SequenceStatus(string text);

    /// <summary>The binding layout being edited (null: the base bindings): the graph shows the bindings as it has them.</summary>
    InputBindingLayout EditingLayout { get; }
}
#endif
