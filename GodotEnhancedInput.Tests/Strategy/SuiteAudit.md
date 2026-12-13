# Suite audit (Phase 1, deliverable 1)

Base: branch `revamp/contracts` at 5b41b670 (PR 98, combined alpha 6, plus the strict test audit). Default run at
that commit: 3,619 passed, 56 skipped (22 opt-in benchmarks and fuzz, 34 opt-in suspected bugs).

This page audits the existing tests. [Contracts.md](Contracts.md) states the behavior they should prove, and
[RiskMatrix.md](RiskMatrix.md) maps one onto the other and ranks the gaps.

## How this audit was made, and how far to trust it

- **Verified** means I read the code at the cited `file:line`. **Inferred** means a script found it and I did not
  read every hit. Inferred counts are approximate. Where I sampled hits by hand, I give the sample's precision.
- The scripts are heuristics over the test sources, kept outside the repository at `/home/user/wt/contracts-tools/`:
  - `audit.py` pulls out every `[Fact]`/`[Theory]` method body. It flags the production path, internal types,
    tick deltas, user and device counts, assertion strength, near-duplicate bodies (Jaccard ≥ 0.6 on 6-token
    shingles after normalising literals) and feature keywords.
  - `scen.py` greps for the owner's scenarios.
  - They read method bodies only. A test that drives the runtime through a helper elsewhere in its file is
    classified by the file instead. I say so wherever that matters.
- Counts are test methods. A Theory counts once, and its `InlineData` rows are counted separately as cases.
  `MemberData` rows are not counted, which is why the case total is below the run's 3,675.
- Paths are relative to `GodotEnhancedInput.Tests/` unless they start with `docs/` or `addons/`.

## 1. Inventory

2,607 test methods (Fact or Theory), of which 33 are Explicit. That is about 3,471 cases plus MemberData rows.

| Folder | Methods | Cases (InlineData) | Explicit | What it holds |
|---|---|---|---|---|
| Core | 1,033 | 1,408 | 0 | values, sources, paths, modifiers, triggers, conditions, sequences, validator, codegen, extension contract |
| Pipeline | 407 | 498 | 17 | contexts, tick, phases, events, consumption, latency, replay, stress, workload, live edits, benchmarks |
| Users | 331 | 348 | 0 | user lifecycle, routes, injection ownership, frames, haptics, settings, GDScript user API |
| Players | 262 | 443 | 0 | devices, backends, reconnect, haptics, touch, XR, MIDI, schemes (`ModeTests`) |
| Rebinding | 148 | 190 | 0 | slots, conflicts, capture, profiles |
| Diagnostics | 115 | 143 | 0 | profiler, calibration, workspaces, culture |
| Prompts | 95 | 203 | 0 | prompt names, glyphs, last device, debug dump |
| Api | 70 | 73 | 0 | public API listings per tier, GDScript parity, diagnostic codes |
| SuspectedBugs | 27 | 34 | 11 | opt-in bug reproductions, plus 16 promoted ones that now run by default (section 5) |
| Samples | 20 | 20 | 0 | sample scenes through real frames |
| UI | 19 | 22 | 0 | `InputUIAdapter` |
| Harness | 18 | 18 | 3 | trace format, goldens, property traces, differential corpus |
| Compatibility | 17 | 18 | 0 | saved formats, alpha-5 fixtures, support policy |
| Testing | 17 | 17 | 0 | `InputTester` |
| Mutation | 11 | 19 | 0 | tests written to kill specific surviving mutants |
| Spikes | 9 | 9 | 2 | engine facts (handle lifetime) |
| Demo | 8 | 8 | 0 | the demo's resources and scene |

## 2. How tests reach the runtime (the dominant structural finding)

The README says it plainly (`README.md`, "How the tests drive input"): "Tests use a standalone `InputPlayer`
(`Rig` in `TestHelpers.cs`), feed it events with `FeedEvent` … and call `Tick` with a fixed delta." **Verified**:

- `Rig` (`TestHelpers.cs:9-46`) is a bare internal `InputPlayer`. `InputPlayer` is `internal partial class`
  (`addons/godot_enhanced_input/Runtime/InputPlayer.View.cs:6`), reached through `InternalsVisibleTo`
  (`GodotEnhancedInput.csproj:21`). It has no `EnhancedInput` host, no route, no `InputWorld`/`InputUser`, no
  window relay, no device registry, no backend intake, no frame publication and no scene tree. `Rig.Dt` is a
  fixed `1.0 / 60.0` (`TestHelpers.cs:11`).
