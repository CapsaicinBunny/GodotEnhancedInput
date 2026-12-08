# Godot Enhanced Input — design and requirements

This document describes what Godot Enhanced Input does, how it is built, and how each
requirement is checked. It is the reference for the staged plan at the end. The runtime and public API
planned for 1.0 are described in [architecture.md](architecture.md) and
[api-proposal.md](api-proposal.md); sections 4 and 5 below describe the runtime and API as they are now. It is written in
this plugin's own terms; names that appear here are the plugin's own API.

## 1. Goals

1. Gameplay code asks for **actions** ("Jump", "Move", "Look"), never for keys or buttons.
2. Which device input drives which action is data: **binding contexts** made of resources,
   switched on and off at runtime with a priority.
3. Each action has a **typed value** (on/off, 1D, 2D or 3D) and a **phase** that moves through
   a small state machine every tick, raising events (started, ongoing, triggered, completed,
   canceled) that code can subscribe to or poll.
4. Raw values are shaped by **modifiers** (deadzones, scaling, curves, axis remaps…) and turned
   into phases by **triggers** (down, pressed, released, hold, tap, pulse, chords, macros…).
5. It plays well with the rest of Godot: the InputMap and `InputEventAction` drive it, physical
   key positions are the default, GUI focus keeps its input, and everything is testable
   headless without a window.

Non-goals: networking and replication.

## 2. Vocabulary

| Term | Meaning |
|---|---|
| **Source** | One physical or virtual input: a key, a mouse button, mouse motion, a joypad axis or stick, an InputMap action, a named virtual control. Resource: `InputSource`. |
| **Game action** | Something the player wants to do, with a value kind. Resource: `EnhancedInputAction`. |
| **Action binding** | "This source drives this action", plus binding-level modifiers and triggers. Resource: `ActionBinding`. |
| **Binding context** | A set of bindings that are switched on and off together. Resource: `EnhancedInputMappingContext`. Added to a player with a priority. |
| **Player** | One local player's input: its device filter, active contexts, raw input state and action states. Node: `InputPlayer`. |
| **System** | The autoload that owns the players, receives Godot input events and ticks the players. Node: `EnhancedInput`. |
| **Tick** | One evaluation of every action of a player (normally once per process or physics frame). |
| **Phase** | Per-tick result of an action's triggers: `Idle`, `Ongoing` or `Triggered` (`TriggerPhase`). |
| **Event** | A change between phases from one tick to the next: `Started`, `Ongoing`, `Triggered`, `Completed`, `Canceled` (`ActionEvents`, a flags enum). |
| **Actuated** | A value whose magnitude reaches a trigger's actuation threshold. |

## 3. Requirements

Each requirement has an ID, the behaviour it asks for, and the test that checks it. Tests live
in `GodotEnhancedInput.Tests` and run headless through 2dog. Stage numbers refer to §6.

### 3.1 Actions and values (stage 1)

| ID | Requirement | Test |
|---|---|---|
| ACT-1 | An `EnhancedInputAction` is a resource with a name, a value kind (`Digital`, `Axis1D`, `Axis2D`, `Axis3D`, `Axis4D`, `Quaternion`, `Euler`), action-level modifiers and triggers, a *consume input* flag (default on), a *trigger when paused* flag (default off) and an accumulation mode. | `ValueTests.GameAction_Defaults_AreSensible` |
| ACT-2 | An `ActionValue` carries the kind and a `Vector3`; it converts to `bool`, `float`, `Vector2` and `Vector3`. Shaping a raw value to a kind keeps only the components the kind has; a digital value holds the source's strength in X and reads as `true` when non-zero. | `ValueTests.*` |
| ACT-3 | When several bindings drive one action in the same tick, their values combine by the action's accumulation mode: **strongest** (per component, the value with the largest magnitude wins) or **sum** (components add up, so opposite keys cancel). | `PipelineTests.Accumulation_Strongest_PicksLargestPerAxis`, `PipelineTests.Accumulation_Sum_OppositeKeysCancel` |
| ACT-4 | Actions are identified by resource identity, not by name. Two different resources with the same name are two actions. | `PipelineTests.Actions_AreComparedByIdentity` |

### 3.2 Sources and raw input (stage 1)

| ID | Requirement | Test |
|---|---|---|
| SRC-1 | Keys match by **physical** key position by default; a source can choose to match the logical key code or the printed key label instead. | `RawInputTests.Key_MatchesPhysicalKeycode_ByDefault`, `RawInputTests.Key_LogicalMode_MatchesKeycode` |
| SRC-2 | Mouse buttons, mouse wheel (one tick of strength per notch), mouse motion (deltas summed over the tick, reset after it), mouse position, joypad buttons, single joypad axes and two-axis sticks are supported. | `RawInputTests.*` |
| SRC-3 | Two convenience composites map keys onto axes: a key pair onto one axis and four keys onto a 2D vector, using Godot's screen convention (up is −Y), so a composite and a stick give the same sign. | `RawInputTests.KeyAxis2D_FollowsGodotScreenConvention` |
| SRC-4 | A source of kind *InputMap action* reads a Godot InputMap action: from `InputEventAction` events and from `Input.GetActionRawStrength`, taking the stronger. | `InputMapTests.InputMapSource_FollowsInputEventAction`, `InputMapTests.InputMapSource_FollowsInputActionPress` |
| SRC-5 | An `InputEventAction` whose action name equals an `EnhancedInputAction`'s name drives that game action directly (as injected input), so tests and tools can press game actions without knowing their keys. Can be turned off. | `InputMapTests.InputEventAction_WithGameActionName_DrivesAction` |
| SRC-6 | No press is lost between ticks, and none is delayed: every on/off change of a channel is queued in arrival order, and one tick evaluates all of them in steps (each step the longest run in which no channel changes twice), so a press and release in one frame are both seen in that frame and changes on different channels keep their order. Per-frame amounts (mouse motion, scrolling, drags, gestures) belong to the last step. | `RawInputTests.TapWithinOneTick_IsSeenInThatTick_InOrder`, `RobustnessTests.TwoPressesBetweenTicks_AreTwoPresses_InOrder`, `CorrectnessTests.ChangesWithinAFrame_*`, `CorrectnessTests.ChordPressedInOrder_*`, `CorrectnessTests.DoubleTap_WithinOneFrame_*`, `CorrectnessTests.MouseMotion_IsInTheFramesFinalState_*` |
| SRC-7 | Key echo (OS auto-repeat) events are ignored. | `RawInputTests.EchoEvents_AreIgnored` |
| SRC-8 | Named **virtual controls** can be set from code (`SetVirtualControl`), for on-screen sticks, touch and tests. | `RawInputTests.VirtualControl_IsReadBySource` |
| SRC-9 | Joypad sources can be limited to one device or accept any device the player owns; disconnecting a joypad clears its state. | `RawInputTests.JoyButton_DeviceFilter`, `RawInputTests.JoyDisconnect_ClearsState`, `RobustnessTests.TwoPads_NeverCombineIntoADiagonal` |
| SRC-10 | Source resources hold no runtime state, so one resource can be shared by many bindings and players. | `PipelineTests.SharedSourceResource_IsIndependentPerPlayer` |

### 3.3 Contexts, priority and consumption (stage 1)

| ID | Requirement | Test |
|---|---|---|
| CTX-1 | Contexts are added to a player at runtime with an integer priority and removed again; adding a context that is already active updates its priority and options. Higher priority evaluates first; ties go to the most recently added. | `ContextTests.AddRemove_ChangesWhatIsBound`, `ContextTests.ReAdd_UpdatesPriority` |
| CTX-2 | Contexts are compared by resource identity. | `ContextTests.ContextsWithSameName_AreDistinct` |
| CTX-3 | When a binding's action has *consume input* on, its sources are hidden from every lower-priority context while the context is active (whether or not the source is currently pressed). Consumption keeps the device or finger: a source on one pad hides that pad only, a source on any pad hides every pad; logical and label keys consume as their physical key. Bindings in the same context are not affected. | `ContextTests.HigherContext_ConsumesSharedKey`, `ContextTests.NonConsumingAction_LetsKeyThrough`, `ContextTests.SameContext_BothBindingsSeeKey`, `RobustnessTests.Consuming*`, `RobustnessTests.LogicalAndPhysical*` |
| CTX-4 | A context can **block** everything below it: with its *block lower priority* setting on, all lower contexts read zero while it is active. | `ContextTests.BlockingContext_SilencesLowerContexts` |
| CTX-5 | A context can be added with *ignore held sources until released*: sources that are actuated when it is added read as zero in that context until they have been released once. | `ContextTests.IgnoreHeldUntilRelease` |
| CTX-6 | **Suppression cancels.** A binding whose context is blocked, whose sources are all consumed or ignored, or whose action does not run while paused is not evaluated: its trigger and modifier memories are reset and it adds neither value nor phase. An action left with nothing to evaluate goes idle as `Canceled`, with the reason in `ActionState.EndReason` (blocked, paused, context removed…), and never fires a release-type trigger because of it. | `ContextTests.RemovingContext_CancelsTriggeredAction_WithItsReason`, `RobustnessTests.Blocking_*`, `RobustnessTests.Consumption_And_ContextRemoval_*`, `RobustnessTests.Suppression_ResetsSmoothing`, `RobustnessTests.BlockedActionMacro_*` |
| CTX-7 | Signals and C# events report contexts being added and removed. | `ContextTests.Signals_AddedRemoved` |

### 3.4 Modifiers (stage 1)

A modifier changes a value. Binding modifiers run per binding, in order, before the binding's
triggers. Action modifiers run on the combined value, before the action's triggers. Modifiers
that need memory between ticks (smoothing) keep it per binding per player, never in the resource.

| ID | Modifier | Behaviour | Test |
|---|---|---|---|
| MOD-1 | `DeadzoneModifier` | **Axial**: each component below the lower bound becomes 0; between lower and upper bound it is rescaled to 0…1 keeping its sign; above the upper bound it is 1. **Radial**: the same on the vector's length, keeping its direction. | `ModifierTests.Deadzone_*` |
| MOD-2 | `ScaleModifier` | Multiplies per component. | `ModifierTests.Scale_*` |
| MOD-3 | `ScaleModifier`, **By delta time** | Multiplies by the tick's delta time. | `ModifierTests.Scale_ByDeltaTime_*` |
| MOD-4 | `NegateModifier` | Flips the sign of chosen components. | `ModifierTests.Negate_*` |
| MOD-5 | `SwizzleModifier` | Reorders components (all six orders). | `ModifierTests.Swizzle_*` |
| MOD-6 | `SmoothingModifier` | Averages the value over the last N ticks, or follows it exponentially at a set rate. | `ModifierTests.Smoothing_*` |
| MOD-7 | `CurveModifier`, **Exponent** shape | `sign(v)·|v|^e` per component. | `ModifierTests.Curve_Exponent_*` |
| MOD-8 | `CurveModifier` | Remaps each component through a Godot `Curve` (sampled on the magnitude, sign kept). | `ModifierTests.Curve_*` |
| MOD-9 | `NormalizeModifier` | Scales to unit length; tiny vectors become zero. | `ModifierTests.Normalize_*` |
| MOD-10 | `ClampModifier` | Clamps each component to a range. | `ModifierTests.Clamp_*` |
| MOD-11 | `WorldAxesModifier` | Places a 2D input onto a 3D plane (XZ ground or XY), so a stick or key composite becomes a world direction. | `ModifierTests.WorldAxes_*` |
| MOD-12 | `ViewRelativeModifier` | Rotates a world direction by the player's view (camera) basis, optionally yaw-only, so "forward" means "away from the camera". | `ModifierTests.ViewRelative_*` |
| MOD-14 | **Modes instead of near-duplicates**: Smoothing gives the average, median, low-pass, rate limit, high-pass and adaptive (1€) follow, rotations along the shortest arc; Quantize keeps the dominant axis or turned directions; ViewRelative turns with a node in a group; Scale also by screen DPI, field of view and delta time (the validator warns when a delta-time step sits on an action that mixes per-tick inputs such as mouse motion with held ones, where it would slow the mouse too); Curve also a power curve; Deadzone also adapts. | `ModifierModeTests.Smoothing_*`, `ModifierModeTests.Quantize_*`, `ModifierModeTests.ViewRelative_*`, `ModifierModeTests.Scale_*`, `ModifierModeTests.Validator_WarnsOfDeltaTime*`, `BindingEditingTests.*` |
| MOD-15 | **Modifiers that read other actions**: Combine (multiply, add, blend, strongest, gate, block), Branch (one of two chains by an action, an Enum option, a setting or the input mode, or a blend of both) and Latch's Sample mode; their action is evaluated at every step; the validator reports a missing or unbound action. Latch also keeps the last non-zero value or the recent peak; FieldMask drops fields of structured values with their tracking. | `ModifierModeTests.Combine_*`, `ModifierModeTests.Branch_*`, `ModifierModeTests.Latch_*`, `ModifierModeTests.FieldMask_*`, `ModifierModeTests.Validator_*` |
| MOD-16 | **Options that close the gaps**: Branch switches over an Enum action's options (one chain per case, the validator reporting a case option the action does not have) and blends by a fixed weight or a player setting; Smoothing predicts ahead by the output's velocity; Curve shapes a vector's length (radial); Quantize snaps only near a direction (snap angle); Normalize turns a round stick gate square or a square one round; Acceleration ramps up while a stick is held at its edge. | `ModifierModeTests.Branch_OptionCases_*`, `ModifierModeTests.Branch_Blend_*`, `ModifierModeTests.Smoothing_Predict_*`, `ModifierModeTests.Curve_Radial_*`, `ModifierModeTests.Quantize_SnapAngle_*`, `ModifierModeTests.Normalize_*`, `ModifierModeTests.Acceleration_*`, `ModifierModeTests.Validator_ChecksABranchsCases` |
| MOD-13 | `ScaleModifier`, **By field of view** | Scales by the view camera's field of view relative to a reference, so aiming feels the same when zoomed. | `ModifierTests.Scale_ByFieldOfView_*` |

### 3.5 Triggers (stage 1)

A trigger looks at a value each tick and reports a phase. Each trigger has an actuation
threshold (default 0.5). Triggers that need memory (timers, counters) keep it per binding per
player, never in the resource.

