# Runtime architecture: where it is, where it goes

**Status: proposal.** Nothing here is implemented yet. It describes the target design for the runtime core and how
to get there in steps that each keep the requirement suite in [design.md](design.md) green. The measured baseline
it starts from is in §9.

## 1. Goals

1. **Performance and latency.** A tick costs little and stays flat as projects grow; steady-state ticks allocate
   nothing; an input is visible to gameplay in the frame it arrives, at its real moment within the frame.
2. **A clean, extendable core.** Each part has one job, owns its state and talks to the rest through a small,
   documented surface. Adding a trigger, modifier, source, device backend or whole feature does not mean editing
   the core.
3. **Validated behaviour.** Every requirement keeps its tests, and the edge cases nobody wrote down are hunted by
   generated input (§7).
4. **An independent plugin.** The API is designed for the plugin's own users; the demo adapts to it, never the
   other way round.
5. **Modern C# where it helps.** Features are used where they make the code faster, safer or shorter to read
   (§8), not for their own sake.

## 2. Where it is today

The runtime is object-oriented and works well; it was not built data-oriented.

```
Godot events ──► EnhancedInput (autoload Node) ──► InputPlayer (one Node per player, 18 partial files, 6.7k lines)
                    intake, ticking, devices           raw state · contexts · compiled bindings · action states ·
                                                        rebinding · haptics · recording · sensors · prompts · layouts ·
                                                        modes · scopes · sequences · profiler — one object's fields
```

What is already right, and is kept:

- **Definitions are separate from state.** Actions, contexts, bindings, sources, modifiers and triggers are
  resources holding settings only; per-player memory lives in the player (SRC-10, MOD/TRG memory).
- **Bindings are compiled** when contexts, profile, mode or bindings change, not every tick (PRF-1).
- **Event-accurate steps.** Each input event within a frame is evaluated as its own step at the moment it arrived,
  so a press and release inside one slow frame last as long as they really did, and time-based triggers stay exact.
- **Consumption is decided before evaluation**, so actions can be evaluated in any order; chords and macros read
  other actions' phases in the same step, a dependency cycle falling back to the previous phase.
- **No frame of delay.** The autoload ticks first in the frame (process priority `int.MinValue`), before gameplay
  code (`TickMode.Auto`); an event fed before a tick is triggered by that tick (measured: 400/400).
- **313 numbered requirements**, each mapped to tests (1,055 tests), plus an opt-in benchmark suite.

What holds it back:

| Issue | Effect |
|---|---|
| One `Node` per player holds every feature's state, split over partial files that share private fields | Any feature can touch any other's state; hard to reason about, test in isolation or extend without editing the class |
| The core state lives in a scene-tree `Node` | The core cannot run without the tree; the "player" concept is tied to local split-screen players (§4) |
| State is found through `Dictionary<EnhancedInputAction, …>` and similar maps keyed by resource identity | A hash lookup per action per step; scattered objects; cost per binding grows with project size (§9: 255 → 564 ns per binding from 100 to 4,000 bindings) |
| Every active binding is evaluated every tick, changed or not | 4,000 bindings with one key held and no events cost 2.3 ms per tick |
| Actions are resolved lazily and recursively (an action that reads another resolves it first) | Correct, but the order is implicit, recursion depth follows the data, and the hot loop carries save/restore bookkeeping |
| Triggers and modifiers are polymorphic resources called through virtual methods, with per-binding memory objects | Flexible, but every built-in pays for the most general shape; `ActionValue` is 104 bytes and is copied through every stage |
| Recompiling allocates heavily | A context added or removed costs 0.37 ms and 180 KB of garbage (a menu opened every tick) |
| Structured values allocate a little every tick | 176 bytes per tick for 200 structured actions held steady |

## 3. Principles of the target design

1. **Authoring and runtime are different layers.** Resources stay the editing and saving format. The runtime
   never walks resources in the hot path; it runs a compiled form.
2. **Data-oriented core, system-style passes.** State lives in flat arrays indexed by dense ids, grouped by what
   is read together. Each pass (system) has declared inputs and outputs and runs in a fixed order. This takes the
   parts of an entity-component-system design that pay off for input — dense data, explicit passes, no hidden
   coupling — without a general entity framework, which input does not need (hundreds to a few thousand bindings,
   not millions of entities).
3. **Do only what changed.** A binding whose inputs, timers and dependencies did not change keeps last step's
   result. Time-based triggers register when they next need a look.
4. **The core is plain C#.** No Godot types or scene-tree calls in the core; Godot is an adapter around it. The
   core is deterministic and single-threaded: the same inputs and deltas give the same outputs.