- `UserRig` (`TestHelpers.cs:52-73`) is a real host and user, but on `TickMode.Manual` with `InputRoute.Manual()`.
  It feeds through `user.Feed`, so host routing, claims, filters, the window relay and the GUI stages are never
  exercised.
- `Hosted.Runtime/Backends/Joypads` (`TestHelpers.cs:80-91`) build a real routed user and then drive its internal
  runtime (`user.State.Runtime`) directly: 79 uses in 30 files, plus 43 uses of `.State.Runtime` in 24 files.

Most production-like path that each default-run test body uses (**inferred**, `audit.py`; categories checked in
order, first match wins):

| Path | Tests | Notes |
|---|---|---|
| no runtime in the body | 1,270 | 922 of them sit in files whose helpers make a `Rig` (466), a host (337) or both (119). About 348 are pure unit or resource tests. |
| standalone `Rig` (internal `InputPlayer`) | 721 | 2,610 uses of `rig.Player.` in 113 files. With the helper-driven ones, roughly 1,200–1,300 default-run tests run on a bare internal player. |
| host + manual user (`user.Feed`, `host.Tick`) | 352 | a public API, but no routing |
| scene tree, `_Input`/`_Process` called by hand, `Tree.Root.AddChild` | 107 | mostly pause, GUI stage and window tests |
| backend intake (`AddBackend`, `Post`, `SetControl`) | 104 | |
| host user, internal runtime driven | 35 | |
| GDScript only | 30 | |
| `host.FeedEvent` (host routing) | 21 | |
| trace harness (host routing, out of the tree) | 14 | |

Only about 34–40 default-run tests deliver input through Godot's own path (`Input.ParseInputEvent` and real
engine frames through `EngineFixture.Frame`). They are `Pipeline/LatencyTests.cs` (6),
`Samples/*SampleTests.cs` (about 27) and a few in `RuntimeRetirementTests`, `InputRouteEdgeTests` and
`InputTesterTests` (**inferred**; LatencyTests and SampleRig **verified**).

Even the real-frame sample rig does not run the shipped default. `Samples/SampleRig.cs:37-45` switches the
autoload to `TickMode.Physics`, with the comment "TickMode.Auto times its ticks on the wall clock". That
contradicts `docs/timing.md` ("`TickMode.Auto` and `Process` use the `_Process` delta") and
`Core/DogfoodRegressionTests.cs:15` (`AutoTick_TimesTriggersByTheFrameDelta_NotTheWallClock`). So the default
`TickMode.Auto` is never run through real engine frames together with a sample's own `_Process` and
`_PhysicsProcess` reads (**verified** for the samples; LatencyTests not re-read for its tick mode).

## 3. Findings by category

### 3.1 Redundant tests and low-value assertions

- **Near-duplicates** (**inferred**): 82 pairs within a folder have Jaccard ≥ 0.6. Pairs read by hand
  (**verified**):
  - `Pipeline/KnownRegressionTests.cs:150` `ActionAcceleration_UsesTheFullTick_WhenAnIdleAlternateBindingHasAnEvent`
    and `Pipeline/ModifierTimingTests.cs:11` `MouseAccelerationUsesTheFullTickEvenWhenAnotherBindingChanges` are
    the same 30-line body. The only difference is whether the `AccelerationModifier` sits on the action or on
    the binding. They should be one Theory over the placement.
  - `UI/InputUIAdapterTests.cs:149`, `:390` and `:615` (scroll) share their setup and differ in one input each.
  - `Pipeline/ContextTests.cs:345`, `:390`, `:404` and `:419`: a custom action reader, trigger, condition and
    modifier "sees an upstream event within the tick". They are one scenario repeated per stage kind and should
    be one Theory.
  - `Pipeline/EventCoverageTests.cs:345` and `:358`: injected input under Strongest and under Sum.
  - `Core/MoreTriggerTests.cs:20` and `Core/TriggerCoverageTests.cs:180`/`:185`: Tap timelines through one helper.
    They are not redundant, since each pins a different boundary, but they belong in the existing
    `TriggerTests.AStockTrigger_GoesThroughThesePhases` table.
  - Not redundant, keep both: `Pipeline/TimingContractTests.cs:157` and `:178` (Auto and Physics tick modes).
    `docs/timing.md` names each in its guarantee table.
