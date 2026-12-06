# Runtime architecture: where it is, where it goes

**Pre-1.0 proposal.** This document describes the runtime and public API the plugin intends to stabilize for
1.0. Public types, signatures and saved formats can change during this work. The behavioral contract lives
in [design.md](design.md). Section 7 defines the cutover checks and §9 records the original benchmark baseline.

## 1. Goals

1. **Performance and latency.** Keep the cost proportional to the input and timers that changed. Aim for zero
   plugin-owned allocations in steady state. Publish input in the first eligible update, with intra-tick timing
   preserved wherever the source can supply it.
2. **A clear, extensible core.** Give each system a documented responsibility and state owner. Define a small
   set of extension points for modifiers, triggers and device backends before stabilizing their signatures.
3. **Verified behavior.** Keep the requirement suite and add expected-result tests, differential traces and
   generated edge cases before switching runtimes (§7).
4. **An independent Godot plugin.** The public API works in a project with no demo assets. The demo exercises the
   same API available to every project.
5. **Practical C# 14.** Adopt language features where they make code clearer, safer or measurably faster (§8).

## 2. Where it is today

The current runtime uses Godot objects and shared state across partial classes.

```
Godot events ──► EnhancedInput (autoload Node) ──► InputPlayer (one Node per player, 18 partial files, 6.7k lines)
                    intake, ticking, devices           raw state · contexts · compiled bindings · action states ·
                                                        rebinding · haptics · recording · sensors · prompts · layouts ·
                                                        modes · scopes · sequences · profiler — one object's fields
```

What is already right, and is kept:

- **Definitions are separate from state.** Actions, contexts, bindings, sources, modifiers and triggers are
  resources holding settings. Per-user runtime memory currently lives in `InputPlayer` (SRC-10, MOD/TRG memory).
- **Bindings are compiled** when contexts, profile, mode or bindings change, not every tick (PRF-1).
- **Event-accurate steps.** The queue preserves the ordered changes delivered to the plugin. When event timing
  is enabled it uses their observed arrival times, so a press and release inside one slow frame can both be
  observed with the appropriate elapsed time.
- **Consumption is decided before evaluation.** Chords and macros read other actions' phases in the same step.
  Recursive reads are guarded and can see an earlier committed value on the back edge. Capture that behavior
  in traces before changing how cycles are evaluated.
- **Same-tick publication.** In `TickMode.Auto`, the autoload uses process priority `int.MinValue` to
  update before ordinary gameplay code. The original benchmark saw a press trigger in the same tick in
  all 400 trials.
- **313 numbered requirements**, each mapped to tests (1,055 tests), plus an opt-in benchmark suite.

What holds it back:

| Issue | Effect |
|---|---|
| One `Node` per player holds every feature's state across partial files | Shared private fields make features harder to reason about, test in isolation and extend. |
| Core state lives on a Godot `Node` | A standalone `InputPlayer` can be fed and ticked without joining a scene tree. The implementation still depends on Godot and the public API uses local-player terminology (§4). |
| State is found through `Dictionary<EnhancedInputAction, …>` and similar maps keyed by resource identity | Evaluating a step requires hash lookups across scattered objects. In the original benchmark the cost grew from 255 to 564 ns per binding between 100 and 4,000 bindings (§9). |
| Every active binding is evaluated every tick, changed or not | 4,000 bindings with one key held and no events cost 2.3 ms per tick |
| Actions are resolved lazily and recursively (an action that reads another resolves it first) | Correct, but the order is implicit, recursion depth follows the data, and the hot loop carries save/restore bookkeeping |
| Triggers and modifiers are polymorphic resources called through virtual methods, with per-binding memory objects | Built-ins use the same general dispatch and memory shape as custom extensions. The 104-byte `ActionValue` passes through every stage. |
| Recompiling allocates heavily | A context added or removed costs 0.37 ms and 180 KB of garbage (a menu opened every tick) |
| Structured values allocate a little every tick | 176 bytes per tick for 200 structured actions held steady |

## 3. Principles of the target design

1. **Compile authored resources.** Godot resources remain the authoring and save format. The built-in evaluation
   path works from compiled data.
2. **Keep ECS inside the plugin.** Use dense IDs, arrays grouped by access pattern and ordered systems with
   explicit inputs and outputs. Gameplay code sees actions, contexts and input users through the Godot API.