5. **Features are modules.** Haptics, recording, sensors, prompts, rebinding, layouts, modes, sequences and the
   profiler each own their state and plug into named points of the pipeline.
6. **Extension points are interfaces with a fast path.** Built-in triggers and modifiers compile to specialised
   kernels; custom ones keep working through the same interface they use today.
7. **The public API is a facade.** Gameplay code keeps its calls; how they are answered changes underneath.

## 4. Input users (what `InputPlayer` really is)

An `InputPlayer` is not about a player character. It is the unit that consumes input through its own contexts:

| It holds | Example |
|---|---|
| The devices it owns | keyboard and mouse, pad 1, a touch area, an XR hand |
| Its active contexts and their priorities | gameplay 0, vehicle 10, pause menu 100 |
| Its raw input and per-action state | values, phases, timers |
| Its profile and settings | rebinds, sensitivity, accessibility timing |

Local players are one use. The same unit serves a bot or AI driving actions by injection, a replay, the editor's
tool input (`ToolInputPlayer` already exists), a UI focus layer with its own contexts, and a remote user whose
events arrive over the network.

Target:

- **`InputUser`** — a plain C# object in the core: contexts, profile, state, owned devices. No `Node`.
- **`InputWorld`** — the core's root: the compiled programs, the users, device routing, the systems, the clock.
  `EnhancedInput` (autoload) owns one and adapts Godot to it.
- **`InputUserNode`** — optional scene-tree wrapper for those who want Godot signals and Inspector editing.
- **Device routing** is its own part: devices are assigned to users (join, claim, release, reconnect), instead of
  each player filtering every event.

Renaming `InputPlayer` is a breaking change, allowed in 0.x. It would keep an `[Obsolete]` alias for one minor
version (decision D1, §10).

## 5. Target structure

```
 Authoring (Resources, editor, saved files) ─── unchanged for users
        │ compile (on change; incremental)
        ▼
 Program (immutable): dense ids · binding table · source table · kernel parameters · dependency order
        │
        ▼
 Core — InputWorld (plain C#)
   per user, flat arrays:  RawChannels[] · BindingState[] · KernelMemory[] · ActionState[] · EventBuffer
   systems per step:       Intake → Route → Consume → Read → BindingModifiers → BindingTriggers
                           → Combine → ActionModifiers → ActionTriggers → Phase & edges → Emit
   module hooks:           before/after named systems (gestures, sequences, sensors, recording, haptics…)
        │
        ▼
 Integration (Godot adapters): EnhancedInput autoload · InputUserNode · GDScript bridge · frame views
        │
        ▼
 Tools: editor dock, inspector, diagnostics, profiler (read the core through its debug surface)
```

### 5.1 Data model

- **Dense ids.** Compiling assigns each action, binding, source channel and kernel an `int` id. Lookups by
  resource happen only at the API edge (one dictionary hit per call from gameplay), never inside a step.
- **Program per context set.** The compiled program depends on the active contexts, the user's layout and
  profile. It is immutable and replaced when those change. Recompiling is incremental (one context added →
  its bindings appended, ids kept) and pooled, so switching contexts costs microseconds and no garbage.
- **State in arrays of small structs.** `ActionState` splits into what the step needs (value, phase, timers) and
  what queries need (last triggered time, provenance), so the hot array stays small. Structured values (poses,
  rays, contacts, skeletons) live in their own arrays and are referenced by id instead of riding inside a 104-byte
  `ActionValue`.
- **Kernel memory.** Each trigger and modifier instance gets a fixed slot (typed fields for built-ins, an object
  slot for custom ones) instead of a `TriggerMemory` object per binding.

### 5.2 Systems and order

One **step** runs the passes in a fixed order; a tick is one step per input event plus the frame step, as today.

1. **Intake** — Godot events (and backend samples) become timestamped channel changes in a queue.
2. **Route** — each change goes to the users that own its device.
3. **Consume** — from the active contexts' priorities, decide which channels each binding may read (as today:
   before evaluation, never from trigger results).
4. **Read → modifiers → triggers → combine → action modifiers → action triggers** — over the bindings and actions
   that are dirty this step, in the program's **dependency order**: an action that reads another (chord, macro,
   condition) comes after it. A cycle is broken at compile time and reads the previous step, which is today's rule
   made explicit, with no recursion at runtime.
5. **Phase & edges** — the phase state machine (EVT-1) and input edges.
6. **Emit** — append events to the user's event buffer (plain structs, no allocation).

