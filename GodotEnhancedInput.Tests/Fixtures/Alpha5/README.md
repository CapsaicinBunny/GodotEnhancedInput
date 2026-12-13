# Alpha 5 fixtures

Files saved by **1.0.0-alpha.5**, commit `deb5536` (main before the alpha 6 API changes), for
`Compatibility/Alpha5FixtureTests` and `SuspectedBugs/CompatibilitySuspectedBugTests`. Do not rewrite them with the
current code: the point is that they keep the alpha 5 names (`Modes`, `DefaultMode`, the `InputMode.cs` script, a
branch modifier's `InputMode`, a recording's `"why":"ModeChanged"`).

They were written by a throwaway test run in a worktree at `deb5536` (not committed): one configuration with two
control schemes (every field set, the second one the default), a context whose third binding has a `BranchModifier`
on the gamepad scheme, and default settings.

| File | Written by (alpha 5) |
|---|---|
| `config_embedded.tres` | `ResourceSaver.Save` of the configuration, everything as sub-resources |
| `split/…` | the same configuration with each action, scheme and context saved to its own file first (`TakeOverPath`) |
| `config_no_default.tres` | the same configuration with `DefaultMode = null` |
| `config_no_modes.tres` | an empty configuration (`Id = "cfg_empty"`) |
| `branch_modifier.tres` | a `BranchModifier` alone (`Condition = InputMode`, `InputMode = "keyboard_mouse"`) |
| `scene.tscn` | a packed scene: an `InputUserNode` with the configuration and an `EnhancedInputContextNode` with its context |
| `profile.json` | `InputProfile.ToJson()` of a user after a rebind, `Modes.SetSetting`, `SetFlag` and `SetHoldToToggle` |
| `recording_live.json` | `InputRecording.ToJson()` of a user's recording: a key pressed and released (made across two mode switches, which a recording does not store: the file holds only the key) |
| `recording_cuts.json` | `InputRecording.ToJson()` of a recording made in code with an inject cut, a channel cancel and a clear for `ModeChanged`, and a clear for `LayoutChanged` |

`ResourceSaver` at run time writes script references by path only. The editor also writes each script's uid
(`uid="uid://…"`), and that is what lets a renamed script be found. `editor/` holds the resource files above with
the uid each script's `.uid` file had at `deb5536` added to its `[ext_resource]` line (and `editor/split` pointing
at its own copies). That is the only change, made with a script that read the `.uid` files of the alpha 5 tree.