- **Misnamed** (**verified**): `Core/MoreTriggerTests.cs:35` `Toggle_FlipsOnEachPress` builds
  `TapTrigger { Taps = 2, Exclusive = true }`, not a toggle. A reader of the name believes toggle is covered
  there.
- **Weak-only assertions** (**inferred**): 29 tests whose only assertions are `NotBeNull`, `NotThrow`, a bare
  `BeTrue()`, `NotBeEmpty` or `>= 0`. Examples read (**verified**):
  - `Pipeline/PipelineTests.cs:116` `Chord_WorksWhicheverOrderActionsAreEvaluated` checks one `IsTriggered` after
    one tick. It never checks that Shift is triggered, that the events come in order, or that Dash fails without
    Shift.
  - `Pipeline/GuiTests.cs:27` `UnhandledPress_IsRead`.
  - `Pipeline/ContextTests.cs:577` `SameContext_BothBindingsSeeKey`.
  - The full list is in `out/tests.tsv` (`weak_only`).
- **Assertions too loose to fail** (**verified**):
  - `Pipeline/StressTests.cs:93-106` `Hold_TriggersAfterTheSameTime_AtAnyFrameRate` accepts any trigger time
    within `dt` of 0.5 s. At 4 fps that is anything between 0.25 and 0.75 s, so an off-by-one-tick or an
    inclusive/exclusive comparison change passes.
  - `Pipeline/SupportedWorkloadTests.cs:45-61` `TenThousandActions_InOneContext_Work` presses C, which 1,250 of
    the 10,000 actions read. It asserts `actions[2]` triggered and `actions[3]` not, so "limit active actions to
    32" or "ignore every Nth action" (for N ≠ 3) passes.
  - `SupportedWorkloadTests.cs:64-86` `ThirtyTwoUsers_WithAThousandBindingsEach_Work` checks one action of user
    31 and one of user 0.
- **Expected values taken from production** (**verified**): `Api/DiagnosticCodeTests.cs:13-27`
  `EveryValidatorRule_HasAStableCode` loops over the internal `IssueRules.All` and checks that the
  rule-to-code-to-rule round trip agrees with itself. Only one rule string and one code are literals. The rule
  ids are a stable public contract (design.md EDT-1, "Every issue names a stable rule"), yet 228 uses of the
  internal `IssueRules.*` constants in 22 files compare production against production. A renamed rule id passes
  every one of them.

### 3.2 Tests of implementation details (internal types, private state)

**Inferred**: 1,005 methods reference an internal type or member. Most of that is `rig.Player` (internal
`InputPlayer`). The rest pin internal structure rather than behavior (**verified** examples):

- **Scheduler internals**: `Pipeline/ContextTests.cs:160-270` (`SettledKeyActionKeepsIdleFactsAndWakesOnLiveChanges`,
  `FinalSchedulerWakes…`, `FinalSchedulerPreservesOrder…`) assert `state.EvalTick < rig.Player.TickCount` and
  `state.LastTick`. That is the Phase 4 "skip settled actions" optimisation. A correct runtime that evaluates
  every action every step fails these tests.
- **Step counts**: `rig.Player.LastTickSteps` is asserted in `Pipeline/StressTests.cs:256`,
  `Pipeline/RobustnessTests.cs:142`, `Pipeline/ReviewThreeTests.cs:63`, `Pipeline/ReviewFourTests.cs:54` and
  `:66`, and `Pipeline/ContextTests.cs:250` and `:563`. Step splitting is described in SRC-6 and EVT-8, but the
  count is an internal measure. The behavior (each change seen on its own, in order, with its time) is what
  matters.
- **Slot allocation policy**: `Users/UserRoutingCoverageTests.cs:62-84` pins "the slot closed last comes back
  first" (LIFO reuse). No doc promises that order. The documented contract is only "a new user never reuses [an
  id], even in the same slot" (`docs/users-actions.md`, Lifetimes).
- **Route and host internals**:
  - `Route.ClaimsDevice` (internal) at `Users/InputRouteTests.cs:114`, `:158-159` and `:353`.
  - `Host.HasReconnectListener()` at `Users/ReconnectQuestionTests.cs:137-151`.
  - `user.State.ProcessData.Find(jump).Log.Count` at `Users/InputUserRetirementTests.cs:202`.
  - `user.State.Runtime.TryPeekState` at `Users/ExtensionReadsAndFrameCountTests.cs:95`.
  - `rig.Player.PublishFrameIfUsed` at `Users/FrameCaptureMembershipTests.cs:71`.

