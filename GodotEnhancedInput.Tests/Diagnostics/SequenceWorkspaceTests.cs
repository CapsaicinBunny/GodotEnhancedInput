using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>The macro graph workspace (editor): an edit of a macro that lives in a mapping context goes to the context.</summary>
[Collection("Godot")]
public class SequenceWorkspaceTests
{
    [Fact]
    public void EditingAMacroInAContext_HandsTheEditToTheHost_InsteadOfCallingItself()
    {
        // Before the fix, a macro outside a layout called EditMacro again forever (a stack overflow in the editor).
        var workspace = new SequenceWorkspace();
        try
        {
            var edit = typeof(SequenceWorkspace).GetMethod("EditMacro", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(string), typeof(Action<EditorUndoRedoManager>) });
            edit.Should().NotBeNull();
            var call = () => edit.Invoke(workspace, new object[] { "Change trigger", (Action<EditorUndoRedoManager>)(_ => { }) });
            call.Should().NotThrow("with no layout and no host there is nothing to save, and the call returns");
        }
        finally { workspace.Free(); }
    }
}
