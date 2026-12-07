# Modes, settings and accessibility

> [!NOTE]
> The code below uses the player API on main. For PR #23, see
> [User modes and settings](users-features.md#choose-the-feature-for-the-job).

## Input modes

An `InputMode` is a way of playing — "keyboard and mouse", "gamepad", "touch", "wheel" — with the
bindings that belong to it. Give bindings **groups** (`ActionBinding.Groups`, or
`binding.InGroups("pad")`) and give each mode the groups it uses; a binding without groups works in
every mode.

Create Keyboard and Gamepad `InputMode` resources. Set the appropriate device kinds, the `kbm` and `pad` groups, and the devices that trigger auto-switching. Add both to the config's **Modes** list. C# can build the same resources with `InputMode.Create`.

| `InputMode` field | Meaning |
|---|---|
| `Groups` | binding groups evaluated in this mode |
| `RequiredDevices`, `OptionalDevices` | device kinds the mode needs / can also use (using an optional kind keeps the mode instead of switching away) |
| `RequiredRoles` | roles that must each be a separate device, e.g. `Wheel` and `Pedals`, or `FlightStick` and `Throttle` |
| `RequiredFeatures` | capabilities some usable device must have, e.g. `MotionSensors` for gyro aiming |

`player.RequiredDevicesAvailable(mode)` checks all three against the devices the player can use
right now — connected, and its own or unowned (`player.GetUsableDevices()`); a mode whose
requirements are not met is never chosen automatically.
| `SwitchOn` | using one of these device kinds switches to this mode |
| `SettingDefaults` | setting values for this mode when the profile has none (e.g. a higher `sensitivity` for sticks) |

With `AutoSwitchModes` (on by default) the player switches to the first mode whose `SwitchOn` lists
the device kind just used; `ModeChanged` reports it and prompts follow. `LockMode(mode)` keeps a mode
the player chose in a menu; `UnlockMode()` lets devices switch again, starting from the device used
last. With no `ActiveMode`, every binding is evaluated.

## Player settings

Settings are named numbers and yes/no flags stored in the player's profile, so they are saved and
loaded with the rebinding choices:

In the PR #23 preview, both examples update the same two settings and read sensitivity with a fallback of 1.0.

# [C#](#tab/csharp)

```csharp
user.Modes.SetSetting("mouse_sensitivity", 1.4);
user.Modes.SetFlag("invert_look_y", true);
double sensitivity = user.Modes.GetSetting("mouse_sensitivity", 1.0);
```

# [GDScript](#tab/gdscript)

```gdscript
user.modes.set_setting("mouse_sensitivity", 1.4)
user.modes.set_flag("invert_look_y", true)
var sensitivity := user.modes.get_setting("mouse_sensitivity", 1.0)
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

- **Hold to toggle**: `player.SetHoldToToggle(aim, true)` turns any held action into press-on,
  press-off — whatever its bindings and triggers. Stored as `toggle:<action name>`.
- **Timing**: the time scales above make taps more forgiving and holds shorter without touching
  the triggers.
- **Vibration**: `vibration_strength` 0 turns all haptics off.
- **Remapping everything**, including composite parts and modifier keys ([rebinding](rebinding.md)).
- **Bigger, movable, fainter touch controls**: [touch layouts](players-and-touch.md#touch-layouts).

Ready-made presets to apply to a profile:

Apply the relevant accessibility preset to the profile. `RelaxedTiming` doubles tap windows, halves hold durations and slows repeats. `NoVibration` turns off vibration, and `HoldToToggle` selects the actions that switch to toggle behavior. These C# factories produce profile data. In the user preview, a settings UI can also call `user.modes.set_hold_to_toggle(action, true)` to select a single action.

`Apply(preset, replace: true)` replaces the profile's settings instead of merging them.