**Dispatch** (callbacks, Godot signals, GDScript) runs after the step from the event buffer, outside the core, so
user code can never run in the middle of a pass. That is already the rule; the buffer makes it structural.

### 5.3 Extension points

| Extend | How (target) | Today |
|---|---|---|
| Trigger | `InputTrigger` resource; built-ins compile to kernels, a custom one runs through the same `Update(in TriggerContext…)` it overrides today | Same resource and method, always virtual |
| Modifier | `InputModifier` resource, same scheme | Same |
| Condition | `InputCondition` resource, same scheme | Same |
| Source / device | `InputBackend` feeding channel changes into Intake | `InputBackend` |
| Feature | A module (`IInputModule`) registering state and hooks before/after named systems | A partial file of `InputPlayer` |
| Output | `IHapticsOutput`, `IAdaptiveTriggerOutput`, `IForceFeedbackOutput` fed by the haptics module | Same interfaces |

Custom extensions written today keep compiling and behaving the same: the compatibility path is the current
virtual call.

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

Kept from today: event-accurate steps, ticking before gameplay (`TickMode.Auto`, first in the frame), no frame of
delay. Added:

- **Late sampling** of polled sources (sensors, XR poses) as close to the tick as the backend allows, with the
  sample's own timestamp carried through to `ActionState`.
- **Timestamps end to end**: when an event carries a time (backends can supply one), it is used instead of the
  arrival time.
- A **latency test** that fails if any input kind needs more than the tick it arrives in (§9 baseline: zero ticks).

### 5.6 Threading

The core runs on the main thread and is deterministic. Backends may produce samples on other threads; they hand
them over through a single-producer queue drained at Intake (today's registries use `lock`; that moves to the
hand-over point only).

## 6. Public API

Gameplay calls keep their shape: `action.WasPressed()`, `player.GetValue(action)`, `OnTriggered`, signals,
GDScript `was_pressed`. They are answered from the core's arrays through the action's id. Breaking changes are
limited to decisions listed in §10 and announced in the changelog with migration notes. The demo is updated to
the API, not the API to the demo.

## 7. Validation

1. **The requirement suite stays the contract.** All 313 requirements keep their tests and must pass at every
   phase.
2. **Differential testing.** While both cores exist, the same generated event streams run through the old and the
   new core and their action values, phases, events and edges are compared step by step. Any difference is either
   a bug or a documented decision.
3. **Property-based and fuzz tests.** Random event streams, deltas, context switches, rebinds, device disconnects
   and replays, checked against invariants:
   - only legal phase transitions (EVT-1);
   - nothing stays pressed after its input is released, cut off or its device disconnects;
   - a replay reproduces the recorded outputs exactly;
   - steady-state ticks allocate nothing;
   - the same inputs and deltas give the same outputs (determinism);
   - a failing case is shrunk to a minimal stream and added as a regular test.
4. **Benchmarks as a gate.** §9's cases run on every phase; a phase may not regress them, and the targets below
   are the bar for the new core.

## 8. Modern C# where it helps

| Feature | Where it helps |
|---|---|
| `readonly struct`, `ref` returns, `Span<T>` / `ReadOnlySpan<T>` | State arrays updated in place (`ref ActionState s = ref states[id]`), no copies of large values, slices of the binding table per action |
| Generic kernels with `static abstract` interface members | Built-in triggers and modifiers compiled to specialised code without virtual calls |
| `params ReadOnlySpan<T>` | API helpers that take several items without allocating an array |
| Nullable reference types | On from the start in the new core and each module as it moves; catches the null cases tests miss |
| `field` keyword | Exported properties that validate or notify in their setter lose their hand-written backing field (about 67), after a test that Godot's generator still lists them correctly |
| Collection expressions | Where they read more clearly; not as a blanket rewrite |
| `System.Threading.Lock` | The backend hand-over point |

Not planned: rewriting `== null` to `is null`, or other changes that only alter style.

## 9. Baseline (measured)

Opt-in benchmarks: `PerformanceTests` and `ArchitectureBaselineTests` (run with
`-- --explicit only --filter-class "*PerformanceTests" --filter-class "*ArchitectureBaselineTests"`).
Measured on revision `033fa2c` plus the new baseline cases, Debug build with `-p:Optimize=true` (JIT optimisation on,
editor code included), headless Godot 4.8 rc2, .NET 10, AMD Ryzen 5 8500G, Windows 11. Medians of 7 × 400 ticks.
Run-to-run noise is visible (the macro case measured faster *with* macros than without, an ordering effect), so
treat differences under ~20 % as noise. **Allocation in the event cases is mostly the benchmark's own**: each case
creates a new Godot `InputEvent` per event (about 105 bytes of managed wrapper each); the touch case, which reuses
pre-made events, shows 10 bytes per tick. The targets' "0 B" means none allocated by the plugin.

