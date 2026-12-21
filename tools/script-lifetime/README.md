# Script lifetime checks (godotengine/godot#109711)

Godot 4.8's C# bridge can abort a game when the last instance of a C# `RefCounted` class is released by the .NET
finalizer while the main thread constructs a new instance of the same class:

```text
ERROR: FATAL: Condition "script.is_null()" is true.
   at: tie_user_managed_to_unmanaged (modules/mono/csharp_script.cpp:1423)
```

The script resource of such a class is referenced only by its live instances. The finalizer drops the last
reference, so the script's count reaches zero on the finalizer thread, and the script leaves Godot's type-to-script
table only afterwards. A `new` in that window gets a null script. This is an engine defect, reported upstream as
godotengine/godot#109711. The add-on works around it for its own classes: from its first object on, for the rest of
the session, it keeps their scripts loaded (`addons/godot_enhanced_input/Runtime/ScriptRetention.cs`). What the workaround leaves exposed is listed in
`docs/support-policy.md` (*Known engine defects*).

The test suite cannot show this. Its fixture keeps every plugin script loaded for the whole run
(`GodotEnhancedInput.Tests/EngineFixture.cs`), and the defect never fires under it. The two checks here run the
official Godot .NET binary, with no such pin:

| Check | What it runs | Passes when |
|---|---|---|
| `run.sh` | A small game with the add-on as shipped (`game/`): users joining and leaving, menus opened and closed, profiles read, contexts built in code, contexts using the game's own trigger, modifier and condition subclasses (`custom`), extra hosts made and freed, scene changes, and settings built with no host (before any host exists: `prehost`, which starts the game without the `EnhancedInput` autoload; after the last one is freed: `nohost`). Ordinary allocation drives the collector. | Every run finishes its workload and exits 0, the add-on's retention was active, and nothing aborted or threw. The abort, or any other crash, fails it. |
| `monitor.sh` | Godot alone (`engine/`): one C# `RefCounted` class, dropped and constructed again while its finalizer runs. No add-on, nothing held. | Every run either aborts with the defect's own signature (*still present*) or finishes (*not reproduced*: review whether the workaround is still needed). Any other ending fails it. |

```sh
bash tools/script-lifetime/run.sh <Godot .NET binary> [runs per workload] [log folder]
bash tools/script-lifetime/monitor.sh <Godot .NET binary> [runs] [log folder]
```

Both build their project in a temporary folder with the .NET SDK on the path, and need nothing else. `run.sh` takes
`ADDON=<folder>` to build the game with another copy of the add-on, and `EXPECT_RETENTION=0` for a version without the
workaround (comparison runs). Without the workaround, `run.sh` failed in most runs on Linux and in about half of them
on Windows. The defect is timing-dependent, so a pass is evidence, not proof.
