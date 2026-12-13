# Risk matrix and ranked coverage gaps (Phase 2, deliverable 3)

This page rates the test evidence for each invariant in [Contracts.md](Contracts.md), then ranks the gaps by
severity. Each gap is mapped to the owner's scenarios (01–49, in the brief) and to the mutation targets.

## How to read it

**Strength:**

| Rating | Meaning |
|---|---|
| none | No test checks it. |
| weak | A test touches it, but the assertion would pass for many wrong implementations: one sampled action, loose tolerance, `NotBeNull`, or a count only. |
| final | It checks only the state after the scenario, not each step or the event sequence. |
| strong | It checks the event sequence or the per-step state, against values worked out independently, including a negative case. |

**Path:** how the test reaches the runtime ([SuiteAudit.md](SuiteAudit.md) §2).

| Code | Path |
|---|---|
| SA | A standalone internal `InputPlayer` (`Rig`). It skips routing, the host, publication and the GDScript layer. |
| HM | A host with a manual user (`UserRig`, `Hosted.Runtime`). The public API is used, but input is fed directly. |
| HB | A host with backend intake. |
| GI | Real Godot input (`Input.ParseInputEvent`) and engine frames. |
| TR | The trace harness: a host out of the tree, with direct intake. |
| GD | The GDScript surface. |

**How the ratings were made:**
- **Verified** ratings come from reading the test body. I read about 100 test bodies.
- All other ratings are **inferred**, from test names, design.md's test column, and the per-file counts my audit
  script produced (rig, host, backend, real frames, multi-user, multi-device, timestamps, non-60 fps).
- Neither the suite nor any mutant was run for this page. A rating says how strong the evidence looks, not that it
  kills a mutant.

The per-file path counts below come from the audit script, across 2,607 test methods:

| File | Tests | SA | HM | Host | HB | GI | 2+ users | 2+ devices | Timestamps | Not 60 fps |
|---|---|---|---|---|---|---|---|---|---|---|
| Pipeline/ContextTests | 28 | 26 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Pipeline/ConsumptionWhileActuatedTests | 26 | 24 | 1 | 2 | 0 | 2 | 1 | 1 | 0 | 1 |
| Pipeline/TwoInputsOneActionTests | 2 | 0 | 0 | 2 | 0 | 1 | 0 | 1 | 0 | 0 |
| Pipeline/MixedDeviceActionsTests | 1 | 0 | 0 | 1 | 0 | 1 | 0 | 0 | 0 | 0 |
| Pipeline/TimingContractTests | 12 | 6 | 5 | 5 | 0 | 3 | 1 | 0 | 2 | 8 |
| Pipeline/SupportedWorkloadTests | 4 | 1 | 0 | 2 | 1 | 0 | 0 | 1 | 0 | 3 |
| Pipeline/LatencyTests | 7 | 2 | 1 | 1 | 0 | 5 | 0 | 0 | 1 | 2 |
| Pipeline/RobustnessTests | 22 | 18 | 2 | 2 | 0 | 2 | 0 | 3 | 0 | 1 |
| Pipeline/EventTests | 12 | 12 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Pipeline/ContextCoverageTests | 25 | 24 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |
| Pipeline/StructuredCutTests | 12 | 12 | 0 | 0 | 6 | 1 | 0 | 0 | 0 | 0 |
| Rebinding/RebindTests | 21 | 20 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Users/InjectionOwnershipTests | 42 | 0 | 13 | 15 | 0 | 0 | 0 | 0 | 0 | 2 |
| Users/InputUserLifecycleTests | 16 | 0 | 3 | 10 | 0 | 0 | 3 | 0 | 0 | 0 |
| Users/UserRoutingCoverageTests | 19 | 0 | 1 | 15 | 0 | 0 | 9 | 0 | 0 | 0 |
| Users/InputRouteDeviceTests | 17 | 0 | 2 | 17 | 1 | 5 | 3 | 5 | 0 | 0 |
| Users/HapticHandleLifetimeTests | 9 | 0 | 0 | 1 | 1 | 0 | 0 | 0 | 0 | 3 |
| Core/CustomStageSafetyTests | 17 | 0 | 12 | 17 | 0 | 0 | 5 | 0 | 0 | 0 |
| Pipeline/ReplayGuaranteeTests | 10 | 0 | 0 | 3 | 1 | 1 | 2 | 0 | 0 | 1 |
| Api/Gdscript{,User,Host}ParityTests | 29 | 0 | 2 | 21 | 0 | 3 | 5 | 6 | 0 | 2 |

## Matrix

### Action independence and concurrency

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-IND-1 | design.md AUD-8 names "the whole suite". `PerformanceTests.Macros_BesideAnEventBurst` is opt-in. No test asserts that an untouched action gets *no* event while others change. | weak (inferred) | SA |
| INV-IND-2 | `ApiBoundaryTests.LettingGoOfOneOfTwoHeldKeys_*` (one action). `ConsumptionWhileActuatedTests` (pairs). `LiveEditTests` checks the edit half. No test holds N independent actions and asserts that each one's phase, value, elapsed time and provenance are untouched by another's release. | weak | SA |
| INV-IND-3 | `SupportedWorkloadTests.cs:45-86` drives 10,000 actions but asserts 1–2 of them (verified). No test has more than a few actions active at once. A "limit active actions to 32" mutant would very likely survive (inferred). | none | SA, HM |
| INV-IND-4 | `ApiTests` and the identity tests (not re-read). No metamorphic rename. | weak (inferred) | SA |
| INV-IND-5 | `CustomStageSafetyTests.cs:129-185` (one resource on two users). 2+ users appear in only 114 tests suite-wide. | weak | HM |
| INV-IND-6 | none (no "add N unused actions" comparison) | none | — |
| INV-CON-1 | `StateMachineTests` (one transition each), `EventTests`, golden `same_step_chord`. All are one or two actions. | final/strong for 1–2 actions; none at scale | SA, TR |
| INV-CON-2 | `ReviewThreeTests.AHeldAction_FiresOncePerFrame_*`, `EventTests.Poll_ReflectsLastTick` | strong (inferred) | SA |
| INV-CON-3 | `ApiBoundaryTests.AFrameView_*`, `RawInputTests.TapWithinOneTick_*` | strong (inferred) | SA |
| INV-CON-4 | `CorrectnessTests.ChordPressedInOrder_*`, golden `same_step_chord` (no independent proof: SuiteAudit §3.8) | strong for chord, golden unproven | SA, TR |
| INV-CON-5 | none (AMB-7) | none | — |

