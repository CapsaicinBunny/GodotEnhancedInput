# Behavioral contracts and invariants (Phase 2, deliverable 2)

This page lists the behavior the suite must prove, as stable IDs (`INV-<AREA>-<n>`) for tests, the reference model
and the risk matrix ([RiskMatrix.md](RiskMatrix.md)) to cite.

**Nothing here redefines behavior.** Each row says where its rule comes from:

| Status | Meaning |
|---|---|
| **DOC** | Stated in the docs. The quoted text is the contract. |
| **DOC-IMPLIED** | Follows directly from documented rules (cited), but no single sentence states it. The owner should confirm it before tests treat it as a contract. |
| **UNDOC** | Current behavior that existing tests pin, with no doc behind it. Accidental until the owner decides. Tests must not treat it as correct. |
| **AMB-n** | The docs conflict, or are silent where a contract is needed. See [Ambiguities](#ambiguities-for-the-owner-to-decide), each with a proposed resolution. |

Sources are given as `docs/<file>` with its section heading, or as a `design.md` requirement ID. design.md uses
some IDs twice: SRC-1 to SRC-4, TRG-1 and MOD-1 appear in §3.2, §3.4 or §3.5 and again in §3.12. Those are written
with their section, for example "design.md §3.12 SRC-2". Quotes are short and verbatim. "Owner NN" refers to the
owner's scenario list in the brief.

**How far to trust the statuses.** DOC rows are verified: I read the cited doc section and the quote is copied
from it. DOC-IMPLIED rows are inferred by me from the cited rules. UNDOC rows are verified only where a test is
named with `file:line`; the others come from earlier auditors' findings files and were not re-read. The docs not
re-read for this page are named in the rows that need them (for example modifiers.md under AMB-21).

## 1. Action independence (INV-IND)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-IND-1 | An input event re-evaluates only the actions that read its channels (directly, through macro steps, or transitively through actions they read), plus every action at the frame's final sample. An action that reads none of the changed channels, and reads no action that does, gets no event and no state change from it. | design.md AUD-8: "an input event evaluates the actions reading its channels … and, transitively, the actions reading those; … every action at the frame's end" | DOC |
| INV-IND-2 | Pressing, holding or releasing the input of action B never ends, resets, re-triggers or changes the value, phase, elapsed time or provenance of an action A that does not read B or B's channels and shares no consumed channel with B. | Edits: `docs/ownership.md`, "The rule": "An edit does not disturb what it did not touch. Editing one binding leaves every other held action held, with no event." Input: follows from INV-IND-1 and per-action state (`docs/concepts.md` diagram, "action state (per player)") | DOC-IMPLIED (input), DOC (edits) |
| INV-IND-3 | There is no limit on how many actions are active (Started and not yet ended) at once. The 128-step budget limits event steps per tick, not active actions. | `docs/limits.md`, "Supported workload": "No count is refused: actions, bindings, contexts, users and devices have no limit". `InputPlayer.MaxStepsPerTick`: "Event steps one tick evaluates, one per change that has to be seen on its own" | DOC |
| INV-IND-4 | Actions and contexts are identified by resource identity, not by name. Renaming an id or name changes no runtime outcome. | design.md ACT-4, CTX-2. `docs/concepts.md`: "Actions are compared by resource identity. The `Name` is used to match `InputEventAction` events and for logs" | DOC (the `InputEventAction` name match is the documented exception) |
| INV-IND-5 | An action resource shared by many contexts and users holds no per-user state. Each user's phase, value and history are its own. | `docs/ownership.md` table: "`EnhancedInputAction` … no: phase, value and history live in each user" | DOC |
| INV-IND-6 | Adding any number of unused actions or bindings (bound to nothing pressed) changes no other action's outcome. | follows from INV-IND-1 and INV-IND-3 | DOC-IMPLIED (metamorphic "add 1,000 unused actions") |

## 2. Concurrent activation (INV-CON)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-CON-1 | Any number of actions may start, trigger and end in one step. Each gets its own events, following the phase table. | design.md EVT-1. `docs/concepts.md`, "The tick": "Phase changes (started, triggered, completed, canceled) are raised at once, in order." | DOC |
| INV-CON-2 | A held action raises its steady events (`Triggered` again, `Ongoing`) at most once per frame, however many other events arrived. | design.md EVT-9. `docs/concepts.md`: "at most once per frame, however many other events arrived" | DOC |
| INV-CON-3 | A one-shot that fired at an event (pressed, released, tap, a macro's last step) stays triggered until the frame ends, and ends on the next frame. | `docs/concepts.md`, "The tick" | DOC |
| INV-CON-4 | A chord and the key it reads, pressed in one step, trigger in that step. For a modifier-first chord, "the same step counts as LB first". | design.md TRG-16. Golden `same_step_chord` | DOC |
| INV-CON-5 | Dispatch order between *different* actions that change in the same step, and between several subscribers of one action's event, is deterministic and stated. | none | AMB-7 |

## 3. Multiple simultaneous sources (INV-MSRC)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-MSRC-1 | Several bindings driving one action combine by its accumulation: Strongest (per component, the largest magnitude) or Sum (opposite keys cancel). | design.md ACT-3. `docs/concepts.md`, "Game actions and values" | DOC |
| INV-MSRC-2 | Letting go of one of two held bindings is no release. While another binding still gives input, the action goes on with no event and no cut. | design.md AUD-17: "letting go of one of two held bindings is no release". RTV-8: "While another binding still gives input, the action goes on with no event and no cut." | DOC |
| INV-MSRC-3 | Losing one device (disconnect, transfer) while another device still holds the action leaves the action held, with no event. Losing the last input ends it Canceled with the device's reason. | `docs/concepts.md`, Binding contexts: "When an action loses its input without being released (… its pad disconnected or given to another player …) it ends as canceled". RTV-12: "as when the owner's device is lost" (structured) | DOC-IMPLIED for numeric actions (RTV-8's rule applied to device loss) |
| INV-MSRC-4 | A two-axis stick source takes both axes from one pad. For "any pad" it takes the pad pushed furthest, and never mixes two pads. | design.md ROB-1 | DOC |
| INV-MSRC-5 | An event's `Binding` is "the strongest that fired". Which binding is named when two give equal magnitude is stated. | `docs/concepts.md`, "Where an event came from". Tie: none (pinned by `Mutation/EvaluateMutationTests.ASecondKeyOnAHeldAction_MovesNeitherItsSourceNorItsChangeTime`) | DOC; tie UNDOC (AMB-18) |
| INV-MSRC-6 | Analog takeover (a stick moved while a key holds the same action) follows accumulation. Switching the current device needs deliberate input "pushed past halfway; poses and sensors do not count". | `docs/sources-and-devices.md`, "What a user is using" | DOC |
| INV-MSRC-7 | The device the user last used changing never disables another device's bindings, except through a configured control scheme switch. | MDE-1: "the mode follows the device used unless locked"; owner 01 expects no disabling | AMB-11 |
| INV-MSRC-8 | Both sides of a key axis held read by the `Opposing`/`OpposingVertical` rule: `Neutral` 0 (default), `LastWins` the side pressed last (release returns to the other), `FirstWins` the first until released, `NegativeWins`/`PositiveWins` that side. This holds at every step order (W, S, release W, D, release S: owner 05). | `docs/sources-and-devices.md`, "Opposing inputs": "the axis reads 0 by default" | DOC |

## 4. Event ordering and conservation (INV-ORD)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-ORD-1 | Every on/off change of a channel is queued in arrival order and evaluated as its own step. A press and release in one frame are both seen in that frame. A tap raises Started, Triggered and Completed on the same tick, in that order. | design.md SRC-6. `docs/concepts.md`: "a tap fires `Started`, `Triggered` and `Completed` on the same tick, in that order" | DOC |
| INV-ORD-2 | Changes on different channels keep their arrival order. Actions that read other actions see only the current step's events, so macros keep their order within a frame. | design.md SRC-6: "changes on different channels keep their order". EVT-10 | DOC |
| INV-ORD-3 | Timestamps place changes in time and never reorder them. A timestamp earlier than the one before it happens at that one's moment. One before the tick's start counts as the start. | `docs/backends.md`, "Time": "Timestamps place changes in time; they never reorder them." `docs/timing.md` row "Backend samples out of order" | DOC |
| INV-ORD-4 | Changes with identical timestamps are evaluated in arrival order, deterministically. | follows from INV-ORD-3: "A tick takes changes in the order they were written" | DOC-IMPLIED |
| INV-ORD-5 | A step's events are dispatched before the next step applies its change. | design.md RTV-7: "a step's events are dispatched before the next step applies its change" | DOC |
| INV-ORD-6 | Conservation within the workload: no press is lost, duplicated or delayed. | `docs/concepts.md`: "No press is lost or delayed, and time is real." SRC-6 | DOC |
| INV-ORD-7 | Lifecycle conservation: each activation has exactly one Started and exactly one terminal event (Completed or Canceled). Triggered and Ongoing occur only inside an activation. A terminal event is never repeated. | design.md EVT-1 table. `TraceProperties.LegalTransitions` checks it on traces | DOC |
| INV-ORD-8 | Past 128 event steps in a tick, the rest wait for the next tick, in order, and are never lost. A stream faster than the tick rate falls behind "by a few ticks at most, not more every tick". | `docs/limits.md`, `InputPlayer.MaxStepsPerTick`. RTV-7: "past the step limit the rest waits one frame, never lost" | DOC (scope and timing of the deferred events: AMB-10) |
| INV-ORD-9 | Past 256 queued changes on one channel, the oldest waiting change after the first is dropped. What stays keeps its own order and time, and the flood ends in its last state. Dropped changes are counted. | `docs/limits.md`, `RawInputState.MaxQueuedChanges` | DOC |
| INV-ORD-10 | Key echo (OS auto-repeat) is ignored, for any duration. | design.md SRC-7 | DOC |
| INV-ORD-11 | Two presses between publications read as one `WasPressed`, and `PressCount` counts both. | `docs/godot-integration.md`, "Physics and process frames" | DOC |
| INV-ORD-12 | An `InputEventAction` press and release within one frame behave like a key tap in one frame. | the concepts.md tap rule vs observed behavior (older-FINDINGS §5) | AMB-12 |

## 5. Context priority, blocking and consumption (INV-CTX)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-CTX-1 | Higher priority is evaluated first. Equal priorities go to the most recently added. | `docs/concepts.md`, Binding contexts. design.md CTX-1 | DOC |
| INV-CTX-2 | Pushing a context that is already active shares it and keeps its priority and options. The handle's `Conflict` reports what differed. `SetContextPriority` changes the priority on purpose. | `docs/concepts.md`, "Scopes and lifetimes" | DOC (conflicts with CTX-1: AMB-1) |
| INV-CTX-3 | Consumption: a binding of a consuming action claims the input it is actually using, only while it uses it, and hides it from every lower-priority context. Input nobody is using reaches the contexts below. | `docs/concepts.md`, Binding contexts, **Consumption** | DOC (conflicts with CTX-3: AMB-2) |
| INV-CTX-4 | Partial consumption: Ctrl + S above claims both keys only while both are held, and leaves S alone and Ctrl alone to the contexts below. A hold in progress claims before it triggers. | `docs/concepts.md`, **Consumption** | DOC |
| INV-CTX-5 | Claims are per channel and per device: W bound above takes W from a WASD composite below, but not A, S or D. A button on one pad is claimed on that pad only. A mapping limited to some controllers claims only on those controllers. | `docs/concepts.md`. design.md AUD-2 | DOC |
| INV-CTX-6 | A binding that cannot run (action disabled, out of the scheme or layout, not running while paused) claims nothing. | `docs/concepts.md`, **Consumption** | DOC |
| INV-CTX-7 | An action below that loses its input to a claim ends Canceled (`Blocked`). When the claim ends it gets the input back as held all along and does not fire again as a fresh press. | `docs/concepts.md`. design.md EVT-11 | DOC |
| INV-CTX-8 | A blocking context hides all sources from every lower context while it is active. | design.md CTX-4 | DOC |
| INV-CTX-9 | Ignore held sources until released: sources down when the context is added read zero in it until released once. Macro steps follow this too. | design.md CTX-5, AUD-1 | DOC |
| INV-CTX-10 | A suppressed binding is not evaluated. Its triggers' and modifiers' memories start over, and an action left with nothing ends Canceled with the reason, never firing a release-type trigger. | design.md CTX-6. `docs/concepts.md` (Bindings are **suppressed**) | DOC (a disabled custom modifier keeps its memory: AMB-14) |
| INV-CTX-11 | Context changes take effect together at the next tick, or at the next step when made from a callback, so there is never a frame with a half-switched set. | `docs/concepts.md`, "Scopes and lifetimes" | DOC |
| INV-CTX-12 | Handles are counted: a context stays active until every hold on it is released. A second dispose is a no-op. The `Force…` operations end every hold. | `docs/concepts.md`. `docs/users-actions.md` | DOC |
| INV-CTX-13 | Bindings in the same context all see the input. Consumption never hides upward or sideways. | `docs/concepts.md`: "Bindings in the same context all see the input." | DOC |
| INV-CTX-14 | Any sequence of push, remove, switch and reprioritise, in any order and of any length, leaves the same state as a fresh push of the final set: no ghost context, stale plan, leaked claim or held input. | owner 13, 21. INV-CTX-11 covers one change, nothing covers a long sequence | UNDOC as a sequence property (DOC-IMPLIED by INV-CTX-11 and INV-RES-1) |

## 6. Accumulation and binding ownership (INV-OWN)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-OWN-1 | Only firing bindings add to the action's value. A binding fires when it has no triggers or its triggers are triggered. | design.md TRG-13 | DOC |
| INV-OWN-2 | Accumulation is rotation-aware for rotation kinds. | design.md VAL-2 | DOC (composition order of two rotations under Sum is not stated; a test pins it: `Mutation/EvaluateMutationTests.TwoRotationBindings_*`; UNDOC) |
| INV-OWN-3 | Structured values are judged by ownership, not by a non-zero value. Hiding a non-owner changes nothing. Hiding the owner with no other candidate cuts the activation off. With another candidate a pose, ray, skeleton or custom value hands over without a break. A contact or pen stroke ends and the other starts a new activation. An explicit owner never hands over. | design.md RTV-12 | DOC |
| INV-OWN-4 | With `BindingOwnership.Explicit`, the selection is by `BindingAddress`, which tells the same resource in different contexts apart. Replays that need it must set it again. | `docs/api-proposal.md` §2.6 | DOC |
| INV-OWN-5 | Injection contributors: each handle is its own contributor. The action gets the strongest numeric value (structured: the actuated sample updated most recently). One handle ending leaves the others' input alone. The action ends only when the contributors gave input and give none any more. | `docs/users-actions.md`, "Continuous injection" | DOC |
| INV-OWN-6 | Virtual-control handles follow the same rule: two on-screen buttons sharing a name each hold it, and the strongest (largest length) wins. `CancelVirtualControl` ends every handle on it. | `docs/users-actions.md`, "Continuous injection" | DOC |

## 7. User and device isolation (INV-ISO)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-ISO-1 | Each user has its own contexts, raw input, action states, profile and settings, and receives only what its route gives it. | design.md PLR-1. `docs/players-and-touch.md`, Users | DOC |
| INV-ISO-2 | Stage memory (modifiers, triggers, conditions) is per user and per evaluated stage slot, even when one resource serves several bindings and users. A field written in `Apply`/`Update` that leaks between users is a bug. | `docs/extensions.md`, "Rules an extension keeps". `docs/api-proposal.md` §2.8 "Memory is isolated per user and per evaluated stage slot" | DOC |
| INV-ISO-3 | A pad a route claims reaches only that user. Claims are exclusive unless shared on every participating route. Explicit claims take precedence over filters. | design.md PLR-2. `docs/api-proposal.md` §2.2 | DOC |
| INV-ISO-4 | Keys reach every user sharing a window. Pointer events reach a user only inside its region. A button or finger pressed in a region stays with that user until released. | `docs/godot-integration.md`, "Split screen and SubViewports" | DOC |
| INV-ISO-5 | One user's faulting extension never stops input for anyone else. | `docs/extensions.md`, "Faults": "An extension that throws never stops input for anyone." | DOC |
| INV-ISO-6 | An exception outside the extension slots (the evaluator itself) in one user's tick does not stop the other users ticking. `EnhancedInput.Tick` rethrows once every user has ticked. | `docs/extensions.md`, "The plugin's own bugs" | DOC |
| INV-ISO-7 | Haptics, lights, trigger resistance and force feedback reach only the user's own devices. A transfer stops the old owner first. | design.md HAP-1, HAP-2, HAP-3, ISO-1 | DOC |
| INV-ISO-8 | Only one route at a time polls Godot's InputMap, and only on the main host. Losing it is a cut. | design.md ROB-2 | DOC |
| INV-ISO-9 | Removing one user's inputs from a trace leaves every other user's log unchanged. | design.md RTV-6 ("keep users isolated"). `TraceProperties.Isolated` | DOC |
| INV-ISO-10 | Replaying into one user changes nothing for other users, live or replaying. | follows from INV-ISO-1. Tested by `ReplayGuaranteeTests.UsersJoiningAndLeaving_*` (not re-read) | DOC-IMPLIED |

## 8. Temporal correctness (INV-TIME)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-TIME-1 | Input time is game time, the sum of the deltas passed to `Tick`, never the wall clock. `Engine.TimeScale`, `--fixed-fps` and Movie Maker apply. | `docs/timing.md`, "The clocks" | DOC |
| INV-TIME-2 | Within a tick, each change is placed at the moment it arrived, as a fraction of the tick. This is on by default and off for `TickMode.Manual` (all changes at the frame's start). | `docs/timing.md`. `docs/godot-integration.md`, "Event times" | DOC |
| INV-TIME-3 | Each action's time advances by exactly the frame's delta over the tick, split at the moments its input changed. A key held 0.2 s of a 0.5 s frame was held 0.2 s. A long press within one slow frame is not a tap. | `docs/concepts.md`, "The tick". design.md EVT-8. `docs/timing.md` "Low frame rates" | DOC |
| INV-TIME-4 | Frame-rate independence: the same timestamped input gives the same logical outcome (events, order, phases, end reasons; values within tolerance) at any cadence, including 15–1000 fps, variable and zero deltas, where the contract is event-time. Differences are limited to where a time-based completion is observed. | design.md PRF-2: "timers are frame-rate independent". `docs/timing.md` "Low frame rates". Owner's timing matrix | DOC for timers and splitting; scope and quantisation AMB-8 |
| INV-TIME-5 | NaN, infinite and negative deltas count as 0. A zero delta advances no timer. | `docs/timing.md`, "A stall or hitch". design.md PRF-2 | DOC |
| INV-TIME-6 | In `Auto`, one tick moves input time by at most one second (or `Engine.TimeScale` seconds when that is larger). `Manual` passes the delta as given. | `docs/timing.md`, "A stall or hitch" | DOC |
| INV-TIME-7 | Pause: an action without `TriggerWhenPaused` is canceled (`Paused`), gets no input while paused, and its timers start over after. One with `TriggerWhenPaused` keeps running and counting. | `docs/timing.md`, rows "Pausing the tree". design.md EVT-6 | DOC |
| INV-TIME-8 | Time-based triggers advance on ticks without new events (a hold completes, a pulse repeats). | design.md TRG-14 | DOC |
| INV-TIME-9 | Thresholds: a hold fires when held "at least the hold time" and a tap when "released within the tap time". The comparison at exactly the boundary, and 1 ms either side, is stated. | design.md TRG-5, TRG-6, TRG-7 | AMB-9 |
| INV-TIME-10 | Per-user `hold_time_scale`, `tap_time_scale` and `repeat_time_scale` stretch durations, not the clock. | `docs/timing.md`, "The clocks" | DOC |
| INV-TIME-11 | Focus loss or suspension (with `ResetInputOnFocusLoss`) ends held input as `FocusLost` or `ApplicationSuspended`. Timers do not resume, and a key still down afterwards is not a new press. | `docs/timing.md`. design.md ROB-3 | DOC |
| INV-TIME-12 | A replay runs on the recorded deltas and arrival moments, not on the live delta. | `docs/timing.md`, "Replay" | DOC |
| INV-TIME-13 | `ElapsedSeconds` counts from the start, including the starting tick. `TriggeredSeconds` counts time spent triggered. Both are still reported on the completing or canceling tick and reset afterwards. | `docs/concepts.md`, "Phases and events" | DOC (EVT-2 wording differs: AMB-6) |
| INV-TIME-14 | Elapsed and triggered time, timestamps and intervals stay accurate over long sessions (hours of ticks). | none (owner: "long-running clock precision") | UNDOC |

## 9. Callback ordering and reentrancy (INV-CB)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-CB-1 | Callbacks run after the step has evaluated every action it touches, so a callback reading another action sees that step's state. | design.md EVT-5 | DOC |
| INV-CB-2 | An action's own events in one step come in phase-table order: Started before Triggered or Ongoing, and an end last. | design.md EVT-1. `docs/concepts.md` (tap order) | DOC |
| INV-CB-3 | A context change made in a callback takes effect for the rest of the tick, from the next step. | design.md EVT-11. `docs/concepts.md`, "Scopes and lifetimes" | DOC |
| INV-CB-4 | An injection begun, changed or ended during a tick (event-step or frame-step callback, fire-action event) counts from the next tick. `ClearInput` cuts at once. | design.md AUD-4. `docs/users-actions.md` | DOC |
| INV-CB-5 | A tick started from inside a tick is ignored and counted (`ReentrantTicksIgnored`), with one warning. | `docs/limits.md`, last paragraph. design.md PRF-2 | DOC |
| INV-CB-6 | A callback or C# handler that throws is skipped, and the others still run. | `docs/extensions.md`, Faults table, "Callback" | DOC |
| INV-CB-7 | Fire-action events that lead back to their own action at any phase are reported as an error, and players skip the event that closes the loop. | design.md AUD-3 | DOC |
| INV-CB-8 | A route change requested during evaluation keeps the event being processed. Later intake follows the new route. | `docs/architecture.md` §2 | DOC |
| INV-CB-9 | A same-step read of another action through an evaluation context sees that action as of this step, whichever binding is listed first. A recursive read uses the previous evaluation of the action being evaluated. | design.md AUD-5. `docs/architecture.md` §4 step 3. `docs/api-proposal.md` §2.8 | DOC (cycles of custom stages: AMB-13) |
| INV-CB-10 | Adding or removing a context binding from a callback is seen before the next input event of the same tick. An in-place edit of a handed-out list from a callback takes effect at the next tick. | `docs/ownership.md`, "How this is checked" | DOC |
| INV-CB-11 | Closing a user from its own callback stops its later callbacks, evaluates nothing after that step, and completes when the tick ends. | tests pin it (`Users/InputUserLifecycleTests.cs:170-215`). `docs/api-proposal.md` §2.3 says only what `Close()` does | UNDOC (timing inside a tick) |
| INV-CB-12 | A stage (modifier, trigger or condition) must not change configuration from inside a tick. What happens if it does is stated. | `docs/extensions.md`: "Do not change the configuration from inside a tick" | AMB-15 |

## 10. Resource ownership and runtime memory (INV-RES)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-RES-1 | An edit to a resource in use takes effect at the next tick, exactly as if the resource had been built that way. Conditions, sequences, `TriggerGroup` lists and Curves edited in place need `RefreshBindings()`. | `docs/ownership.md`, "The rule" and table | DOC (conflicting guidance: AMB-5) |
| INV-RES-2 | An edit leaves every untouched held action held, with no event. | `docs/ownership.md`, "The rule" | DOC |
| INV-RES-3 | A binding change under a held input ends the action as Canceled (`BindingChanged`; a layout switch: `LayoutChanged`; the layout's reason wins when both happen before one recompile), never as a release. | design.md MAP-7, CUT-1, RTV-10 | DOC (ownership.md says "completes": AMB-4) |
| INV-RES-4 | Stage memory is per user and per stage slot. A plan rebuild keeps memory when the slot, binding, effective source and stage identities match. Changing them starts new memory. | `docs/api-proposal.md` §2.8, "Memory and resource edits". design.md AUD-7 | DOC |
| INV-RES-5 | Reads never write. Collections are copies taken at the call. Profile sources are deep copies. Authored resources are shared by reference. | `docs/api-tiers.md`, "What a read hands out". design.md AUD-22 | DOC |
| INV-RES-6 | A dropped context, subscription or injection handle stays in effect until its user closes. There is no release on garbage collection. | `docs/users-actions.md`, "Lifetimes" | DOC |
| INV-RES-7 | Steady-state ticks allocate nothing (1,000 bindings). | design.md PRF-1 | DOC |
| INV-RES-8 | Bounded retention: a published frame keeps at most 256 events per action and counts stay exact. A recording stops growing at its limits and warns once. | `docs/limits.md` | DOC |
| INV-RES-9 | Repeated setup and teardown (users, contexts, scopes, backends, recordings) retains nothing: memory, Godot objects and subscriptions return to the baseline. | none. The `Spikes` folder pins engine handle facts only | UNDOC |
| INV-RES-10 | A custom stage's memory reset occasions are stated, and a disabled stage's memory is handled the same way for triggers and modifiers. | trigger reset documented (InputPlayer.Evaluate.cs ClearDisabled comment, stages-FINDINGS §5). Modifier keeps memory | AMB-14 |

## 11. Device identity and lifecycle (INV-DEV)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-DEV-1 | A device's `Id` stays the same when it reconnects, even under another index. A pad is matched by serial, else by model. Identical pads without serials get separate identities. | `docs/sources-and-devices.md`, "Identity and reconnection". design.md DEV-5, DEV-7 | DOC |
| INV-DEV-2 | A different pad (another model, or by identity) that receives a freed index never inherits the claim, and the missing pad still goes home. | design.md PLR-4, DEV-7 | DOC |
| INV-DEV-3 | A disconnect cuts off what the pad held (Canceled, `DeviceDisconnected`), keeps the claim, raises `DeviceLost`, and `DeviceRegained` on return. Every held button and axis of that pad ends, whatever their number. | design.md PLR-4, CUT-1 | DOC (all-held-at-once is DOC-IMPLIED) |
| INV-DEV-4 | Ambiguous identical pads follow `ReconnectWithoutSerial` (`Automatic`: to the user who lost theirs first, game told; `Ask`: waits, input reaches nobody). | design.md DEV-8 | DOC |
| INV-DEV-5 | Being told twice that a pad connected is not a reconnection. | `docs/sources-and-devices.md` | DOC |
| INV-DEV-6 | `TransferDevice` moves the claim and cuts the old owner off. Reassigning a pad mid-hold releases it for the old owner without pressing for the new one. | design.md PLR-2, PRF-2 | DOC |
| INV-DEV-7 | When the device in use disconnects, the user falls back to another usable one (another pad, then keyboard and mouse, then touch). | design.md DEV-6. `docs/sources-and-devices.md`, "What a user is using" | DOC |
| INV-DEV-8 | Effects on a lost device end and do not resume on reconnect. Looping effects stop. | design.md HAP-2 ("effects on a lost device end") | DOC (no-resume: tests pin it, `HapticHandleLifetimeTests.ADisconnect_*`) |
| INV-DEV-9 | Backend devices have persistent ids apart from runtime indices. Two backends with the same type and index stay apart. Input from removed or superseded devices is ignored. | design.md BKD-1, BKD-2 | DOC |
| INV-DEV-10 | Stuck input (a release that went elsewhere) is released, never pressed, by comparing with Godot's state, for users whose routes take Godot's input on a host in the tree. | design.md CUT-2. `docs/godot-integration.md`, "Event times" | DOC |
| INV-DEV-11 | A non-finite device reading is read as no input (zero). | `docs/users-actions.md`, "Feed input and inject values" | DOC |
| INV-DEV-12 | A device that sends a second press without a release, or a release without a press, gives at most one activation and never a stuck state. | none | AMB-23 |

## 12. Injection and replay isolation (INV-INJ)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-INJ-1 | Injected values skip binding modifiers and triggers, and go through the action's own. They work whether or not the action is in an active context. | `docs/concepts.md`, "Injected input". design.md EVT-7 | DOC |
| INV-INJ-2 | Injected input that was an action's only input and ends is a release (Released, Tap and charge triggers fire). Input cut off with `ClearInput` is not. | `docs/concepts.md`. design.md AUD-4 | DOC |
| INV-INJ-3 | Overlapping injection handles may be released or canceled in any order. Each affects only its own contribution (INV-OWN-5). | `docs/users-actions.md`, "Continuous injection" | DOC |
| INV-INJ-4 | NaN or infinity from code throws `ArgumentException` in C# (an error and `false`/`null` in GDScript), and nothing is injected. | `docs/users-actions.md` | DOC |
| INV-INJ-5 | During a replay, live input (events, on-screen controls, injections from code, backend devices, live cut-offs) is ignored, and `BeginInjection` returns an inactive handle. | `docs/recording-and-tools.md`, "Recording and replay". `docs/users-actions.md` | DOC |
| INV-INJ-6 | A replay gives the same values, phases and events on the same ticks, given the documented preconditions (start while nothing is held, the same contexts, scheme, profile and settings; game-code context changes are not recorded). | design.md REC-1. `docs/recording-and-tools.md` | DOC |
| INV-INJ-7 | Raw input is cleared when a replay starts, and whatever the replay still holds is released (`Replay`) when it ends or is stopped. | `docs/recording-and-tools.md`. design.md REC-2 | DOC |
| INV-INJ-8 | Recordings carry cut-offs with reasons, sensor samples in the right frame, and each input's moment within its tick. Live cut-offs do not reach a replay. | design.md REC-2 | DOC |
| INV-INJ-9 | An injection into an action that is in no context records and replays like any other. | INV-INJ-1 plus REC-1. Suspected bug `SurfacesSuspectedBugTests.AnInjectionIntoAnActionInNoContext_Replays` | DOC-IMPLIED |

## 13. Process and physics publication (INV-PUB)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-PUB-1 | `Auto` ticks once per frame, after the frame's input and before the first physics step and `_Process`. Code in either loop sees the same tick, and a press triggers once however many physics steps the frame has. `Physics` ticks every physics step and a press still triggers once. | `docs/godot-integration.md`, ticking table. `docs/timing.md` "Several physics steps per frame" | DOC |
| INV-PUB-2 | A loop's view collects the events of every tick and shows them for exactly one frame of its loop. A short press in a frame without a physics step is seen by the next physics step, and a frame with two physics steps does not see it twice. | `docs/godot-integration.md`, "Physics and process frames". `docs/api-proposal.md` §2.5 | DOC |
| INV-PUB-3 | Values and `IsTriggered` in a view reflect the latest publication of that loop. A frame keeps reporting its last publication during callbacks, while user reads see the current step. | `docs/api-proposal.md` §2.5 | DOC |
| INV-PUB-4 | An event admitted before a frame is readable in that frame's process and physics callbacks (also when the game ticks manually before reading). One arriving after the autoload ticked is readable in the next frame. | design.md RTV-7 | DOC |
| INV-PUB-5 | Frame event counts stay exact when the per-action log keeps only its newest 256 (`DroppedEventCount`, `EventLogTruncated`). | `docs/api-proposal.md` §2.5. `docs/limits.md` | DOC |
| INV-PUB-6 | A retained `ActionSnapshot` owns its data and never changes. Frames are live views. | `docs/api-proposal.md` §2.5. `docs/users-actions.md` | DOC |
| INV-PUB-7 | Consuming a buffered trigger through either loop's frame or through the user uses the activation up for all of them. A frame uses only an activation it has published. | `docs/users-actions.md` | DOC |
| INV-PUB-8 | A host out of the tree, ticked by hand, publishes only through `PublishFrames`. | `docs/godot-integration.md`. `docs/users-routing.md` | DOC |

## 14. C# and GDScript equivalence (INV-GD)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-GD-1 | Each snake_case GDScript method gives the same result as its C# member for the same state and inputs: reads, edges, phases, frames, subscriptions, injections, scopes and features. | `docs/architecture.md` §7.2: "equivalent results in C# and GDScript". `docs/api-proposal.md` §5 | DOC |
| INV-GD-2 | Every enum the GDScript API takes or returns has named values in `GEI`. | CHANGELOG ("for every enum the GDScript API takes or returns") | DOC (suspected bug `GdscriptSuspectedBugTests`; it is a default-run test since PR 98, not re-checked) |
| INV-GD-3 | A typed GDScript getter on a wrong kind reports an error and returns the neutral value. `has_value`/`get_sample` tell the cases apart. | `docs/users-actions.md`, "When a read has no usable value". design.md AUD-23 | DOC |
| INV-GD-4 | An end reason means the same in C# and GDScript, and one representation compares reliably across the API. | `get_state()["end_reason"]` is a string, `GEI.EndReason` is an int (api6-FINDINGS §5) | AMB-17 |
| INV-GD-5 | GDScript callables and lambdas held by a user (signals, subscriptions, scopes) are released when the user closes. | `docs/api-proposal.md` §2.3 ("tears down … subscriptions") | DOC |

## 15. Recovery and teardown (INV-REC)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-REC-1 | Overload may lose detail, but never the last state: a button never stays held and an output never keeps running because something filled up. | `docs/limits.md`, intro | DOC |
| INV-REC-2 | Cut-off input never releases. Focus loss, suspension, disconnects, reassignment, context removal, scheme and binding changes end held actions as Canceled with `EndReason`, and release-based triggers do not fire. | design.md CUT-1, CUT-3. `docs/concepts.md` | DOC |
| INV-REC-3 | An extension that throws fails closed: no input rather than wrong input, nothing left held or vibrating, `InputEndReason.ExtensionFault`, reported once per distinct fault. The next tick evaluates normally (one Started for one press). | `docs/extensions.md`, "Faults" | DOC (the "next tick" part is DOC-IMPLIED: "memories start afresh") |
| INV-REC-4 | `Close()` drops pending input, cancels held actions (Canceled, not released), and tears down contexts, subscriptions and outputs. The closed handle keeps its id, reads neutral and rejects mutations. Closing the host closes its users. | `docs/api-proposal.md` §2.3. `docs/users-routing.md` | DOC |
| INV-REC-5 | An id names one user for good. A stale handle (closed user, slot reused) can never read or drive the new user in that slot. | `docs/users-actions.md`, "Lifetimes": "a new user never reuses it, even in the same slot". `docs/architecture.md` §2 | DOC |
| INV-REC-6 | A refused backend post makes the host, at the next poll, end every input of that backend's devices (`Cleared`, haptics stopped), warn and call `ReportCurrentState()`. | `docs/limits.md`, `InputBackend.MaxPendingPosts`. `docs/backends.md` | DOC |
| INV-REC-7 | A window leaving the tree cuts what was held through it. Its claim stays. | `docs/godot-integration.md`, "More than one window" | DOC |
| INV-REC-8 | A profile that cannot be read (corrupt, not a profile, newer format) is refused with `LastLoadStatus`. Malformed entries are skipped with a warning. | design.md MAP-6. `docs/users-features.md` | DOC (loading under held input: AMB-22) |
| INV-REC-9 | Haptics, trigger resistance and force feedback are released on transfer, user removal, focus loss and suspension (`StopHapticsWhenInactive`). | design.md HAP-3. `docs/timing.md` | DOC |
| INV-REC-10 | Removing a backend ends its attachment before `Detached`. Posts are refused afterwards, and its devices disconnect. Freeing the host does the same. | `docs/backends.md`, "Threads". Suspected bugs `SurfacesSuspectedBugTests.FreeingTheHost_*` | DOC |

## 16. Scalability without arbitrary limits (INV-SCALE)

| ID | Invariant | Source | Status |
|---|---|---|---|
| INV-SCALE-1 | No count of actions, bindings, contexts, users or devices is refused. | `docs/limits.md`, "Supported workload" | DOC |
| INV-SCALE-2 | At 10,000 actions in one context, 32 users, 1,000 active bindings per user and 256 devices from one backend, input still works *for every action, user and device*, not just a sampled one. | `docs/limits.md` table: "at each one input still works" | DOC (what "works" covers: INV-IND-3) |
| INV-SCALE-3 | Every queue and history is bounded, with the overflow policy in `docs/limits.md` (step budget, channel queue, pending posts, recording, backups, frame events, depth limits, glyph cache). | `docs/limits.md`, "Limits" | DOC |
| INV-SCALE-4 | One backend flooding (up to its pending-post limit) never delays or drops another backend's or device's input beyond the documented step budget. | none (owner 49) | UNDOC |
| INV-SCALE-5 | Per-tick cost grows at most linearly with users and bindings. | `docs/architecture.md` §9 lists a target ("linear, ≤ 15 µs per user"), and `SupportedWorkloadTests` catches only quadratic paths | UNDOC as a contract (a design goal) |

## Accidental behavior pinned by current tests (UNDOC)

Tests pin these, but no doc states them. A test should not treat them as correct until the owner decides. Each
is listed with the test that pins it.

| What | Pinned by | Proposed decision |
|---|---|---|
| Freed user slots are reused last-closed-first | `Users/UserRoutingCoverageTests.cs:62-84` | not a contract: assert only "new generation, old id never matches" |
| Settled actions skip evaluation (`EvalTick < TickCount`, `LastTick`) | `Pipeline/ContextTests.cs:160-270` | performance, not behavior: move to a benchmark or diagnostics test |
| Exact step counts (`LastTickSteps`) | `StressTests.cs:256`, `RobustnessTests.cs:142`, `ReviewThreeTests.cs:63`, `ReviewFourTests.cs:54`, `:66`, `ContextTests.cs:250`, `:563` | replace with the observable effect (each change seen separately, in order, with its time) |
| On equal magnitude, the binding that was already giving input keeps the provenance | `Mutation/EvaluateMutationTests.ASecondKeyOnAHeldAction_*` | AMB-18 |
| Two rotation bindings under Sum compose in binding order | `Mutation/EvaluateMutationTests.TwoRotationBindings_*` | document it in structured-values.md, or relax the test |
| A disabled custom modifier keeps its memory | `CustomStageSafetyTests.DisablingACustomModifier_*` (stages) | AMB-14 |
| A mutual cycle of custom triggers sustains itself, and a cycle's reader ends one frame late | `CustomStageSafetyTests` (stages) | AMB-13 |
| A stage that releases a context or closes a user mid-tick works | `CustomStageSafetyTests` (stages) | AMB-15 |
| Source path leniencies (`key2:a`, `pad:a+`, `pad:button+3`, empty composite parts) | `InputSourcePathCoverageTests.APath_ParsesTo_ItsCanonicalForm` (stages) | document them in sources-and-devices.md "Source paths", or refuse them |
| A settings change raises `BindingsChanged` and `Profile.Changed` | `Users/UserSettingsTests` (api6) | document it (rebinding.md relies on it) |
| `SetForceFeedback(device, …)` is false for a backend wheel | api6-FINDINGS §5 | decide, then document it in the result table |

## Ambiguities for the owner to decide

Each item gives the conflicting or missing text and a proposed resolution. Until the owner decides, tests should
assert only what both readings agree on.

**AMB-1. Re-pushing an active context.**
- design.md CTX-1: "adding a context that is already active updates its priority and options".
- `docs/concepts.md`: "Pushing an active context again shares it and keeps its priority and options".
- The internal player follows CTX-1 (`Pipeline/ContextTests.cs:32-43` `ReAdd_UpdatesPriority`, on a bare `Rig`).
  The public `PushContext` follows concepts.md.

Proposed: concepts.md is the contract for the public API. Rewrite CTX-1, and move `ReAdd_UpdatesPriority` to
`user.PushContext` with the `Conflict` assertion, or to `SetContextPriority`.

**AMB-2. When consumption applies.**
- design.md CTX-3: sources are hidden "while the context is active (whether or not the source is currently
  pressed)".
- `docs/concepts.md`: a binding "claims the input it is actually using, and only while it uses it".

These contradict each other. Proposed: concepts.md (claim while in use) is the contract, since
`Pipeline/ConsumptionWhileActuatedTests` is built on it. Rewrite CTX-3.

**AMB-3. `ActionValue` shape.**
- design.md ACT-2: "carries the kind and a `Vector3`; it converts to `bool`, `float`, `Vector2` and `Vector3`".
- `docs/concepts.md`: four components, "there are no implicit conversions".

Proposed: rewrite ACT-2 from concepts.md, as api6-FINDINGS also proposed.

**AMB-4. Does a binding edit complete or cancel?**
- `docs/ownership.md`, "The rule": "An action whose new settings no longer actuate it completes
  (`InputEndReason.BindingChanged`)".
- design.md MAP-7 ("cancels the action (reason `BindingChanged`) instead of completing it") and CUT-1 ("binding
  changes end held actions as `Canceled`").

Proposed: Canceled, per CUT-1. Fix the word "completes" in ownership.md, and add a test that edits a held
binding's source in place and asserts Canceled, no Released edge and no release-type trigger.

**AMB-5. Whether an in-place edit needs `RefreshBindings`.**
- `docs/ownership.md`: every saved property of actions, contexts, bindings, sources and built-in stages is "seen
  without a refresh". Only conditions, sequences, `TriggerGroup` lists and Curves need `RefreshBindings`.
- `docs/api-tiers.md`, "What a read hands out": "after changing an authored list or source in place, call
  `user.RefreshBindings()`".
- `docs/api-proposal.md` §2.8: "If an edit changes what an active binding reads, notify the context … or call
  `user.RefreshBindings()`".

Proposed: ownership.md is the precise one, and `LiveEditTests` enforces it. Make the other two point to its table.

**AMB-6. When elapsed and triggered time reset.**
- design.md EVT-2: "both reset when it goes idle".
- `docs/concepts.md`: "still reported on the completing or canceling tick and reset afterwards".

Proposed: concepts.md. Rewrite EVT-2.

**AMB-7. Dispatch order between actions in one step, and between subscribers.** Only "raised at once, in order" is
stated (concepts.md), which covers one action's phase order. Nothing states:
- the order between two actions that change in the same step (context priority? binding order? action
  registration order?)
- the order between several subscribers of one event
- the order between the user's C# event, its Godot signal and `On` callbacks

Owner 07 asks for a deterministic tie-break. Proposed contract:
- (a) within a step, actions dispatch in a fixed order that does not depend on registration or hash order
  (proposed: evaluation order, that is context priority, then binding order within the context, then action
  order)
- (b) one action's subscribers run in subscription order
- (c) the doc states (a) and (b)

Until decided, tests should assert only per-action order and "deterministic across runs and registration
orders".

**AMB-8. Frame-rate invariance.**
- Manual ticking turns event times off (godot-integration.md, "Event times"), so outcomes there depend on how
  input is split into ticks by design.
- In Auto, Process and Physics, a time-based completion (a hold reaching its time between events) is detected at
  the next step. The docs do not say whether that is the frame's end or a moment placed inside the tick, nor what
  the event's `Timestamp` is.

Proposed contract for INV-TIME-4:
- with event times on, the event *sequence*, phases and end reasons are identical at every cadence for the same
  timestamped input
- a time-based completion is observed at the first evaluation step at or after its due time, so it may be up to
  one frame late but never early, and with a timestamp no earlier than the due time
- with event times off, the same holds once each event is fed in a tick of its own

The owner should confirm "never early, at most one frame late".

**AMB-9. Boundary comparisons.**
- design.md says "at least the hold time" (≥) and "released within the tap time" (inclusive?). The tap gap is
  unstated.
- The code adds a `TimeEpsilon` (`Triggers/HoldTrigger.cs:59`, `TapTrigger.cs:97`, `:100`, `:118`, `:135`,
  `:162`, read) that no doc mentions.

Owner 26 asks for 1 ms before, at and after every threshold. Proposed:
- Hold fires when held time ≥ hold time.
- Tap succeeds when the press lasted ≤ tap time.
- Gap succeeds when ≤ gap time.
- Buffer succeeds when ≤ buffer time.
- A tolerance of a stated size absorbs float accumulation, and is documented in triggers.md with its value.

Tests then assert at ±1 ms with event times on.

**AMB-10. The step budget's scope, and when deferred events happen.**
- `MaxStepsPerTick` is enforced per `InputPlayer`, that is per user (`Runtime/InputPlayer.Tick.cs:75`, read). The
  doc says only "Event steps one tick evaluates".
- No doc says what time a deferred event is placed at in the next tick: its original arrival moment (in the
  past, clamped to the tick's start) or later. That decides whether a hold measured across the backlog keeps its
  real duration.

Proposed:
- the budget is per user per tick
- deferred events keep their arrival order and are placed at the start of the tick that evaluates them, so input
  time never runs backwards
- limits.md states both

**AMB-11. Control-scheme auto-switching against device independence.**
- Owner 01: "last-used device change doesn't disable other devices".
- MDE-1: the active mode (control scheme) "follows the device used unless locked", and a switch cuts bindings of
  groups the new scheme lacks (`ControlSchemeChanged`).

Proposed: INV-MSRC-7 holds unconditionally when no control scheme is configured, or when the active scheme's
groups include every bound device's group. With auto-switching schemes, the cut is the documented exception.
Scenario 01 runs without schemes and once with a scheme that holds both groups.

**AMB-12. `InputEventAction` taps.**
- concepts.md: "A press and release within one frame are both seen in that frame — a tap fires `Started`,
  `Triggered` and `Completed` on the same tick".
- An `InputEventAction` quick press and release is Triggered in one tick and Completed in the next
  (`InputMapTests.InputEventAction_QuickPressAndRelease_IsSeenOnce`, older-FINDINGS §5).

Proposed: either make `InputEventAction` follow the tap rule, or document the exception in godot-integration.md
("InputMap actions").

**AMB-13. Cycles between stages.**
- PRF-2: "chord cycles neither hang nor fire".
- architecture.md §4: "A recursive read falls back to the action's previous evaluation".
- A mutual cycle of *custom* triggers (A = key or B, B = key or A) sustains itself with no input, and a cycle's
  reader ends one frame late on release (stages-FINDINGS §5).

Proposed: a cycle never fires or holds without input in any member, the same for built-in and custom stages.
Self-sustaining is a bug: write it as a suspected-bug test, not a pin.

**AMB-14. A disabled stage's memory.** A disabled trigger's memory is cleared, but a disabled custom modifier keeps
its memory and resumes with it (stages-FINDINGS §5). Proposed: the same rule for both. Clear on disable, as for a
suppressed binding (CTX-6), so a smoothing modifier switched back on starts fresh.

**AMB-15. Configuration changes from inside a stage.** extensions.md forbids them ("Do not change the configuration
from inside a tick"), but the runtime accepts a stage that releases a context or closes a user, and tests pin that
(stages-FINDINGS §1A). Proposed: keep it forbidden, and document the actual effect as "applied as if made from a
callback at that step" (the same rule as INV-CB-3), so a misbehaving extension is predictable. The owner decides
whether to refuse it instead.

**AMB-16. `RebindCaptured` for a refused press.**
- The XML doc (`InputUserRebinding.cs:40-44`): raised "after the rebind was made".
- `docs/rebinding.md:145`: it "still reports every capture".

Proposed: it reports every capture, and carries the result, so a menu can tell a refused press apart. Fix the XML
doc.

**AMB-17. End reasons in GDScript.** `get_state()["end_reason"]` is a string, while `GEI.EndReason` values are ints
(api6-FINDINGS §5). Proposed: GDScript state dictionaries carry the int (`GEI.EndReason`), with a separate
`end_reason_name` string. This is a breaking change before V1, so the owner decides.

**AMB-18. Provenance on equal magnitude.** "The strongest that fired" (concepts.md) says nothing about ties.
Proposed: on a tie, the binding already giving input keeps the provenance (current behavior), which avoids prompt
flicker. Document it in concepts.md, "Where an event came from".

**AMB-19. Slot reuse order.** It is pinned as last-closed-first (UNDOC table), and nothing documents it. Proposed:
not a contract. Relax the test to "a new generation, and the old id never resolves".

**AMB-20. `TickMode.Auto` under real frames.**
- `Samples/SampleRig.cs:37-39` says "TickMode.Auto times its ticks on the wall clock" and switches to Physics.
- `docs/timing.md` says Auto uses the `_Process` delta, and `Core/DogfoodRegressionTests.cs:15` pins that.

This is a test-side conflict. Proposed: correct the comment, and run at least one sample through real frames in
`Auto`, since it is the shipped default.

**AMB-21. Integrate without per-second.** Is a held state added once per tick, or once per evaluation step? The
suspected bug `OlderTestsSuspectedBugTests.IntegrateWithoutPerSecond_*` expects once per tick. modifiers.md was not
re-read for this page. Proposed: once per tick, the frame's final sample, like other per-frame amounts (SRC-6).

**AMB-22. Loading a profile or layout under held input.** Nothing states the end reason when `Profiles.Load`,
`LoadNamed` or `Layouts.Set` changes a held binding. Proposed: the same as a rebind or a layout switch
(INV-RES-3). `BindingChanged` for a profile, `LayoutChanged` for a layout, and never a release.

**AMB-23. Malformed device sequences.** Nothing states what a duplicate press without a release, a release
without a press, or a malformed sample does. Proposed:
- a second press on a held channel is no new activation
- a release of an up channel is nothing
- a non-finite sample is zero (as INV-DEV-11)

**AMB-24. Duplicate requirement IDs.** design.md defines SRC-1 to SRC-4, TRG-1 and MOD-1 twice (SuiteAudit §6).
Proposed: renumber the §3.12 rows (for example SRC-11 to SRC-14, TRG-17, MOD-17). Add a test that design.md's IDs
are unique and that the tests it names exist (21 do not).
