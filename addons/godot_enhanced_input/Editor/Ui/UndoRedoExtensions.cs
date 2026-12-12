#if TOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The undo steps the editor builds again and again: a property set (and set back), a method run after doing and after
/// undoing, and a whole step that saves what it changed.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class UndoRedoExtensions
{
    /// <summary>Sets <paramref name="property"/> to <paramref name="value"/>; undoing gives it back its current value.</summary>
    public static void SetProperty(this EditorUndoRedoManager undo, GodotObject target, StringName property, Variant value)
        => undo.SetProperty(target, property, value, target.Get(property));

    /// <summary>Sets <paramref name="property"/> to <paramref name="value"/>; undoing sets it to <paramref name="was"/>.</summary>
    public static void SetProperty(this EditorUndoRedoManager undo, GodotObject target, StringName property, Variant value, Variant was)
    {
        undo.AddDoProperty(target, property, value);
        undo.AddUndoProperty(target, property, was);
    }

    /// <summary>Runs <paramref name="method"/> with the same arguments after doing and after undoing (a save, a refresh).</summary>
    public static void CallAfter(this EditorUndoRedoManager undo, GodotObject target, StringName method, params Variant[] args)
    {
        undo.AddDoMethod(target, method, args);
        undo.AddUndoMethod(target, method, args);
    }

    /// <summary>
    /// One undo step named <paramref name="label"/>: <paramref name="fill"/> adds its changes, then <paramref name="method"/>
    /// runs after doing and after undoing it (see <see cref="CallAfter"/>). The step is done at once.
    /// </summary>
    public static void Commit(this EditorUndoRedoManager undo, string label, Action<EditorUndoRedoManager> fill, GodotObject target, StringName method, params Variant[] args)
    {
        undo.CreateAction(label);
        fill(undo);
        undo.CallAfter(target, method, args);
        undo.CommitAction();
    }
}
#endif