3. **Evaluate changes and due timers.** Reuse a binding's previous result when its input, dependencies and
   eligibility are unchanged and it has no pending work. Honor custom hooks and time-based behavior on every
   step they require.
4. **Use a deterministic, plain C# core.** Given the same intake, deltas, configuration and extension results,
   the same ordered operations produce the same output. Godot-specific work goes through the adapter.
5. **Give features ownership of their state.** Extract a module when it has a clear boundary and use named
   integration points for haptics, recording, sensors, prompts, rebinding, layouts, modes, sequences and profiling.

## 4. InputUser and InputWorld

**`InputUser` is the public handle for an independent input consumer.** It has active mapping contexts
and priorities, a binding layout and profile, routed inputs, and independent action values and timers.
A consumer can be a document window, an editor tool, a replay, a bot, or a set of gameplay objects. It
can receive several devices or only synthetic input. Use another context when the same consumer needs
different bindings. Create another user when the routing or action state needs to be independent.

**`InputWorld` is the internal runtime owner.** It owns compiled programs, user state, device routing, the
clock and the ECS systems. The user's public identity stays stable until it is removed, even if internal
storage is compacted. A stale handle must never start reading a newly created user that reused its storage.
Saved profile IDs, Godot device IDs and dense ECS indices each have their own lifetime.

The `EnhancedInput` autoload owns the world for normal Godot use. It collects events, runs the configured
ticks, publishes frame views and dispatches signals and callbacks. The explicit API starts with zero users.
A host creates the users it needs and selects their routes. Optional scene and editor adapters can own that
setup and expose Inspector properties and signals. Standalone tools or test hosts can supply their own
intake and clock through an adapter. Device assignment, focus, sharing and reconnect are routing policies
managed by the world.

## 5. Target structure

```
 Authoring (Godot resources, editor, saved files)
        │ compile changes incrementally
        ▼
 Program (immutable): dense ids · binding table · source table · kernel parameters · dependency order
        │
        ▼
 Internal ECS — InputWorld (plain C#)
   per user, flat arrays:  RawChannels[] · BindingState[] · KernelMemory[] · ActionState[] · EventBuffer
   systems per step:       Intake → Route → Consume → Read → BindingModifiers → BindingTriggers
                           → Combine → ActionModifiers → ActionTriggers → Phase & edges → Emit
   named integration points for sequences, sensors, recording, haptics and profiling
        │
        ▼
 Public API: EnhancedInput · InputUser · actions · contexts · routes · frame views
 Optional host adapters: Godot nodes · GDScript bridge · editor/debug tools
        │
        ▼
 Gameplay, UI, tools, replay and the demo use the public API
```

### 5.1 Data model

- **Dense ids.** Compilation assigns each action, binding, source channel and kernel a dense integer ID.
  Resource lookup belongs at the API or compilation boundary. Dense indices stay private to the program.
- **Program per context set.** The compiled program depends on the active contexts, layout and binding
  overrides. Replace it at a documented boundary. Carry modifier and trigger memory forward for entries whose
  identities and effective settings permit it. Use incremental compilation and pooling where benchmarks identify
  a meaningful cost from context switches or profile edits.
- **State in arrays of small structs.** `ActionState` splits into what the step needs (value, phase, timers) and
  what queries need (last triggered time, provenance), so the hot array stays small. Structured values (poses,
  rays, contacts, skeletons) live in their own arrays and are referenced by id instead of riding inside a 104-byte
  `ActionValue`.
- **Kernel memory.** Each trigger and modifier instance gets a fixed slot (typed fields for built-ins, an object
  slot for custom ones) instead of a `TriggerMemory` object per binding.

### 5.2 Systems and order

A tick processes ordered input steps, then a final sample for accumulated deltas and open timers.

1. **Intake** — Godot events (and backend samples) become timestamped channel changes in a queue.
2. **Route** — each change goes to the users that own its device.
3. **Consume** — from the active contexts' priorities, decide which channels each binding may read (as today:
   before evaluation, never from trigger results).
4. **Read → modifiers → triggers → combine → action modifiers → action triggers** — over the bindings and actions
   that are dirty this step, in dependency order. An acyclic chord, macro or condition reads its upstream action
   from this step. For read cycles, specify which edges use prior committed values, test that rule and review
   any differences from the current guarded recursion. Keep unconditional event feedback validation separate.
5. **Phase & edges** — the phase state machine (EVT-1) and input edges.
6. **Emit** — append events to the user's event buffer (plain structs, no allocation).

