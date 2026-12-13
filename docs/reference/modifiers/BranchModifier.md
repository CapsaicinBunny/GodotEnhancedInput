# BranchModifier

![Godot Inspector showing the BranchModifier settings](../../assets/editor/BranchModifier.png)

Runs one of several modifier chains as a condition holds — `BranchModifier.Then` or `BranchModifier.Else` by another action triggered, an Enum action on an option, a player setting on, an input mode active, any `InputCondition`; or one of `BranchModifier.Cases` by an Enum action's option — or blends `BranchModifier.Then` and `BranchModifier.Else` by a weight (another action's strength, a fixed number, a setting). An empty chain passes the value through. Each chain keeps its own memory per binding and player; a chain not chosen is not run.

[API reference for BranchModifier](xref:GodotEnhancedInput.BranchModifier).

## Inspector settings

- **Condition**. What is asked.
- **Action**. The action asked about (ActionTriggered, ActionOption, OptionCases), or whose strength blends the chains.
- **Option**. The option id the Enum action must have (ActionOption).
- **Setting**. The player setting that must be on (Setting condition: a yes/no setting such as "invert_look"), or that gives the blend weight (Blend from Setting: 0…1).
- **InputControlScheme**. The input mode id that must be active (InputControlScheme): "gamepad", "keyboard_mouse"…
- **When**. The condition that must hold (Condition): any `InputCondition`, combined freely.
- **Mix**. Choose a chain, or blend Then and Else.
- **WeightFrom**. Where the blend weight comes from (Blend).
- **Weight**. The blend weight (Blend from Fixed): 0 gives Else's result, 1 Then's.
- **Then**. The modifiers run when the condition holds.
- **Cases**. One chain per option of the Enum action (OptionCases).
- **Else**. The modifiers run otherwise (OptionCases: when no case is for the action's option).

## Try it

Create two different scale chains. Toggle the condition or change the option and watch which output appears. In Blend mode, compare weights 0, 0.5, and 1.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