| Case | Time per tick | Allocated per tick | Target for the new core |
|---|---|---|---|
| 100 bindings, one key held, no events | 25.5 µs (255 ns/binding) | 0 B | ≤ 3 µs |
| 1,000 bindings, one key held, no events | 298 µs (298 ns/binding) | 0 B | ≤ 30 µs |
| 4,000 bindings, one key held, no events | 2,255 µs (564 ns/binding) | 0 B | ≤ 120 µs |
| 1,000 bindings, one key event per tick | 359 µs | 122 B | ≤ 40 µs, 0 B |
| 600 bindings (200 actions, 8 contexts), mouse motion | 107 µs | 114 B | ≤ 15 µs, 0 B |
| Same, 16 keys down and up per frame (32 steps) | 565 µs | 3,372 B | ≤ 80 µs, 0 B |
| Players: 1 / 4 / 8 × 600 bindings | 71 / 287 / 621 µs (~72–78 µs per player) | 111 B | linear, ≤ 15 µs per player |
| 100 held actions, no listeners / C# callback each / signal connected | 48 / 51 / 56 µs | 0 B | ≤ 6 µs + dispatch |
| Context added or removed every tick (600 + 20 bindings) | 366 µs | 180,151 B | ≤ 20 µs, 0 B |
| Press to triggered, 620 bindings | same tick (400/400); event + tick 74 µs median, 138 µs p99 | 0 B | same tick; ≤ 15 µs |
| 200 structured actions steady | 198 µs | 176 B | ≤ 30 µs, 0 B |
| Touch: 16 drags per frame | 203 µs | 10 B | ≤ 40 µs |
| XR: 8 poses committed at 1 kHz (feed + tick) | 222 µs | 0 B | ≤ 40 µs |
| Recording on / replay | 113 / 91 µs | 1,562 / 0 B | ≤ 20 µs, ~0 B |
| Profiling on | 273 µs | 310,661 B | opt-in; ≤ 10 % over the tick, pooled |

`ActionValue` is 104 bytes. Dispatch itself is cheap (about 30 ns per C# callback and 80 ns per signal event);
the cost is in evaluation, which is where the redesign aims.

Targets are an order of magnitude below today: the work per binding in a step is a few loads and compares, so a
flat-array layout that skips unchanged bindings should land well under 30 ns per binding. They are goals to
measure against, not promises; §11's phases report the numbers as they land.

## 10. Decisions needed

| # | Question | Proposal |
|---|---|---|
| D1 | Rename `InputPlayer` to `InputUser` (with `InputUserNode` for the scene tree)? | Yes, with an `[Obsolete]` alias for one minor version |
| D2 | Keep a `Node` per user at all? | Optional `InputUserNode`; the core does not need it |
| D3 | GDScript API: keep the current names? | Keep; they call the facade |
| D4 | Keep same-step chord semantics exactly (an action reading another sees this step's phase; cycles see the previous one)? | Yes, it is a requirement (CTX/TRG tests) |
| D5 | Engine pin | Move to Godot 4.8 stable when it ships, before phase 3 |

## 11. Phases

Each phase ships on its own, passes the full suite and the benchmarks, and leaves the public API working.

| Phase | Work | Done when |
|---|---|---|
| 0 | This document and the baseline benchmarks | Agreed |
| 1 | **Test harness first**: generated event streams, invariants, shrinking; a determinism check | Fuzz suite runs in CI and finds nothing on today's core (or the findings are fixed) |
| 2 | **Modules**: move haptics, recording, sensors, prompts, profiler, layouts, modes, scopes, sequences out of `InputPlayer` behind module interfaces | `InputPlayer` is the pipeline plus contexts and state; benchmarks unchanged |
| 3 | **InputUser and InputWorld**: the core as plain C#; device routing on its own; `EnhancedInput` and the player node become adapters; D1 applied | Core tests run without a scene tree |
| 4 | **Data layout**: dense ids, state arrays, event buffer, incremental pooled recompiling | Allocation targets met; differential tests green |
| 5 | **Ordered systems and kernels**: dependency order replaces lazy resolving; dirty tracking; built-in kernels | Time targets met; differential tests green |
| 6 | Remove the old core and the differential harness; nullable on everywhere in the runtime | Suite, fuzz and benchmarks green |