**Dispatch** drains the event buffer after each step through the adapter. Preserve callback order and define
when writes from callbacks become visible, including injected actions, context changes and rebinds.
Custom modifiers, triggers and conditions run at defined evaluation points through the public
extension interfaces.

### 5.3 Extension points

| Extend | How (target) | Today |
|---|---|---|
| Trigger | An `InputTrigger` resource supplies settings and a virtual evaluation hook for custom code. Compile built-ins to kernels where profiling justifies it. | `InputTrigger.Update` |
| Modifier | An `InputModifier` resource transforms a value with the evaluation step and sample timing available. | `InputModifier.Apply` |
| Condition | An `InputCondition` resource reads the inputs and action state available to the current step. | `InputCondition` |
| Source / device | `InputBackend` feeding channel changes into Intake | `InputBackend` |
| Feature | An internal module owns its state and declares the passes it uses | A partial file of `InputPlayer` |
| Output | `IHapticsOutput`, `IAdaptiveTriggerOutput`, `IForceFeedbackOutput` fed by the haptics module | Same interfaces |

Exercise the extension surface with custom Godot resources outside the demo. Confirm that it supports
sample timing, per-user state and current-step action reads. A specialized built-in kernel must meet the
same behavioral contract as its reference implementation.

### 5.4 Feature modules

| Module | From today's | Owns |
|---|---|---|
| Rebinding & profiles | `InputPlayer.Rebinding` | profile, capture, presets, settings |
| Layouts | `InputPlayer.Layouts` | resolved layout per user (an input to compiling) |
| Modes | `InputPlayer.Modes` | active mode, switching on device use |
| Scopes | `InputPlayer.Scopes` | temporary context pushes, subscriptions |
| Sequences | `InputPlayer.Sequences`, `Sequences/` | macro runs, markers |
| Sensors | `InputPlayer.Sensors` | polling, fusion, orientation |
| Structured values | `InputPlayer.Structured` | pose, ray, contact, pen, skeleton arrays |
| Haptics | `InputPlayer.Haptics` | effects, mixing, outputs |
| Recording & replay | `InputPlayer.Recording` | recorder, replay clock |
| Prompts | `InputPlayer.Prompts`, `Prompts/` | prompt queries, icon sets |
| Profiler & debug | `InputPlayer.Profiler`, `.Debug` | trace buffers (opt-in, read-only on the core) |
| Godot output | `InputPlayer.Godot`, `.View` | InputMap mirroring, frame views |

### 5.5 Latency

Keep event-accurate steps and publish the configured update's input view before its gameplay callbacks. An
event admitted before the intake cutoff must be visible in the first update that can process it. An event
arriving after the cutoff is eligible for the next update. An interaction such as Hold or exclusive Tap may
delay its output by design. Its progress and completion still belong to the correct step.

Sample polled sensor and XR sources as late as the backend allows. Carry trustworthy backend timestamps in a
defined monotonic clock domain and preserve intake order for ties. When a source supplies no usable timestamp,
use the adapter's observed arrival time. Section 7 specifies how to verify update eligibility, ordering and
elapsed latency.

### 5.6 Threading

The world evaluates on one thread. Backends that produce samples on other threads hand them over at intake.
Use a single-producer queue per producer or an explicitly multi-producer queue. Define ordering across producers
and test queue limits and reconnect behavior. Any threading change must preserve the same event trace for the
same ordered input.

## 6. Public API

### 6.1 Actions, contexts and consumers

The current API uses player zero as the target for action shortcuts and many GDScript calls. Each
additional `*_for` method repeats a player-index lookup. Replace that pattern in the new API with one
explicit handle and one set of action queries. A caller acquires an `InputUser` at setup and passes it
to whichever part of the application needs input.

| Concept | Responsibility |
|---|---|
| Action | A reusable command or value definition. The same saved action can represent Save, Select, Move or a tool gesture. |
| Mapping context | A named set of bindings and its priority within one user's active contexts. |
| Input route | How events reach a user. A host can choose a specific Godot window, selected devices, or manual intake for tools and replay. |
| Input user | Reads action state, activates contexts and owns scoped subscriptions for one independent consumer. |
| EnhancedInput | Creates users, manages routing and adapts the Godot lifecycle. Profiles, recording and diagnostics use explicit operations on the selected user. |

