# InputUserPrompts.Changed

Refresh labels, glyphs, and control hints when the sources for a user's prompts
may have changed. This includes route and device changes, edits to active
bindings, context changes, layout switches, profiles, and control schemes.

The signal has no arguments and fires at most once at the end of a tick.
Reading prompt text after an edit uses the updated data immediately, even if the
signal is still pending. A handler should reread the prompt because the text
can remain identical after a source change.

Publisher: [InputUserPrompts](../customization/InputUserPrompts.md).

[Generated API reference](xref:GodotEnhancedInput.InputUserPrompts.ChangedEventHandler).