### Multiple sources

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-MSRC-1 | `PipelineTests.Accumulation_Strongest_PicksLargestPerAxis`, `…_Sum_OppositeKeysCancel` | strong for 2 bindings (inferred) | SA |
| INV-MSRC-2 | `ApiBoundaryTests.LettingGoOfOneOfTwoHeldKeys_*`, `KnownRegressionTests.RTV8_*`, `TwoInputsOneActionTests` (2 tests) | strong for 2 keys. None for keyboard + pad + mouse + virtual (owner 02) | SA, GI |
| INV-MSRC-3 | `MixedDeviceActionsTests.cs:14-50` (1 test, verified), `TwoInputsOneActionTests`, `StressTests.ReassigningAJoypadMidHold_*` | weak: one device pair, one action | Host, GI |
| INV-MSRC-4 | `RobustnessTests.TwoPads_NeverCombineIntoADiagonal` | strong (inferred) | SA |
| INV-MSRC-5 | `EvaluateMutationTests.ASecondKeyOnAHeldAction_*` pins the tie (UNDOC, AMB-18) | strong but pins undocumented | SA |
| INV-MSRC-6 | `DeviceRuntimeTests.Switching_*`, `ModeTests` | weak for takeover with accumulation (inferred). Owner 09 has no direct test. | Host, SA |
| INV-MSRC-7 | none without schemes. `ModeTests` and `ControlSchemeSuspectedBugTests` cover the switching side. | none | — |
| INV-MSRC-8 | `CompoundLayoutTests`, `ProcessingTests` (`Opposing`, `LastWins`, `FirstWins`) | final for short orders (inferred). Owner 05's five-step order is not found. | SA |

### Ordering and conservation

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-ORD-1 | `RawInputTests.TapWithinOneTick_*`, `RobustnessTests.TwoPressesBetweenTicks_*`, `CorrectnessTests.ChangesWithinAFrame_*` | strong (inferred) | SA |
| INV-ORD-2 | `ReviewThreeTests.AnActionMacro_SeesItsStepsInOrder_*`, `WorkloadLimitsTests.AnOverflowingChannel_KeepsEventsOnOtherChannelsInOrder` | strong (inferred) | SA |
| INV-ORD-3 | `TimingContractTests` row "Backend samples out of order" (not re-read). Event times are set in 21 tests suite-wide. | weak | HB? |
| INV-ORD-4 | none (owner 07) | none | — |
| INV-ORD-5 | `LatencyTests.*` (RTV-7) | strong (inferred) | GI |
| INV-ORD-6 | `TraceProperties.NothingStuck` and `LegalTransitions` on the "standard" scenario only. The generator never emits `OnEvent`, `MouseButton`, `TransferDevice` or `SelectBinding` (verified, `TraceProperties.cs:131-235`). | weak | TR |
| INV-ORD-7 | `TraceProperties.LegalTransitions` (verified), `StateMachineTests` | strong on traces that exist, but one scenario | TR, SA |
| INV-ORD-8 | `WorkloadLimitsTests.AStreamFasterThanTheTickRate_FallsBehindByABoundedAmount`, `LatencyTests`, `RuntimeLifecycleTests`. The step count is asserted through `LastTickSteps` in 7 places (SuiteAudit §3.2). | final/implementation-detail | SA |
| INV-ORD-9 | `WorkloadLimitsTests.AFloodOfChanges_*`, `InterleavedFloods_*`, `CutOffs_StayWithinTheQueueLimit` | strong (inferred) | SA |
| INV-ORD-10 | `RawInputTests.EchoEvents_AreIgnored`. No 60 s soak (owner 11). | weak (one echo) | SA |
| INV-ORD-11 | `GodotIntegrationTests` (`PhysicsFrame.WasPressed`, `:261`) | weak (one frame) | SA |
| INV-ORD-12 | `InputMapTests.InputEventAction_QuickPressAndRelease_IsSeenOnce` pins the split (AMB-12) | pins undecided | SA |

### Contexts

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-CTX-1 | `ContextTests.AddRemove_*`, `ContextTests.ReAdd_UpdatesPriority` (`:32-43`, verified, Rig; AMB-1). The context mutants were 100% killed after new tests (mutation-FINDINGS). | strong on SA. The public `PushContext` share-and-keep path is weak. | SA |
| INV-CTX-2 | `InputUserContextTests` (14 of 15 on a host), `SetContextPriority` in 2 files | weak (inferred) | HM |
| INV-CTX-3, -4, -5, -6 | `ConsumptionWhileActuatedTests` (26), `ReviewSixTests.AMappingForOneMake_*` | strong (inferred) | SA |
| INV-CTX-7 | `ReviewThreeTests.AKeyHeldThroughAMenu_*`, `ContextTests.RemovingContext_CancelsTriggeredAction_WithItsReason`, E05 killed | strong | SA |
| INV-CTX-8 | `ContextTests.BlockingContext_SilencesLowerContexts`, E03 killed | strong | SA |
| INV-CTX-9 | `ContextTests.IgnoreHeldUntilRelease`, `ReviewSixTests.AMacroStep_*` | strong (inferred) | SA |
| INV-CTX-10 | `RobustnessTests.Blocking_*`, `EvaluateMutationTests.ACutOff_NeverFiresTheActionsOwnReleaseTriggers` | strong for built-ins | SA |
| INV-CTX-11 | `ContextCoverageTests.cs:307-360` (verified, callback changes), golden `callback_opens_a_menu` | strong for one change | SA, TR |
| INV-CTX-12 | `InputUserContextTests`, `ApiCleanupCoverageTests` | final (inferred) | HM |
| INV-CTX-13 | `ConsumptionWhileActuatedTests` | strong (inferred) | SA |
| INV-CTX-14 | none (owner 13, 21) | none | — |