Action resources and generated action members identify the action. One user runs the queries, whether the
caller passes a resource or uses the GDScript bridge. Keep the distinction between physical input edges
and trigger lifecycle events. Process and physics frame views expose the same read vocabulary for their
respective snapshots. Share the lookup and value conversion implementation across polling, frame views
and scripts.

### 6.2 Show the everyday API with an application

These signatures illustrate the proposal. Set up routing and mappings once for the window and keep their
lifetime with the window owner.

```csharp
var input = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(window));
var shortcuts = input.PushContext(editorCommands);
```

The window reads input through the selected handle.

```csharp
if (input.WasPressed(saveDocument))
    SaveDocument();
```

Release the context handle when the shortcut set is no longer needed and close a window-owned user when
its window closes. Other objects can borrow the same handle. A second document window can use the same
action resources with its own focus route and state. A game with several independent control sets uses
the same calls with separate device routes. A game can also let several systems share one user's state.

Device routing occurs before context consumption. An explicit sharing policy can route one device to
several users, for example two sets of keys on one keyboard. Each user evaluates its own contexts and
consumption rules. Window routing uses window-scoped events and respects the host's focus and intake
policy. Assign window-independent devices explicitly. Manual users receive events or injections sent
to their handle. Device join, hot-seat switching and character possession are application workflows
assembled through these operations.

### 6.3 Pre-1.0 API policy

Ship one public API for input consumers. Replace `InputPlayer`, numeric player lookups, implicit
default-action shortcuts and player-index GDScript variants with explicit `InputUser` handles. Remove
superseded APIs when their replacement is ready. Pre-1.0 source and binary compatibility, deprecated
wrappers and migration of old saved formats are outside the cutover requirements.

Update the demo, generated bindings, examples and tests to use the current API in the same change.
Record changes affecting early adopters in the changelog. Before 1.0, document the supported public
surface, extension hooks and saved resources. Use broadly applicable names, predictable errors and
the same action semantics in C# and GDScript.

Keep host and player policies (joining, possession, hot-seat switching) in optional adapters and
application code, outside the general-purpose action API.

## 7. Validation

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

## 8. Modern C# where it helps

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

## 9. Baseline (measured)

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

## 10. Decisions before cutover

| Area | Decision |
|---|---|
| Input API | Ship explicit `InputUser` handles with one action query vocabulary. Use pre-1.0 to remove superseded entry points and settle the surface intended for 1.0. |
| Scene integration | Keep `InputWorld` internal. Use the autoload or an optional adapter to set up window, device and manual routes. |
| Dependency cycles | Preserve acyclic same-step reads. Approve and pin any change in feedback read behavior with an expected-result test before it becomes the default. |
| Engine and benchmark pins | Compare runtimes on the same pinned Godot and .NET versions. Rebaseline separately when upgrading the toolchain. |
| Performance envelope | Agree on the supported burst sizes, user counts and tail-latency budgets from comparable baseline runs. Publish the envelope with the cutover results. |

## 11. Phases

Each phase is independently reviewable. Update the API, examples and fixtures together when a pre-1.0 change
breaks a caller. Run the relevant behavioral, serialization and performance checks on each change.

| Phase | Work | Done when |
|---|---|---|
| 0 | Agree on the public input API and its boundary with the internal ECS. | Review the same calls for a document window, multiple independent users and manual input in a project without the demo. |
| 1 | Build the test harness, add known regressions, and reproduce the latency and allocation baseline. | Expected-result tests, deterministic traces, seeded cases and adapter latency measurements run against the current runtime. |
| 2 | Extract modules with clear state owners and test their behavior through the Godot facade. | Behavioral, current-format and adapter suites pass and benchmark results show no repeatable regression. |
| 3 | Introduce `InputUser` and the internal `InputWorld`. Replace superseded public entry points as their new paths become available. | Plain C# core tests run without Godot. Public API and extension tests exercise the Godot adapter. |
| 4 | Introduce dense storage, compiled routing and ordered systems. Optimize dirty updates and kernels where measurements justify them. | Expected-result tests and differential traces pass. The benchmark report shows the gains and identifies remaining bottlenecks. |
| 5 | Verify the ECS runtime in development builds, then switch the shipped runtime. | All §7.4 cutover requirements pass for the release candidate. |
| 6 | Finalize the documented API and extension surface for 1.0. | Regression, trace replay, fuzz and latency checks cover the supported behavior, including the current saved formats. |
