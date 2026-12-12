# SensitivityModifier

![Godot Inspector showing the SensitivityModifier settings](../../assets/editor/SensitivityModifier.png)

Scales by a sensitivity the player chose, stored as a setting in their profile (`InputProfile.SetSetting`), times `SensitivityModifier.Scale`. `SensitivityModifier.InvertYSetting` and `SensitivityModifier.InvertXSetting` name yes/no settings that flip an axis. Use one setting per group — "mouse_sensitivity", "stick_sensitivity" — so keyboard/mouse and joypad are tuned separately.

[API reference for SensitivityModifier](xref:GodotEnhancedInput.SensitivityModifier).

## Inspector settings

- **Setting**. Setting holding the multiplier (1 when not set).
- **SettingX**. Optional setting for X only (horizontal sensitivity), times the main setting.
- **SettingY**. Optional setting for Y only (vertical sensitivity), times the main setting.
- **Scale**. Fixed multiplier applied as well.
- **InvertYSetting**. Optional yes/no setting that flips Y (e.g. "invert_look_y").
- **InvertXSetting**. Optional yes/no setting that flips X.

## Try it

Change the named sensitivity setting, then enable the named Y inversion flag. Check amplitude and sign independently.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