### Ownership, isolation and time

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-OWN-1 | `PipelineTests.ActionLevelTriggers_GateBindingPhase`, `RobustnessTests.UnsatisfiedChord_AddsNoValue`, E08 killed | strong | SA |
| INV-OWN-2 | `RotationAndTickTests.Quaternion_*`, `EvaluateMutationTests.TwoRotationBindings_*` | strong (pins undocumented order) | SA |
| INV-OWN-3 | `StructuredCutTests` (12) | strong (inferred) | SA |
| INV-OWN-4 | `EventCoverageTests`, `InputUserReadTests` (`BindingAddress`) | weak (inferred) | HM |
| INV-OWN-5, -6 | `InjectionOwnershipTests` (42) | strong (inferred) | HM |
| INV-ISO-1 | `InputUserLifecycleTests.AManualUser_GetsOnlyWhatItIsFed`, `InputRouteTests` | final | HM |
| INV-ISO-2 | `CustomStageSafetyTests.cs:129-185` (custom stages, 2 users). Built-in stateful stages (smoothing, integrate, hold or tap memory) on 2+ users with interleaved input are not found. | weak for built-ins | HM |
| INV-ISO-3 | `InputRouteTests.AnExclusiveClaim_*`, `TransferDevice_*` | strong (inferred) | Host |
| INV-ISO-4 | `TouchCoverageTests`, split-screen tests (not re-read) | unknown, not checked | — |
| INV-ISO-5 | `CustomStageSafetyTests`, `ExtensionFaultClassificationTests` (6, no host) | final (inferred) | HM |
| INV-ISO-6 | none (grep found no test. The suite runs with `ThrowInternalFaults`, `StrictFaults.cs`) | none | — |
| INV-ISO-7 | `ReviewThreeTests.GivingAPadAway_*`, `ReviewFourTests.RemovingAPlayer_*`. The haptics mutants were not run. | final (inferred) | HB |
| INV-ISO-8 | `InputRouteDeviceTests.InputMapPolling_*` | strong (inferred) | Host |
| INV-ISO-9 | `PropertyTraceTests` `Isolated` (verified). Keys and mouse go to user 0 only, and device = user index. | weak | TR |
| INV-ISO-10 | `ReplayGuaranteeTests.UsersJoiningAndLeaving_*` | final (inferred) | Host |
| INV-TIME-1 | `TimingContractTests` (8 of 12 not at 60 fps), `DogfoodRegressionTests.cs:15` | strong for the row it covers | HM, GI |
| INV-TIME-2, -3 | `ReviewThreeTests.ALongPressWithinOneSlowFrame_*`, `LatencyTests.EdgesInsideALongFrame_*` | strong for one slow frame | SA, GI |
| INV-TIME-4 | 2,503 of 2,611 `Tick` calls are at 60 fps. There are 0 at 120 or 144 fps (one file uses `/ 120` or `/ 144`: `ReplayGuaranteeTests`). `StressTests.cs:93-106` tolerates dt drift (verified). There is no same-trace-at-many-cadences comparison. | weak | SA |
| INV-TIME-5, -6 | `StressTests.ZeroAndNegativeDeltas_*`, `TimingContractTests` | strong (inferred) | SA, HM |
| INV-TIME-7 | `PipelineTests.Paused_OnlyPauseActionsRun`, E04 killed. Not combined with tap, pulse, sequence or hold (owner 37). | final for single features | SA |
| INV-TIME-8 | `PipelineTests.Hold_CompletesWithoutFurtherEvents` | strong | SA |
| INV-TIME-9 | Threshold tests sit at round multiples of 1/60. `TimeEpsilon` is referenced by no test. No test is at 1 ms either side. | weak | SA |
| INV-TIME-10 | scale settings tests (not re-read) | unknown | — |
| INV-TIME-11 | `RobustnessTests.FocusLoss_*` (`_Notification(FocusOut)`), `OutputCleanupContractTests`. Focus loss between taps of a double tap (owner 35): 0 tests. | final | SA, Host |
| INV-TIME-12 | `ReplayGuaranteeTests` | strong (inferred) | Host |
| INV-TIME-13 | `StateMachineTests.Timing_ElapsedAndTriggeredSeconds`, `PhaseMachineMutationTests` | strong | SA |
| INV-TIME-14 | none | none | — |

### Callbacks, resources, devices, injection, publication, GDScript, recovery, scale

