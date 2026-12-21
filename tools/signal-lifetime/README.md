# Signal lifetime check (#169)

The add-on's signals and script calls under ordinary gameplay, in the **official Godot .NET player**, with the add-on
copied into a game as a game installs it. The game (`game/`) runs several players, each on a pad, while pads drop and
come back, routes change, the jump key is rebound, control schemes switch, contexts built in code are pushed and
released, custom predicates (C# and GDScript) run, and guests join and leave.

Every add-on signal is heard four ways, in this order: a method of a node (a direct Godot connection), a
`Callable.From` lambda, the typed C# event, and GDScript (`game/Watcher.gd`). GDScript also polls the collection
methods every frame for every player (`get_state`, `get_all_states`, `get_usable_devices`, `get_owned_devices`,
`get_trigger_progress`, `get_contexts`, `layouts.get_bindings`, `EnhancedInput.get_devices`) and keeps the last results.
A HUD scene (`game/Hud.gd`), replaced by a new instance every 300 frames as a game changes scenes, calls the other
collection-returning methods for every open player every frame (rebinding slots and conflicts, layouts, prompts,
control schemes, haptics, ownership, frames, routes, injections, a tester's captures), keeps what it read across
frames, changes some of it and keeps nested parts after their parent. The verdict line counts its calls
(`hudCalls`) and the reads through the objects it kept (`hudReads`), with the managed heap (`memMB`) and Godot's
object count (`objects`) at the end.
For each signal each listener keeps a count and an order-sensitive hash of the argument identities it received, and
the driver knows how many emissions to expect of most of them.

| Mode | Garbage collection |
|---|---|
| `alloc` | Short-lived arrays every frame: the collector runs on its own, as in a game. |
| `collect` | Diagnostic: a thread collects and drains finalizers all the time, beside the main thread. |

A run passes when it finishes and exits by itself, every listener heard every signal with the same arguments in the
same order (`lost=0 reordered=0 wrong=0`), every captured key is the pressed one (`badValues=0`), and the log has no
engine error (`Handle is not initialized`, `!is_released()`, any `ERROR:`) or exception. A run that finishes and then
does not exit is reported as a shutdown hang.

```sh
bash tools/signal-lifetime/run.sh <Godot .NET binary> [runs per mode] [log folder]            # Linux, macOS
pwsh tools/signal-lifetime/run.ps1 -Godot <Godot .NET console binary> [-Runs 3] [-Out <folder>]  # Windows
```

`ADDON=<folder>` (`-Addon` on Windows) builds the game with another copy of the add-on, such as a release's, to compare.
`EXPORT=debug` or `EXPORT=release` (`-Export` on Windows) exports the game with Godot's official export templates and
runs the exported game instead of the project in the player: the templates installed for that Godot, or on Windows a
folder holding `windows_debug_x86_64.exe` and `windows_release_x86_64.exe` from them (`-Templates`). The Linux script
writes a Linux preset, Windows a Windows Desktop one with its console wrapper, and both a solution for the .NET export.
The race is timing-dependent: a clean run is evidence, not proof.
