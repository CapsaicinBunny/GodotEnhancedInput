# Control schemes, settings and accessibility

## Control schemes

An `InputControlScheme` is a way of playing — "keyboard and mouse", "gamepad", "touch", "wheel" — with the
bindings that belong to it. Give bindings **groups** (`ActionBinding.Groups`, or
`binding.InGroups("pad")`) and give each scheme the groups it uses; a binding without groups works in
every scheme.

Create Keyboard and Gamepad `InputControlScheme` resources. Set the appropriate device kinds, the `kbm` and `pad` groups, and the devices that trigger auto-switching. Add both to the config's **Control Schemes** list. C# can build the same resources with `InputControlScheme.Create`.

| `InputControlScheme` field | Meaning |
|---|---|
| `Groups` | binding groups evaluated in this scheme |
| `RequiredDevices`, `OptionalDevices` | device kinds the scheme needs / can also use (using an optional kind keeps the scheme instead of switching away) |
| `RequiredRoles` | roles that must each be a separate device, e.g. `Wheel` and `Pedals`, or `FlightStick` and `Throttle` |
| `RequiredFeatures` | capabilities some usable device must have, e.g. `MotionSensors` for gyro aiming |
| `SwitchOn` | using one of these device kinds switches to this scheme |
| `SettingDefaults` | setting values for this scheme when the profile has none (e.g. a higher `sensitivity` for sticks) |

`user.ControlSchemes.RequiredDevicesAvailable(scheme)` checks all three against the devices the player can use
right now — connected, and its own or unowned (`user.GetUsableDevices()`); a scheme whose
requirements are not met is never chosen automatically.

With `user.ControlSchemes.AutoSwitch` (on by default) the player switches to the first scheme whose `SwitchOn` lists
the device kind just used; `ControlSchemeChanged` reports it and prompts follow. `user.ControlSchemes.Lock(scheme)` keeps a scheme
the player chose in a menu; `user.ControlSchemes.Unlock()` lets devices switch again, starting from the device used
last. With no `user.ControlSchemes.Active`, every binding is evaluated.

## Player settings

Settings are named numbers and yes/no flags stored in the player's profile, so they are saved and
loaded with the rebinding choices:

Both examples update the same two settings and read sensitivity with a fallback of 1.0.

# [C#](#tab/csharp)

```csharp
user.Settings.SetValue("mouse_sensitivity", 1.4);
user.Settings.SetFlag("invert_look_y", true);
double sensitivity = user.Settings.GetValue("mouse_sensitivity", 1.0);
```

# [GDScript](#tab/gdscript)

```gdscript
user.settings.set_value("mouse_sensitivity", 1.4)
user.settings.set_flag("invert_look_y", true)
var sensitivity: float = user.settings.get_value("mouse_sensitivity", 1.0)
```

---

Built-in pieces that read settings:

| Setting | Read by |
|---|---|
| any name you choose | `SensitivityModifier.Setting`, `InvertXSetting`, `InvertYSetting`; `DeadzoneModifier.LowerSetting` |
| `hold_time_scale` | hold and hold-release durations, the delay before the first repeat |
| `tap_time_scale` | tap and multi-tap windows |
| `repeat_time_scale` | pulse and repeat intervals |
| `vibration_strength` | rumble and handheld vibration (0…1) |
| `toggle:<action name>` | hold-to-toggle for that action |

## Accessibility

- **Hold to toggle**: `user.Settings.SetHoldToToggle(aim, true)` turns any held action into press-on,
  press-off — whatever its bindings and triggers. Stored as `toggle:<action name>`.
- **Timing**: the time scales above make taps more forgiving and holds shorter without touching
  the triggers.
- **Vibration**: `vibration_strength` 0 turns all haptics off.
- **Remapping everything**, including composite parts and modifier keys ([rebinding](rebinding.md)).
- **Bigger, movable, fainter touch controls**: [touch layouts](players-and-touch.md#touch-layouts).

[`AccessibilityPresets`](xref:GodotEnhancedInput.AccessibilityPresets)
provides ready-made presets for a profile.

Apply the relevant accessibility preset to the profile. `RelaxedTiming` doubles tap windows, halves hold durations and slows repeats. `NoVibration` turns off vibration, and `HoldToToggle` selects the actions that switch to toggle behavior. These C# factories produce profile data. A settings UI can also call `user.settings.set_hold_to_toggle(action, true)` to select a single action.

`Apply(preset, replace: true)` replaces the profile's settings instead of merging them.