These tests are not worthless, but a refactor that keeps behavior breaks them, while a behavioral bug slips past
them whenever the internal number happens to stay the same. The constant `InputPlayer.MaxStepsPerTick` is used
by `PropertyTraceTests.cs:82` and two others. That is acceptable, since limits.md documents the value.

### 3.3 Internal shortcuts that bypass production paths

- **The bare player.** Section 2 above. **Verified** consequences:
  - Routing (claims, filters, `Shared`, pointer regions, window relays), the `_Input`/`_UnhandledInput` split
    (GD-1), `ReleaseStuckInput` (CUT-2), `ResetInputOnFocusLoss`, auto-tick and publication are not on the path
    of the roughly 1,200 Rig tests.
  - Those tests feed `IntakeStage` values by hand. For example `Pipeline/GuiTests.cs:45-48` simulates "the GUI
    accepted the release" by choosing `IntakeStage.Early` instead of running a focused control.
- **Direct stage calls** (**verified** counts): 41 calls of `trigger.Evaluate(new TriggerContext(…))` in 15 files,
  43 `new ModifierContext(` in 18, 128 `new ModifierMemory(`, and 159 `condition.Evaluate(rig.Player)` in 4
  files. Example: the timeline helper `Core/MoreTriggerTests.cs:15-17`. These are proper unit tests of trigger
  math, which the brief says to keep, but they skip the evaluator's step splitting, memory reset on suppression,
  role combination and scheduling. A trigger correct alone but wired wrongly passes them.
- **The trace harness** is the only randomised end-to-end path. It too bypasses parts (**verified**,
  `Harness/TraceRunner.cs`):
  - the host is outside the scene tree (`:7`, `:41`)
  - every key and mouse event enters at `IntakeStage.Direct` with `viaRelay: true` (`:76`), so the GUI stage
    split is skipped
  - the clock is installed on the internal runtime (`:61`)
  - steps are observed through the internal `IStepObserver` (`:191`)
  - publication (`user.Process`/`user.Physics`) is never read
- **Physics publication tests** (**verified**): `Pipeline/TimingContractTests.cs:157-195` calls
  `host._Process`/`_PhysicsProcess` by hand, feeds `player.FeedEvent` into the internal runtime and counts
  callbacks only. Neither test reads `user.Physics` or `user.Process`, the frame views that
  `docs/godot-integration.md` ("Physics and process frames") promises.

### 3.4 Features tested only alone, never together

**Inferred** (`audit.py` feature keywords on method bodies; helper-built scenarios and the trace generator are
the exceptions noted below). Pairs that no test body combines:

- **Pause** never with: tap, pulse, sequence, rebind, replay, inject, scheme, structured, multi-device, mouse.
  Pause with a timed sequence: only `TimingContractTests.Pause_*`, which uses a hold.
- **Blocking context** (`BlockLowerPriority`/Blocked) never with: hold, tap, multi-user, multi-device,
  disconnect, focus loss, inject, layout, replay, scheme, structured, callback mutation, close user.
- **Consumption** never with: tap, pulse, multi-user, disconnect, layout, replay, scheme, structured, touch,
  transfer.
- **Disconnect** never with: hold, tap, pulse, inject, layout, sequence, priority, structured, touch, virtual.
- **Focus loss** never with: hold, pulse, sequence, haptics, rebind, transfer. Focus loss between the taps of a
  multi-tap (scenario 35) has no test.
- **Transfer** never with: tap, pulse, sequence, layout, inject, scheme, structured, virtual, touch, rebind,
  replay, consume, block.
- **Chord** never with: disconnect, focus, inject, multi-device, replay, structured, touch, transfer, close-user.
- **Sequence** never with: mouse, multi-device, disconnect, focus, scheme, inject, replay, structured(1), touch,
  transfer, pause.

Exceptions that combine many features (**verified**):

- The trace generator (`Harness/TraceProperties.cs:131-235`) mixes hold, tap, chord, macro, context priority,
  layout, rebind, injection, virtual controls, `ClearInput` and pad disconnects over 1–3 users, but only for
  one fixed scenario (section 4).
- `Pipeline/LiveEditTests.cs` edits every saved property while input is held.
- `Core/ExtensionContractTests.cs` puts every hostile extension next to a working action and a second user.
- `Pipeline/MixedDeviceActionsTests.cs:14-50` is the one test of keys, a stick and a jump held together. It has
  three actions, no mouse, no event order check, values checked only after the third tick, and runs at 60 fps.