| ID | Evidence now | Strength | Path |
|---|---|---|---|
| INV-CB-1 | `EventTests.Callbacks_SeeConsistentState` | strong (inferred) | SA |
| INV-CB-2 | `EventTests.Bind_ReceivesEachRequestedEvent_InOrder` (P02 and P05 killed by it) | strong per action. None across actions (AMB-7). | SA |
| INV-CB-3 | `ContextCoverageTests.cs:307-360`, `ReviewThreeTests.AKeyHeldThroughAMenu_*` | strong | SA |
| INV-CB-4 | `ReviewSixTests.AnInjectionFromAnEventCallback_*`, `AFireActionEvent_*` | strong (inferred) | SA |
| INV-CB-5 | `StressTests.Tick_*` (`ReentrantTicksIgnored`) | strong (inferred) | SA |
| INV-CB-6 | `ExtensionFaultClassificationTests`, `CustomStageSafetyTests` | final (inferred) | HM |
| INV-CB-7 | `ReviewSixTests.ALayoutWhoseEventsFireTheirOwnAction_*`, `RobustnessTests.AHoldThatFiresItselfWhenCanceled_*` | strong for 1-cycles. A→B→C→A (owner 39) not found. | SA |
| INV-CB-8 | `UserRoutingCoverageTests` (not re-read) | unknown | HM |
| INV-CB-9 | `ReviewSixTests.AModifierReadingAnotherAction_SeesItAsOfThisStep_WhicheverIsListedFirst` | strong (one ordering pair) | SA |
| INV-CB-10 | `LiveEditTests` (3) | weak (3 tests) | SA |
| INV-CB-11 | `InputUserLifecycleTests.cs:170-215` (verified) | strong, but pins undocumented timing | HM |
| INV-CB-12 | `CustomStageSafetyTests` pins "works" (AMB-15) | pins undecided | HM |
| INV-RES-1, -2 | `LiveEditTests` (3: `ThePage_*` page-vs-code check plus held-edit tests) | weak | SA |
| INV-RES-3 | `RebindTests.RebindWhileHeld_CancelsAction_WithoutARelease` (E01 killed), `KnownRegressionTests.RTV10_*`, golden `layout_change_while_held` | strong for one rebind on SA | SA, TR |
| INV-RES-4 | `ReviewSixTests.ReplacingAnActionsModifier_*` (AUD-7) | strong (inferred) | SA |
| INV-RES-5 | `ApiBoundaryTests.AFormerRebindId_*`, `PublicApiTests` | weak (inferred) | SA |
| INV-RES-6 | `Spikes/HandleLifetimeSpikeTests`, `HapticHandleLifetimeTests` (`GC.Collect`) | final | Host |
| INV-RES-7 | `StressTests.Bindings_*`, `ArchitectureBaselineTests` | strong (inferred, allocation counter) | SA |
| INV-RES-8 | `WorkloadLimitsTests.ARecording_*`, `ExtensionReadsAndFrameCountTests` (`EventLogTruncated`) | strong (inferred) | SA, HM |
| INV-RES-9 | none | none | — |
| INV-RES-10 | `CustomStageSafetyTests` pins the asymmetry (AMB-14) | pins undecided | HM |
| INV-DEV-1, -2, -4, -5 | `ReconnectTests` (9), `DeviceRuntimeTests` (8), `ReconnectQuestionTests`, `InputRouteDeviceTests`. The devices mutation lane was not run (22 mutants). | strong by name, unproven by mutation | Host, HB |
| INV-DEV-3 | `InputRouteDeviceTests.APadGoingAndComingBack_*`, `TwoInputsOneActionTests`. Every button and axis held at once (owner 30): not found. | final | Host, GI |
| INV-DEV-6 | `StressTests.ReassigningAJoypadMidHold_*`, `CorrectnessTests.ReleaseTrigger_DoesNotFire_WhenThePadDisconnects_OrIsReassigned` | strong for one held button | SA, Host |
| INV-DEV-7 | `DeviceRuntimeTests.LosingTheCurrentPad_*` | strong (inferred) | Host |
| INV-DEV-8 | `HapticHandleLifetimeTests.ADisconnect_*` (2), `ReviewThreeTests.GivingAPadAway_*`. The haptics lane was not run (23 mutants). | final | HB |
| INV-DEV-9 | `ReviewThreeTests.TwoBackends_*`, `ReviewFourTests.ThreeBackendsInOneNamespace_*`, `BackendContractTests` (19) | strong (inferred) | HB |
| INV-DEV-10 | `RotationAndTickTests.StuckInput_*` | strong (inferred) | SA |
| INV-DEV-11 | `HostileInputTests` (4), NaN tests | final | various |
| INV-DEV-12 | none (owner 46) | none | — |
| INV-INJ-1, -2 | `EventTests.Inject_*`, `ReviewThreeTests.InjectedInput_*`, E23 killed | strong | SA |
| INV-INJ-3 | `InjectionOwnershipTests` | strong (inferred) | HM |
| INV-INJ-4 | `InjectionOwnershipTests`, `GdscriptUserParityTests` | strong (inferred) | HM, GD |
| INV-INJ-5 | `ReplayGuaranteeTests` (10). Owner 43, a replay while physical devices are active: partly covered (inferred). | final | Host |
| INV-INJ-6 | `ReplayTests` (2), `ReplayGuaranteeTests`. The recording lane was not run (20 mutants). Suspected bugs remain on scheme switches and injection replay (surfaces-FINDINGS). | final | Host |
| INV-INJ-7, -8 | `ReviewThreeTests.CutOffsAndArrivalMoments_*`, `AReplayThatEndsWithAKeyDown_*` | strong (inferred) | SA |
| INV-INJ-9 | `SurfacesSuspectedBugTests.AnInjectionIntoAnActionInNoContext_Replays` (suspected bug, status not re-run) | — | Host |
| INV-PUB-1 | `TimingContractTests.cs:157-195` drives physics through `_PhysicsProcess` on the internal runtime and checks callbacks only (verified). `DogfoodRegressionTests`. | weak | HM |
| INV-PUB-2 | `GodotIntegrationTests.cs:261` (on a Rig), `ApiBoundaryTests.AFrameView_*`. A frame with two physics steps or none, read on a host's `PhysicsFrame`: not found. | weak | SA |
| INV-PUB-3 | `InputUserReadTests` (`PhysicsFrame`, `:356`), `FrameCaptureMembershipTests` | final (inferred) | Host |
| INV-PUB-4 | `LatencyTests.ManualTicking_BeforeReading_SeesTheEventInTheSameFrame` (5 of 7 tests on real frames) | strong | GI |
| INV-PUB-5 | `ExtensionReadsAndFrameCountTests` | strong (inferred) | HM |
| INV-PUB-6 | `UserFeatureCoverageTests.ASnapsh*` (P08) | final | HM |
| INV-PUB-7 | buffered-trigger tests (not re-read) | unknown | — |
| INV-PUB-8 | `PublishFrames` appears in 20 files | final (inferred) | Host |
| INV-GD-1 | `GdscriptParityTests.cs:216-276` (verified), `GdscriptUserParityTests` (10), `GdscriptHostParityTests` (15). These are per-call comparisons, not a whole-scenario differential. | weak to final | GD |
| INV-GD-2 | `GdscriptConstantsTests`, `GdscriptSuspectedBugTests` | final | GD |
| INV-GD-3 | `GdscriptValidationTests` | final (inferred) | GD |
| INV-GD-4 | none (AMB-17) | none | — |
| INV-GD-5 | not found | none | — |
| INV-REC-1 | `WorkloadLimitsTests.AFloodOfChanges_*_EndsInTheLastState`, `TraceProperties.NothingStuck` | strong for floods | SA, TR |
| INV-REC-2 | `CutOffNotReleaseTests` (4), `CorrectnessTests.ReleaseTrigger_*`, `EvaluateMutationTests.ACutOff_*`. E04 and E24 (reason swaps) were killed. | strong | SA, Host, GI |
| INV-REC-3 | `ExtensionFaultClassificationTests`, `CustomStageSafetyTests`, `OutputCleanupContractTests` | final (inferred) | HM |
| INV-REC-4 | `InputUserLifecycleTests` (16) | strong (inferred) | HM |
| INV-REC-5 | `InputUserLifecycleTests.cs:60-83` checks the stale handle's id only (verified). `UserRoutingCoverageTests.cs:62-84` pins LIFO slots (verified). No test drives or reads through a stale handle after its slot was reused. | weak | HM |
| INV-REC-6 | `BackendContractTests` (`MaxPendingPosts`), `WorkloadLimitsTests` | final (inferred) | HB |
| INV-REC-7 | `RuntimeLifecycleTests.AWindowLeavingTheTree_*` (P01 and P10 killed by it) | strong | Host |
| INV-REC-8 | `ProfileTests` (8), `HostileInputTests` (4). Not loaded mid-game under held input (owner 45). | final | SA |
| INV-REC-9 | `ReviewFourTests.ResistanceAndForces_*`, `OutputCleanupContractTests` (one theory over six endings) | final (inferred) | HB |
| INV-REC-10 | `SurfacesSuspectedBugTests.FreeingTheHost_*`, `RuntimeOutputTeardownTests` | final | Host |
| INV-SCALE-1, -2 | `SupportedWorkloadTests` (4, verified: asserts 1–2 actions) | weak | SA, HM, HB |
| INV-SCALE-3 | `WorkloadLimitsTests.ThePage_StatesEveryLimit_WithTheValueTheCodeUses` (doc vs code) plus the limit tests | strong for the limits it covers | SA |
| INV-SCALE-4 | none (no starvation test) | none | — |
| INV-SCALE-5 | `SupportedWorkloadTests` half-second bound, `PerformanceTests` (opt-in) | weak | — |

