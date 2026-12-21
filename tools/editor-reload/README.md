# Editor reload checks (issue #180)

Investigation tooling, not part of the add-on. It drives a real Godot 4.8 .NET **editor** through C# rebuilds, plugin
toggles, live editor-tool hosts and users, join adapters, the dock's live profiler and recording replay, edits with
undo and redo, and reports what survives each reload and what the editor logs.

The driver is a GDScript editor plugin (`template/addons/gei_reload_probe/probe.gd`). GDScript is not reloaded by a C#
rebuild, so the driver keeps running through every reload it causes. `template/Probe/ToolHostProbe.cs` is a `[Tool]`
node in the test project: it creates an `EnhancedInput` host with users and a join adapter and reports their state.

Each session copies `template/` and the add-on into a temporary project, builds it, imports it, opens the editor with
`GEI_STEPS` and checks the log.

```sh
GODOT=<Godot .NET binary> ADDON=addons/godot_enhanced_input DEMO=addons/godot_enhanced_input_demo \
  bash tools/editor-reload/run-session.sh <label> "<steps>" [headless|xvfb]
```

```powershell
pwsh tools/editor-reload/run-session.ps1 -Label <label> -Steps "<steps>" -Godot <console exe> `
  -Addon addons/godot_enhanced_input -Demo addons/godot_enhanced_input_demo -Out <log folder> [-Headless]
```

Steps are space separated; `a+b*3` repeats `a b` three times.

| Step | What it does |
|---|---|
| `rebuild` | Changes `Probe/Touch.cs`, runs `dotnet build`, waits until the editor has reloaded the assembly |
| `button` | The same through the editor's own Build button |
| `toggle`, `off`, `on` | Turns the add-on off and on in the running editor |
| `users:N` | An editor-tool host with N users and a join adapter |
| `pad:K`, `hotplug:K` | A press on pad K (through the host), Godot's own `joy_connection_changed` for pad K |
| `stop` | Closes the users and frees the host and adapter |
| `profiler`, `profiler:off` | The dock's live profiler on a demo context |
| `replay` | Loads `Probe/recording.json` into the dock's replay and plays it |
| `edit`, `edit:save`, `undo`, `redo`, `res` | An undoable edit of a demo action (saved), undo and redo, and what the resource and its file hold |
| `open:<scene>`, `save` | Opens a scene; saves all scenes |
| `check` | One line: plugin instances, inspector plugins seen and still alive, docks, "Generate C# class" buttons, orphan nodes, the host's state |
| `audit` | Lists the C# delegates connected in the editor that Godot's reload cannot serialize (their connections are left without a delegate) |
| `wait:S` | Waits S seconds |

The summary line per session gives the result (`ok`, `ABORT` with the fatal condition, `HANG-or-KILLED`,
`UNFINISHED`), and counts, before the driver's last step, of "Handle is not initialized", `ObjectDisposedException`,
dead delegate connections, failed disconnects, exceptions and engine errors. A headless editor does not show every
editor behaviour; run interactive sessions too before concluding anything about editor reliability.

`mrp-delegate/` is a Godot-only reproduction with no add-on (`TEMPLATE=mrp-delegate`, no `ADDON`): a node connects a C#
delegate to `Input.joy_connection_changed` and disconnects it in `_ExitTree`. After one C# reload the disconnect fails
("Attempt to disconnect a nonexistent connection") and the connection stays on `Input` after the node is freed.
`analyze.sh <log folder>` prints one line per session: reloads, slow or failed assembly unloads, unserializable and dead
delegates, failed disconnects, orphan nodes, inspector plugins alive.