### 3.5 Missing temporal, lifecycle, ownership, routing and state-transition coverage

Owner scenarios with no or thin evidence (**inferred** by `scen.py`, spot-checked):

- **Temporal**:
  - Frame rates 120, 144 and 240+ appear only in `StressTests.cs:93` (240 and 1000, with a loose tolerance), in
    stage unit tests at 1/240 and in the generator's cadence list. No test runs the same timestamped trace at
    several frame rates and compares the outcome, and no test passes `Tick(1.0/120)` or `Tick(1.0/144)` (grep).
  - Stalls: a 1 s clamp (`TimingContractTests.TimeScale_AHitchCountsAsAtMostOneSecond`) and 0.25–0.5 s frames.
    No 2–5 s stall with held input and timers.
  - OS key repeat for 60 s (scenario 11): only `RawInputTests.EchoEvents_AreIgnored`, a few echoes.
  - Long-running clock precision: none.
- **Lifecycle**:
  - Close a user inside its own callback: tested (`Users/InputUserLifecycleTests.cs:170-215`).
  - Create a user right after closing another, then use the *old* handle (scenario 33): the id tests
    (`InputUserLifecycleTests.cs:60-83`, `UserRoutingCoverageTests.cs:62-84`) check only that the ids differ
    (**verified**). No test drives `Feed`/`Inject`/`PushContext`/`On` on the stale handle and checks the new
    user is unaffected (grep found none).
- **Ownership**:
  - A held device transferred between players (scenario 34): tested for a pad held mid-hold
    (`StressTests.ReassigningAJoypadMidHold_*`, `CorrectnessTests.ReleaseTrigger_DoesNotFire_WhenThePadDisconnects_OrIsReassigned`).
    Not tested with timed triggers, sequences, structured values or several held buttons.
  - Scenario 30 (unplug with *all* buttons held): only one or two held inputs in each test.
- **Routing**: shared routes, pointer regions and two windows are covered in `Users/InputRouteDeviceTests.cs`
  and `InputRouteEdgeTests.cs` (not re-read). No test runs 4 users with mixed devices, joins, disconnects and
  reconnects in one scenario (scenario 27). `Samples/CouchCoopSampleTests` is the nearest.
- **State transitions**:
  - `Pipeline/StateMachineTests` checks the 9 transitions one at a time.
  - `TraceProperties.LegalTransitions` checks them along random traces, but only for the standard scenario.
  - No test checks transitions across *every* end reason with every trigger kind (a hold canceled by each cut
    reason, a tap by each, and so on).
- **Haptics during disconnect** (scenario 48): 2 tests (`HapticHandleLifetimeTests.ADisconnect_*`,
  `ABackendDeviceThatReconnects_*`). The mutation audit did not run the haptics and devices mutants (0 of 23 and
  0 of 22 run, mutation-FINDINGS).
- **Backend starvation** (scenario 49): no test floods one backend while another gives normal input. The flood
  tests (`WorkloadLimitsTests`) use one channel or one source.

### 3.6 Hidden assumptions

These are **inferred** unless marked.

- **Frame rate**: 2,503 of 2,611 `Tick(...)`/`TickFor(...)` calls (96%) use the default 1/60 s or a tick count at
  it. The distribution: `.Tick()` 1,572, `.Tick(Rig.Dt)` 628, integer counts about 300. All other deltas
  together come to 108 calls (0.25 s: 26; 0.1: 14; 0.5: 10; 0.02: 7; 0.05: 4; 0: 4; −1.0: 1; 1/30: 2).
- **Event times are off**: `Rig` is a manual player, and `docs/godot-integration.md` ("Event times") says event
  times are off for `TickMode.Manual`. So almost every test places all of a tick's changes at its start. Only 21
  tests set `Clock`/`UseEventTimes` or a backend timestamp. The trace harness does set its clock
  (`TraceRunner.cs:61`).
- **One user**: 114 tests (4%) create two or more users or rigs. The trace generator uses 1–3 users. The supported
  workload test uses 32 but checks two of them.
- **One device**: 103 tests (4%) use a device index of 1 or more. The trace generator gives every user exactly
  one pad, with index = user (**verified** `TraceProperties.cs:169`; `TraceRunner.cs:57`), and keys and mouse go
  only to user 0 (`TraceProperties.cs:161`, `:187`).
