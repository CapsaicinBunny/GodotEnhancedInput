# ContextCondition

![Godot Inspector showing the ContextCondition settings](../../assets/editor/ContextCondition.png)

True while a mapping context is active on the player: "the vehicle context is active".

[API reference for ContextCondition](xref:GodotEnhancedInput.ContextCondition).

## Inspector settings

- **Context**. The context (when set, it wins over `ContextCondition.ContextId`).
- **ContextId**. The context's id or name, when it is not given as a resource (a configuration's context).

## Example

Set the context to Vehicle. Enter and leave the vehicle to verify that the condition follows the context stack.

[!include[Describe example](../../includes/context-condition-describe.md)]

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
