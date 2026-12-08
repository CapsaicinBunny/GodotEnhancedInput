# RuleCondition

![Godot Inspector showing the RuleCondition settings](../../assets/editor/RuleCondition.png)

A logic rule typed as an expression, for checks the other conditions would need several resources for: `held("aim") and value("brake") > 0.5`, `device() == "Joypad" or flag("precision")`, `(held("lb") or held("rb")) and not triggered("block")`. It is a Godot `Expression`: `and`, `or`, `not`, comparisons, arithmetic and Godot's math functions (`abs`, `clamp`…), with the functions of `RuleScope` to ask about actions, settings, the device, the control scheme and contexts.

A rule that does not parse never holds (the validator reports it). Rules are parsed once, but each step runs Godot's expression interpreter, which is slower than the other conditions and allocates a little: prefer those for conditions checked on many bindings.

Actions are named by literal strings (`held("aim")`), so the player can evaluate the actions a rule reads before it. A name built while the rule runs (`held("a" + x)`) reads nothing, and the validator says so.

Asking a rule is re-entrant: a rule reads another action, whose trigger may ask the same (shared) rule for that action before the first answer is in. Each nesting level has its own parsed expression and scope, made once and kept, so no level overwrites another's player.

[API reference for RuleCondition](xref:GodotEnhancedInput.RuleCondition).

## Inspector settings

- **Rule**. The rule: an expression that is true or false.

## Example

Combine a calibration or accessibility flag with an action condition. Verify each input to the rule individually before testing the combined expression.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