- **Few actions and contexts**: most tests have 1–3 actions. 13 test bodies make 4 or more contexts, and those
  are mostly validator tests. The 10,000-action test asserts two actions (3.1).
- **Arrival order equals timestamp order**: the generator sorts offsets (`TraceProperties.cs:155`). Equal
  timestamps appear in the generator and in `LatencyTests.EdgesInsideALongFrame_*`. No test feeds a timestamp
  earlier than the previous one through the host, except
  `TimingContractTests.OutOfOrderSamples_AreAppliedInArrivalOrder_AndTimeNeverRunsBackwards` (backend samples).
- **Registration order**: no test reverses action, binding or device registration order and compares outcomes
  (scenario 08). `PipelineTests.cs:116` checks a chord with one alternative binding order.

### 3.7 Final-state-only tests

**Inferred**: 305 methods assert only after their last input-driving call and keep no event log. In a hand-read
sample of 14:

- 3 were genuinely multi-step with only the end checked:
  - `Core/BufferTriggerRepressTests.cs:43`
  - `Core/AnalogAndGestureTests.cs:83` (four taps fed, one final `WasTriggered`)
  - `Core/SequenceTests.cs:172`
- 7 were single-step tests, where "final" is the only step, but none checks the events or their order.
- 4 were false positives with interleaved checks.

So roughly 60–100 tests feed a sequence and look only at the end (extrapolated, not counted). **Verified**
examples:

- `Pipeline/PipelineTests.cs:227` `ActionLevelModifiers_ApplyToCombinedValue`.
- `Core/StructuredValueTests.cs:296` `Contact_TakenByTheSystem_EndsCanceled_WithItsFinalSample`. It never checks
  the contact's Started and Triggered state before the cancel.

At the suite level, `TraceProperties.NothingStuck` (`TraceProperties.cs:312-321`) is final-state-only by design:
a stuck-then-unstuck action passes it.

### 3.8 Golden and differential traces without independent proof

**Verified**:

- **Goldens.** There are four files in `Harness/Golden/` (`TraceHarnessTests.cs:44`), and they are rewritten with
  `GEI_WRITE_GOLDEN=1` (`:62`).
  - Each has a separate test that asserts a few contract facts independently of the file (`:82-129`): the
    Jump events and times, the same-step chord, the LayoutChanged reason, and the callback's Blocked cut. That
    is the right pattern.
  - Everything else in the files is pinned history: every other action's per-step samples, the step kinds and
    the Binding ids. A golden rewrite accepts it without review.
- **Differential corpus.** `Harness/Baselines/phase3-afedfe5-v1.zip` was captured from the pre-cutover runtime,
    and `phase7-329e567-v2.zip` re-recorded its 24 seed logs at 329e567 after an approved behavior change
    (README "Current corpus").
  - The default run replays only the 3 migration cases (`DifferentialTraceTests.cs:16-25`). They were copied
    unchanged from v1, so they really are differential against the old runtime.
  - The 24 seed traces are opt-in (`ComparePreCutoverCorpus`, `:27`). They now compare the runtime with its own
    past output.
  - Neither is evidence of correctness. A behavior both runtimes got wrong is pinned in both.
- **Compatibility fixtures** (`Compatibility/`) and the **API listings** (`Api/PublicApi.*.txt`, rewritten with
  `GEI_WRITE_API=1`) are snapshots too. That is right for format and surface stability, but they are not
  behavior evidence.

## 4. The trace harness: how it works and what it lacks

**How it works** (**verified**):

- `InputTrace` holds ordered operations with absolute microsecond times:
  - keys, mouse buttons and motion
  - pad buttons, axes and disconnects
  - device transfer and binding selection
  - virtual controls and their cancel
  - inject, start and stop injecting
  - add and remove context
  - set layout, rebind, clear input
  - modelled callbacks (`OnEvent`)
- `TraceRunner` (`Harness/TraceRunner.cs:26-162`) plays a trace into a fresh `EnhancedInput` host:
  - user 0 has a window route plus pad 0, and user u has pad u
  - each user's runtime gets a trace clock
  - a `StepRecorder` writes one `TraceStep` per evaluation step: the changed `ActionSample`s (phase, 4 values,
    pose, flags, edges, down, cut reason) and the dispatched events (action, event, end reason, binding id)
- `TraceComparer` compares two logs step by step: exact discrete state and values within 1e-5
  (`TraceLog.cs:120-143`).
