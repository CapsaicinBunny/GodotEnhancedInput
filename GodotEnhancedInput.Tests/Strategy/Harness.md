# The world harness (Phase 3, deliverable 4)

The world harness extends the trace harness in `Harness/` (`InputTrace`, `TraceRunner`, `TraceProperties`,
`TraceShrinker`, goldens, regressions). It does not replace it. A **world** is a whole configuration as plain data. A
**timeline** is timestamped input and changes, independent of frame rate. A **schedule** cuts the clock into frames.
Compiling the three gives an ordinary `InputTrace`, with the world and schedule stored inside it. A failure therefore
replays from its `trace.json` alone.

| File | What it holds |
|---|---|
| `WorldSpec.cs` | `WorldSpec`, `WorldBuilder`, `WorldStages` (triggers, modifiers, conditions, sequences, custom stages by name), `WorldResources` (builds the Godot resources fresh for each run) |
| `WorldClock.cs` | `ScheduleSpec` (fixed fps, seeded irregular, zero-delta ticks, one stall), `WorldTimeline` (ms-timestamped operations, `Compile`) |
| `WorldRunner.cs` | `WorldRunner.Run`: plays a world trace through a real host. Also `SyntheticBackend` (an `InputBackend` of the test's own) |
| `WorldLog.cs` | The per-step recorder's records: `Input`, `Event`, `Step`, `Publication`, `Mutation`, `Haptic` |
| `WorldInvariants.cs` | `IWorldInvariant`, `WorldChecker` and the standard invariants. They run after every record. |
| `WorldChecks.cs` | The paired-run invariants, `Assert`, the failure report and its saved files |
| `TraceProperties.cs` | `TraceShrinker.ShrinkWorld`: shrinks the operations, then the world's bindings, actions and contexts |
| `Scenario01MultiDeviceTests.cs` | The owner's scenario 01, the reference use of all of the above |
| `WorldHarnessTests.cs` | Tests of the harness itself, a mixed world, the pinned world regressions, and `ReplayWorldTraceFile` |

## Writing a scenario

```csharp
var world = new WorldBuilder("dash").Keyboard().Pad("pad0", 0)
    .User("P1", window: true, "pad0").Starts("gameplay")
    .Action("move", ActionValueKind.Axis2D).Action("dash")
    .Context("gameplay")
    .Bind("move", InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))
    .Bind("dash", InputSource.ForJoyButton(JoyButton.B), triggers: new[] { WorldStages.Hold(0.2) })
    .Spec;
var timeline = new WorldTimeline()
    .At(0).Key(Key.W, true).At(15).Button(0, JoyButton.B, true)
    .At(260).Button(0, JoyButton.B, false).At(300).Key(Key.W, false);
foreach (double fps in ScheduleSpec.MatrixFps)
    WorldChecks.Assert(timeline.Compile(world, ScheduleSpec.FixedFps(fps)), $"dash-{fps}",
        fps == 60 ? PairedChecks.All : PairedChecks.None, () => new IWorldInvariant[] { new MyOracle() });
```

- **Devices.** `Keyboard()` and `Mouse()` belong to the user that claims the window. `Pad(id, index)` is a Godot
  joypad, registered with `NotifyJoypadConnection`. `BackendDevice(id, type, index)` is a device of the
  `SyntheticBackend`. Its controls are bound as `@type:control` and written with `Control(device, control, value)`,
  stamped with the operation's time.
- **Users.** `User(name, window, devices…)` builds a route: `ForWindow(root)`, plus `WithDevices` when devices are
  given, or `ForDevices(…)` alone. `Starts(context, priority)` adds a startup context.
- **Actions** may be any `ActionValueKind`. `consume:`, `triggers:` and `modifiers:` set them up at action level.
  `Fillers(n, context)` adds `n` actions bound to virtual controls nobody sets.
- **Contexts.** `Context(name, priority, block)` opens a context. The `Bind` calls that follow go into it, and take
  binding-level `triggers:`, `modifiers:` and `conditions:` (`WorldStages.Held`, `Triggered`).
  `WorldStages.Sequence(step, "key:Q", "key:E")` is a sequence trigger. To add a custom stage, register a factory in
  `WorldStages.Custom["name"]` and use `WorldStages.CustomStage("name")`.
- **Timeline operations.** Inputs: `Key`, `Mouse`, `MouseMotion`, `Button`, `Axis`, `Control`, `Virtual`. Changes:
  `PushContext`, `RemoveContext`, `SetPriority`, `ClearInput`, `Disconnect`, `Connect`, `Transfer`, `Rumble`,
  `SetEnabled`. `Add(TraceOp)` takes any other `TraceOp`, for example `CloseUser`, `Inject`, or `OnEvent` (a modelled
  callback). Operations at the same time keep the order they were added in.
- **Intake.** `WorldIntake.Godot` (the default) sends keyboard, mouse and pad events through `Input.ParseInputEvent` and
  `Input.FlushBufferedEvents`, so the viewport delivers them to the host's `_Input`. `WorldIntake.HostFeed` uses
  `EnhancedInput.FeedEvent` instead. `Scenario01MultiDeviceTests.HostFeedIntake_MatchesGodotIntake` checks that both
  give the same records.

A scenario's own expectations go in an **oracle**: an `IWorldInvariant` that computes what should happen from the
scenario's plan. It must not use production code. `Scenario01Oracle` is the model: it gives the expected phase of
every action at every step and at every publication, plus the start and end order, the elapsed time at release, the
device and the value.

## Running at cadences

`ScheduleSpec.FixedFps(f)` makes frames whose k-th tick ends at round(k·10⁶/f) µs, so the clock does not drift.
`ScheduleSpec.MatrixFps` holds 15, 30, 60, 120, 144, 240 and 1000. `Irregular(seed, min, max)` makes seeded deltas,
`.WithZeroTicks(n)` adds a zero-delta tick after every n-th tick, and `.WithStall(atMs, stallMs)` adds one long frame.
`Compile` puts each operation in the tick whose window (start, end] holds its time. Ticks run until `tailMs` past the
last operation, and for at least `tailTicks` (default 2) ticks after the tick of the last operation. Each tick's
delta is exactly its window. The same timeline therefore means the same input under every schedule.
`Scenario01MultiDeviceTests.Cadences()` is the standard set: the matrix, two irregular seeds, zero-delta ticks, and
stalls of 100 ms and 5 s. Paired checks cost whole runs, so run them at one cadence and the online checks at all of
them.

## The recorder

`WorldRunner` writes one `WorldLog`. Every record has a sequence number shared by all record kinds, plus the tick and
the virtual clock. It uses only public, Extension or Tooling APIs:

| Record | When | What | API |
|---|---|---|---|
| `Input` | each device input or virtual control, as delivered | source path, value, device, owner | the op itself |
| `Event` | each dispatched action event | action, event, phase, value and kind, elapsed and triggered seconds, timestamp, device, source, binding, context, end reason, the user it names | `InputUser.ActionEvent` |
| `Step` | each evaluation step (before-event, event, frame) | per action: phase, value, events, cut reason, firing bindings and suppressed bindings, each as `context@priority/source`, plus what suppressed them | `InputProfiler` (Tooling), with `IncludeIdle` and `IncludeSuppressedBindings` |
| `Publication` | after each tick | per action: phase and previous phase, value and kind, down, edges, events, Started/Triggered/Completed/Canceled counts, presses, releases, dropped, elapsed, provenance, the event log. Also whether physics agrees with process. | `user.Process` and `user.Physics` (`PublishFrames`) |
| `Mutation` | before and after each change | the op, its kind, the result (for example the rumble handle), the user's contexts with priorities | `InputUser.Contexts`, `GetContextPriority` |
| `Haptic` | each output command | pad motors (`IHapticsOutput`), backend rumble and force feedback | `InputUser.Haptics.Output`, `InputBackend.Rumble` |

`WorldLog.Projection(user, action)` is one action's records as comparable lines. The paired checks compare these.

### What cannot be observed this way

- **The per-user clock.** Arrival times of Godot's own events come from `user.State.Runtime.Clock` (internal), which
  the runner sets to the virtual clock. No public API sets them. Backend devices use public timestamps.
- **Which change the step budget deferred**, and to when (AMB-10). Only the outcome is visible.
- **Partial consumption.** The profiler names the context that suppressed a binding, not which channels of a chord
  were claimed (INV-CTX-4, INV-CTX-5).
- **Elapsed time per step.** The profiler has none. Elapsed is recorded only on events and publications.
- **Recency of equal-priority pushes.** So INV-CTX-1 is judged only between different priorities.
- **Pad haptics of synthetic pads.** `InputDeviceInfo.CanVibrate` cannot be set publicly, so the runtime never
  commands their motors (`AMixedWorld_IsActuallyDriven` uses a backend device instead). Lights and trigger motors are
  not driven either.
- **Subscriber order** between the C# event, Godot signals and `On` callbacks (AMB-7). Only `InputUser.ActionEvent` is
  recorded.

### Paths that still bypass the host

- Ticks are called by hand (`EnhancedInput.Tick(delta)`, with `TickMode.Auto` set), and so is publication
  (`PublishFrames`). This bypasses Godot's `_Process`/`_PhysicsProcess` ordering, the Auto mode's per-frame clamp
  (INV-TIME-6) and several physics steps per frame (INV-PUB-1, INV-PUB-2).
- The per-user clock, as above.
- Pads are registered with `NotifyJoypadConnection`, not through Godot's `joy_connection_changed`.
- Backend controls are written from test code between ticks, not from `Poll` or a posted action.
- Only the root window is used: no SubViewports, no split screen regions, no second window.
- `WorldIntake.HostFeed` skips the viewport, by design.
- Everything runs from C#. The GDScript wrappers are not driven.

## The invariants

Each runs after every record. Ids are those of `Strategy/Contracts.md`. A suffix after `/` names one part of an
invariant, so a known deviation in one part does not hide failures in the rest.

| Id | Where | Checks |
|---|---|---|
| INV-CON-1 | `StepTransitions` | each step's phase change raises the phase table's events (EVT-1); entering a phase in a tick dispatches its event |
| INV-ORD-7 | `EventLifecycle` | one Started, Ongoing/Triggered only inside, exactly one end, no orphan or duplicate end |
| INV-REC-2 | `EventLifecycle` | Completed is a release; Canceled has a reason; a triggered action is not Canceled as Released |
| INV-ORD-6 | `EventConservation` | Started, Completed and Canceled raised by a step are each dispatched exactly once |
| INV-CON-2 | `EventConservation` | steady events at most once per lifecycle per tick |
| INV-PUB-5 | `EventConservation` | published counts and event log equal what was dispatched |
| INV-PUB-2/flags | `EventConservation` | published `Events` equal the dispatched events (**known deviation**) |
| INV-PUB-3 | `PublicationIntegrity` | a publication is the tick's last step (phase, value, previous phase) |
| INV-PUB-1 | `PublicationIntegrity` | physics view equals process view of the same tick |
| INV-DEV-11 | `ValueIntegrity` | values are finite and of the declared kind (the kind half has no Contracts.md id: proposed addition) |
| INV-ISO-1 | `IdentitySafety` | an event names the user whose runtime raised it |
| INV-ORD-3 | `TemporalOrder` | timestamps and step times never go back |
| INV-TIME-3 | `TemporalOrder`; oracles | elapsed never negative, never shrinking in a lifecycle; equal to the held time at release (oracle) |
| INV-TIME-3/shared-step | `Scenario01Oracle` | the same for a press sharing a step with an earlier change (**known deviation**) |
| INV-CTX-1 | `ContextRanking` | a binding is never suppressed by a lower-priority context |
| INV-CTX-8 | `ContextRanking` | nothing below an active blocking context fires |
| INV-ORD-6/presses | `InputConservation` | press and release counts and IsInputDown equal an independent model of the input records (button-like sources; not in worlds with blocking or consumption; stops at the first cut, rewire or over-budget tick) |
| INV-IND-6 | `FillersStayInert` | filler actions never raise an event or publish non-idle |
| INV-REC-4 | `RecoveryAfterTeardown` | after every user closes and the host is freed: all closed, all idle, no output still running |

Paired runs (`WorldChecks.CheckAll` with `PairedChecks`):

| Id | Check |
|---|---|
| INV-ORD-4 (determinism; Contracts.md has no id of its own) | a second run and a run from the JSON round trip record the same |
| INV-IND-6 | with `IndependenceFillers` (64) more actions, every original action's events, steps and publications are the same |
| INV-ISO-9 | without one user's operations, every other user's records are the same (skipped when devices move between users) |
| INV-IND-1 (source independence) | without one device's input, every action that cannot read that device is the same |

**Known deviations.** `WorldInvariants.KnownDeviations` maps an invariant id to the opt-in suspected-bug test that
shows it. Their failures go to `WorldRun.Known` instead of `Failures`, and the actions involved are left out of the
paired comparisons. When the bug is fixed they are compared again on their own. Set `GEI_REPORT_KNOWN=1` to report
them as failures. Remove the entry when the bug is fixed.

### Adding an invariant

1. Find its id in `Strategy/Contracts.md`. If it has none, use the nearest one and say so in its summary.
2. Implement `IWorldInvariant`. `OnRecord(record, context)` sees every record in order. `context.StepState`,
   `PreviousStepState` and `Published` hold every action's latest state. Keep per-run state in fields: a new
   instance is made for each run. Report with `context.Fail(this, record, detail, expected, actual, identity, action)`.
   The identity is what the shrinker keeps while it removes operations, so make it stable: user, action and what
   went wrong, with no times or values in it.
3. Add it to `WorldInvariants.Standard()` if it holds for every world. Otherwise return it from a test's `oracle`.
4. Prove it: add a case to `WorldHarnessTests.AnInvariant_CatchesAHandMadeViolation`, and if you can, a temporary
   production mutation that it catches (reverted with `git checkout`, never committed).
5. Expected values come from the docs or from the scenario's plan, never from production code.

## Reading a failure

`WorldChecks.Assert` fails with:

```
[INV-CTX-8] a blocking context hides every lower context: jump (user 1): its binding in gameplay (priority 0) fires below the blocking vehicle (priority 5)
  at #5 user 1 tick 1 step 1 (Event at 12 ms into the tick, clock 13.889 ms)      <- the first divergent record
  expected: no binding below an active blocking context fires
  actual:   gameplay@0/pad:a
seed: 0   schedule: fixed 144 fps   note: mixed at fixed 144 fps
initial configuration (as shrunk): …                                              <- WorldSpec.Describe() of the minimal world
minimal operation sequence (2 of 69 operations): …
first divergent step: … the full record …
saved in $GEI_TRACE_OUT/mixed-fps-144-<time> (trace.json, world-log.json)
replay: $env:GEI_TRACE = "…/trace.json"; dotnet run … -- --explicit only --filter-method "*WorldHarnessTests.ReplayWorldTraceFile"
pin it: copy trace.json to GodotEnhancedInput.Tests/Harness/Regressions/World/<name>.json
```

(The example is the reversed-priority mutant shrunk from the mixed world.) The shrinker removes chunks of
operations, folding removed ticks' time into the next tick. It then removes bindings, unused actions and empty
contexts, for as long as the same invariant fails with the same identity. Other failures may appear along the way.
`GEI_TRACE_OUT` defaults to a `gei-traces` folder under the system's temporary folder.

## Pinning a regression

Copy the saved `trace.json` to `Harness/Regressions/World/<what-it-shows>.json`.
`WorldHarnessTests.APinnedWorldRegression_StillHolds` runs every file there with the standard invariants and the
determinism check. A pinned trace must pass on correct code. Name the file after the behavior, and do not edit the
operations by hand. Pinned so far:

- `blocking-context-hides-lower.json`: kills the reversed-priority mutant.
- `published-flags-release-frame.json`: the shrunk trace of a known deviation. It passes in the default run, and
  `SuspectedBugs/HarnessSuspectedBugTests.PinnedWorldRegressions_HoldWithKnownDeviationsReported` (opt-in) fails on
  it until the bug is fixed.

Golden files and baselines are never regenerated to make a failure go away. The world harness has no golden logs of
its own: its expectations are invariants and oracles.
