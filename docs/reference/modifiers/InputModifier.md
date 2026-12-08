# InputModifier

Changes a value on its way from a source to an action. Binding modifiers run per binding before its triggers; action modifiers run on the combined value before the action's triggers.

[API reference for InputModifier](xref:GodotEnhancedInput.InputModifier).

## Inspector settings

- **Enabled**. A disabled modifier passes values through unchanged.
- **Field**. For structured actions (poses, rays, contacts, pens): the field this modifier changes — `ValueField.Primary` is the kind's first field (a pose's position, a ray's direction). Only fields in `InputModifier.SupportedFieldsFor` are changed; numeric actions ignore it.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
