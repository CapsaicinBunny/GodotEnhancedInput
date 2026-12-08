# Mappings

Use Mappings to edit the connection from a physical or virtual input to a game action.

1. Select the mapping context and the binding you want to edit, or add a binding and choose its action.
2. In **Input**, choose a source from the searchable picker, enter a path, or use **Listen** to capture an input. Build a chord or axis composite when several controls contribute to the same binding.
3. Set the device and group filters, direction and input parameters, then add modifiers and triggers to the binding. Use **Glyphs** to set its prompt artwork and rebind fields to expose it in the controls menu.
4. Open **Graph** to work on the same binding as a macro or inspect its steps. Changes in both workspaces use the same resources and support undo.

The selected layout determines whether you are editing a base binding or an override. If the layout inherits a binding, reset the local override to restore its inherited fields. Assign a shared rebind ID deliberately when one controls-menu setting should affect several bindings.

See [sources](../../sources-and-devices.md), [layouts](../../layouts.md), [rebinding](../../rebinding.md), [modifiers](../modifiers/index.md), and [triggers](../triggers/index.md).

![Mappings workspace showing the Gameplay context and its input bindings](../../assets/editor/workspace-mappings.png)

## API reference

- [ActionBinding](xref:GodotEnhancedInput.ActionBinding)
- [EnhancedInputMappingContext](xref:GodotEnhancedInput.EnhancedInputMappingContext)
- [InputSourcePath](xref:GodotEnhancedInput.InputSourcePath)
- [BindingEditing](xref:GodotEnhancedInput.BindingEditing)
