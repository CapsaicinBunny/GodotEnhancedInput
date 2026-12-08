# BindingValidator

Looks for mistakes in binding contexts before the game runs: bindings without an action or input, empty modifier and trigger slots, chords and macros that point nowhere, inputs that drive two unrelated actions in one context, ambiguous rebind ids, unnamed or same-named actions, and actions whose value kind cannot be filled by the input bound to them. Used by the editor dock; also handy in a test that keeps a project's contexts clean.

[API reference for BindingValidator](xref:GodotEnhancedInput.BindingValidator).

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
