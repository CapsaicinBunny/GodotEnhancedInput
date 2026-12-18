# GodotEnhancedInput.Tests

Tests for Godot Enhanced Input, run against a real headless Godot embedded by
[2dog](https://github.com/outfox/2dog), with xUnit v3 on the Microsoft Testing Platform.

## Running

From the repository root:

```powershell
dotnet build GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build
```

`dotnet run` launches the test executable directly; the VSTest path (`dotnet test` through
vstest.console) does not work with 2dog on .NET 10. Filter with xUnit's options after `--`, e.g.
`-- --filter-class "*ContextTests"`.

## Layout

| Folder | What |
|---|---|
| `Core/` | values (incl. structured values: poses, rays, contacts, pens, options, integers), raw input and sources, InputMap / `InputEventAction`, modifiers, triggers, the binding validator |
| `Pipeline/` | contexts, the whole tick (accumulation, chords, combos, pause), the phase state machine, events, GUI intake, robustness, recording and replay, stress (compiled bindings, allocations, reentrancy, frame rates); opt-in benchmarks (`PerformanceTests`, run with `-- --explicit only --filter-class "*PerformanceTests"`, results also appended to the file in `GEI_BENCH_OUT`) |
| `Rebinding/` | rebind slots, conflicts, capture and its options, composite parts, profile JSON, named profiles and presets |
| `Players/` | joypad assignment and joining, devices, backends, XR, haptics, modes and settings, touch sources, gestures, on-screen controls, safe area, touch layouts |
| `Prompts/` | prompt names, joypad styles, last used device, icon sets, the debug dump and overlay |
| `Demo/` | the demo's saved resources and scene (pause menu, rebinding ids, joining) |
| `Api/` | the public API as checked-in listings, one per compatibility tier (`PublicApi.Gameplay.txt`, `.Extension`, `.Tooling`, `.Unsupported`; see docs/api-tiers.md; rewrite with `GEI_WRITE_API=1` when a change is intended), and GDScript parity: a GDScript compiled at run time reads the same frames as the C# API, and the documented GDScript methods match the ones Godot exposes |
| `Spikes/` | engine facts a design rests on, pinned so an upgrade that changes them fails first: how Godot keeps and releases a C# `RefCounted` handle that C# and GDScript share, counted per object (api-proposal §2.3, §8) |
| `Harness/` | trace format and builder, scenarios, the runner and step recorder, the comparer, golden traces (`Golden/`), seeded property traces with shrinking, and pinned regression traces (`Regressions/`) |

Older test classes cite requirement IDs from the [historical design](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/c25dbf88/docs/design.md).

## Opt-in tests

A plain run skips 25 tests marked `Explicit`, by design, and the known-defect reproductions in `KnownDefects/`.
None needs hardware, and none is skipped for a missing engine feature. Run them with `-- --explicit only` and a filter.

| Tests | Why opt-in |
|---|---|
| `PerformanceTests` (12), `ArchitectureBaselineTests` (5), `LatencyTests.Latency_WallClock` | Benchmarks: slow, and their numbers depend on the machine |
| `PropertyTraceTests.RotatingSeeds_KeepEveryProperty`, `RichTraceTests.RotatingRichSeeds_KeepEveryProperty` | Fuzzing with new seeds each day (`GEI_FUZZ_RUNS`, `GEI_FUZZ_START`) |
| `DifferentialTraceTests.ComparePreCutoverCorpus` | Replays all 27 traces against the tracked Phase 4 baseline |
| `TraceReplayTests.ReplayTraceFile` | Replays the trace file in `GEI_TRACE` |
| `LifecycleMemoryDiagnostic.ManyUserLifecycles_DoNotClimbInManagedMemory` | A resource investigation, not a correctness test: the whole process's managed memory over 2,000 user lifecycles. Run it alone, in a fresh process (`-- --explicit only --filter-class "*LifecycleMemoryDiagnostic"`): it refuses a process that already holds over 256 MB. In the full suite that memory is what earlier tests left (#165); the default suite's `LifecycleBoundsTests` checks retained collections instead |
| `HandleLifetimeSpikeTests.DisposingAScriptedHandleWhileAScriptHoldsIt_StripsItsScript`, `.AnIgnoredDispose_KeepsTheWrapperFromEverBeingReleased` | Leak objects on purpose, to show why a handle a script holds is never disposed and why the handle has no `Dispose` override (the rejected design) |
| `KnownDefects/` (each with its issue as a `KnownDefect` trait) | Known, filed, deferred defects: each states an approved contract and fails today. Run them apart (`-- --explicit only --filter-namespace "GodotEnhancedInput.Tests.KnownDefects"`) and report them apart; one that passes is investigated and promoted ([KnownDefects/README.md](KnownDefects/README.md)) |

## How the tests drive input

Before any test, the fixture loads every script of the plugin (each class GDScript can see), over a few engine frames if need be: right after a rebuild, a test that made such an object before Godot could load its script crashed the run (`script.is_null()` in `tie_user_managed_to_unmanaged`). A script that never loads fails the run by its path. No frames run in the shared engine, except in `LatencyTests`, which step real frames. Tests use a standalone `InputPlayer` (`Rig` in
`TestHelpers.cs`), feed it events with `FeedEvent` (key events set `PhysicalKeycode`), and call
`Tick` with a fixed delta. Nodes are freed synchronously at the end of each test.

## Traces, goldens and seeds

- **Golden traces** live in `Harness/Golden` (one re-recorded after an approved behavior change in a folder of its
  version, `Golden/v4`). After an approved behavior change, rewrite them with
  `$env:GEI_WRITE_GOLDEN = "1"` and the `*GoldenTrace_MatchesItsLog` filter, and review the diff.
- **Phase 4 baseline.** [`phase3-afedfe5-v1.zip`](Harness/Baselines/phase3-afedfe5-v1.zip) contains the 27 original Godot
  captures from pre-cutover commit `afedfe5ab14a4281a6df68c611c65bc0b1c93231`. The default suite replays three
  migration cases covering structured poses, explicit binding ownership, device handoff and disconnection,
  timed triggers, sequences, layouts, and callback mutations. The opt-in comparison adds 24 fixed-seed traces.
- **Phase 7 baseline.** [`phase7-329e567-v2.zip`](Harness/Baselines/phase7-329e567-v2.zip): the same
  27 traces, with the three migration cases copied unchanged from v1 and the 24 seed logs re-recorded at `329e567` after an
  approved behavior change. `AccelerationModifier` (Speed) now takes a held stick's own length as its speed, so the
  `look` action's stick values no longer depend on frame time. Every difference from v1 is in `look`'s value, or a step
  where that value no longer changes because its input didn't; with the old modifier, v1 still matches. v2 stays in the
  folder as a historical baseline.
- **Alpha 6 baseline.** [`alpha6-fbfe99f-v3.zip`](Harness/Baselines/alpha6-fbfe99f-v3.zip): the same
  27 traces (same operations), all 27 logs captured at `fbfe99f6` with `GEI_DIFFERENTIAL_WRITE=1` and stored with sorted
  entries, 1980 timestamps and deflate level 9. The three migration cases are unchanged from v2 except line endings (v2
  kept v1's CRLF). The 24 seed logs differ from v2 because of three approved alpha 6 fixes, and only those (with the three
  reverted, the corpus matches v2):
  - injected input on a bound action no longer names an idle binding as its source (all 24 seeds; `da5b62b7`);
  - a one-shot fired at an event stays triggered to the frame end, and a second firing in the same frame is a second
    `Triggered` (17 seeds; `3fc82dce`, `1a45cf08`);
  - removing a context while an action is held ends it with reason `ContextRemoved`, not `BindingChanged` (seeds 04
    and 15; `2a756213`).

  v3 stays in the folder as a historical baseline.
- **Current corpus.** The comparison reads [`alpha6-7c0e6f1-v4.zip`](Harness/Baselines/alpha6-7c0e6f1-v4.zip): the same
  27 traces (same operations), all 27 logs captured at `7c0e6f10` (alpha 6 recovery, Step 6) with
  `GEI_DIFFERENTIAL_WRITE=1`. The archive has sorted entries and deflate, but fixed 2026-12-15 timestamps and the default
  deflate level rather than v3's 1980 timestamps and level 9: it is the exact file the owner reviewed (its SHA-256 below),
  so it was committed as reviewed rather than repacked. The owner approved each kind of difference from v3, attributed
  user-tick by user-tick, and nothing else differs:
  - an action whose key is at rest under a context above is no longer cut as `Blocked`: input at rest is nobody's
    (`dash` under the menu; `ea66a71d`);
  - input handed back to an action below while still held is held all along, without a `Pressed` edge (`dash` at
    hand-backs; `d8e5d224`);
  - in seed 18, `shift`'s edges are recorded at an earlier step of tick 1 (an evaluation moment; every public read at
    every step is the same);
  - a loss (clear, focus loss, disconnect, device handover, touchscreen removal) is one event: its cut-offs are one step,
    so 1,252 steps are gone, and an action below no longer starts and ends at once part way through a loss
    (A; `62c13831`, `4da75028`, `502c1bdc`);
  - a pad's input earlier in its disconnect's tick is seen before the disconnect ends what is still held (B; `5ed2f95c`);
  - the step before a loss evaluates held actions under the input before it, with no reason from the loss
    (C; `040cfbff`);
  - end reasons follow the order of the operations: `Blocked` when a menu took the key before a focus loss, `FocusLost`
    or `Cleared` when the loss came before a rebind or layout change, device reasons at the disconnect or handover step
    (D);
  - a menu opened while its key is held lets an action start in the step before a loss (held keys are not ignored
    unless the menu opts in), and the loss then ends it: legitimate, not manufactured (E);
  - 5 ticks after a disconnect end a tap that B now triggers before it (F).

  The golden `callback_opens_a_menu` was re-recorded at the same commit and is in [`Golden/v4`](Harness/Golden/v4); the
  file it replaces stays in `Golden/` byte for byte. SHA-256:

  | File | SHA-256 |
  |---|---|
  | `Baselines/phase3-afedfe5-v1.zip` | `ad78eef690943e0bf65ee0c84fce4cdcf69ffc5f6c503084578e929ce2299ba2` |
  | `Baselines/phase7-329e567-v2.zip` | `af5e6e061d7164558df928c3bf2a8a4423f7b93cc42dbb7c3d8748b33282d7f8` |
  | `Baselines/alpha6-fbfe99f-v3.zip` | `65fdc5e5836919c4e52f78849f01d6711a02b1df2cf82079404a9fad4f076148` |
  | `Baselines/alpha6-7c0e6f1-v4.zip` | `c053111d9f5e31eb3e1c993ffcef6fdd93cb7a6419d2d3daa8b33e69b2def8b1` |
  | `Golden/callback_opens_a_menu.json` (history) | `48e6ef89afb31381899572abefc8f6b4caa8c2d1acc4d05437240a50543a5b35` |
  | `Golden/v4/callback_opens_a_menu.json` | `af0b8fbad448b2cfaf9b1e99715d581d43bc6409fcfdc1268fb5ededd6b270d4` |

  Known open timing gaps kept in v4 as they are (Beta 1): a pointer ray's tracking loss ends `Completed/Released`
  (#138), and an injected action cut by a clear ends at its next evaluation, later than the clear (#139).

  After a later approved behavior change, add a new version the same way and record here what changed. A re-recorded
  golden goes in a folder of its version (`TraceHarnessTests.GoldenVersions`).

  ```powershell
  dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug -- --explicit only --filter-method "*ComparePreCutoverCorpus"
  ```

  CI runs the complete comparison on every platform. The command uses the tracked archive. Set
  `GEI_DIFFERENTIAL_OUT` to compare against a separate directory, or
  also set `GEI_DIFFERENTIAL_WRITE=1` to create a capture there. Preserve each archive as it was recorded.
- **A failing trace** (a golden mismatch or a property failure) is saved with both logs to `GEI_TRACE_OUT` (default:
  `gei-traces` in the temporary folder); the failure message has the replay command
  (`$env:GEI_TRACE = "<dir>\trace.json"`, then `-- --explicit only --filter-method "*TraceReplayTests.ReplayTraceFile"`).
  Pin a shrunk property failure by copying its `trace.json` into `Harness/Regressions`, with a `Note` saying what it
  pinned: every run replays the folder with the trace's scenario's properties (it must exist and hold at least one trace).
- **Longer property runs**: `-- --explicit only --filter-method "*RotatingSeeds_KeepEveryProperty"` (and
  `"*RotatingRichSeeds_KeepEveryProperty"` for the rich scenario), with
  `GEI_FUZZ_RUNS` (default 200) and `GEI_FUZZ_START` (default: today's date as a number).
- **Latency**: `LatencyTests` run real engine frames (`EngineFixture.Frame`) with a GDScript consumer made at run
  time; the wall-clock matrix is opt-in (`-- --explicit only --filter-method "*Latency_WallClock"`).

## Regenerating the demo resources

The demo's `.tres` files and `demo.tscn` are written by Godot from `DemoContent.cs`:

```powershell
$env:GEI_WRITE_DEMO = "1"
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --filter-method "*WriteDemoResources*"
Remove-Item Env:GEI_WRITE_DEMO
```

## Coverage

`coverage.runsettings` measures only the plugin assembly and excludes Godot's generated code and
the editor plugin.

## If a run fails with `NativeMethodBindNotFoundException`

A stale `.godot/mono` cache built against another Godot version is the usual cause. With the
editor closed, delete `.godot`, `GodotEnhancedInput.Tests/bin` and `GodotEnhancedInput.Tests/obj`,
then build and run again, letting 2dog populate the cache first.