- `TraceScenarios` registers **only `"standard"`** (`Harness/TraceScenarios.cs:30-33`). It has 12 actions, 2
  contexts and 1 layout, one action of each interesting kind.
- `TraceGenerator` (`TraceProperties.cs:131-235`):
  - makes seeded traces of 40 ticks
  - cadence is drawn from {1/60 ×3, 1/240, 1/30, 0, 0.25}
  - each tick has 0–4 events, and 1 tick in 10 has 100–159 (past the 128-step budget)
  - ends by releasing everything and waiting 60 ticks
- `PropertyTraceTests` runs 12 fixed seeds with 1–3 users. The opt-in `RotatingSeeds_KeepEveryProperty` runs
  200 traces of 80 ticks.
- `TraceShrinker` removes chunks of operations, keeping absolute times and adding removed tick time to the next
  tick.

**The four properties** (`TraceProperties.cs:253-350`):

1. `LegalTransitions`: event-versus-phase legality and lifecycle open/closed, Completed only as Released, and
   Canceled-from-Triggered never as Released.
2. `NothingStuck`: everything idle, zero and not down at the end.
3. `Deterministic`: the same log twice and after a JSON round trip.
4. `Isolated`: removing one user's operations leaves the other users' logs unchanged.

**What it lacks** (**verified** unless marked):

- **Scenarios**:
  - One scenario. No configurable sizes for actions, devices, contexts, users or bindings.
  - No pause, Tracked/PassThrough evaluation, structured kinds beyond one Pose3D action, touch, backends,
    haptics, control schemes or the user-level `ClearInput` reasons beyond Cleared/FocusLost.
- **Generator**:
  - Never emits `OnEvent`, `MouseButton`, `TransferDevice` or `SelectBinding` (`PropertyTraceTests.cs:94`
    excludes them from its coverage check).
  - Never reconnects a disconnected pad, never creates or closes a user mid-trace, never pushes the same context
    twice, never reprioritises.
  - Keys and mouse go to user 0 only, and each user has one pad.
  - Times are sorted, so a later event never carries an earlier time.
- **What is recorded**:
  - Not elapsed or triggered seconds, the event timestamp, the source channel, the device, the user id, the event
    value, the `InputSample`, buffered-trigger state or consumption.
  - Not published `Process`/`Physics` frames or haptics outputs. Nothing about context priority except through
    events.
  - The brief's "record at every … publication, external outputs" is not met.
