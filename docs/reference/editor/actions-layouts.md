# Actions & Layouts

Use this workspace to see an action across contexts and compare the effective bindings for a layout.

- Select **Base** to edit the shared resources, or select a layout to edit its overrides. **Overridden only** filters to actions changed by that layout. Use the device filter to limit visible sources.
- Select an action to edit its value kind, accumulation, pause behavior, and structured ownership. Switch to the Inspector to edit all fields, including options, events, and action-level processing.
- Add a binding in the target context. Use **Change input**, **Disable in layout**, **Enable in layout**, or **Reset to inherited** for a binding. A binding added by a layout can be deleted locally.
- Use the layout menu to rename, duplicate, compare with the parent, reset overrides, import or export, or delete a layout. **Separate shared binding ids** helps when copies of an ID need to be independently edited.

Layouts inherit from a parent or the base bindings. A context-qualified override affects that binding in its own context. Check the comparison with the parent before saving edits that should apply to more than one context.

See [binding layouts](../../layouts.md) and [action resources](../actions/EnhancedInputAction.md).

![Actions and Layouts workspace with an action selected](../../assets/editor/workspace-actions-layouts.png)

## API reference

- [EnhancedInputAction](xref:GodotEnhancedInput.EnhancedInputAction)
- [EnhancedInputConfig](xref:GodotEnhancedInput.EnhancedInputConfig)
- [InputBindingLayout](xref:GodotEnhancedInput.InputBindingLayout)
- [ResolvedBinding](xref:GodotEnhancedInput.ResolvedBinding)
