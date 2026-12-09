# Runtime architecture

This document describes the runtime on `main` after [Phase 3](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/23) and [Phase 4](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/29). See [design and requirements](design.md) for the behavior contract and the [public API design](api-proposal.md) for the consumer-facing contracts.

## 1. Runtime boundaries

```text
Godot input and device backends
    → EnhancedInput host and routing
    → per-user raw input and compiled evaluation plan ← direct feeds and injections
    → action state, ordered events and callbacks
    → process and physics frame publication
```

`EnhancedInput` is the Godot node that handles intake, devices, routing, ticking and frame publication. A host starts with zero users. Phase 3 introduced `InputUser` as the public handle and moved device and window assignment to `InputRoute`. The [migration guide](users-migration.md) maps the removed player API to these entry points.

## 2. InputUser and InputWorld

The internal `InputWorld` owns user identity and lifetime. `InputUserId` identifies a world, slot and generation, so reusing a slot cannot retarget an old handle. Each open user has an internal `InputPlayer` evaluator. It is still a Godot node internally. Phase 4 optimized that evaluator in place. The [original architecture plan](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/ecaf807/docs/architecture.md) records the proposed ECS and Godot-independent evaluator.

A user's route determines which window and device events reach that evaluator. Rules for claims, transfer, disconnection and reentrancy live at the host boundary. A route change requested during evaluation preserves the event already being processed, and later intake follows the new route. Closing a user tears down its runtime and leaves a readable closed handle.

## 3. Authored resources and compilation

Actions, mapping contexts, bindings, sources, modifiers and triggers remain Godot resources. Raw channels, timers, modifier and trigger memory, action state and profile overrides belong to the user's runtime. Users can share authored resources and evaluate them independently.

The evaluator compiles active contexts, effective sources and consumption information into binding slots and ordered action programs. Runtime evaluation, rebinding, prompts and inspection use the same effective binding rules. Phase 4 reused binding slots and consumption lookups across plan rebuilds, and added compiled route recipients and input dependency indexes. Route, policy and resource changes invalidate the affected work.

## 4. Tick and publication

1. Route incoming Godot events and backend samples to their recipients. The evaluator keeps ordered changes and accumulated input in raw state.
2. Process the queued changes as input steps, then evaluate the final sample for accumulated input and timers. The evaluator admits up to 128 queued event steps per tick and leaves remaining events queued for later ticks.
3. Decide channel consumption before evaluating actions. Run binding modifiers and triggers, combine the results, then run action modifiers and triggers. A same-step dependency can resolve its upstream action on demand. A recursive read falls back to the action's previous evaluation.
4. Advance phases, record edges and provenance, and dispatch events in order. A callback can inspect the evaluation step. Process and physics consumers read the most recent publication of their loop.

Phase 4 schedules affected work by plan slot. Settled actions, including actions that remain suppressed, can skip evaluation until relevant input or a change in policy, ownership or resources wakes them. Timed and custom evaluation paths retain regular work. Mutable Godot array aliases keep checking their live stages.

Frame publication copies compact action facts, resolves fixed keyboard and mouse provenance, and keeps exact event counts. Published frames are reusable views. A retained `ActionSnapshot` owns its data. Phase 4 also reduced work in pose routing, haptics, recording and profiling.

## 5. Extensions and threading