## Ranked gaps

Severity:

| Level | Meaning |
|---|---|
| **S1** | Can silently corrupt gameplay or lose input in a shipped game. |
| **S2** | Wrong under realistic combined use. |
| **S3** | Edge cases. |
| **S4** | Hygiene. |

Each gap lists its invariants, the owner scenarios it maps to, and the mutation targets it would kill.

### S1

**G1. No assertion of the whole active set under concurrency or at scale.**
- Every concurrency test has one or two actions.
- `SupportedWorkloadTests.cs:45-86` drives 10,000 actions or 1,000 bindings and asserts one or two.
- Nothing asserts, at every step, which of N concurrent actions are active, with what phase, value, elapsed time
  and provenance.
- Needed: owner 01 with an expected-active set per step, then repeated at 1, 2, 4 … 1,024 actions, and with timed
  triggers.
- Invariants: INV-IND-1, -2, -3, -6; INV-CON-1; INV-SCALE-2.
- Owner: 01, 03, 04, 12.
- Mutants: *ignore every 3rd action*, *limit active actions to 32*.

**G2. Frame-rate correctness is barely exercised.**
- 96% of ticks are at 60 fps, none at 120 or 144, and event times are set in 21 tests.
- No test runs one timestamped trace at many cadences and compares.
- `StressTests.cs:93-106` accepts drift.
- Threshold tests sit on multiples of 1/60, so `TimeEpsilon` (`HoldTrigger.cs:59`, `TapTrigger.cs:97`) and the
  ≥/> choice are never probed at ±1 ms.
- Invariants: INV-TIME-3, -4, -9.
- Owner: 23, 26, the timing matrix.
- Mutants: *inclusive↔exclusive timing comparison*.

**G3. Most evidence comes through a path the shipped game does not use.**
- About 1,200 tests drive a standalone internal `InputPlayer` (`Rig`), which skips routing, the host, window and
  region filters, publication and GDScript.
- About 34–40 tests use real Godot input with engine frames.
- Physics frame views are read in about 5 files, and `TimingContractTests.cs:157-195` checks only callbacks.
- A defect in intake, routing or publication would pass most of the suite.
- Invariants: INV-PUB-1, -2, -3; INV-ISO-4; every SA-rated row above.
- Owner: 23–29 (genre scenarios through the real host).
- Mutants: *callbacks in wrong order* (publication side).

**G4. Releases from several devices on one action.**
- Only `TwoInputsOneActionTests` (2) and `MixedDeviceActionsTests` (1, verified) mix devices on one action.
- No keyboard + pad + mouse + virtual control on one action released one at a time.
- No pad unplugged with every button held while a keyboard also holds.
- Invariants: INV-MSRC-2, -3; INV-DEV-3.
- Owner: 02, 30.
- Mutants: *drop releases from secondary devices*, *ignore device disconnect*.

**G5. Stale user handles after slot reuse.**
- `InputUserLifecycleTests.cs:60-83` compares ids only.
- No test reads, injects, pushes contexts or subscribes through a closed handle after another user took its slot.
- `UserRoutingCoverageTests.cs:62-84` pins last-closed-first reuse, which makes the reuse likely and the risk
  real.
- Invariants: INV-REC-5.
- Owner: 33.
- Mutants: *reuse stale user handle*.

**G6. Whole subsystems have never been mutation-tested.**
- 211 of 299 mutants were not run: devices 22, haptics 23, recording 20, rebinding 17, schemes 23, settings 11,
  value 25, modifiers 28, triggers 33 (mutation-FINDINGS).
- In the lanes that were run, 17 of 88 mutants survived before new tests (19%), and 13 of them were real gaps. A
  similar rate in the untested lanes is likely (inferred).
