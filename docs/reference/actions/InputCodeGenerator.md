# InputCodeGenerator

Writes a strongly typed C# class for an `EnhancedInputConfig`, so game code names actions and mapping contexts as members instead of strings or hand-assigned resources:  The class has one property per action and one nested class per mapping context (with that context's actions). Members are resolved by stable id when the class is created, so renaming a display name does not break code; renaming an id keeps working through its former ids. Regenerate after adding, removing or renaming actions or mapping contexts (the config's Inspector and the Enhanced Input dock have a button). The output is deterministic, so it diffs cleanly in version control.

[API reference for InputCodeGenerator](xref:GodotEnhancedInput.InputCodeGenerator).

## Related guide

[getting started](../../getting-started.md)
