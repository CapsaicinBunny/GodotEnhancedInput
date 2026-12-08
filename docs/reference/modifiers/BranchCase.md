# BranchCase

![Godot Inspector showing the BranchCase settings](../../assets/editor/BranchCase.png)

One case of a `BranchModifier` in `BranchCondition.OptionCases`: the modifiers run while its Enum action has the option `BranchCase.Option`.

[API reference for BranchCase](xref:GodotEnhancedInput.BranchCase).

## Inspector settings

- **Option**. The option id this case is for (one of the Enum action's `InputEnumOption.Id`s).
- **Modifiers**. The modifiers run while the action has that option.

## Try it

Give each enum option its own case. Switch to an option with no case and verify that the branch's Else chain runs.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