Custom modifiers, triggers, conditions and sequence nodes use their evaluation contexts to access the current user and read same-step action state. Device backends deliver samples through the host. Godot objects, routing and evaluation are used on the main thread. See the [public API design](api-proposal.md#28-extension-hooks-see-the-user) for the extension boundary.

## 6. Verification and performance

Phase 3 changed the public API. Phase 4 preserved the public C# snapshot and the GDScript surface checked by the PR. The [test guide](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/ecaf807/GodotEnhancedInput.Tests/README.md) describes the API snapshot, Godot parity tests, expected-result fixtures, seeded traces, and real-frame latency checks.

[PR #28](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/28) checked in the 27 captures from pre-cutover commit `afedfe5`. The default suite replays three migration cases, and CI compares the full archive. [PR #29](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/29) reports that all 27 matched on Windows, Linux and macOS at `5090870`. It reports 1,360 passing local tests with 22 opt-in skips, zero missed same-tick updates in the benchmark workloads, and zero managed bytes per tick for numeric steady state.

Default-JIT steady-motion publication improved on all three runners. Steady-motion evaluation and dispatch still had higher medians than the Phase 3 baseline in the shared-process default-JIT runs. The [benchmark reports](https://github.com/CapsaicinBunny/GodotEnhancedInput/actions/runs/48279687143) record these stages separately along with tail latency. Physical device checks were outside the Phase 4 runs.

## 7. Historical validation plan

### 7.1 Define expected behavior before comparing runtimes

- Keep every supported behavioral requirement in [design.md](design.md) backed by a test or documented
  manual check. Rewrite tests for replaced entry points around the new public API. Capture golden traces
  for intra-tick press and release, same-step chords, layout changes and callback-driven transitions.
  Specify expected results from the contract at each boundary.
- Add independent regressions for known issues before baselining the new runtime. The PR #18 follow-up
  found context-specific rebind slots read through the wrong context, action-level acceleration varying
  with an inactive alternate binding's event, and macro modifiers using step timing for accumulated deltas
  and sample windows. Give each case an explicit expected result. Fix the reference runtime or list each
  approved correction as an expected difference. [PR #18](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/18)
- Compare both runtimes from fresh state in a test harness or pinned reference build using a common trace
  format. Include ordered intake and arrival
  timestamps, tick boundaries and deltas, device assignments, context and layout changes, edits, profile
  changes, injections, and modeled callback requests. Seed clocks, IDs and generated inputs. Keep external
  effects out of the comparison runner so it cannot emit duplicate haptics, signals or writes.
- Compare after **every evaluation step and at each final sample**. Compare action values and provenance,
  presence and tracking flags, phase and edge transitions, cancellation reasons, consumed channels, and
  dispatched events in order. Check exact agreement for discrete state and order. Bound floating-point
  tolerances per value kind and use exact phase and threshold outcomes. Report the first divergent step
  with both traces and a replay command.

### 7.2 Exercise edge cases at three levels

| Level | What must be exercised |
|---|---|
| Plain C# core tests | Virtual time, zero-delta and long ticks, equal timestamps, press–release and release–press in one tick, timers at exact thresholds, simultaneous input, and held state across many ticks. Include ordered acyclic reads, cyclic reads, event feedback guards, and deeply nested or malformed definitions. |
| Godot adapter tests | Deliver synthetic engine events through the scene input path. Check GUI consumption, pinned touch and window routing, device claim and reassignment, focus loss, pause, process/physics views, callback reentrancy, and Godot InputMap mirroring where supported. Round-trip actions, layouts, profiles and recordings written in the current format. Exercise custom resources and bindings authored outside the demo. |
| Interactive and hardware checks | Exercise editor save, reload and undo with other layouts, captured mouse at different stretch settings, gamepad removal and reconnect, touch cancellation, and available sensor or XR devices. Record the platform, backend and configuration. List hardware or platform paths that were not exercised. |

Add public API fixtures in a minimal Godot project without demo assets. Exercise startup with no user,
one window owning input, two independent routes sharing action definitions, and an isolated replay user.
Verify focus handoff, explicit device sharing, removal without retargeting an existing handle,
delivery once per routed event, and equivalent results in C# and GDScript.

Cover these cross-cutting cases in the trace corpus and turn failures into focused examples.

- **Users and routing.** Test two users on separate devices, shared routes where supported, one user with no
  hardware, device ID reuse, and removing a user while input is held. Check isolation and verify that a stale
  handle cannot target a replacement.
- **Context and profile changes.** Combine overlapping contexts, priority ties, disabled bindings, inherited
  layouts, slot aliases and overrides with input already held. Check cancellation versus physical release,
  ignore-until-release behavior, and whether modifier and trigger memory should survive the change.
- **Timing and value shapes.** Use direct bindings, action modifiers and macro steps. Check queued changes,
  accumulated deltas, frame-sampled filters, holds, repeats, taps and release velocity. Include focus loss
  between taps, analog noise around thresholds, absent versus identity rotation, and valid structured values
  at zero coordinates or with payload-only changes.
- **Queues, extensions and replay.** Interleave multiple sources, bursts at and over the step limit, custom
  modifiers and triggers, callbacks that request changes, and recorded playback across context changes. Verify
  ordered draining and the documented overflow behavior. Run the same trace twice and after serialization.

Run seeded, property-based traces in CI and rotate additional seeds on regular longer runs. Vary frame cadence,
input types, user counts, context changes, reconnects and queue pressure together. Use invariants such as legal
phase transitions, no stuck input after release or cancellation, deterministic replay and isolation between users.
Save seed, build, platform and minimized trace on failure, then add the smallest reproduction to the fixed suite.

### 7.3 Measure latency in ticks and time

| Measure | How to verify it | Cutover requirement |
|---|---|---|
| **First eligible update** | Stamp an accepted event at Godot intake and log the first process or physics view where a consumer can read its result. Exercise arrivals just before and just after the configured intake cutoff, automatic and manual ticking, and mixed event bursts. Use immediate actions for the latency check. | **Zero additional ticks** for admitted events within the supported workload. Arrivals past the cutoff must appear in the next eligible update. |
| **Intra-tick order and timers** | Feed timestamped edges at equal times and at known offsets within long frames. Assert which step observes each edge, how long the input was held, and which events dispatch before the next step. Also test when event timing is disabled or unavailable. | Preserve order, elapsed time and expected transitions. Intentional delays from configured triggers follow their own deadlines. |
| **Wall-clock latency and cost** | Record intake, core evaluation, publication and dispatch separately on the same monotonic clock. Compare old and new on the same machine, engine version, build settings and prerecorded stream. Warm up, repeat runs, reuse input events, and report median, p95, p99, worst case and missed updates at idle, steady input, bursts and context churn. Track plugin-owned allocations separately. | Improve the agreed hot-path scenarios and show no repeatable regression in p95/p99 or missed updates beyond the measured run-to-run noise. Measure that noise and agree on workload budgets before judging the result. |

Report the input rate, tick cadence, active users and binding counts, queue limits, and coalescing settings
for each run. Cross-check core timing with a real Godot consumer that reads the view in its process or
physics callback. Use fixed 30, 60 and 120 Hz schedules and repeat with irregular cadence and a deliberate
long frame. These measurements cover latency inside the plugin and its Godot integration. Claims about
device-to-display latency need a separate hardware measurement.

### 7.4 Switch after the evidence is complete

1. Run the requirement suite, independent regressions, adapter tests and current-format round trips on
   supported CI platforms. Require zero unexplained trace differences. Document intentional behavior
   changes and cover each with an expected-result test.
2. Re-run the latency and allocation matrix on a comparable build and publish the results against the old
   runtime. Record the tested workload envelope and the manual checks completed.
3. Exercise the ECS runtime in development builds and test the release candidate through the new API.
   Make it the single shipped runtime after the checks above pass. Use a pinned reference build for
   comparisons and regression diagnosis.
4. Retain the expected-result fixtures, saved traces, replay runner, fuzz corpus and latency checks after
   removing the old runtime from the release path. Use that evidence to review future changes to the API
   and behavior intended for 1.0.

## 8. C# design guidance

Use C# 14 where it simplifies the implementation, eliminates a measured allocation or makes ownership clearer.
Keep straightforward loops and data types where they already express the behavior. Verify features used with
Godot resources against the supported compiler and source generator before using them across the plugin.

| Candidate | When to adopt it |
|---|---|
| `readonly struct`, `ref` access and spans | Use in internal state buffers where in-place updates avoid copies and the lifetime is obvious. |
| Generic kernels with `static abstract` members | Use if profiling shows meaningful dispatch overhead and a specialized implementation passes the same correctness suite. |
| `params ReadOnlySpan<T>` | Consider when it removes a measured allocation and callers can use the signature easily. |
| Nullable reference types | Use in new core code and enable for extracted modules when their null contracts are clear. |
| `field` keyword | Use where a property becomes clearer. For exports, check Inspector visibility, property order and saved-resource round trips first. |
| Collection expressions | Use where the type and allocation behavior are clear. |

## 9. Historical baseline measurements

These are the historical results supplied with the original proposal. The reported fixtures were
`PerformanceTests` and `ArchitectureBaselineTests`, run on revision `033fa2c` with the added baseline cases.
The build was Debug with `-p:Optimize=true`, headless Godot 4.8 RC2 and .NET 10 on an AMD Ryzen 5 8500G
running Windows 11. Figures were reported as medians of seven runs of 400 ticks.

The original report observed run-order noise of roughly 20% and noted that the event cases allocated new
Godot `InputEvent` wrappers in the benchmark itself. Reproduce the baseline with reused events and matched
build settings before comparing new results. The allocation targets refer to plugin-owned allocations.

| Case | Time per tick | Allocated per tick | Target for the new core |
|---|---|---|---|
| 100 bindings, one key held, no events | 25.5 µs (255 ns/binding) | 0 B | ≤ 3 µs |
| 1,000 bindings, one key held, no events | 298 µs (298 ns/binding) | 0 B | ≤ 30 µs |
| 4,000 bindings, one key held, no events | 2,255 µs (564 ns/binding) | 0 B | ≤ 120 µs |
| 1,000 bindings, one key event per tick | 359 µs | 122 B | ≤ 40 µs, 0 B |
| 600 bindings (200 actions, 8 contexts), mouse motion | 107 µs | 114 B | ≤ 15 µs, 0 B |
| Same, 16 keys down and up per frame (32 steps) | 565 µs | 3,372 B | ≤ 80 µs, 0 B |
| 1 / 4 / 8 input users with 600 bindings each | 71 / 287 / 621 µs (~72–78 µs per user) | 111 B | linear, ≤ 15 µs per user |
| 100 held actions, no listeners / C# callback each / signal connected | 48 / 51 / 56 µs | 0 B | ≤ 6 µs + dispatch |
| Context added or removed every tick (600 + 20 bindings) | 366 µs | 180,151 B | ≤ 20 µs, 0 B |
| Press to triggered, 620 bindings | same tick (400/400), event + tick 74 µs median and 138 µs p99 | 0 B | same tick, ≤ 15 µs |
| 200 structured actions steady | 198 µs | 176 B | ≤ 30 µs, 0 B |
| Touch: 16 drags per frame | 203 µs | 10 B | ≤ 40 µs |
| XR: 8 poses committed at 1 kHz (feed + tick) | 222 µs | 0 B | ≤ 40 µs |
| Recording on / replay | 113 / 91 µs | 1,562 / 0 B | ≤ 20 µs, ~0 B |
| Profiling on | 273 µs | 310,661 B | opt-in, ≤ 10 % over the tick, pooled |

`ActionValue` measured 104 bytes in that build. Dispatch measured about 30 ns per C# callback and 80 ns
per signal event. Evaluation is the first optimization target on that evidence.

The targets are design goals from the original proposal. Use the comparable benchmark runs and the
behavioral requirements in §7 to decide readiness.

### 9.1 Reproduced with reused events (phase 1)

The same fixtures on this branch (phase 1, which includes the RTV fixes), on the same machine class: AMD Ryzen 5
8500G, Windows 11 Pro (Insider Preview), headless Godot 4.8 RC2 through 2dog, .NET SDK 11.0.100 building
`net10.0`, Debug with `-p:Optimize=true`. Every input event is made once and fed again, and each case runs once
untimed before its seven timed runs of 400 ticks. Times are the medians of three separate processes, with their
range where all three ran the case; rows without a range (held actions, recording) and the press-to-triggered row
come from runs 1 and 2 only. Runs 1 and 2 agreed within about 10% for most cases, but up to 28% (structured values).
Run 3 was slower in some cases, up to about 40% (several input users, the context switch), and close to the others
in the rest, so the machine's own run-to-run noise is at least that large. Without the untimed run, the first case of a process measured up to seven
times slower.

| Case | Original | Reproduced: time per tick | Allocated per tick |
|---|---|---|---|
| 100 bindings, one key held, no events | 25.5 µs | 26.0 µs (25.4–26.1) | 0 B |
| 1,000 bindings, one key held, no events | 298 µs | 300 µs (300–321) | 0 B |
| 4,000 bindings, one key held, no events | 2,255 µs | 1,869 µs (1,635–1,938) | 0 B |
| 1,000 bindings, one key event per tick | 359 µs, 122 B | 349 µs (347–388) | **0 B** |
| 600 bindings (200 actions, 8 contexts), mouse motion | 107 µs, 114 B | 82 µs (71–87) | **0 B** |
| Same, 16 keys down and up per frame (32 steps) | 565 µs, 3,372 B | 460 µs (457–522) | **0 B** |
| 1 / 4 / 8 input users with 600 bindings each | 71 / 287 / 621 µs, 111 B | 71 / 282 / 642 µs (67–96 / 279–429 / 629–944) | 7 B |
| 100 held actions: no listeners / C# callback each / signal connected | 48 / 51 / 56 µs | 46 / 51 / 54 µs | 0 B |
| Context added or removed every tick (600 + 20 bindings) | 366 µs, 180,151 B | 341 µs (336–493) | 180,100 B |
| Press to triggered, 620 bindings | same tick 400/400; 74 µs median, 138 µs p99 | same tick 400/400; 67 µs median, 114 µs p99 (runs 1–2) | 0 B |
| 200 structured actions steady | 198 µs, 176 B | 180 µs (158–201) | 176 B |
| Touch: 16 drags per frame | 203 µs, 10 B | 175 µs (165–183) | 0 B |
| XR: 8 poses committed at 1 kHz (feed + tick) | 222 µs | 158 µs (156–204) | 0 B |
| Recording on / replay | 113 / 91 µs, 1,562 / 0 B | 114 / 80 µs | 1,354 / 0 B |
| Profiling on | 273 µs, 310,661 B | 257 µs (255–289) | 310,518 B |

What this changes:

- **The event allocations were the benchmark's.** Every event case allocates 0 B per tick once events are reused.
  The plugin-owned allocations left are structured values (176 B), the system tick (7 B), recording (1,354 B),
  recompiling on a context switch (180 KB) and profiling (310 KB). These are the allocation targets for the new core.
- **Times reproduce within noise.** The two steady runs agree with the original to within 2% for 100 and 1,000
  bindings. The 4,000-binding case came in 17% faster, inside the noise measured above. A comparison of runtimes must
  interleave old and new runs in the same session and repeat them; it cannot be judged against this table alone.

**Latency (architecture §7.3).** `LatencyTests` checks the tick-level requirements on every run. Through Godot's input
path and real frames, an event admitted before a frame is readable in that frame's process and physics callbacks, and
one that arrives after the autoload ticked is readable in the next frame. When the game ticks manually before reading,
the event is still readable in the same frame. A probe behind 40 events is readable in the same frame. Behind more
events than the step limit (128), it waits exactly one frame.

The opt-in wall-clock matrix (`LatencyTests.Latency_WallClock`, 620 bindings, events reused, 200 untimed ticks, 400
samples, two runs) times intake, evaluation with dispatch, and publication separately:

| Workload | Intake (median) | Event to Started callback: median / p95 / p99 / worst | Tick: median / p99 | Publication | Missed | Allocated per tick |
|---|---|---|---|---|---|---|
| Idle | 0.8 µs | 21 / 26 / 35 / 41 µs | 86–94 / 139 µs | 0.1 µs | 0 | 0 B |
| Steady mouse motion | 1.2 µs | 22–23 / 30–32 / 36–38 / 46 µs | 115–124 / 180–206 µs | 0.1–0.2 µs | 0 | 0 B |
| Burst of 32 key events | 9–10 µs | 601–615 / 706–781 / 818–985 / 1,126 µs | 688–697 / 897–1,113 µs | 0.1–0.2 µs | 0 | 0 B |
| Context switch every tick | 0.8 µs | 254–269 / 493–498 / 976–1,106 / 15,159 µs | 408–427 / 1,137–1,280 µs | 0.1 µs | 0 | 186,520 B |

The event-to-callback time grows with the burst, because the probe is evaluated after the 32 events queued before
it. The context-switch worst cases (about 15 ms) are garbage collections of the recompile's allocations. In the burst
case, the intake worst case (22–32 ms) is a single outlier in each run and was not investigated. Missing: fixed 30,
60 and 120 Hz real-time schedules, irregular cadence and a deliberate long frame through real frames; physics-loop
timing; and device-to-display latency (which needs hardware).

## 10. Merged changes and remaining work

- [Phase 3](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/23) shipped explicit users, routes and scoped lifetimes, and removed the public player API.
- [Phase 4 baseline](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/28) preserved the pre-cutover trace corpus.
- [Phase 4 runtime](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/29) shipped compiled routing, selective evaluation and compact publication in the C# runtime.
- [V2 runtime research](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/30) tracks a separate comparison of C# Native AOT, C++ and Rust.