- **Properties**:
  - No conservation (each physical press gives at most one Started per activation, and every Started gets
    exactly one end).
  - No arrival-order check across actions, no temporal oracle (a hold's trigger time against its press time) and
    no frame-cadence metamorphic check.
  - No reference model: every check is the runtime against itself, apart from transition legality.
  - `Isolated` cannot see a leak through a shared device, because keyboard and mouse operations belong to user 0
    (`InputTrace.cs:151-157`). Removing user 0 removes the keyboard for everyone.
  - `NothingStuck` is final-state-only.
- **Regressions**: `Harness/Regressions/` does not exist, so `PinnedRegressionTraces_KeepEveryProperty` returns
  at once (`PropertyTraceTests.cs:41`) and passes having checked nothing.
- **Shrinking**: chunk removal only. It does not shrink values, times or user counts.
- **Path**: the host is out of the tree, intake goes through `IntakeStage.Direct`, and there are no real frames
  (section 3.3).

## 5. Per-folder notes

- **Core** (1,033):
  - Strongest unit coverage in the suite: values, paths with a grammar fuzz, modifiers, triggers, conditions,
    sequences, the validator.
  - About 290 Rig tests and about 300 via file helpers. Direct stage calls (3.3).
  - Keep the math, parsing and serialization units. Consolidate the timeline Facts into the existing table
    Theories. `IssueRules` constants as expected values (3.1).
- **Pipeline** (407):
  - The behavioral core: contexts, the tick, latency, replay, live edits, workload limits. 265 use a bare Rig.
  - The scheduler and step-count internals (3.2) live here.
  - `LatencyTests` and `TimingContractTests` are the only real-frame or tick-mode evidence. The physics tests
    read callbacks, not frames.
  - `SupportedWorkloadTests` asserts too little (3.1).
- **Users** (331):
  - The most production-like folder: 166 host and manual-user tests, 33 with a tree or window, 19 using
    `host.FeedEvent`.
  - Lifecycle, callbacks and injection ownership (`InjectionOwnershipTests`) are well covered.
  - Gaps: stale-handle use after slot reuse (3.5), internal route and claim asserts (3.2).
- **Players** (262):
  - Devices, reconnect and backend contract tests are broad (49 backend-intake tests).
  - The devices, haptics and schemes mutation lanes were not run by the earlier audit, so their kill rate is
    unknown.
- **Rebinding** (148): profile JSON and capture are well covered. Rebind while held: `RebindTests.RebindWhileHeld_*`
  (Rig). Rebind with timed triggers or sequences mid-activation (scenarios 17 and 18): none found.
- **Prompts** (95), **Diagnostics** (115): mostly pure units with real expected strings. Low risk to gameplay.
  Earlier audits fixed their culture issues, and one product culture bug stays Explicit.
- **Api** (70):
  - Snapshots of the API surface, and GDScript parity.
  - `GdscriptParityTests.cs:216-276` compares GDScript reads with C# reads frame by frame over one scripted
    sequence of 4 frames, fed from C#. It is differential, GDScript against C#, from the same runtime. It does
    not cover GDScript-driven input, callbacks, scopes or injection over time.
- **Harness** (18): section 4.
- **Samples** (20), **Demo** (8), **UI** (19): real scenes, the right path. Few assertions per scenario. Samples
  force `TickMode.Physics` (section 2).
- **Compatibility** (17), **Spikes** (9), **Testing** (17): snapshots, engine facts, the `InputTester` tool.
  Format stability, not behavior.
- **Mutation** (11): tests written to kill specific survivors (mutation-FINDINGS). All are Rig-based.
- **SuspectedBugs** (27 methods): 16 methods now run by default because PR 98 fixed them, yet the class
  comments still say "opt-in (Explicit)". `StagesSuspectedBugTests.cs:8-12` against its `[Fact]`s at `:30`,
  `:60` and `:80`, and `ControlSchemeSuspectedBugTests.cs:24` (**verified**). They should move to their area
  folders as regression tests.

## 6. Documentation hygiene found on the way

**Verified**:

- `docs/design.md` defines **SRC-1, SRC-2, SRC-3, SRC-4, TRG-1 and MOD-1 twice**: SRC-1 to SRC-4 in §3.2
  (lines 54-57) and again in §3.12 (lines 209-212), TRG-1 in §3.5 and §3.12, MOD-1 in §3.4 and §3.12. A test
  that "covers SRC-1" is ambiguous. [Contracts.md](Contracts.md) cites them by section.
- 21 of 543 test references in `docs/design.md` name tests that no longer exist. Most were merged by the earlier
  audits:
  - `ContextTests.NonConsumingAction_LetsKeyThrough`, `ContextTests.RemovingContext_CancelsTriggeredAction_WithItsReason`
    (cited by CTX-3, CTX-6, CUT-1)
  - `PipelineTests.Accumulation_Sum_OppositeKeysCancel` (ACT-3)
  - `RawInputTests.Key_MatchesPhysicalKeycode_ByDefault`, `Key_LogicalMode_MatchesKeycode` (SRC-1)
  - `TriggerTests.Down_*`, `Pressed_*`, `Released_*`, `Hold_*`, `Tap_*`, `Pulse_*` (TRG-2 to TRG-8)
  - `ApiBoundaryTests.AScriptAskingAButtonForARay_*`, `EveryScriptMethodThatReadsAPlayer_*`,
    `RemovingPlayerZero_*`
  - `CorrectnessTests.TouchReassignment_*`, `DeviceTests.AssignDevice_*`, `ReviewFourTests.RemovingAPlayer_*`
  - `SkeletonAndCustomTests.GDScript_*`, `StructuredValueTests.GDScript_*`, `ApiTests.TheAutoloadsConfiguration_*`

  No test checks design.md's references, while `docs/timing.md` and `docs/limits.md` do have such checks.
- Several design.md rows describe the removed player API, and other docs contradict them (Contracts.md,
  ambiguities AMB-1 to AMB-3).

## 7. What this audit did not check

- I read about 60 test bodies in full and about 40 in part. Everything else is classified by script. Feature
  keywords miss behavior built in helpers, scenario resources (`DemoContent`, `LiveEditTests.Subjects`) or
  generated classes.
- I did not run the suite, any mutant, or any of the opt-in tests. Every "would survive" statement here is an
  inference from reading assertions, not a mutation result.
- I did not audit the Api listings, the Compatibility fixtures, the Diagnostics UI tests or the editor tests
  line by line.
- I did not check macOS or Windows behavior.
