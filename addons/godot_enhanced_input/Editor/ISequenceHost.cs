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

    /// <summary>
    /// While a layout is edited: what holds a binding's <paramref name="field"/> (its input, modifiers or triggers) in
    /// it — the binding itself when the layout added it, else the layout's override of it, made on the spot (copy on
    /// write: the copies' originals are noted in <paramref name="copies"/>) when it inherits the field. Null without a layout.
    /// </summary>
    GodotObject LayoutOwner(string path, ActionBinding binding, BindingOverrideFields field, Dictionary<Resource, Resource> copies);

    /// <summary>One undoable edit of the editing layout's resources, saved into its config after it (and after undo and redo).</summary>
    void EditLayout(string label, Action<EditorUndoRedoManager> fill);

    /// <summary>Removes bindings in the editing layout: deletes those it added, disables the others there (the base keeps them).</summary>
    void RemoveInLayout(string path, IReadOnlyList<ActionBinding> bindings);

    /// <summary>Adds a binding that exists only in the editing layout.</summary>
    void AddInLayout(string path, ActionBinding binding);

    /// <summary>The layouts of the shown config, in order (the editing layout is one of them, or null for the base).</summary>
    IReadOnlyList<InputBindingLayout> SequenceLayouts();

    /// <summary>Edits another layout (null: the base bindings): Actions &amp; Layouts, Mappings and Graph all follow.</summary>
    void SelectLayout(InputBindingLayout layout);

    /// <summary>Opens the Create Layout dialog.</summary>
    void NewLayout();

    /// <summary>
    /// While a layout is edited: a binding's layout menu at a screen position — change its input, override it,
    /// view what it inherits, reset, disable, copy to another layout, delete it when the layout added it.
    /// </summary>
    void LayoutBindingMenu(string path, ActionBinding binding, Control anchor, Vector2 screen);

    /// <summary>
    /// While a layout is edited: the layout's override of an action's own <paramref name="field"/> (modifiers,
    /// triggers, events or accumulation), made on the spot with copies when it inherits the field (copy on write).
    /// Null without a layout.
    /// </summary>
    ActionLayoutOverride ActionLayoutOwner(EnhancedInputAction action, ActionOverrideFields field, Dictionary<Resource, Resource> copies);

    /// <summary>The action's settings in the editing layout (its card: accumulation, modifiers, triggers, events), or null in the base.</summary>
    Control ActionLayoutCard(EnhancedInputAction action);

    /// <summary>A binding's input modes, controllers and rebind slot in the editing layout (overridden there), or null in the base.</summary>
    Control LayoutBindingCard(string path, ActionBinding binding);

    /// <summary>The problems of the shown config's layouts (see <see cref="InputBindingLayout.Validate"/>).</summary>
    IReadOnlyList<LayoutIssue> SequenceLayoutIssues();
}
#endif
