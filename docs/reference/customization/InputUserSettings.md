# InputUserSettings

A user's own settings: named numbers and yes/no flags (sensitivity, inverted look, timing scales, hold to toggle) stored in its profile, so they are saved and loaded with its rebinds. `GetValue` and `GetFlag` fall back to the active control scheme's `SettingDefaults`, then to the value given. A handle under the lifecycle contract of the user's feature objects: on a closed user, reads answer the fallback and changes throw `System.ObjectDisposedException`. GDScript reaches it as `user.settings`.

[Generated API reference](xref:GodotEnhancedInput.InputUserSettings).

## Related guide

[control schemes, settings and accessibility](../../modes-and-accessibility.md#player-settings)