- Invariants: INV-DEV-*, INV-REC-9, INV-INJ-6, INV-RES-3.
- Owner: 24, 27, 31, 43, 48.
- Mutants: *ignore device disconnect*, *skip invalidation after rebind*.

**G7. One user's evaluator exception stopping the others.**
- extensions.md, "The plugin's own bugs", promises the other users still tick and `EnhancedInput.Tick` rethrows
  afterwards.
- No test checks it. The suite runs in strict mode (`StrictFaults.cs`).
- Invariants: INV-ISO-6.
- Owner: 42 (the built-in counterpart), 27.

**G8. Backend starvation.**
- No test floods one backend toward `MaxPendingPosts` while another gives normal input.
- `MaxStepsPerTick` is per user (`InputPlayer.Tick.cs:75`), but the docs do not say whether one user's flood delays
  another device's input on the same user (AMB-10).
- Invariants: INV-SCALE-4, INV-ORD-8.
- Owner: 49.

### S2

**G9. Features combined.**
- Pause, block, transfer and focus loss are each tested alone with a plain press. None is tested with tap, pulse,
  sequence, charge or hold in flight.
- Focus loss between the taps of a double tap: 0 tests.
- A context switch under a held key in a vehicle-style sandwich: covered only for one menu.
- Invariants: INV-TIME-7, -11; INV-CTX-7, -10; INV-DEV-6.
- Owner: 16, 17, 18, 35, 36, 37.
- Mutants: *remove a cancellation reason* (combined paths).

**G10. Dispatch order across actions and subscribers.**
- It is undocumented (AMB-7) and untested.
- Per-action phase order is tested (`EventTests.Bind_ReceivesEachRequestedEvent_InOrder`).
- Order between actions in a step, between subscribers, and between the C# event, the signal and `On` is not
  tested.
- Invariants: INV-CON-5, INV-CB-2.
- Owner: 07, 08, 40.
- Mutants: *callbacks in wrong order*, *dispatch Started twice* (only `LegalTransitions` on one trace scenario
  would see it).

**G11. The trace harness covers one scenario and four properties.**
- "standard" is the only scenario (`TraceScenarios.cs:30-33`).
- The generator never emits `OnEvent`, `MouseButton`, `TransferDevice` or `SelectBinding`, keys and mouse go only
  to user 0, and device = user index.
- There is no reconnect, user create or close, context churn or multi-device user.
- `Harness/Regressions` does not exist, so `PinnedRegressionTraces` passes vacuously (`PropertyTraceTests.cs:41`).
- Goldens and baselines have no independent proof (SuiteAudit §3.8).
- Invariants: INV-ORD-6, -7; INV-ISO-9; all metamorphic forms.
- Owner: all, especially 01, 13, 21, 27.

**G12. Per-user memory of built-in stages.**
- `CustomStageSafetyTests.cs:129-185` proves it for custom stages.
- No test interleaves two or more users through the same built-in smoothing, integrate, hold, tap or pulse
  resources and checks each user's timeline.
- Invariants: INV-ISO-2, INV-IND-5.
- Owner: 19, 27.
- Mutants: *share modifier state between users*.

**G13. Long sequences of context changes.**
- No test pushes, removes and reprioritises thousands of times under held input and then compares with a fresh push
  of the final set.
- No test removes a five-deep sandwich in another order.
- Invariants: INV-CTX-14, -11, -12.
- Owner: 13, 15, 21, 22.
- Mutants: *reverse context priority* (E03 was killed for one pair; the long sequence is untested).

**G14. Rebind, profile and layout changes under combined use.**
- A rebind under hold is tested once on SA.
- A profile load mid-game under held input (AMB-22), repeated layout save and load with continuous input, and
  replacing a hold trigger with a tap mid-activation are not found.
- Invariants: INV-RES-1, -3; INV-REC-8.
- Owner: 17, 18, 45, 47.
- Mutants: *skip invalidation after rebind*.

### S3

**G15. Odd timing and device sequences through the host.**
- Identical timestamps: none.
- Out-of-order timestamps: one row, path not re-read.
- Duplicate presses and orphan releases: none.
- OS repeat: one echo, no soak.
- Threshold oscillation: none.
- Press, release, press, release in one tick through a host: SA only.
- Invariants: INV-ORD-3, -4, -10; INV-DEV-12.
- Owner: 06, 07, 10, 11, 46.

Further S3 gaps beyond the top 15:
- long-session clock precision (INV-TIME-14)
- A→B→C→A cycles and custom-trigger cycles (INV-CB-7, AMB-13; owner 39)
- NaN or extreme values from custom modifiers through the host (owner 41)
- GDScript whole-scenario equivalence rather than per-call (INV-GD-1)
- retention under repeated setup and teardown (INV-RES-9), which could be S2 for long-running games

### S4 (hygiene)

- **Implementation-detail tests to replace with observable checks:**
  - `EvalTick` and `LastTick` (`ContextTests.cs:160-270`)
  - `LastTickSteps` (7 sites)
  - `IssueRules` constants as expected values (`DiagnosticCodeTests.cs:13-27`; 228 uses in 22 files)
  - LIFO slot order (`UserRoutingCoverageTests.cs:62-84`)
- **Duplicates:**
  - `KnownRegressionTests.cs:150` duplicates `ModifierTimingTests.cs:11`
  - 82 near-duplicate pairs within folders
  - 29 tests with weak-only assertions
- **Misnamed test:** `MoreTriggerTests.cs:35` is named Toggle but tests something else.
- **Stale comments:**
  - `SampleRig.cs:37-39` contradicts timing.md (AMB-20)
  - promoted tests are still in `SuspectedBugs/` with "opt-in" comments (`StagesSuspectedBugTests.cs:8-12`)
- **design.md:** duplicate IDs (AMB-24), and 21 of the 543 test references it names do not exist.

## Top 15 at a glance

"Basis" says how the gap's central claim was established: **verified** means I read the cited test or source, or a
grep over the whole test tree came back empty; **inferred** means it rests on script counts or test names.