| ID | Trigger | Behaviour | Test |
|---|---|---|---|
| TRG-1 | *(none)* | With no triggers, the binding is `Triggered` whenever its value is non-zero and `Idle` otherwise. | `TriggerTests.NoTriggers_TriggeredWhileNonZero` |
| TRG-2 | `DownTrigger` | `Triggered` every tick the value is actuated. | `TriggerTests.Down_*` |
| TRG-3 | `PressedTrigger` | `Triggered` only on the tick the value becomes actuated. | `TriggerTests.Pressed_*` |
| TRG-4 | `ReleasedTrigger` | `Ongoing` while actuated, `Triggered` on the tick it stops being actuated. | `TriggerTests.Released_*` |
| TRG-5 | `HoldTrigger` | `Ongoing` while actuated for less than the hold time, then `Triggered` (every tick after, or only once if *one shot*). Released early: back to `Idle`, which cancels. | `TriggerTests.Hold_*` |
| TRG-6 | `HoldTrigger`, **Fire on release** | `Ongoing` while actuated; `Triggered` on release if held at least the hold time; otherwise `Idle` (cancel). | `TriggerTests.Hold_FireOnRelease_*` |
| TRG-7 | `TapTrigger` | `Ongoing` while actuated; `Triggered` on release if released within the tap time; held longer: `Idle` until released. | `TriggerTests.Tap_*` |
| TRG-8 | `PulseTrigger` | While actuated: `Triggered` on the first tick (optional), then once every interval, `Ongoing` in between; an optional pulse limit after which it stays `Idle` until released. | `TriggerTests.Pulse_*` |
| TRG-9 | `ConditionTrigger`, **Require** an `ActionTriggeredCondition` (a chord) | Implicit. `Triggered` only while another action is triggered this tick. | `PipelineTests.Chord_*` |
| TRG-10 | `ConditionTrigger`, **Block** on an `ActionTriggeredCondition` | Blocker. Stops the set from triggering while another action is triggered, so a plain action stays quiet while its chorded variant fires. | `PipelineTests.Blocker_SilencesPlainAction` |
| TRG-11 | A macro of actions (`SequenceTrigger`) | Steps on other actions' events, each within the time allowed since the previous step. `Ongoing` while partway; `Triggered` on the tick the last step is done; resets when a step times out, when a step's action fires out of turn (Strict Order), or when its Cancel When holds (another action triggering). | `PipelineTests.ActionMacro_*` |
| TRG-12 | **Roles.** Each trigger is *explicit*, *implicit* or a *blocker*. The explicit side is satisfied when any explicit trigger is triggered, or — with no explicit triggers — when the value is non-zero. The set is `Triggered` when the explicit side is satisfied, every implicit trigger is triggered and no blocker is. Otherwise it is `Ongoing` when the explicit side shows progress (an explicit trigger ongoing or triggered, or a non-zero value with no explicit triggers) or an implicit trigger is ongoing, else `Idle`. A triggered blocker forces `Idle`. | `TriggerTests.Roles_*` |
| TRG-13 | **Binding vs. action triggers.** A binding *fires* when it has no triggers or its triggers are triggered; only firing bindings add to the action's value (the unfiltered value is `RawValue`). Without action triggers, the phase is the strongest binding phase (a trigger-less binding counts as triggered while non-zero). With action triggers, they decide on the combined value — so release, tap and hold-release work at action level — and the action shows ongoing while a binding is partway. | `PipelineTests.ActionLevelTriggers_GateBindingPhase`, `RobustnessTests.ActionLevel_*`, `RobustnessTests.UnsatisfiedChord_AddsNoValue` |
| TRG-14 | Time-based triggers advance on ticks, not on events, so holding a key without new events still completes a hold or pulses. | `PipelineTests.Hold_CompletesWithoutFurtherEvents` |
| TRG-15 | **Modes instead of near-duplicates**: Threshold also triggers while above (on at the band's top, off at its bottom or at zero); Hold also fires on release, with an optional release window after which a charge fizzles; Tap also counts several taps (gaps, a pointer distance) and, with a tap time of 0, presses of any length (mashing); Pulse also waits longer before its second pulse (key-style repeat). The validator reports a release window shorter than the hold and a single tap of any length. | `TriggerModeTests.AddLists_*`, `MoreTriggerTests.Tap_Double*`, `MoreTriggerTests.Pulse_Repeat_*`, `MoreTriggerTests.Down_WithAReleaseThreshold_*`, `TriggerModeTests.Threshold_WhileAbove_*`, `TriggerModeTests.Hold_OnRelease_*`, `TriggerModeTests.Tap_OfAnyLength_*`, `ConditionTests.Validator_ChecksConditions` |
| TRG-16 | **Condition trigger**: asks an `InputCondition` (§3.18) and requires it (implicit), blocks on it (blocker) or fires by it (explicit); asked at every step, or once when the binding's input goes down and kept until release (modifier-first chords: LB then A fires, A then LB does not; the same step counts as LB first). Prompts show a chord for any Condition trigger requiring another action. A rule in code is a `PredicateCondition`; code that decides a phase of its own is a trigger of the project's own. | `TriggerModeTests.ConditionTriggers_*`, `TriggerModeTests.Condition_InCode_*`, `MoreTriggerTests.OwnTrigger_*`, `ConditionTests.Require_AtPress_*`, `ConditionTests.Block_AndFire_Modes`, `DemoTests.SavedContexts_*` |

### 3.6 Phase state machine and events (stage 1)

| ID | Requirement | Test |
|---|---|---|
| EVT-1 | Each tick the player compares an action's new phase with the previous one and raises: Idle→Ongoing: `Started`+`Ongoing`; Idle→Triggered: `Started`+`Triggered`; Ongoing→Ongoing: `Ongoing`; Ongoing→Triggered: `Triggered`; Triggered→Triggered: `Triggered`; Triggered→Ongoing: `Ongoing`; Ongoing→Idle: `Canceled`; Triggered→Idle: `Completed`; Idle→Idle: nothing. | `StateMachineTests.*` (one test per transition) |
| EVT-2 | An action's state reports its value, phase, the events of the last tick, the seconds since it started (elapsed) and the seconds spent triggered; both reset when it goes idle. | `StateMachineTests.Timing_ElapsedAndTriggeredSeconds` |
| EVT-3 | Code can subscribe per action and per event set with C# callbacks (`Bind` returns a handle that unsubscribes), and can poll (`GetValue`, `GetPhase`, `IsTriggered`, `WasStarted`, `WasTriggered`, `WasCompleted`, `WasCanceled`). | `EventTests.Bind_*`, `EventTests.Poll_*` |
| EVT-4 | The player node emits Godot signals for each event (`ActionStarted`, `ActionOngoing`, `ActionTriggered`, `ActionCompleted`, `ActionCanceled`). | `EventTests.Signals_AreEmitted` |
| EVT-5 | Callbacks run after each evaluation step (EVT-8) has evaluated every action it touches, so a callback reading another action sees that step's state. | `EventTests.Callbacks_SeeConsistentState` |
| EVT-6 | While the scene tree is paused, actions without *trigger when paused* receive no input (so they complete or cancel and stay idle). | `PipelineTests.Paused_OnlyPauseActionsRun` |
| EVT-7 | Injected input: `InjectInput(action, value)` feeds one tick of value; `StartInjecting`/`StopInjecting` feed it every tick. Injected values go through the action's own modifiers and triggers. | `EventTests.Inject_*` |

### 3.7 Godot integration (stage 1 unless noted)

| ID | Requirement | Test |
|---|---|---|
| GD-1 | The system never calls `SetInputAsHandled`; GUI keeps its input. By default, presses are read from `_UnhandledInput` (so a focused `LineEdit` keeps its keys) and anything that lowers a value (releases, axes moving toward zero) from `_Input`, so a key never sticks when focus changes. A policy setting reads everything from `_Input` instead. | `GuiTests.PressConsumedByGui_IsIgnored`, `GuiTests.ReleaseIsAlwaysSeen` |
| GD-2 | The tick runs once per frame right after input is delivered, before physics and process (`Auto`, default), or in `_Process`, `_PhysicsProcess`, or manually through `Tick(delta)`. The system processes while paused. | `RotationAndTickTests.AutoTick_*`, `PipelineTests.ManualTick_*`, `PipelineTests.System_RoutesEvents*` |
| GD-3 | Raw events can be fed directly (`FeedEvent`) for tests and replays. | used throughout |
| GD-4 | Touch: screen touch and drag sources, virtual stick and buttons. *(stage 3)* | stage 3 |
| GD-5 | Button-prompt names for a source and for an action's current bindings. | see PRM-1 … PRM-6 |
| DEMO-1 | The demo's saved resources load, and the demo scene runs (chords, tap/hold, a macro, blocking menu). | `DemoTests.*` |

### 3.8 Player-mappable bindings and rebinding (stage 2)

A binding becomes **rebindable** by giving it a rebind id. Each player has an **input profile**
that can replace the source of any rebindable binding; the binding resources themselves are never
changed, so the designer's defaults stay intact and one profile can be reset at any time.

| ID | Requirement | Test |
|---|---|---|
| MAP-1 | `ActionBinding` has a rebind id (empty: not rebindable), a display name, a category and a list of former ids. A player lists its **rebind slots** — one per id, from its active contexts and any contexts registered for rebinding — with the action, the default source and the current source. | `RebindTests.Slots_*` |
| MAP-2 | The player's profile overrides the source of every binding with a given id, in every context, from the next tick. A slot can be cleared (no source), reset to its default, or all slots reset. Changes raise a signal. | `RebindTests.Rebind_*`, `RebindTests.Clear_*`, `RebindTests.Reset_*` |
| MAP-3 | Rebinding reports **conflicts**: other bindings whose sources read any of the same input channels — within the slot's own contexts by default, or in all known contexts. A policy decides what happens: allow, reject, swap (the first conflicting rebindable slot takes the old source) or clear the conflicting rebindable slots. Fixed bindings are reported, never changed. | `RebindTests.Conflict_*` |
| MAP-4 | `InputSource.FromEvent` builds a source from a press: key (physical by default), mouse button or wheel, joypad button, or joypad axis past a threshold (as a half axis in the pushed direction). Joypad axis sources can read the full axis or only its positive or negative half. | `CaptureTests.FromEvent_*`, `RawInputTests.JoyAxis_HalfRanges` |
| MAP-5 | **Capture.** `StartCapture(id, options)` turns the next qualifying press into the slot's source (through the conflict policy). Options choose the accepted devices, the cancel keys (Escape by default) and the axis threshold. The captured press never reaches actions, and is marked handled so the GUI does not also act on it — the one case where the plugin marks an event handled. Signals report the result or the cancellation. | `CaptureTests.*` |
| MAP-6 | Profiles **save** to and **load** from JSON (default `user://input/<ProfileId>.json`, where the profile id is given in a user's options when it is created) with a format number. Enum values are stored by name. Entries for unknown ids are kept, entries saved under a binding's former id apply to its current id, malformed entries are skipped with a warning, and a newer format is refused. | `ProfileTests.*` |
| MAP-7 | Rebinding a source that is held cancels the action (reason `BindingChanged`) instead of completing it, and half-done holds and smoothing histories of the binding start over. | `RebindTests.RebindWhileHeld_CancelsAction_WithoutARelease`, `CorrectnessTests.Rebinding_ForgetsHalfDoneHolds` |

### 3.9 Local players and touch (stage 3)

| ID | Requirement | Test |
|---|---|---|
| PLR-1 | A host makes several users, each with its own contexts, raw input, action states and profile; none exists until the game creates it, and each receives only what its route gives it. | `InputUserLifecycleTests.CreateUser_GivesAnOpenUser_ListedInCreationOrder`, `InputUserLifecycleTests.AManualUser_GetsOnlyWhatItIsFed`, `InputRouteTests.ADeviceRoute_GetsOnlyItsPads` |
| PLR-2 | **Pad claims.** A pad a route claims reaches only that user; claims are exclusive unless shared; `TransferDevice` moves a claim and cuts the old owner off. Filters select what no explicit claim takes. | `InputRouteTests.AnExclusiveClaim_ConflictsAndCreatesNothing`, `InputRouteTests.TransferDevice_MovesTheClaim_CutsTheOldOwner_AndRaisesRouteChangedOnBoth`, `InputRouteTests.Filters_SelectWhatNoExplicitClaimTakes_AndLoseItLikeATransfer` |
| PLR-3 | **Joining.** A press on a pad no route claims or selects raises `UnclaimedDeviceUsed` and reaches no user; `InputJoinAdapter` makes a user for the pad (up to its limit), and the joining press reaches actions only when configured to. | `InputRouteDeviceTests.AnUnclaimedPad_RaisesUnclaimedDeviceUsed_AndItsJoiningPressReachesNoUser`, `InputUserAdapterTests.AJoinAdapter_MakesAUserPerPress_UpToItsLimit` |
| PLR-4 | Disconnecting a pad cuts off what it held and keeps the claim for when it comes back (`DeviceLost`, `DeviceRegained`); a *different* pad (by identity) under the same index does not inherit it. Closing a user leaves its pads unclaimed. | `InputRouteDeviceTests.APadGoingAndComingBack_RaisesDeviceLostAndRegained_AndAvailability`, `DeviceRuntimeTests.ADifferentPad_DoesNotInheritAClaim`, `InputRouteDeviceTests.APadIsUnclaimedAgain_WhenItsUserCloses` |
| TCH-1 | **Touch sources.** A *Touch* source reads one finger or any finger: *pressed* (1 while down; a tap shorter than a tick is still seen once), *position* (viewport pixels), or *drag* (movement summed over the tick). Touch follows the same GUI rules as the mouse. | `TouchTests.TouchSource_*` |
| TCH-2 | **Virtual deltas.** Code can add to a virtual control for the current tick only (`AddToVirtualControl`), alongside its held value. | `TouchTests.VirtualDelta_LastsOneTick` |
| TCH-3 | **On-screen stick.** `VirtualJoystick` (a `Control`) follows one finger that starts inside it and writes a 2D value (−1…1, up is −Y) to a virtual control; optionally floating (centred where the finger lands); back to zero on release. | `TouchControlTests.Joystick_*` |
| TCH-4 | **On-screen button.** `VirtualButton` writes 1 while any finger that started on it is down, and 0 after. | `TouchControlTests.Button_*` |
| TCH-5 | **Touch zone.** `TouchZone` turns drags that start inside it into per-tick deltas on a virtual control (camera look on half the screen). | `TouchControlTests.Zone_*` |
| TCH-6 | On-screen controls handle several fingers at once, can also be driven by the mouse for desktop testing, can hide themselves where there is no touchscreen, and mark the events they use as handled so they do not also act as gameplay touches or clicks. | `TouchControlTests.MultiTouch_*`, `TouchControlTests.Mouse_*` |

### 3.10 Robustness (after review)

| ID | Requirement | Test |
|---|---|---|
| ROB-1 | Two-axis joypad sticks take both axes from one pad (for "any pad": the pad pushed furthest), never a mix of two pads. | `RobustnessTests.TwoPads_NeverCombineIntoADiagonal` |
| ROB-2 | Only a route that asks (`WithInputMap()`, on the main host, one route at a time) polls Godot's global InputMap state (it bypasses device filters and the GUI); other users read InputMap actions only from the events they receive. | `InputRouteDeviceTests.InputMapPolling_IsTheMainHostsAndOneRoutesAtATime_AndLosingItIsACut` |
| ROB-3 | Losing window or application focus, or being suspended, cuts off every player's held input and every on-screen control: actions end as canceled with a reason, never as a release. | `RobustnessTests.FocusLoss_*`, `CorrectnessTests.ReleaseTrigger_DoesNotFire_WhenInputIsCutOff` |
| ROB-4 | A stick reversal is a release of the old direction, read before the GUI, and a press of the new one, which must pass the GUI like any press. | `RobustnessTests.StickReversal_ReleasesBeforeTheGui_AndPressesOnlyIfTheGuiAllows` |
| ROB-5 | Rebind conflicts tell devices and fingers apart. | `RobustnessTests.Overlaps_RespectsDevices` |
| ROB-6 | `ChangedTrigger` fires on ticks the value changes (with an optional tolerance); `PointerSpaceModifier` converts pointer positions to normalized, centred, rect or 2D-world coordinates of the player's pointer viewport. | `RobustnessTests.ChangedTrigger_*`, `RobustnessTests.PointerSpace_Conversions` |

### 3.11 Prompts and debugging (stage 4)

| ID | Requirement | Test |
|---|---|---|
| PRM-1 | **Source names** for on-screen prompts: keys as the current layout labels them (physical keys are translated), mouse buttons and wheel, joypad buttons, axes, half axes and sticks, key composites, InputMap actions (their first event), touch and virtual controls. | `PromptTests.Names_*` |
| PRM-2 | **Joypad styles.** Button and axis names follow a style — generic, Xbox-like, PlayStation-like or Nintendo-like — detected from the joypad's name, or chosen per call. | `PromptTests.Style_*` |
| PRM-3 | **Last used device.** Each player tracks the kind of device it last received a deliberate input from (keyboard and mouse, joypad, touch) and the joypad index, ignoring tiny mouse and stick movements, and raises a signal when it changes. | `PromptTests.LastDevice_*` |
| PRM-4 | **Action prompts.** For an action, a player lists the current sources of its bindings in active contexts (rebinds applied, cleared slots skipped), each with text, an icon key, its device kind and joypad style; filtered to one device kind (by default the last used one, falling back to all when nothing matches). | `PromptTests.ActionPrompts_*` |
| PRM-5 | **Icons.** A `PromptIconSet` resource maps icon keys to textures, trying the style-specific key before the generic one, and turns a prompt into BBCode (an image, or bold text when there is no icon). | `PromptTests.Icons_*` |
| PRM-6 | **Glyphs.** Kenney's CC0 glyphs ship as SVGs; `InputGlyphs` names the glyphs of a source — key caps, mouse, touch and gestures, joypad controls by position in each style (generic: Xbox), one per composite part — or none; every glyph it names exists; outlined variants where they exist; several render as one strip at a height, light, inverted or tinted. A binding's own glyph (`PromptGlyph`, or for one glyph family `PromptGlyphsByFamily`) wins over its source's, also as the prompt icon until it is rebound; its own tint (`PromptTint`) wins over the tone; a flair (`PromptFlair`, `GetFlairs`) is drawn over the last glyph, keeping its colours in the dark tone. Structured sources (STV) get glyphs: touch contacts and counts, poses and rays by their device, XR hands and controller controls. The editor's Mappings tab shows them per input, in a chosen style or the connected pad's, and picks a mapping's own glyph. | `GlyphTests.*` |
| DBG-1 | **Text dump.** A player describes its state as text: devices and last used device, contexts in priority order with their flags and ignored sources, a running capture, profile overrides, and every action's phase, value, events and timings (optionally only active ones). The autoload describes all players. | `DebugTests.Dump_*` |
| DBG-2 | **Overlay.** `InputDebugOverlay` (a `CanvasLayer`) shows the dump for one user or every user of a host, refreshed every frame, with a short history of recent events, toggled by a key (F3 by default) without consuming it. | `DebugTests.Overlay_*` |

### 3.12 Extended feature set (stage 5)

| ID | Requirement | Test |
|---|---|---|
| SRC-1 | **More sources.** Mouse wheel as a per-tick scroll axis (trackpad pans included), pen pressure, tilt and eraser, motion sensors of pads and of the handheld device, joypad buttons and axes by raw index, controls of backend devices; touch-emulated mouse events ignored by default. | `DeviceTests.MouseWheel_*`, `DeviceTests.Pen_*`, `DeviceTests.MotionSensors_*`, `DeviceTests.RawPadIndices_*`, `DeviceTests.TouchEmulatedMouse_*` |
| SRC-2 | **Composites**: two-, four-, six- and eight-part axes of any sources (one to four axes, a part may be unset), held modifiers then a value ("Ctrl + S"), and the strongest of several. | `DeviceTests.Composite_*`, `CompoundLayoutTests.Axis3DAndAxis4D_*`, `CompoundLayoutTests.AxisPaths_*` |
| SRC-3 | **Text paths** for every source kind, round-tripping through parse and format, with aliases; all kinds round-trip through profile JSON. | `DeviceTests.Paths_*`, `DeviceTests.NewKinds_RoundTripThroughJson`, `GestureTests.Paths_AndJson_ForGestures` |
| SRC-4 | Each source has a value nature (state, delta, absolute) that modifiers can use. | `MoreModifierTests.Scale_ByDeltaTime_LeavesDeltaValuesAlone`, `MoreModifierTests.Integrate_And_Differentiate` |
| DEV-1 | **Device registry** with connect and disconnect events, guessed roles, and device assignment for any device kind. | `DeviceTests.Registry_*`, `DeviceTests.Roles_*`, `DeviceTests.AssignDevice_*` |
| DEV-2 | **Device profiles** match by GUID or name and calibrate, invert and name axes and buttons. | `DeviceTests.DeviceProfile_*` |
| DEV-3 | **Backends** add devices whose controls route like joypads; an XR backend turns tracker inputs and poses into controls. | `DeviceTests.CustomBackend_*`, `DeviceTests.XRBackend_*` |
| DEV-4 | **Haptics**: rumble to the player's pads, joypad lights, handheld vibration, all through a replaceable output, scaled by the player's vibration strength. | `HapticsTests.Rumble_*` |
| TRG-1 | Multi-tap (Tap), toggle, repeat (Pulse), threshold (with a band and direction), hysteresis (Down with a release threshold), flick and distance triggers, and a trigger of one's own in code. | `MoreTriggerTests.*` |
| MOD-1 | Remap, sensitivity (player setting, inversion), acceleration, anti-deadzone, calibration, quantize, hysteresis, integrate, differentiate, DPI scale and gyro drift removal modifiers; a player-tunable deadzone. | `MoreModifierTests.*`, `ModeTests.DeadzoneSetting_LetsPlayersTuneIt` |
| MDE-1 | **Input modes** select binding groups; the mode follows the device used unless locked; modes can require devices; prompts follow the active mode. | `ModeTests.Groups_*`, `ModeTests.NoActiveMode_*`, `ModeTests.Modes_*`, `ModeTests.Prompts_*` |
| MDE-2 | **Player settings** live in the profile and fall back to the mode's defaults; hold-to-toggle per action; timing scales; presets apply as one change. | `ModeTests.Settings_*`, `ModeTests.HoldToToggle_*`, `ModeTests.TimingScales_*`, `ModeTests.Presets_*`, `MoreModifierTests.ProfileSettings_*` |
| MAP-8 | Rebinding one **part** of a composite, also by capture. | `MoreRebindTests.Parts_*`, `MoreRebindTests.Capture_OfOnePart` |
| MAP-9 | Capture ignores inputs held when it starts (sticks until centred), supports exclusions, filters, modifier chords and a timeout. | `MoreRebindTests.Capture_*` |
| MAP-10 | Several **named profiles** per player, presets to import and export, writes that cannot leave a half-written file; a swap reaches listeners as one change. | `MoreRebindTests.NamedProfiles_*`, `MoreRebindTests.Presets_*`, `MoreRebindTests.Swap_*` |
| GST-1 | **Gestures**: pinch, twist, two-finger drag and swipe from touches, trackpad pinch; long press and double tap as triggers on touch. | `GestureTests.Pinch_*`, `GestureTests.TrackpadMagnify_*`, `GestureTests.Rotate_*`, `GestureTests.Swipe_*`, `GestureTests.Gestures_WorkWithTriggers_*` |
| GST-2 | On-screen controls keep inside the **safe area**; **touch layouts** place, scale and fade controls, can be edited by dragging, and save as JSON. | `GestureTests.SafeArea_*`, `GestureTests.TouchLayout_*` |
| REC-1 | **Recording and replay**: a player's input and time steps are recorded tick by tick and replay to the same values, phases and events; live input is ignored during a replay; recordings save as JSON with every event kind. | `ReplayTests.*` |
| PRF-1 | Active bindings are **compiled** once and recompiled only when contexts, profile, mode or bindings change; steady-state ticks allocate nothing (1000 bindings). | `StressTests.Bindings_*`, `StressTests.ManyActionsAndContexts_*` |
| PRF-2 | A tick started from inside a tick is ignored; chord cycles neither hang nor fire; timers are frame-rate independent and ignore zero or negative deltas; reassigning a pad mid-hold releases it for the old owner without pressing for the new one. | `StressTests.Tick_*`, `StressTests.ChordCycle_*`, `StressTests.Hold_*`, `StressTests.ZeroAndNegativeDeltas_*`, `StressTests.Tap_*`, `StressTests.ReassigningAJoypadMidHold_*` |
| EDT-1 | **Validation** finds missing actions and inputs, empty slots, dangling chords and macros, conflicting plain bindings, ambiguous rebind ids, unnamed or same-named actions and axis mismatches. Every issue names a stable rule (`IssueRules`) and has a key that survives reordering; issues marked intentional (`IntentionalIssues` on the context or action) are still found and reported as intentional. | `ValidatorTests.*` |
| EDT-2 | **Editor dock**: a top bar (config shown, counts, problem counters, help) and workspaces with a toolbar and panes, coloured from the editor theme. Mappings: every binding context, searchable and filterable, with input paths, glyphs, modifier and trigger tags and problems marked; a mapping inspector edits a binding's action (or creates one), the action's type (button, value or pass-through) and control type, binding name, input path (validated as typed, by listening, or chosen from a searchable list of every input; part by part, with the parts of the action's control type shown as soon as it is chosen — two per axis, pitch, yaw and roll, a pose's or ray's fields — each coloured by axis and offered only the inputs that fit it), groups, rebind id, triggers and modifiers as cards (added from a list with a search and a category filter) and glyphs (per family or for all), with undo, saved at once. Actions: the library and an action inspector. Problems: filters, counts, details, jump to the mapping, mark intentional. Connected pads with family, ids, features, live axes and buttons, a rumble test and the light; an input log that shows each event's path. | `BindingEditingTests.*`, `InputControlCatalogTests.*`, `CompoundLayoutTests.*`, `StackEntryInfoTests.*` (the dock's widgets are checked by hand and by loading it in the editor) |

### 3.13 Rotations, devices and correctness (stage 6)

| ID | Requirement | Test |
|---|---|---|
| VAL-1 | Values carry four components; `Axis4D` keeps all four, lower kinds drop the rest. `ActionState.InputValue` holds the untouched input before modifiers. | `RotationAndTickTests.Axis4D_*` |
| VAL-2 | **Rotation values**: `Quaternion` actions read normalized, the identity counts as no input and the magnitude is the angle as a fraction of half a turn; `Euler` actions hold radians; accumulation, deadzone, scale, negate and normalize are rotation-aware. | `RotationAndTickTests.Quaternion_*`, `RotationAndTickTests.ScaleRotation_*` |
| VAL-3 | **Rotation modifiers** convert between Euler angles (radians or degrees), quaternions and rotation vectors; offset a rotation by fixed or player-set angles; smooth it along the shortest arc at any frame rate. | `RotationAndTickTests.RotationConvert_*`, `RotationAndTickTests.RotationOffset_*`, `RotationAndTickTests.Smoothing_Exponential_*` |
| CUT-1 | **Cut-off input never releases.** Focus loss, suspension, disconnects, reassignment, context removal, mode and binding changes end held actions as `Canceled` with `ActionState.EndReason`; release-based triggers do not fire for them. | `CorrectnessTests.ReleaseTrigger_*`, `ContextTests.RemovingContext_CancelsTriggeredAction_WithItsReason`, `PipelineTests.Paused_OnlyPauseActionsRun` |
| CUT-2 | **Stuck input** whose release went elsewhere is released (never pressed) by comparing with Godot's own key and button state each tick. | `RotationAndTickTests.StuckInput_*` |
| ISO-1 | Backend device controls and polled sensors go through recording and are ignored during a replay; explicit pad indices (sensors, haptics, lights) respect ownership; action modifiers see the bindings' value nature; touch and keyboard reassignment cut off the previous player's input. | `CorrectnessTests.DeviceControls_*`, `CorrectnessTests.ExplicitPadIndices_*`, `CorrectnessTests.ActionModifiers_*`, `CorrectnessTests.TouchReassignment_*` |
| MDE-3 | Modes require device kinds, separate roles (wheel **and** pedals) and capabilities from devices that are connected and usable by the player. | `CorrectnessTests.Modes_CanRequireSeparateRoles_*` |
| HAP-1 | **Haptic effects** (`HapticEffect`: motor strengths, length, attack, release, envelope, repeats, loop, frequency, trigger motors) play per device and end on their own; several mix per motor (strongest, sum, or override by priority); the vibration setting scales running effects; effects go only to the player's own devices; actions can play an effect on an event. | `HapticsTests.*` |
| FFB-1 | **Force feedback** (constant, spring, damper, friction, jolt) reaches the player's wheels through backends or an output, scaled by a player setting. | `RotationAndTickTests.ForceFeedback_*` |
| FAM-1 | **Controller families** (Xbox 360, One/Series, Elite, PlayStation 3/4/5/Edge, Switch Pro, Joy-Con, Steam Deck, Steam Controller, Steam Input) are recognised by name or USB ids, with hardware features, display names and prompt styles. | `DeviceRuntimeTests.Families_*`, `DeviceRuntimeTests.RegisteredPads_*` |
| DEV-5 | **Device identity** survives reconnecting, also under another index (serial number, else identity); identical pads get separate identities; a different pad never inherits an assignment; the registry is checked against Godot every few seconds. | `DeviceRuntimeTests.Reconnecting_*`, `DeviceRuntimeTests.IdenticalPads_*`, `DeviceRuntimeTests.ADifferentPad_*` |
| DEV-7 | A returning pad is matched by serial number and **model** (vendor and product ids grouped by family), not by GUID, so switching between a cable and Bluetooth keeps its identity and owner; ownership follows the pad, not the index, so a pad of another model on a freed index takes nothing and the missing pad still returns wherever it reconnects. | `ReconnectTests.Guids_*`, `ReconnectTests.SwitchingBetweenCableAndBluetooth_*`, `ReconnectTests.APadOfAnotherModel_*`, `ReconnectTests.UnassigningAMissingPad_*`, `ReconnectTests.BeingToldTwice_*` |
| DEV-8 | **Pads that cannot be told apart** (same model, no serial): with several candidates the pad goes to the player who lost theirs first and the game is told (`Automatic`), or it waits unassigned with its input reaching nobody (`Ask`); the game can settle or correct it with `ResolveJoypadReconnect`. | `ReconnectTests.TwoIdenticalPadsLost_*`, `ReconnectTests.Ask_*` |
| DEV-6 | **Device switching**: each player tracks the device it is using (pads, keyboard and mouse, touch, backend devices); losing it falls back to another usable device; `PlayerDeviceLost` and `PlayerDeviceRegained` report it. | `DeviceRuntimeTests.Switching_*`, `DeviceRuntimeTests.LosingTheCurrentPad_*`, `DeviceRuntimeTests.Reconnecting_*` |
| XR-1 | **XR**: controller and head poses as position, orientation (quaternion), Euler rotation and velocities; hands (joints, pinch, grab, tracked); face (eye gaze, blinks, jaw); per-hand vibration at the effect's frequency. | `XRAndEyeTests.XRPose_*`, `XRAndEyeTests.XRHand_*`, `XRAndEyeTests.XRFace_*`, `DeviceTests.XRBackend_*` |
| EYE-1 | **Desktop eye trackers** through a small adapter (`IEyeTracker`): gaze (screen, pixels, centred), validity, presence and head pose as device controls; the device disconnects when the tracker is gone; a mouse-driven simulator for development. `DwellTrigger` selects by looking. | `XRAndEyeTests.EyeTracker_*`, `XRAndEyeTests.Dwell_*` |
### 3.14 Stabilization (third review)

| ID | Requirement | Test |
|---|---|---|
| EVT-8 | **Event-accurate time.** A tick evaluates input events one at a time; before each, time passes for the actions it touches under the input as it was; each action's time adds up to the frame's delta. Changes are placed by arrival time when ticking in real time. A long press within one slow frame is not a tap. | `ReviewThreeTests.ALongPressWithinOneSlowFrame_*`, `ReviewThreeTests.WithoutArrivalTimes_*` |
| EVT-9 | **Once per frame.** Held actions raise steady events at most once per frame whatever else happens; one-shots stay triggered to the frame's end. | `ReviewThreeTests.AHeldAction_FiresOncePerFrame_*`, `EventTests.Poll_ReflectsLastTick` |
| EVT-10 | **Order across channels.** Each input event is its own step, and actions that read other actions see only the current step's events, so macros of actions keep their order within a frame. | `ReviewThreeTests.AnActionMacro_SeesItsStepsInOrder_*`, `CorrectnessTests.ChordPressedInOrder_*` |
| EVT-11 | **Held through hiding.** A binding that returns from being hidden with its key held counts it as held all along (no fresh press); callbacks that change contexts mid-tick take effect for the rest of the tick. | `ReviewThreeTests.AKeyHeldThroughAMenu_*`, `DemoTests.DemoScene_Runs_AndOpensTheMenu` |
| CUT-3 | Cut-offs are queued changes with reasons; injected input and touches the system canceled are cut off too. | `ReviewThreeTests.InjectedInput_*`, `ReviewThreeTests.ATouchTheSystemCanceled_*` |
| REC-2 | Recordings carry cut-offs, sensor samples in the right frame, tracked device controls and each input's moment within its tick; live cut-offs do not reach a replay; a replay releases what it held when it ends. | `ReviewThreeTests.CutOffsAndArrivalMoments_*`, `ReviewThreeTests.AReplayThatEndsWithAKeyDown_*`, `CorrectnessTests.DeviceControls_*` |
| TRK-1 | **Tracked values**: tracked controls are input while present, even at identity or origin; losing tracking cancels with `TrackingLost`; `GetSample` reports value, tracking, validity and change time. | `ReviewThreeTests.ATrackedIdentity_*` |
| HAP-2 | Haptics follow ownership (transfers stop the old owner first, effects on a lost device end), per-device stops leave wildcard effects off that pad, slow changes are sent, lights and trigger motors only reach capable pads, adaptive trigger resistance is separate. | `ReviewThreeTests.GivingAPadAway_*`, `ReviewThreeTests.StoppingOnePad_*`, `ReviewThreeTests.ASlowRamp_*`, `ReviewThreeTests.LightsTriggerMotorsAndResistance_*` |
| DEV-9 | **Ownership by identity**: a device's owner is kept on its registry record (`InputDeviceInfo.Owner`), connected or missing; players list their devices by persistent id (`GetOwnedDevices`, `OwnedDeviceIds`); joypad indices only route input. | `ReconnectTests.Ownership_*` |
| BKD-1 | Backend devices have persistent ids separate from runtime indices; two backends with the same type and index stay apart; a replacement backend takes a device over. | `ReviewThreeTests.TwoBackends_*`, `ReviewThreeTests.AReplacementBackend_*` |
| PRF-3 | The worst case — many events per frame over 1000 bindings — stays within a frame budget; intake cost per event is measured. | `StressTests.WorstCase_*` |

### 3.15 Fourth review and the public API (stage 8)

| ID | Requirement | Test |
|---|---|---|
| ANA-1 | Analog channels keep their turning points within a frame (`AnalogSampling`: `Latest`, `Extremes`, `All`), so a threshold crossed and recrossed within one frame is seen; resting noise within `AnalogBand` makes no steps. | `ReviewFourTests.ATriggerSqueezed*`, `ReviewFourTests.AnalogSampling_*`, `ReviewFourTests.RestingNoise_*` |
| TRK-2 | Tracking gained and lost are queued changes, also at the origin, evaluated and recorded in order. | `ReviewFourTests.APositionAtTheOrigin_*` |
| HAP-3 | Adaptive trigger resistance and force feedback are released on transfer, player removal, focus loss and suspension, and follow the strength settings at once. | `ReviewFourTests.ResistanceAndForces_*`, `ReviewFourTests.RemovingAPlayer_*` |
| DEV-10 | Assigning a backend device cuts it off for every other player, including implicit recipients. | `ReviewFourTests.AssigningAnUnownedDevice_*` |
| DEV-11 | **Pad touchpads** are sources with their own paths (`pad:touchpad/position`…); the touchpad's click stays a button. | `TouchpadTests.TouchpadPaths_*` |
| DEV-12 | A player reads a pad's touchpad (any pad or one); polled touchpad readings are recorded as channels and replayed. | `TouchpadTests.Player_ReadsTheTouchpad_*`, `TouchpadTests.TouchpadReadings_*` |
| DEV-13 | Pads with a touchpad describe its fingers in their layout; live input graphs them; touchpad calibration maps the edges reached to 0 and 1. | `TouchpadTests.LayoutsAndCapture_*`, `TouchpadTests.TouchpadCalibration_*` |
| DEV-14 | A pad gyroscope Godot already calibrates gets no second correction. | `TouchpadTests.GyroscopeGodotCalibrates_*` |
| DEV-17 | **MIDI**: `MidiInputBackend` turns Godot's MIDI events (offered to backends first, `InputBackend.HandleEvent`) into `@midi:` controls — notes with their velocity, per-note pressure, controllers, pitch bend, channel pressure and program, for any channel or one (`ch10/`) — named as musicians do in prompts and listed under MIDI in the input list. | `MidiTests.*` |
| DEV-16 | **Mappings for one kind of controller**: `ActionBinding.Controllers` limits a mapping's pad input to some controller types (a family or models); its prompts are listed only for them, a capture for its slot takes only their pads, the validator does not report makes sharing a button, and recordings keep each pad's kind for the replay. XR controllers (Meta Quest, Valve Index, Vive, Windows Mixed Reality) are kinds too, told by their OpenXR profile, with their own glyphs. | `ControllerLimitTests.*`, `InputControlCatalogTests.ControllerSections_*` |
| DEV-15 | A mouse dragged with its left button (pressure 1 on some platforms) is not a pen: pen channels follow motion only once a pen showed itself (a pressure between 0 and 1, tilt or the eraser). | `ReviewFiveTests.MouseDrags_*` |
| BKD-2 | Backend ids stay unique for any number of backends in one namespace; input from removed or superseded devices is ignored. | `ReviewFourTests.ThreeBackendsInOneNamespace_*` |
| API-1 | **Shortcuts**: actions answer for themselves on the default player (or a given one); short factories; contexts bind from text paths; binding helpers for common triggers and modifiers. | `ApiTests.ActionsAnswerForThemselves_*` |
| API-2 | **Stable ids** on actions, contexts, bindings, modes and configurations, with former ids; lookups and recordings use them. | `ApiTests.Ids_*` |
| API-3 | **Input configurations** set a player (or every player) up and switch contexts by id. | `ApiTests.AConfiguration_*`, `ApiTests.TheAutoloadsConfiguration_*` |
| API-4 | **Provenance**: events carry the binding, exact channel, device, timestamp and end reason. | `ApiTests.Events_SayWhich*` |
| API-5 | **Evaluation policies**: continuous, on change, event-driven, pass-through, tracked. | `ApiTests.Policies_*`, `ApiTests.PassThrough_*`, `ApiTests.Tracked_*` |
| API-6 | **Lifetimes**: context handles, scopes tied to a node, per-action enable. | `ApiTests.ScopesAndHandles_*`, `ApiTests.ASingleAction_*` |
| API-7 | **Device layouts**: control descriptors for gamepads (by family), keyboard and mouse, touch, pens and backend devices; every path binds. | `ApiTests.Layouts_*` |

### 3.16 Calibration and diagnostics tooling

| ID | Requirement | Test |
|---|---|---|
| TOOL-1 | **Opt-in profiling.** Nothing is traced unless a profiler is attached and enabled; without one the pipeline allocates nothing for tracing. | `ProfilerTests.Profiling_IsOffByDefault_*`, `ProfilerTests.Profiling_Disabled_AddsNoAllocationsToATick`, `StressTests.ManyActionsAndContexts_TickQuickly_WithoutGarbage` |
| TOOL-2 | The profiler records each binding's raw source value, its value after every modifier, its context and the context's priority, whether it fired, and the action's input, final value, phase and events. | `ProfilerTests.Profiler_RecordsRawValue_*` |
| TOOL-3 | Each trigger's own phase is recorded, and an action's evaluations form a timeline over input time. | `ProfilerTests.Profiler_RecordsEachTriggersPhase_*` |
| TOOL-4 | Left-out bindings are recorded with the reason (blocked, consumed, ignored until released, paused, disabled) and the context responsible; the recorded actions can be limited. | `ProfilerTests.Profiler_ShowsConsumedAndBlockedBindings_*` |
| TOOL-5 | Input events are recorded with their arrival time and place in the tick; arrivals are counted per device as **measured arrival rates**, labelled as neither hardware polling rates nor latency. | `ProfilerTests.Profiler_PlacesEventsAtTheirArrival_*` |
| TOOL-6 | The profiler keeps the last N ticks, round-trips through JSON, and its view shows the pipeline at a chosen moment. | `ProfilerTests.Profiler_KeepsOnlyTheLastTicks_*`, `ProfilerTests.ProfilerView_*` |
| TOOL-7 | **Calibration** of a stick measures its rest point (drift), noise and range; moving during the rest step restarts it; results fill a device profile and size a deadzone. | `CalibrationTests.Stick_*`, `CalibrationTests.Moving_*` |
| TOOL-8 | Triggers, pedals (also those resting at ±1 and reading downwards when pressed) and wheels calibrate to 0…1 or −1…1; a range that is never fully reached can be accepted. | `CalibrationTests.Pedal_*`, `CalibrationTests.Trigger_And_Wheel_*` |
| TOOL-9 | A gyroscope's bias and a stick's rest point seed the gyro calibration and adaptive deadzone modifiers of an active binding. | `CalibrationTests.Gyroscope_*`, `CalibrationTests.StickResult_*` |
| TOOL-10 | The calibration wizard runs a session, reports the result and writes the profile. | `CalibrationTests.Wizard_*` |
| TOOL-11 | **Hardware diagnostics** measure per control the range, drift and noise at rest, jitter and measured sample rate, and report findings; opt-in per player or fed directly. | `DiagnosticsToolTests.HardwareMonitor_*`, `DiagnosticsToolTests.Monitor_*` |
| TOOL-12 | **Output testing** drives each motor, trigger motors, adaptive triggers (only where supported), lights and handheld vibration, plays patterns over time and logs every command. | `DiagnosticsToolTests.OutputTester_DrivesMotors*`, `DiagnosticsToolTests.OutputTester_PlaysPatterns_*` |
| TOOL-13 | Output tests can go through a player's haptics. | `DiagnosticsToolTests.OutputTester_ThroughAPlayer_*` |
| TOOL-14 | **Recording tools** summarize, list, slice and trim captured sessions. | `DiagnosticsToolTests.RecordingInspector_*` |
| TOOL-15 | Captured sessions replay step by step, seek (deterministically) and play at a speed, with the profiler attached. | `DiagnosticsToolTests.RecordingPlayback_*` |
| TOOL-16 | A **diagnostics report** describes engine, OS, plugin, devices with their controls, measurements and calibrations, as text and JSON. | `DiagnosticsToolTests.Report_WithoutASystem_*` |
| TOOL-18 | **Stick analysis** measures circularity error, the outline reached in each direction, an estimate of axis resolution, drift and noise at rest, and the measured arrival rate, and keeps a trail. | `VisualizationTests.StickAnalyzer_*` |
| TOOL-19 | The stick plot reports what it measured; the history graph keeps its time window and each channel's range. | `VisualizationTests.StickVisualizer_*`, `VisualizationTests.HistoryPlot_*` |
| TOOL-20 | The calibration wizard shows a stick plot for sticks and a graph for other targets, traced from the same readings. | `VisualizationTests.Wizard_*` |
| TOOL-21 | **Input capture** records joypad axes (also past the standard six), both sticks as pairs, buttons, pad and handheld motion sensors (only changed readings), mouse movement, velocity, position, wheel and buttons, keys (without repeats), touch and pens, each with statistics. | `CaptureTests.Capture_RecordsEveryKindOfDevice_*` |
| TOOL-22 | Captured channels keep mean, standard deviation, range and measured rate; the log keeps the newest samples and exports as CSV and JSON. | `CaptureTests.Capture_Statistics_*` |
| TOOL-23 | Graphs keep per-channel statistics, can fit their scale to the data, read values back at a time, and pause; the live view opens lanes for sticks, triggers and sensors on its own and lets any channel be graphed. | `CaptureTests.HistoryPlot_*`, `CaptureTests.ScopeView_*` |
| TOOL-24 | The calibration wizard offers both sticks, both triggers and every axis by index. | `CaptureTests.Wizard_*` |
| TOOL-25 | Each captured channel keeps its arrival-gap percentiles and RMS; the log counts what it overwrote. | `WorkspaceTests.Channel_KeepsGapPercentiles_Rms_AndTheLogCountsWhatItOverwrote` |
| TOOL-26 | Held keys and buttons are recorded as released when focus is lost. | `WorkspaceTests.Capture_ReleasesHeldButtons_WhenFocusIsLost` |
| TOOL-27 | Graphs in a group share their clock, window, cursor and freeze. | `WorkspaceTests.Graphs_InAGroup_ShareClock_Window_Cursor_AndFreeze` |
| TOOL-28 | The live view's presets choose what is graphed; pinned channels are graphed; a trigger fires on a threshold crossing and marks it. | `WorkspaceTests.ScopeView_Presets_Pins_AndTriggeredCapture` |
| TOOL-29 | The device drawing measures its joypad's sticks (only that joypad's) and counts the most keys held at once. | `WorkspaceTests.DeviceVisualizer_MeasuresSticks_AndCountsKeyRollover` |
| TOOL-30 | An incomplete stick calibration corrects only the centre; a gyroscope that moved is rejected; both say why. | `WorkspaceTests.Results_ThatAreNotTrustworthy_SayWhy` |
| TOOL-31 | The guided wizard previews the correction, validates it, and applies (and reverts) only when asked. | `WorkspaceTests.GuidedWizard_PreviewsTheCorrection_Validates_AndAppliesOnlyWhenAsked` |
| TOOL-32 | The pipeline view numbers an evaluation's stages; a profiled tick records its processing time. | `WorkspaceTests.PipelineView_NumbersTheStages_AndTheTickIsTimed` |
| TOOL-33 | An accelerometer turned onto all six sides gets an offset and scale that read gravity. | `CalibrationTypeTests.Accelerometer_SixSides_GiveOffsetAndScale_ThatReadGravity` |
| TOOL-34 | An accelerometer not turned every way is incomplete and applies nothing. | `CalibrationTypeTests.Accelerometer_NotTurnedEveryWay_IsIncomplete_AndAppliesNothing` |
| TOOL-35 | A magnetometer turned every way gets its hard-iron offset. | `CalibrationTypeTests.Magnetometer_TurnedEveryWay_GivesTheHardIronOffset` |
| TOOL-36 | Pen pressure calibration finds the lightest touch and the hardest press, and waits for Done. | `CalibrationTypeTests.PenPressure_FindsTheLightestTouch_AndTheHardestPress_AndWaitsForDone` |
| TOOL-37 | Triggers, pedals and wheels get activation, hysteresis and asymmetry; each device offers what it can calibrate. | `CalibrationTypeTests.Triggers_Pedals_AndWheels_GetTheirExtraMeasurements`, `CalibrationTypeTests.EachDevice_OffersWhatItCanCalibrate` |
| TOOL-38 | A unit's device profile (by serial) wins over its model's and needs the serial. | `CalibrationTypeTests.UnitProfiles_WinOverModelProfiles_AndNeedTheSerial` |
| TOOL-40 | **Device catalogue**: `DeviceCatalog` lists every model the editor previews (gamepads, handhelds, desktop and touch, specialty, XR) with its family, prompt style, glyph family (one that ships), features, drawing and layout; a recognised family finds its model; `DeviceVisualizer` draws a model without the hardware. | `DeviceCatalogTests.*` |
| TOOL-39 | The live view keeps its view and opens remembered channels when they appear. | `CalibrationTypeTests.ScopeView_RemembersItsView_AndOpensRememberedChannelsWhenTheyAppear` |
| TOOL-40 | Channels map to their joypad axes for calibration; values are shown compactly; XR polling is safe without XR. | `CalibrationTypeTests.Scope_MapsChannelsToAxes_ShowsCompactValues_AndPollsXRSafely` |
| TOOL-41 | Touchpad calibration completes on pads that stop short of their edges; finished without a touch, it reports no range. | `ReviewFiveTests.Touchpad_*` |
| TOOL-42 | The wizard's Revert gives the profile back what it held before the last Apply; a calibration is canceled when its pad disconnects, and other pads coming or going leave it alone. | `ReviewFiveTests.Revert_*`, `ReviewFiveTests.Calibration_IsCanceled_*` |
| TOOL-43 | Stopping the editor's live profiling detaches only the profilers it attached and gives a game's own profiler back its action filter. | `ReviewFiveTests.EditorProfiling_*` |
| TOOL-44 | Live capture records a polled channel's next reading after a reset; CSV fields are quoted and escaped; mistyped touchpad paths are rejected; the profiler names a binding's source as it is now. | `ReviewFiveTests.Capture_*`, `ReviewFiveTests.TouchpadPaths_*`, `ReviewFiveTests.Profiler_*` |
| TOOL-17 | From a running system the report lists devices, owners, players and contexts with priorities, and leaves serial numbers out unless asked. | `DiagnosticsToolTests.Report_FromASystem_*` |

### 3.17 Structured value types

Nine value kinds whose values are records (or discrete choices) rather than plain numbers. Each has its
own processing semantics; numeric kinds behave exactly as before. Numbers, flags and sample information are
kept apart: `ActionValue` has a kind, flags (presence, validity, actuation, tracking, coherence), a contact
phase, four numeric lanes (exposed as named **fields**) and sample information (timestamp in microseconds,
sequence, source). Numeric actions store only their kind and numbers, so their ticks cost what they did.

| ID | Requirement | Test |
|---|---|---|
| STV-1 | New kinds — `Integer`, `Enum`, `Pose2D`, `Pose3D`, `Ray3D`, `TouchContact`, `PenSample` — are appended to `ActionValueKind` (and every other serialized enum only gains members at its end). Numeric values keep their meaning, have no flags and zero extra lanes. Fields (`GetField` / `WithField`) map onto lanes per kind; replacing a field keeps flags, phase and sample. | `StructuredValueTests.ExistingKindNumbers_*`, `StructuredValueTests.NumericValues_*`, `StructuredValueTests.Fields_*` |
| STV-2 | **Presence, validity, actuation and magnitude are separate.** A tracked pose at the origin is present, valid and actuated with magnitude 0; an incoherent pose is present but not valid; a contact's final sample is present but not actuated; enum option 0 is a real option. Actuation comes from the kind's flags, never from a magnitude. | `StructuredValueTests.PresenceValidity*` |
| STV-3 | **One device per sample.** A `pose(…)`, `pose2d(…)` or `ray(…)` composite reads every part from one device, resolved once per reading (kept while it has the first part, else the first device that has it; with none, a partial tracker, see STV-31); parts naming different devices make the reading invalid unless `AllowMixedDevices`. | `StructuredValueTests.Pose_ReadsEveryPartFromOneDevice_*` |
| STV-4 | **Committed samples.** `InputBackend.SetPose` writes a whole pose as one queued group with one sequence number (the XR and eye-tracker backends use it); a reading whose parts carry different sequences is not coherent and not valid. Tracking loss cancels with `TrackingLost`. | `StructuredValueTests.Pose_CommittedWhole_*`, `StructuredValueTests.Pose_TrackingLost_*` |
| STV-5 | **Touch contacts.** `touch:contact` follows one finger (by default the first down, kept until lifted) through Began, Moved, Stationary and Ended or Canceled, with position, delta, velocity, pressure and its finger. A contact that began in a frame reads as Began until the frame ends; its final sample is delivered (completing, or canceling with `SystemCanceled`) and stays the reading for the rest of its frame before another finger takes over. `touch:count` counts fingers. | `StructuredValueTests.Contact_*`, `StructuredValueTests.TouchCount_*` |
| STV-6 | **Pen samples.** `pen:sample` gives position, delta, pressure, tilt and the eraser as one sample, present while the pen touches; Godot reports neither hover nor barrel rotation. | `StructuredValueTests.Pen_*` |
| STV-7 | **Rays.** A ray from a pose points along its −Z; `ray(mouse:position)` is projected through the view camera once per tick and recorded, so a replay uses the rays that were seen. Intersections stay in the game. | `StructuredValueTests.Ray_*` |
| STV-8 | **Modifier compatibility.** Modifiers declare the fields they can change per kind (`SupportedFieldsFor`) and target one (`Field`); unsupported ones are skipped and reported; rotation modifiers turn directions and headings; a ray's direction stays a unit vector; flags never reach a modifier. | `StructuredValueTests.Modifiers_*`, `StructuredValueTests.RotationModifiers_*` |
| STV-9 | **Triggers** see actuation from the value's flags (press, hold, release follow presence or contact); `ChangedTrigger` compares every field, flag and the phase; threshold, distance, flick and release-velocity triggers can watch a chosen field. | `StructuredValueTests.ChangedTrigger_*`, `StructuredValueTests.ThresholdTrigger_*`, `StructuredValueTests.PressedAndHold_*` |
| STV-10 | **Enum options** have stable ids (bindings select by id, so reordering is safe); `WhileHeld` falls back to the default, `Latch` keeps the option while idle (present, not actuated), `Direct` reads the index from the value; the selector pressed last wins; invalid indices follow `InvalidOption`; switching while held is a change. | `StructuredValueTests.Enum_*` |
| STV-11 | **Integers** round by the action's policy (round half away from zero, floor, ceiling, truncate) after its modifiers, clamp to an optional range, and saturate at ±2^24. | `StructuredValueTests.Integer_*` |
| STV-12 | **Injection, recording and replay** keep whole structured values (every lane, flag, phase and sample; committed poses as one entry; enum selections at the start, none included; format 3, see STV-20); replays stamp samples with their recorded moments and start from the recorded enum selections; a malformed entry is skipped with a warning, and older and newer formats are refused with one. | `StructuredValueTests.InjectedPose_*`, `StructuredValueTests.BackendPose_*`, `StructuredValueTests.TouchAndPenSamples_*`, `StructuredValueTests.EnumLatch_*`, `StructuredValueTests.RecordingsOfAnotherFormat_*` |
| STV-13 | The **validator** reports keys bound to poses and rays, parts from different devices, enum bindings without or with unknown options, enum actions without options, and modifiers or triggers pointed at fields a kind does not have. | `StructuredValueTests.Validator_*` |
| STV-14 | C# readers (`ReadInt`, `ReadOption`, `ReadPose`, `ReadPose2D`, `ReadRay`, `ReadTouch`, `ReadPen`) and GDScript getters (`get_int`, `get_option`, `get_pose`, `get_pose_data`, `get_pose2d`, `get_ray`, `get_touch`, `get_pen`, `is_present`…) read structured values. | `StructuredValueTests.GDScript_*` |
| STV-15 | Text paths: `touch:contact`, `touch2:contact`, `touch:count`, `pen:sample`, `pose(…)`, `pose2d(…)`, `ray(…)`; `pose(@xr:aim)` and `ray(@xr:aim)` expand to the pose's parts. | `StructuredValueTests.Paths_*`, `StructuredValueTests.PoseShorthand_*` |
| STV-16 | Structured ticks allocate nothing in steady state, and numeric ticks cost about what they did before structured values (the opt-in benchmarks report both; no threshold is enforced). | `StructuredValueTests.StructuredTicks_AllocateNothing`, `PerformanceTests.*` (explicit) |
| STV-17 | **Skeletons.** A backend commits a whole hand or body (`SetSkeleton`) as one immutable `InputSkeleton` snapshot on one channel with one sequence; the action's value, events and readers refer to it without copying; joints carry position, rotation, radius, velocities and tracking; the root joint is the value's pose; "any device" follows one skeleton; losing tracking cancels; only the root's position can be scaled. | `SkeletonAndCustomTests.Skeleton_*`, `SkeletonAndCustomTests.TwoHands_*` |
| STV-18 | The XR backend commits every hand tracker as `@xr:hand` (all 26 joints) and every body tracker as `@xr:body`, only when the joints changed. | `SkeletonAndCustomTests.XRHandAndBody_*` |
| STV-19 | **Custom values** carry a device's record (`ICustomInputPayload`), four numeric lanes and the device's flags; triggers take actuation from its `Actuated` flag and can watch a lane; modifiers change chosen lanes. | `SkeletonAndCustomTests.Custom_*` |
| STV-20 | Recording format 3 keeps committed skeletons and custom values and the records of injected ones; custom records are read back through registered readers; unknown payload types and layouts are skipped with a warning; other formats are refused. | `SkeletonAndCustomTests.SkeletonsAndCustomValues_*`, `SkeletonAndCustomTests.UnknownPayloadTypes_*`, `SkeletonAndCustomTests.InjectedSkeleton_*` |
| STV-21 | GDScript getters (`get_skeleton`, `get_joint`, `get_custom`), validator rules (keys bound to skeletons, sources without a record) and the `skeleton(@xr:hand)` path. | `SkeletonAndCustomTests.GDScript_*`, `SkeletonAndCustomTests.Validator_*`, `SkeletonAndCustomTests.SkeletonPath_*` |
| STV-22 | Held skeletons and custom values allocate nothing per tick (they are read by reference). | `SkeletonAndCustomTests.HeldSkeletonsAndCustomValues_*` |
| STV-23 | Parts on different devices are refused with the reason shown by the profiler; with **Allow Mixed Devices** each part that names a device is read from it. | `StructuredReviewTests.MixedDevices_*` |
| STV-24 | Enum options can be injected (as a value or an index; numbers cannot make other structured kinds, which warn), and a binding with triggers selects only while they trigger. | `StructuredReviewTests.EnumOptions_CanBeInjected_*`, `StructuredReviewTests.EnumSelection_WaitsForTheBindingsTriggers` |
| STV-25 | A replay starts from the recorded enum state, none included; recordings skip entries they cannot read (unknown kinds, malformed entries) with a warning and keep the rest. | `StructuredReviewTests.Replay_StartsFromTheRecordedEnumState_*`, `StructuredReviewTests.Recordings_SkipWhatTheyCannotRead_*` |
| STV-26 | With `ContactSelection.Latest` a newer finger takes over only after the followed contact ends as canceled (`TakenOver`). | `StructuredReviewTests.LatestContact_*` |
| STV-27 | The profiler marks modifiers that were skipped (unsupported field) and keeps that in its JSON. | `StructuredReviewTests.Profiler_ShowsModifiersThatWereSkipped` |
| STV-28 | XR whole skeletons are opt-in (`XRInputBackend.Skeletons`, no body tracking by default); `AsInt` saturates; unknown joint names throw; a ray takes one or two parts. | `StructuredReviewTests.SmallEdges_*`, `SkeletonAndCustomTests.XRHandAndBody_*` |
| STV-29 | **Ownership policies.** An action's `Ownership` decides which binding owns a structured action: `WhilePresent` (default for poses, contacts, pens, skeletons, custom values), `WhileActuated` (default for rays), `WhileTriggered`, `Strongest`, `Latest` or `Explicit` (`SetBindingOwner`). A present-but-idle owner yields to an actuated binding unless the policy keeps it; with nothing actuated, a still-present owner stays. | `OwnershipAndConversionTests.Ownership_*` |
| STV-30 | **Release velocity.** A contact's Ended sample keeps the finger's last velocity if it moved within `ReleaseVelocityWindow` of lifting, else zero; a Canceled sample has zero delta, velocity and pressure, its velocity marked not valid. | `OwnershipAndConversionTests.TouchRelease_*` |
| STV-31 | **Partial poses.** A source tied to no device follows a rotation-only (or other partial) tracker when no device has the first part; the pose is valid and `Partial`, unavailable fields neutral; a device with the first part is preferred; parts are never combined across devices. | `OwnershipAndConversionTests.RotationOnlyPose_*` |
| STV-32 | **Strict conversions.** Typed accessors read only the kinds that hold that meaning (`AsEuler` on a vector, a 2D pose, a ray or a skeleton throws), each with a `TryAs…` partner that returns false for another kind or no reading. | `OwnershipAndConversionTests.Conversions_*`, `SkeletonAndCustomTests.Skeleton_IsOneSnapshot_*` |
| STV-33 | `Latest` ownership orders bindings by the frame's input events (evaluation steps), not by frame; a payload (a skeleton, a custom record) changes in the same step as its channel's value. | `OwnershipAndConversionTests.Latest_*` |
| STV-34 | Injected input takes part in the ownership policy as one more candidate after the bound ones; `Explicit` actions take it only when it is the owner set in code (`SetInjectedInputOwner`). | `OwnershipAndConversionTests.InjectedInput_*` |
| STV-35 | Only the owner's cut-offs and tracking end its activation: another binding's disconnect or replacement is ignored, and another tracked binding does not hide the owner's tracking loss. | `OwnershipAndConversionTests.AnotherBindingsDisconnect_*`, `OwnershipAndConversionTests.TheOwnersTrackingLoss_*` |
| STV-36 | A ray is valid only with both an origin and a direction; a direction alone is a partial ray (`HasOrigin` false), never a ray from zero. | `OwnershipAndConversionTests.Ray_WithoutAnOrigin_*` |

### 3.18 Conditions

A condition is a question about a player's input that is true or false now. Conditions are resources of their own,
separate from modifiers and triggers, so one can be shared by triggers, modifiers and — in the macro work — layers,
mapping contexts and combination recognition. They keep no state: time comes from the action states the player keeps.

| ID | Requirement | Test |
|---|---|---|
| CND-1 | **Other actions**: held (its input is non-zero this step, before its triggers), triggered this step, its value (a field or the magnitude) above, below, between or outside levels, an Enum action's option, and how long an action has been under way, triggered, or since it started firing (at least and at most). | `ConditionTests.ActionHeld_*`, `ConditionTests.ActionValue_*`, `ConditionTests.Time_*`, `ConditionTests.Option_*` |
| CND-2 | **The player**: the device kind in use (and a controller family), the active control scheme or input mode, a mapping context active (by resource, id or name), a setting or flag; and code (a C# function or a GDScript callable). | `ConditionTests.Device_Scheme_Context_AndSetting_ReadThePlayer`, `ConditionTests.Predicate_*` |
| CND-3 | **Combinations**: all of (an empty list never holds), any of, not (nothing to invert never holds), nesting freely; they read other actions when a child does and list every action their children read. | `ConditionTests.AllOf_AnyOf_Not_Nest` |
| CND-4 | **Order and cost**: an action whose triggers or modifiers ask a condition that reads other actions is evaluated at every step and sees their changes in order, whichever is bound first; a condition on its own action sees the previous step and never loops; held conditions allocate nothing per tick. The Branch modifier runs `Then` or `Else` by any condition. | `ConditionTests.Conditions_SeeOtherActionsChangesInTheSameStep`, `ConditionTests.ASelfReferencingCondition_*`, `ConditionTests.HeldConditions_*`, `ConditionTests.Branch_ByACondition` |
| CND-5 | **Validation and catalog**: the validator reports a missing condition (`missing-condition`), one not filled in (`incomplete-condition`), one reading an action no context binds (`unbound-condition-action`) or its own action (`self-condition`, info), and an option the Enum action does not have; each condition type has a category and a line for lists. | `ConditionTests.Validator_ChecksConditions`, `ConditionTests.EveryBuiltInCondition_*` |
| CND-6 | **Rules**: a logic check typed as an expression (Godot's `Expression`, with functions for actions held, triggered, their values, options and times, settings and flags, the device, the control scheme, contexts and input time); it reads other actions when it names them; a rule that does not parse never holds and the validator reports it (`invalid-rule`), as well as action names no context binds. | `ConditionTests.Rule_*`, `ConditionTests.Validator_ChecksRules` |
| CND-7 | **Cycles**: a condition holding itself, directly or through others, is found by reference; the one that comes round again answers false (a Not around it does not flip the cycle to true); asking, describing and listing actions stop at the repeat; a shared condition (the same one in two places) is not a cycle; the validator reports `condition-cycle` with the path, and the Inspector refuses to put a condition into one it holds. | `ConditionSafetyTests.CyclicCondition_*`, `ConditionSafetyTests.SharedCondition_IsNotACycle`, `ConditionSafetyTests.WouldCycle_*`, `ConditionSafetyTests.Validator_*` |
| CND-8 | **Re-entrant rules**: a rule asked again inside itself (it reads an action whose trigger shares it) keeps each ask's player and parsed expression, one per nesting level, made once. | `ConditionSafetyTests.SharedRule_AskedInsideItself_KeepsEachAsksPlayer` |
| CND-9 | **Literal action names**: a rule reads only the actions it names by literal strings, so every action it reads is ordered before it; a name built at run time reads nothing and the validator warns (`rule-dynamic-action`). | `ConditionSafetyTests.Rule_ReadsOnlyTheActionsItSpellsOut` |
| CND-10 | **Structured readings**: one Status condition asks about any kind's reading (present, valid, actuated, tracked, position/rotation/velocity tracked, hovering, eraser, latched, a skeleton's joint tracked); fields are compared with ActionValue's `Field`; rules have `has`, `field`, `field_axis` and `joint_tracked`; the validator warns when a status never applies to the action's kind (`condition-status-kind`). | `ConditionSafetyTests.Status_*` |

### 3.19 Sequences (macros)

| ID | Requirement | Test |
|---|---|---|
| SEQ-1 | **Graph and run**: a sequence is nodes and links from a start node. After a node is done, the nodes it links to are waited for, and the first of them done wins (alternatives). Reaching an end node fires the action once and starts over. Each node counts only within its window after the previous one and while its Only condition holds. A window that closes breaks the run. Cancel When resets it. | `SequenceTests.Chain_*`, `SequenceTests.Window_*`, `SequenceTests.Alternatives_*`, `SequenceTests.Only_AndCancelWhen` |
| SEQ-2 | **Steps**: any trigger as a step (fresh each time it is reached); modifier nodes wired into a step's value, which run in chain order and change only what that step reads; fresh presses, releases and holds of inputs or actions; chords within a window in any order; stick motions (direction, quarter and half circles ending in a direction, rotations by degrees either way, flick, charge); waits; conditions. | `SequenceTests.Chord_*`, `SequenceTests.Rotation_*`, `SequenceTests.QuarterCircle_*`, `SequenceTests.Charge_AndFlick`, `SequenceTests.Steps_ByAction_*`, `SequenceTests.TriggerStep*`, `SequenceTests.ModifierWires_*` |
| SEQ-3 | **Markers** run after the step's dispatch: named events (`SequenceEvent` signal and `SequenceEventRaised`), fired actions (seen on the next frame), haptic effects. | `SequenceTests.Chain_*`, `SequenceTests.Markers_*` |
| SEQ-4 | Runs are per player and allocate nothing per frame. A player's first step counts inputs already down as fresh. | `SequenceTests.Steps_ByAction_AndEachPlayerHasItsOwnRun`, `SequenceTests.Ticks_AllocateNothing` |
| SEQ-5 | **Builders and validation**: recorded presses become chains with windows around their gaps. The validator reports missing sequences, missing ends, unreachable steps, missing inputs, empty markers and swapped windows. | `SequenceTests.AMacroOfActions_*`, `SequenceTests.FromRecording_*`, `SequenceTests.Validator_ChecksSequences` |
| SEQ-7 | **Turns** are the net angle: back and forth never adds up; going back past `ReverseToleranceDegrees` from the furthest point, or behind where it began, starts the turn over; a change bigger than `MaxJumpDegrees` between two steps doesn't count, so a half circle passes through the directions in between. | `SequenceReviewTests.Rotation_*`, `SequenceReviewTests.HalfCircle_AJumpDoesNotCount_ItMustPassThrough` |
| SEQ-8 | **Cancel When** ends a run under way and keeps one from starting; a press made meanwhile is not fresh later. | `SequenceReviewTests.CancelWhen_KeepsARunFromStarting` |
| SEQ-9 | **Steps on actions** wait for an explicit moment: the action's input pressed, released or held (before its triggers), or its started, triggered, completed or canceled event, counted only in its own step. An input taken away (context removed, device lost, mode changed) is not a release. Chords read actions' inputs. | `SequenceReviewTests.ActionStep_*`, `SequenceReviewTests.Chord_OfActions_ReadsTheirInputs` |
| SEQ-10 | **Alternatives and markers**: alternatives race and the first done wins; a marker every way passes through runs at once; a marker on one alternative runs only if a step after it wins; a marker after the start runs with the first step. | `SequenceReviewTests.Markers_*` |
| SEQ-11 | **Structured values and validation**: Trigger and Motion steps refuse structured values; the validator reports duplicate ids, dangling links, marker loops, modifier loops, structured steps, action events that fire their action again, dead-end branches, modifiers that can't apply, duplicate chord inputs, ambiguous alternatives and sequences without steps. | `SequenceReviewTests.Steps_RefuseStructuredValues`, `SequenceReviewTests.Validator_*` |
| SEQ-6 | **Editor**: the dock's Graph tab edits a sequence as a graph, with undo, saving the context after each edit. Steps are added from the searchable list. A form edits the selected step, with Listen for inputs and the condition builder for conditions. Record turns a performance into steps, and Test runs the macro on live input and lights the steps it waits for. Not covered by automated tests. | (in the editor) |

### 3.20 Binding layouts

| ID | Requirement | Test |
|---|---|---|
| LAY-1 | **Sparse overrides**: a layout replaces a binding's input, modifiers, triggers, on / off, glyph, modes, controllers or rebind id one property at a time; an overridden empty chain differs from an inherited one; the base binding is never changed; a reset inherits again and an override with nothing left is removed. | `LayoutTests.ALayout_OverridesWhatABindingReads_AndResetGoesBackToTheBase`, `LayoutTests.AnEmptyChain_ThatIsOverridden_DiffersFromOneThatIsInherited`, `LayoutTests.ModesControllersAndRebindIds_CanBeOverridden_PerLayout` |
| LAY-2 | **Inheritance**: each property comes from the nearest layout that overrides it, then the binding; a parent's later change reaches a child that does not override it. | `LayoutTests.Properties_AreInheritedOneByOne_ThroughParentLayouts` |
| LAY-3 | **Added and disabled bindings**: a layout adds bindings of its own (with ids) and disables inherited ones; deleting an added binding is not disabling it, and neither touches the context. | `LayoutTests.Bindings_CanBeDisabled_AndAdded_PerLayout` |
| LAY-4 | **Action settings**: a layout overrides an action's own modifiers, triggers, events and accumulation, inherited the same way; the action resource is never changed. | `LayoutTests.ALayout_ChangesTheActionsOwnTriggers_AndHowItsBindingsAddUp` |
| LAY-5 | **Switching**: `SetLayout` by id or name compiles once; unchanged bindings keep their state, changed ones end with `LayoutChanged`; the player's rebinds apply on top, by the layout's rebind slots; modes and prompts follow the layout; GDScript `set_layout` / `get_layout`. | `LayoutTests.Switching_KeepsTheStateOfUnchangedBindings_AndRestartsChangedOnes`, `LayoutTests.ThePlayersOwnRebinds_ApplyOnTopOfTheLayout_AndResetToIt`, `LayoutTests.Prompts_ShowTheLayoutsInput_AndItsGlyph`, `InputUserScriptTests.GDScript_UsesTheFeatureObjects` |
| LAY-6 | **The player's choice** is kept in their profile (JSON `layout`), restored when the profile is given or the configuration loads after it, and switched by presets. | `LayoutTests.ThePlayersLayout_IsKeptInTheirProfile_AndComesBackWithIt` |
| LAY-7 | **Resources**: layouts save and load with their config; duplicates are independent siblings; copy on write copies nested resources (conditions, sequences) but shares actions; copying a binding to another layout gives it copies of its own. | `LayoutTests.Layouts_SurviveSavingAndLoading`, `LayoutTests.Duplicates_AreIndependentSiblings`, `LayoutTests.CopyOnWrite_CopiesEverythingInside_ButSharesActions`, `LayoutTests.CopyingToAnotherLayout_GivesItTheSameBinding_WithCopiesOfItsOwn` |
| LAY-8 | **Undo**: the editor's snapshots put every layout back: overrides, added bindings, properties, binding settings and action overrides. | `LayoutTests.EditorSnapshots_PutEveryLayoutBack_ForUndo`, `LayoutTests.EditorSnapshots_PutBackActionOverrides_AndBindingSettings` |
| LAY-9 | **Validation**: missing and duplicate ids, cycles, parents outside the config, orphan overrides, added bindings without an action, layout bindings that read nothing, rebind slots taken from another action, shared binding ids. | `LayoutTests.Validation_FindsMissingAndDuplicateIds_Cycles_AndOrphans`, `LayoutTests.Validation_FlagsLayoutBindings_ThatReadNothing_OrTakeAnotherActionsRebindSlot` |
| LAY-10 | **Editor**: a shared editing layout in the top bar; Actions & Layouts matrix with action and binding cards; Mappings tags and layout card; Graph drawn in the layout (outlines, right-click menu, Changed only, action node, macros copied on edit); Compare with parent; Profiler layout. Ids are made from display names. Otherwise not covered by automated tests. | `LayoutTests.LayoutIds_AreMadeFromDisplayNames`, (in the editor) |

### 3.21 Code audit

| ID | Requirement | Test |
|---|---|---|
| AUD-1 | **Macro steps read through their mapping's context**: Press, Chord, Trigger and Motion steps do not see an input a higher context consumes, nor one held when their context opened (ignore-until-release covers the inputs macro steps read); an input nobody consumes still reaches them. | `ReviewSixTests.AMacroStep_DoesNotSeeAnInputAHigherContextConsumes`, `ReviewSixTests.AMacroStep_IgnoresAKeyHeldWhenItsContextOpened_UntilItIsReleased` |
| AUD-2 | **Controller-limited consumption**: a mapping limited to some controllers consumes a pad's channel only on those controllers, also after a reconnect. | `ReviewSixTests.AMappingForOneMake_ConsumesTheButtonOnlyOnItsControllers` |
| AUD-3 | **Event loops**: an action's fire-action events that lead back to it at any moment of its phases — started, triggered, completed or canceled (a hold its injection never finishes cancels) — directly or through others, as a layout and its parents have them, are an error with the path, and players skip the event that closes the loop. | `ReviewSixTests.ALayoutWhoseEventsFireTheirOwnAction_IsAnError_AndDoesNotLoopInPlay`, `RobustnessTests.AHoldThatFiresItselfWhenCanceled_IsALoop_AndStops` |
| AUD-4 | **Injections**: an injection made during a tick (an event-step or frame-step callback, a fire-action event) is for the next tick; injected input that was an action's only input and ends is a release for Released, Tap and charge triggers; a cut-off is not. | `ReviewSixTests.AnInjectionFromAnEventCallback_*`, `ReviewSixTests.AFireActionEvent_*`, `ReviewSixTests.InjectedInput_*` |
| AUD-5 | **Current-step action reads**: Combine, Latch and Branch modifiers read another action as of the step (`GetStateThisTick`), whichever binding is listed first. | `ReviewSixTests.AModifierReadingAnotherAction_SeesItAsOfThisStep_WhicheverIsListedFirst` |
| AUD-6 | **Rotation offset**: an all-zero (unreported) rotation stays unreported; a reported identity is turned. | `ReviewSixTests.ARotationOffset_DoesNotTurnAnUnreportedRotationIntoOne_ButTurnsTheIdentity` |
| AUD-7 | **Action memories follow their resources**: when an action's own modifier or trigger list is swapped or compiled again, memories stay with the entries still there and new ones start afresh. | `ReviewSixTests.ReplacingAnActionsModifier_StartsItAfresh_AndOneThatOnlyMoved_KeepsItsMemory` |
| AUD-8 | **Scheduling by reads**: an input event evaluates the actions reading its channels (macro steps' inputs included) and, transitively, the actions reading those; actions whose reads cannot be known are evaluated at every step; every action at the frame's end. | the whole suite; `PerformanceTests.Macros_BesideAnEventBurst` (opt-in benchmark) |
| AUD-9 | **Macros of actions**: an empty step keeps a macro from firing (the tick goes on), and filling it in makes it work; each completion counts for one step only, while two different inputs within the tolerance still come in either order. | `ReviewSixResourceTests.AMacroWithAnEmptyStep_*`, `ReviewSixResourceTests.OnePress_CompletesOneStep_EvenWithATolerance` |
| AUD-10 | **Spring**: the exact damped-spring motion — finite and settling at every exported setting and frame length, and frame-rate independent. | `ReviewSixResourceTests.TheSpring_*` |
| AUD-11 | **Resources holding themselves**: a composite input, a Branch modifier and a macro inside themselves are found by identity, reported (`source-cycle`, `modifier-cycle`, `sequence-nested-cycle`) with the path, and inert at runtime; every walk through them finishes; a long acyclic layout chain is reported as too deep, not as a cycle. | `ReviewSixResourceTests.ACompositeInputHoldingItself_*`, `ReviewSixResourceTests.ABranchHoldingItself_*`, `ReviewSixResourceTests.AMacroHoldingItself_*`, `ReviewSixResourceTests.ALongChainOfLayouts_*` |
| AUD-12 | **Triggers at their edges**: a threshold crosses once at its edge each way and never from zero; Changed hears a new record with the same numbers but not a newer time alone; a macro Trigger step combines its triggers exactly as a mapping (`TriggerSet`). | `ReviewSixResourceTests.AThresholdWithoutABand_*`, `ReviewSixResourceTests.Changed_*`, `ReviewSixResourceTests.AMacroTriggerStep_*` |
| AUD-13 | **Adaptive smoothing** holds its output at a zero-time update and smooths a queued change. | `ReviewSixResourceTests.AdaptiveSmoothing_SmoothsAQueuedChange_InsteadOfPassingItThrough` |
| AUD-14 | **Sensor calibration** on a binding is the preview's offset and gain, in the sensor's unit, readings beyond the sweep included. | `CalibrationTypeTests.Accelerometer_SixSides_GiveOffsetAndScale_ThatReadGravity`, `CalibrationTypeTests.Magnetometer_TurnedEveryWay_GivesTheHardIronOffset` |
| AUD-15 | **Validation**: a macro binding needs no input of its own; bindings of one context sharing a rebind slot get ids of their own when a layout changes one, and `SeparateSharedIds` gives existing ones ids of their own, copying the overrides; the validator compares bindings only on shared channels. | `ReviewSixResourceTests.AMacroBinding_*`, `ReviewSixResourceTests.TwoActionsOnOneRebindSlot_*`, `ReviewSixResourceTests.SeparatingSharedIds_*`, `ReviewSixResourceTests.TheValidator_ComparesOnlyBindingsThatShareAChannel` |
| AUD-16 | **Layouts validated as resolved**: the binding validator's checks run on each layout's resolved bindings and report what the layout brings, on that binding; actions that read each other in a loop are reported (`action-read-cycle`) apart from event loops. | `ReviewSixResourceTests.ALayoutsOwnProblems_*`, `ReviewSixResourceTests.ActionsThatReadEachOther_*` |
| AUD-17 | **Input edges**: `WasPressed` / `WasReleased` (player, action, frame views, GDScript) are the action's input going down and being let go — its bindings combined after their modifiers, with injected input — whatever its triggers do; letting go of one of two held bindings is no release, input taken away is none; `WasStarted` / `WasCompleted` are the triggers' lifecycle. | `ApiBoundaryTests.WasReleased_WaitsForTheKey_*`, `ApiBoundaryTests.LettingGoOfOneOfTwoHeldKeys_*`, `ApiBoundaryTests.InputTakenAway_*`, `ApiBoundaryTests.AFrameView_*` |
| AUD-18 | **Omitted priority**: a context added, pushed or switched to by resource without a priority gets its `DefaultPriority`, as by name; an explicit 0 stays 0. | `ApiBoundaryTests.AContextWithoutAPriority_*` |
| AUD-19 | **Refused player removal changes nothing**: player 0 and a player of another autoload keep their InputMap actions and pointer captures. | `ApiBoundaryTests.RemovingPlayerZero_OrAStranger_*` |
| AUD-20 | **Authoring is all or nothing**: an extra that is not a modifier or trigger (a condition: `.When` / `.Unless`) is refused with its index and type before anything changes; `Bind` reads every path first; `Scale(f)` scales all four axes. | `ApiBoundaryTests.AConditionAmongTheExtras_*`, `ApiBoundaryTests.BindWithABadPath_*`, `ApiBoundaryTests.ScaleShortcut_*` |
| AUD-21 | **Fluent edits reach players**: a binding's shortcuts tell every context it was added to or compiled in (a binding resource may be shared), so every player using one plays the change from the next tick. | `ApiBoundaryTests.AHoldAddedToAnActiveBinding_*`, `ApiBoundaryTests.AFluentEditOfABindingSharedByTwoContexts_*` |
| AUD-22 | **Reads never write**: a source looked up through a former rebind id leaves the profile alone; the override moves when the profile and the context meet, raising `Changed` once. | `ApiBoundaryTests.AFormerRebindId_*` |
| AUD-23 | **Script readers**: a typed getter on an action of another kind returns an absent value of the kind asked for (`present`, `valid` false); every script method reading a player has a `_for` variant. | `ApiBoundaryTests.AScriptAskingAButtonForARay_*`, `ApiBoundaryTests.EveryScriptMethodThatReadsAPlayer_*` |
| AUD-24 | **Value shapes**: an input says how many axes it gives (`InputSource.Axes`) or that only its samples tell; validation and macro steps both use it; generated classes have a reader of each action's own type. | `ApiBoundaryTests.AnInputSaysHowManyAxesItGives_*`, `ApiBoundaryTests.AGeneratedClass_*` |
| AUD-25 | *Withdrawn: combos, and converting them to macros, were removed (see the changelog).* | — |
| AUD-26 | **New ids keep what layouts did**: when a binding that shared an id (a rebind slot) gets one of its own — a layout's first edit, or separating shared ids — each layout's override for the shared id is copied for the new one: the layout and its parents at runtime, every layout of every config in the editor (undoably), so a disabled binding stays disabled. | `LayoutTests.EditingTheSourceOfADisabledSharedBinding_*`, `LayoutTests.SeparatingSharedIds_KeepsWhatAnotherConfigsLayoutsDid` |
| AUD-27 | **Composite depth**: a composite nesting deeper than players read (`InputSource.MaxCompositeDepth`) is an error (`source-too-deep`); saving it, rebinding to it or loading one is refused with the reason, never cut short. | `RobustnessTests.ACompositeNestedTooDeep_IsReported_AndRefusedBeforeSaving` |

### 3.22 Analog input and gestures

| ID | Requirement | Test |
|---|---|---|
| GES-1 | **Rates at input events**: `DifferentiateModifier` per second divides changes by the time they took; changes where no time passes wait for the next time that passes, each counting once; the first sample is the baseline; 4D values include W. | `AnalogAndGestureTests.DifferentiatePerSecond_*` |
| GES-2 | **Radial curves keep direction** in 4D: the whole length, W included, is shaped. | `AnalogAndGestureTests.ARadialCurve_*` |
| GES-3 | **Where a tap lands**: `TapTrigger.MaxDistance` measures each press at the pointer that made it (a touch binding's finger, on any finger the one that pressed; on the action itself, the finger of the binding its input came from; the mouse otherwise); 0 is anywhere. | `AnalogAndGestureTests.ADoubleTapOnTouch_*`, `AnalogAndGestureTests.ATapOnAnyFinger_*`, `AnalogAndGestureTests.ADoubleClick_*`, `AnalogAndGestureTests.AnActionsOwnTap_*` |
| GES-4 | **Release speed by time**: `ReleaseVelocityTrigger` keeps the fastest speed of its time window, whatever the input rate. | `AnalogAndGestureTests.AFastMoveInsideTheWindow_*` |
| GES-5 | **Dwelling anywhere**: a structured value's presence (contact, tracking) decides whether `DwellTrigger` has a position; a plain number's zero is none. | `AnalogAndGestureTests.ATouchHeldStill_*` |
| GES-6 | **Press and release thresholds**: `InputTrigger.ReleaseThreshold` keeps a pressed value pressed down to it; 0 is one threshold. | `AnalogAndGestureTests.AReleaseThreshold_*` |
| GES-7 | **Single or double tap**: an `Exclusive` tap fires only for exactly its taps, after the gap; a press after them held too long to be a tap is no tap, so it fires then; a canceled one forgets its pending tap; players and bindings keep their own. | `AnalogAndGestureTests.OneTap_Selects_*`, `AnalogAndGestureTests.APendingTap_*`, `AnalogAndGestureTests.ATapThenAHold_*` |
| GES-8 | **Rise and return**: `SmoothingModifier.ReturnRate` limits the way back to the centre apart from the rise; crossing over returns, then rises, within one step; 0 is one rate. | `AnalogAndGestureTests.KeyboardSteering_*` |
| GES-9 | **Flicks**: `FlickTrigger` and a macro's Flick step share one recognizer — from rest within a time, optionally towards a direction; a stick already pushed must come back to rest first. | `AnalogAndGestureTests.AFlickRight_*`, `AnalogAndGestureTests.AMacroFlickStep_*` |

### 3.23 Runtime validation (architecture phase 1)

Expected results pinned before the runtime is rebuilt ([architecture.md](architecture.md) §7.1).

| ID | Requirement | Test |
|---|---|---|
| RTV-1 | **Rebind slots per context**: a binding's rebind slot, and the source it reads, are resolved in the context it is read in, so a layout can give one binding a slot of its own in each context that has it. Slots, conflicts, prompts, compiled bindings and ignore-until-release all read it that way. Overrides are local to their context (RTV-13): a context the layout does not change keeps the binding's own slot. | `KnownRegressionTests.ContextSpecificRebindSlot_*`, `KnownRegressionTests.ARebindSlotOverriddenInOneContextOnly_*`, `KnownRegressionTests.AChildsOverrideForAnotherContext_*` |
| RTV-2 | **Action modifiers see the value's own nature**: an action's own modifiers treat the combined value as the bindings that gave it are (motion stays motion while an idle alternate binding has events); mixed contributing natures count as held state; with no binding giving a value, every binding evaluated decides. This holds for every modifier that reads the nature: acceleration, scale by delta time and integrate (the first two are tested). Injected values do not count towards the nature. | `KnownRegressionTests.ActionAcceleration_*`, `KnownRegressionTests.ActionScaleByDeltaTime_*` |
| RTV-3 | **Macro-step modifiers keep tick timing**: modifiers wired into a macro step sample once per tick (sample windows) and measure delta inputs over the tick, as a binding's modifiers do; stepped outside a tick, every call is a sample. | `KnownRegressionTests.MacroSmoothing_*`, `KnownRegressionTests.MacroAcceleration_*` |
| RTV-4 | **Traces**: a trace (ordered intake with arrival times, ticks and deltas, context, layout and profile changes, injections, virtual controls, cleared input, disconnects and modelled callbacks) plays into the runtime from fresh state through the host's routing and records every evaluation step: each action's value, phase, input edges and cut reason, and the dispatched events in order with end reasons and bindings. Traces and logs round-trip through JSON. | `TraceHarnessTests.Traces_*`, `TraceHarnessTests.TwoUsers_*` |
| RTV-5 | **Comparison and golden traces**: two logs are compared step by step (the same steps, exact phases, edges, reasons and events; values within a tolerance) and the first divergent step is reported with both steps, the saved files and a replay command. Golden traces pin intra-tick press and release, a same-step chord, a layout change under a held key and a callback that opens a context mid-tick, each with its contract asserted apart. | `TraceHarnessTests.GoldenTrace_*`, `TraceHarnessTests.Comparer_*`, `TraceHarnessTests.IntraTick*`, `.SameStepChord_*`, `.LayoutChange_*`, `.CallbackOpeningAMenu_*` |
| RTV-6 | **Seeded property traces**: generated traces (several users, varying cadence with zero-length and long ticks, equal timestamps, bursts past the step limit, context, layout and profile changes, injections, cleared input, disconnects) keep legal phase transitions with matching events, leave nothing down once everything is let go, replay identically (twice and after JSON) and keep users isolated; a failure is shrunk to a small trace and saved for pinning in `Harness/Regressions`. | `PropertyTraceTests.*` |
| RTV-7 | **Latency in ticks**: through Godot's input path and real frames, an event admitted before a frame is readable in that frame's process and physics callbacks (also when the game ticks manually before reading); one arriving after the autoload ticked is readable in the next frame; past the step limit the rest waits one frame, never lost. Inside a long frame, edges at equal times and at known offsets are separate steps in order with the time between them (without event timing, all at the frame's start); a step's events are dispatched before the next step applies its change. Wall-clock costs are an opt-in benchmark. | `LatencyTests.*` |
| RTV-8 | **Taken away is not let go, with other bindings left**: a binding hidden (consumed, blocked, paused) while it gave the action input (its value after its modifiers was not zero) cuts the action off with that reason, also when another of its bindings is still read but gives nothing; no Released edge. While another binding still gives input, the action goes on with no event and no cut. Structured actions: RTV-12. | `KnownRegressionTests.RTV8_*`, golden `callback_opens_a_menu` |
| RTV-9 | **An end names its input**: when nothing gives the action a value any more, its events name the binding the input last came from while that binding is still bound (API-4). | `KnownRegressionTests.RTV9_*` |
| RTV-10 | **Layout changes end as LayoutChanged**: a held binding that a layout switch changes ends as `LayoutChanged`; one a rebind or an edit changes ends as `BindingChanged`. When both happen before the same recompile, the layout's reason wins. | `KnownRegressionTests.RTV10_*`, golden `layout_change_while_held` |
| RTV-11 | **Prompts read the effective binding**: a prompt carries the controllers the player's layout limits its binding to in the prompt's context (`ActionPrompt.Controllers`), and its glyph strip and icon are drawn for them (an XR mapping limited to the Valve Index draws the Index set, and its own glyph for the Index family wins). One resolver serves the runtime, slots, conflicts and prompts (api-proposal §2.7). | `KnownRegressionTests.RTV11_*` |
| RTV-12 | **Taken away is not let go, for structured values**: judged by ownership, not by a non-zero value. Hiding a binding that does not own the action changes nothing. Hiding the owner with no other candidate ends the activation as cut off (`Blocked`, or `Paused`), naming the owner, never as a release; a contact taken away gives its final sample as `Canceled`, its value as it was given. With another candidate, a pose, ray, skeleton or custom value hands over without a break (as when the owner's device is lost); a contact or a pen stroke ends, and the other starts an activation of its own from the next step, so a stroke never goes on with another finger or pen. An explicit owner never hands over. An option follows its selection policy (a latched one keeps its option, a held one goes back to the default) without a Released edge. When nothing gives the action a value, its events name the binding it last came from while that one is still bound (as RTV-9). | `StructuredCutTests.*` |
| RTV-13 | **Layout overrides belong to their context**: a layout override is addressed by a context and a binding id. Resolving, editing (`Set…`, `GetOverride`) and resetting read, make and remove the override of the address given, never one of another context that holds the same binding resource. Each field comes from the profile (a rebind for the effective rebind id, source only), else the selected layout, else its parents (same address, nearest first), else the base binding. A lookup with no context resolves the base binding; a player given none uses the first of its known contexts that holds the binding. A rebind id is the deliberate way to share. | `ContextLocalOverrideTests.*`, `KnownRegressionTests.ARebindSlotOverriddenInOneContextOnly_*` |

## 4. Architecture (current runtime)

The target runtime is in [architecture.md](architecture.md).

```
Godot events ──► on-screen controls (VirtualJoystick, VirtualButton, TouchZone: take their touches,
   │              write virtual controls)
   ▼
                 EnhancedInput (autoload node)
                   │ routes joypad events to the joypad's owner (joining on a button press if
                   │ enabled), other events to the players that accept that kind of device
                   ▼
                 InputPlayer ── rebind capture (takes the next press, if running)
                   │         ── last used device (for prompts)
                   │         ── RawInputState (per source: current value, queued on/off changes,
                   │                           motion and touch-drag accumulators, virtual controls)
                   │         ── InputProfile (rebind id → replacement source; JSON on disk)
                   │ Tick(delta):
                   │   1. order active contexts (priority, then most recent)
                   │   2. read each binding's sources; zero them if consumed/blocked/ignored
                   │   3. per action, lazily: binding modifiers → binding triggers →
                   │      combine bindings → action modifiers → action triggers → phase
                   │   4. phase change → events, timings
                   │   5. dispatch callbacks and signals; clear per-tick raw data
                   ▼
                 ActionState (per action per player): value, phase, events, timings
                   │
                   ▼
                 read by gameplay (polling, callbacks, signals), prompts (GetPrompts) and the
                 debug dump / overlay
```

Key decisions:

* **Tick-driven.** Events only update the raw state. All evaluation happens in the tick, so
  time-based triggers work while nothing new arrives.
* **Resources are definitions only.** `EnhancedInputAction`, `EnhancedInputMappingContext`, `ActionBinding`,
  `InputSource`, modifiers and triggers hold settings. Per-player memory (raw values, trigger
  timers, smoothing buffers, action states) lives in the player, keyed by resource identity.
  Modifiers and triggers receive a small memory object they may use.
* **Consumption is decided before evaluation.** Which sources are consumed depends only on the
  active contexts, never on this tick's trigger results. That lets actions be evaluated lazily
  in any order, which is what chords and macros need (they ask for another action's
  phase this tick; a dependency cycle falls back to last tick's phase).
* **Value shape.** Sources yield a `Vector3`. It is shaped to the action's kind before binding
  modifiers run. A digital action keeps the source strength in X, so trigger thresholds work
  with analog triggers.
* **Rebinding never edits resources.** A binding's source is resolved through the player's
  profile every tick (`GetEffectiveSource`), so defaults stay intact, profiles are per player, and
  consumption and prompts follow rebinds automatically.
* **Few exceptions to "never handled".** The autoload never marks events handled except a press
  taken by a rebind capture; on-screen controls mark the touches they use. Everything else reaches
  the GUI and other nodes.
* **Godot conventions.** Up is −Y for 2D input (as `Input.GetVector` does); `WorldAxesModifier`
  maps X/Y onto X/Z, so "up on the stick" becomes −Z, Godot's forward.

## 5. Public API sketch (current API)

Input is read through `InputUser` handles made with input routes; the full design is in [api-proposal.md](api-proposal.md).

For explicit timing in a C# test, feed the standalone player's event queue and call `Tick(1.0 / 60.0)`. The matching gameplay scripts below activate a resource, use the raw Look vector, and subscribe to Jump's trigger signal.

# [C#](#tab/csharp)

```csharp
// setup
var user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));
var gameplay = user.PushContext(gameplayContext, priority: 0);
var menu = user.PushContext(menuContext, priority: 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });

// subscribe
var subscription = user.On(jump, ActionEvents.Triggered, e => Jump());
user.On(move, ActionEvents.Triggered | ActionEvents.Completed, e => _move = e.Value.AsVector2());

// poll
Vector2 look = user.Read<Vector2>(look);
if (user.WasTriggered(jump)) Jump();

// tests
var host = new EnhancedInput { TickMode = TickMode.Manual };
var bot = host.CreateUser(InputRoute.Manual());
bot.Feed(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = true });
host.Tick(1.0 / 60.0);
```

---

## 6. Staged plan

All eight stages are done. The plugin is still pre-1.0: the API and runtime change as [architecture.md](architecture.md) §11 describes, without compatibility shims.

| Stage | Content | Done when |
|---|---|---|
| **1 — Core** | Actions and typed values; sources incl. physical keys, InputMap actions and `InputEventAction`; contexts with priority, consumption and blocking; all modifiers in §3.4; all triggers in §3.5 with roles; tick-driven phase state machine with events and timings; C# callbacks, polling and signals; GUI-safe event intake; demo scene; docs. | Every stage-1 test in §3 passes; docs written. |
| **2 — Rebinding** | Rebindable bindings and slots, per-player profiles, conflict policies, capture-a-press rebinding, half-axis joypad sources, JSON save/load; a rebinding menu in the demo. | MAP-* tests pass. |
| **3 — Players and touch** | Multiple players with device filters and joypad assignment; screen touch/drag sources; on-screen stick and buttons writing virtual controls. | PLR-1, GD-4 tests pass. |
| **4 — Prompts and debug** | Prompt names, joypad styles, last used device, action prompts, icon sets; debug text dump and overlay. | PRM-* and DBG-* tests pass. |
| **5 — Extended** | More sources and composites, text paths, value natures; device registry, profiles, backends, XR, haptics; more triggers and modifiers; input modes, player settings, accessibility; composite-part rebinding, capture options, named profiles; gestures, safe area, touch layouts; recording and replay; compiled bindings and allocation-free ticks; validation and the editor dock; CI on three platforms and a hardware checklist. | SRC-*, DEV-*, TRG-1, MOD-1, MDE-*, MAP-8…10, GST-*, REC-1, PRF-*, EDT-1 tests pass. |
| **6 — Rotations, devices, correctness** | Four-component, quaternion and Euler values and rotation modifiers; ordered evaluation of every change within a frame; cut-off input with end reasons; stuck-input release; Auto ticking; isolation fixes; haptic effects and force feedback; controller families; device identity, reconnection, switching and fallback; XR hands, face and eyes; desktop eye trackers and dwell; editing in the editor dock. | VAL-*, CUT-*, ISO-1, MDE-3, HAP-1, FFB-1, FAM-1, DEV-5…8, XR-1, EYE-1, EDT-2 tests pass. |
| **7 — Stabilization** | Event-accurate time and once-per-frame steady events; cut-offs everywhere; recording alignment; tracked values; haptics ownership and trigger kinds; backend device identity; worst-case benchmark. | EVT-*, CUT-3, REC-2, TRK-1, HAP-2, DEV-9, BKD-1, PRF-3 tests pass. |
| **Tools — calibration and diagnostics** | Opt-in pipeline profiler with timeline view and live profiling from the editor's Debugger panel; calibration sessions and wizard; hardware diagnostics; device inspector; output testing; recording inspection and controlled replay; diagnostics report. | TOOL-* tests pass. |
| **Structured values** | Integer, Enum, Pose2D, Pose3D, Ray3D, TouchContact, PenSample, Skeleton and Custom with flags apart from numbers, coherent samples, ownership policies (by default owners hold until the final sample), release velocity, partial poses, strict typed conversions, field-targeted modifiers and triggers, enum options by id, recording format 3, grouped value-kind picker; numeric performance unchanged. | STV-* tests pass. |
| **8 — API and review four** | Analog turning points, queued tracking changes, persistent outputs on transfer, implicit device recipients, backend id uniqueness; shortcuts, stable ids, input configurations, provenance, evaluation policies, scopes, device layouts. | ANA-1, TRK-2, HAP-3, DEV-10, BKD-2, API-* tests pass. |
| **Code audit** | Consumption through macro steps and controller limits; event loops in layouts; injections during a tick; current-step action reads; action memories by resource; scheduling by what actions read; macros of actions, spring, thresholds, Changed, macro trigger steps, adaptive smoothing, sensor calibration; resources holding themselves; layouts validated as resolved; separate ids for shared rebind slots; shared trigger reduction, modifier loop and action finalization; an indexed validator. Then the API: input edges, omitted priorities, player removal, all-or-nothing authoring, fluent edits reaching players, reads that never write, script readers, value shapes and typed generated readers. | AUD-* tests pass. |
| **Analog input and gestures** | Rates at input events, radial curves in 4D, where a tap lands, release speed by time, dwelling at the origin, press and release thresholds, exclusive single and double taps, rise and return rates, one flick recognizer with directions. | GES-* tests pass. |
| **Binding layouts** | Alternate layouts as sparse per-property overrides of bindings and actions with inheritance, added and disabled bindings, switching that keeps unchanged state, the player's choice in their profile, validation; edited in Actions & Layouts, Mappings and Graph. | LAY-* tests pass. |
