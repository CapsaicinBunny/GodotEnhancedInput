# SettingCondition

![Godot Inspector showing the SettingCondition settings](../../assets/editor/SettingCondition.png)

True while a player setting is on (a flag) or within a range: "precision mode on" (an accessibility option), "sensitivity at least 1.5". See `InputPlayer.GetSetting`.

[API reference for SettingCondition](xref:GodotEnhancedInput.SettingCondition).

## Inspector settings

- **Setting**. The setting's name.
- **Comparison**. How the setting is compared; `ValueComparison.Above` with a level of 1 reads a flag.
- **Level**. The level (1: a flag that is on).
- **UpperLevel**. The upper level, for `ValueComparison.Between` and `ValueComparison.Outside`.

## Example

Set up an `aim_assist` flag in the input profile. Require it on an aim modifier branch and check the effect with both settings.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