| Rank | Gap | Sev | Owner scenarios | Mutation targets | Basis |
|---|---|---|---|---|---|
| 1 | G1 Whole active set under concurrency and scale | S1 | 01, 03, 04, 12 | ignore every 3rd action; limit active actions to 32 | verified (`SupportedWorkloadTests.cs:45-86` asserts 1–2 actions); "no other test" inferred |
| 2 | G4 Releases from several devices on one action | S1 | 02, 09, 30 | drop releases from secondary devices; ignore device disconnect | verified (`MixedDeviceActionsTests.cs:14-50`); the rest inferred |
| 3 | G5 Stale user handles after slot reuse | S1 | 32, 33 | reuse stale user handle | verified (`InputUserLifecycleTests.cs:60-83`, `UserRoutingCoverageTests.cs:62-84`) |
| 4 | G2 Frame-rate and boundary timing | S1 | 23, 25, 26, timing matrix | inclusive↔exclusive timing comparison | verified (grep: no test names `TimeEpsilon`; no `Tick` at 1/120, 1/144 or 1/240); 96% at 60 fps inferred |
| 5 | G3 Evidence mostly through the standalone player | S1 | 14, 23–29 | callbacks in wrong order (publication side) | inferred (script counts); `TimingContractTests.cs:157-195` verified |
| 6 | G6 Subsystems never mutation-tested | S1 | 24, 27, 31, 43, 48 | ignore device disconnect; skip invalidation after rebind | verified (mutation-FINDINGS kill table: 211 of 299 not run, at the earlier base e6740a6) |
| 7 | G7 One user's internal fault stopping other users | S1 | 27, 42 | — (none of the brief's targets; needs its own mutant: stop the user loop on the first throw) | verified (grep: the only test that turns strict mode off, `ExtensionFaultClassificationTests.cs:50`, calls `ExtensionFaults.Report` directly and ticks no user) |
| 8 | G8 Backend starvation | S1 | 49 | — (needs its own mutant: serve one backend's queue to exhaustion first) | inferred |
| 9 | G10 Dispatch order across actions and subscribers | S2 | 01, 07, 08, 40 | callbacks in wrong order; dispatch Started twice | per-action order verified via mutation-FINDINGS (P02, P05 killed by `EventTests.Bind_ReceivesEachRequestedEvent_InOrder`); cross-action absence inferred |
| 10 | G9 Features combined (pause, block, transfer, focus with timed triggers) | S2 | 16, 17, 18, 22, 24, 34, 35, 36, 37 | remove a cancellation reason | inferred |
| 11 | G12 Per-user memory of built-in stages | S2 | 19, 27 | share modifier state between users | verified for custom stages (`CustomStageSafetyTests.cs:129-185`); built-in absence inferred |
| 12 | G11 Trace harness: one scenario, four properties | S2 | all; 01, 08, 13, 21, 27 | all of them indirectly | verified (`TraceScenarios.cs:30-33`, `TraceProperties.cs:131-235`; `Harness/Regressions` does not exist) |
| 13 | G13 Long context-change sequences | S2 | 13, 15, 20, 21, 22 | reverse context priority | inferred |
| 14 | G14 Rebind, profile and layout changes under use | S2 | 17, 18, 38, 45, 47 | skip invalidation after rebind | verified (E01 killed by `RebindTests.RebindWhileHeld_*`, the only SA case); the rest inferred |
| 15 | G15 Odd timing and device sequences through the host | S3 | 06, 07, 10, 11, 46 | ignore same-tick releases (host path) | inferred |

G3 ranks below G1, G4, G5 and G2 because it says where evidence is thin, not that a behavior is wrong: it is the
multiplier on every SA-rated row. G7 and G8 are S1 by consequence (input lost for other players) but rest on
weaker evidence of absence.

Further gaps outside the top 15, numbered so the scenario index can cite them:

| Gap | Sev | What | Invariants | Owner | Basis |
|---|---|---|---|---|---|
| G16 | S3 | Five-step vector composition (W, S, release W, D, release S) checked step by step | INV-MSRC-8 | 05 | inferred |
| G17 | S3 | A→B→C→A cycles, through actions and through custom triggers | INV-CB-7, AMB-13 | 39 | inferred |
| G18 | S3 | NaN, infinity or extreme values from a custom modifier, through the host | INV-DEV-11, INV-ISO-5 | 41 | inferred |
| G19 | S3 | GDScript whole-scenario equivalence (same trace, both surfaces, compare every step) | INV-GD-1 | — (brief "API equivalence") | verified that `GdscriptParityTests.cs:216-276` is per call |
| G20 | S3 | Long-session clock precision | INV-TIME-14 | timing matrix | inferred |
| G21 | S2/S3 | Retained resources across repeated setup and teardown | INV-RES-9 | 21, 47 | inferred |
| G22 | S3 | Touch regions, multitouch and split-screen through the host; XR poses with partial tracking | INV-ISO-4 | 28, 29 | not checked |

## Mutation targets from the brief

None of these was run. "Likely" is my reading of the assertions that exist, not a result.

| Target | Closest existing evidence | Expected outcome today | Gap |
|---|---|---|---|
| Ignore every 3rd action | Layouts with three or more actions exist (demo, scenario resources), but few tests assert the third action's state | killed only incidentally, if at all (inferred) | G1 |
| Drop releases from secondary devices | `TwoInputsOneActionTests` (2), `ApiBoundaryTests.LettingGoOfOneOfTwoHeldKeys_*` (same device) | likely killed for the second pad of a pair; survives for mouse and virtual sources (inferred) | G4 |
| Reverse context priority | E03 (`>` to `>=` on the block rank) killed by 9 tests; a full reversal was not run | likely killed (inferred, `ContextTests`, `ConsumptionWhileActuatedTests` order two contexts) | G13 for long sequences |
| Limit active actions to 32 | `SupportedWorkloadTests` asserts 1–2 of 10,000 actions (verified) | likely survives (inferred) | G1 |
| Dispatch Started twice | `EventTests.Bind_ReceivesEachRequestedEvent_InOrder`, `TraceProperties.LegalTransitions` | likely killed (inferred: P05, the opposite mutant, was killed by the same test) | G10 |
| Ignore same-tick releases | `RawInputTests.TapWithinOneTick_*`, `RobustnessTests.TwoPressesBetweenTicks_*` (SA) | likely killed on SA; the host intake path is unproven | G15 |
| Share modifier state between users | `CustomStageSafetyTests.cs:129-185` (custom stages only) | survives for built-in smoothing, integrate and trigger memory (inferred) | G12 |
| Skip invalidation after rebind | E01 killed by 5 tests (verified in mutation-FINDINGS); rebinding lane (17) not run | killed for the held-rebind path; other rebind paths unknown | G14, G6 |
| Use previous-step dependency | `ReviewSixTests.AModifierReadingAnotherAction_SeesItAsOfThisStep_*` | likely killed for one ordering pair (inferred) | G10 |
| Ignore device disconnect | `ReconnectTests`, `DeviceRuntimeTests`, `CorrectnessTests.ReleaseTrigger_DoesNotFire_WhenThePadDisconnects_*`; devices lane (22) not run | likely killed for one held button (inferred) | G4, G6 |
| Reuse stale user handle | `InputUserLifecycleTests.cs:60-83` compares ids only (verified) | likely survives | G5 |
| Inclusive↔exclusive timing comparison | Threshold tests at round multiples of 1/60, `TimeEpsilon` untested (verified by grep) | likely survives at the hold and tap boundaries (inferred) | G2 |
| Remove a cancellation reason | E04 and E24 (reason swaps) killed (verified in mutation-FINDINGS) | killed for Paused, Blocked and Released; `LayoutChanged`, `DeviceLost`, `FocusLost` and `BindingChanged` not checked here | G9 |
| Callbacks in wrong order | P02 and P05 killed per action; nothing orders actions or subscribers | survives across actions and subscribers (inferred; the order is undocumented, AMB-7) | G10 |

## Owner scenario index

The gaps each owner scenario falls under. "Partly covered" names the strongest existing test.

| Scenario | Gaps | Note |
|---|---|---|
| 01 Simultaneous multi-device | G1, G10, G2, G3 | no expected-active set per step anywhere (inferred) |
| 02 Many-to-one | G4 | |
| 03 One key, 100 actions | G1 | |
| 04 32 sources, 128 actions | G1, G4 | |
| 05 Vector composition | G16 | `CompoundLayoutTests`, `ProcessingTests` for short orders |
| 06 Press/release twice in one tick | G15 | SA only |
| 07 Identical timestamps | G15, G10 | none |
| 08 Reversed registration order | G10, G11 | none (needs a metamorphic transform) |
| 09 Analog takeover | G4 | `DeviceRuntimeTests.Switching_*` (weak) |
| 10 Threshold oscillation | G15 | none |
| 11 OS key repeat 60 s | G15 | one echo event |
| 12 Mixed value kinds at once | G1 | each kind tested alone |
| 13 Five-context sandwich | G13 | none |
| 14 Partial consumption | G3 | `ConsumptionWhileActuatedTests` (SA, strong, inferred) |
| 15 Equal priorities | G13 | |
| 16 Held key across a context switch | G9 | one menu case |
| 17 Live rebind while held | G9, G14 | `RebindTests.RebindWhileHeld_*` (SA) |
| 18 Hold replaced by tap mid-activation | G9, G14 | none |
| 19 16 users, one resource | G12 | custom stages only, 2 users |
| 20 Context change in a callback | G13 | `ContextCoverageTests.cs:307-360` (one change) |
| 21 Thousands of context ops while held | G13, G11, G21 | none |
| 22 Disable/enable during input | G9, G13, G14 | single features |
| 23 FPS | G3, G2 | |
| 24 Racing | G6, G4, G9 | haptics and devices lanes not run |
| 25 Flight | G3, G2, G1 | |
| 26 Fighting | G2 | no ±1 ms boundary tests |
| 27 Four-player local | G12, G5, G7, G11, G3 | |
| 28 Mobile | G22, G3 | not checked |
| 29 XR | G22, G3 | not checked |
| 30 Pad unplugged, all held | G4 | one held button |
| 31 New pad reuses an old id | G6 | devices lane not run |
| 32 Delete user in own callback | G5 | `InputUserLifecycleTests.cs:170-215` (pins undocumented timing) |
| 33 Create after delete | G5 | |
| 34 Transfer a held device | G9 | `InputRouteTests.TransferDevice_*` (plain press) |
| 35 Focus lost between taps | G9 | none |
| 36 Alt-tab while held | G9 | `RobustnessTests.FocusLoss_*` (final) |
| 37 Pause in a timed sequence | G9 | none |
| 38 Bindings edited in dispatch | G14 | `LiveEditTests` (3) |
| 39 Dependency cycle | G17 | one-step cycles only |
| 40 Callback re-fires its action | G10 | `ReviewSixTests.AFireActionEvent_*` (strong, inferred) |
| 41 Custom modifier NaN | G18 | |
| 42 Custom trigger throws | G7 | `ExtensionFaultClassificationTests` (no host) |
| 43 Replay with live devices | G6 | `ReplayGuaranteeTests` (final) |
| 44 Injection handles in any order | — | `InjectionOwnershipTests` (42, strong, inferred) |
| 45 Bad profile mid-game | G14 | `ProfileTests`, `HostileInputTests` (not under held input) |
| 46 Duplicate presses, missing releases | G15 | none (AMB-23) |
| 47 Layout save/load under input | G14, G21 | none |
| 48 Disconnect during looping haptics | G6 | `HapticHandleLifetimeTests.ADisconnect_*` (2) |
| 49 Backend starvation | G8 | none |

## Not checked

- I did not run the suite or any mutant. Mutation outcomes quoted here come from mutation-FINDINGS, run at e6740a6
  (an earlier base, draft PR 90), not at 5b41b670.
- Ratings marked "inferred" come from names and script counts, not from reading the body.
- I did not open the GDScript-side tests under `Api/` beyond `GdscriptParityTests.cs:216-276`.
- Rows marked "unknown" were not looked into: INV-ISO-4, INV-TIME-10, INV-CB-8, INV-PUB-7.
