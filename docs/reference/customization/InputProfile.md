# InputProfile

One player's rebinding choices: for each rebind id, the source that replaces the binding's own. A null source means "cleared" (the binding reads nothing). Ids that no current binding uses are kept, so a profile survives contexts that are not loaded yet. It also keeps the player's settings and the binding layout they chose (`InputProfile.Layout`).

[API reference for InputProfile](xref:GodotEnhancedInput.InputProfile).

## Related guide

[rebinding](../../rebinding.md)
