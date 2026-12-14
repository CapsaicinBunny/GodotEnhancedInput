# Time and determinism

This page states what Godot Enhanced Input guarantees about time. Each row of the table below has a test in
`GodotEnhancedInput.Tests/Pipeline/TimingContractTests.cs`. A test there checks that this page names every one of
those tests and only tests that exist. A changed guarantee therefore fails CI until the page and its test agree.

## The clocks

| Clock | What it is | Where it comes from |
|---|---|---|
| Arrival time | when an event or a backend sample reached the user | `Time.GetTicksUsec` when it was fed, or a backend's own timestamp (`SetControl(..., timestampUsec)`) |
| Input time | the time actions and stages run on: hold and tap durations, timers, rates | the sum of the deltas passed to `Tick` |
| Frame time | how far input time moves in one tick | `TickMode.Auto` and `Process` use the `_Process` delta, `Physics` uses the `_PhysicsProcess` delta, and `Manual` uses the delta you pass |
| Replay time | the input time of a recording | the delta stored with each recorded tick |

Input time is **game time**. It is never the wall clock. Hold and tap durations, cooldowns and rates are measured in
it. Godot scales the process delta by `Engine.TimeScale`, and fixes it under `--fixed-fps` and Movie Maker, so all of
those apply to input too. A user's `hold_time_scale`, `tap_time_scale` and `repeat_time_scale` settings
(`InputTrigger.HoldTimeScaleSetting` and the others) stretch durations per user, for accessibility. They do not change the clock.

Within a tick, each change is placed at the moment it arrived, as a fraction of the tick. This is on by default, except
when the host is ticked manually (`UseEventTimes`). Time is split at each change, so a hold that ends inside a long
frame is measured to the release.

## The guarantees

| Scenario | Guarantee | Test |
|---|---|---|
| Pausing the tree | An action without `TriggerWhenPaused` is canceled (`InputEndReason.Paused`) and receives no input while paused. Its timers start over when the pause ends: a hold counts neither the time before the pause nor the pause. | `Pause_CancelsActionsThatDoNotRunWhenPaused_AndTheirTimersStartOverAfter` |
| Pausing the tree | An action with `TriggerWhenPaused` keeps running, and its timers go on counting. | `Pause_ActionsThatRunWhenPaused_KeepTheirTimers` |
| `Engine.TimeScale`, slow motion | Durations are in game time. At time scale 0.5, a 0.5 s hold takes one real second. | `TimeScale_HoldsAndTapsRunOnTheFrameDeltaGodotGives` |
| A stall or hitch | In `Auto` mode one tick moves input time by at most one second (or `Engine.TimeScale` seconds when that is larger). `Manual` passes your delta as given. | `TimeScale_AHitchCountsAsAtMostOneSecond` |
| `Manual` deltas | A negative, NaN or infinite delta moves input time by nothing: evaluation counts it as 0. (A recording still keeps a negative delta as given; see the known discrepancy below.) | `ManualDeltas_NegativeAndNonFinite_MoveInputTimeByNothing` |
| Low frame rates | Every press and release in a frame is its own step, so two taps in one 4 fps frame trigger twice. | `LowFrameRate_APressAndReleaseInOneFrame_AreBothSeen` |
| Low frame rates | Time is split at each change. A key held for 0.2 s of a 0.5 s frame was held for 0.2 s. | `LowFrameRate_TimeWithinAFrame_IsSplitAtEachChange` |
| Several activations in one frame | Each activation is counted and raised (`ActionState.TriggerCount`, the `Triggered` event), apart from the state the frame publishes, which is the last one. Input buffering holds the latest activation and uses it once: it is not a queue. | `Activations_TwoTapsInOneFrame_AreTwoActivations_AndTheBufferUsesTheLatestOnce` |
| More changes than a frame evaluates | A tick evaluates at most `InputPlayer.MaxStepsPerTick` (128) changes, in arrival order. The rest waits for the next tick, which merges it to fit, so it is never more than one tick late and its final state is kept. Taps inside the merged part can be lost; the player warns once per overload (see [Limits](limits.md)). | `StepBudget_InputPastTheBudget_WaitsOneTick_AndNoLonger` |
| Callbacks | Event handlers run between steps. A change one makes (a context added, an action enabled) applies from the next step of the same tick, never to the step that raised it. | `Callbacks_AContextAddedInACallback_AppliesFromTheNextStep` |
| Several physics steps per frame | `Auto` ticks once per frame, whichever loop comes first, so a press triggers once however many physics steps the frame has. Code in `_PhysicsProcess` and in `_Process` sees the same tick. | `PhysicsSteps_AutoTicksOncePerFrame_SoAPressTriggersOnce` |
| Several physics steps per frame | `Physics` ticks every physics step. A press still triggers once; the steps after it see it held. | `PhysicsSteps_PhysicsModeTicksEachStep_AndAPressStillTriggersOnce` |
| Replay | A replay runs on the recorded deltas and arrival moments, not on the live delta, so it triggers on the same ticks as the recording. | `Replay_RunsOnRecordedTime_NotTheLiveDelta` |
| Application suspension, focus loss | With `ResetInputOnFocusLoss` (the default), held input ends (`ApplicationSuspended`, `FocusLost`) and timers do not resume. A key still down afterwards is not a new press. With `StopHapticsWhenInactive`, outputs stop too. | `Suspension_EndsHeldInput_AndAKeyStillDownAfterwardIsNotANewPress` |
| Backend samples out of order | Samples are applied in the order they arrived. A timestamp earlier than the one before it is clamped, so time never runs backwards: the time between the two counts as nothing. A timestamp before the tick's start counts as its start. | `OutOfOrderSamples_AreAppliedInArrivalOrder_AndTimeNeverRunsBackwards` |

## Steps, ticks and what a frame publishes

A tick runs one step per change that arrived since the last tick, in arrival order, then a final step with no new
change for the time left. Each step runs every trigger and modifier on input time up to that step's moment, so
holds, taps, pulses, repeats and sequence step windows are all measured in input time.

`Auto` ticks once per frame, at whichever of `_Process` and `_PhysicsProcess` comes first, and both loops read the
same published frame. `Physics` and `Process` tick in their own loop. `Manual` ticks when you call `Tick(delta)`.
Recording stores each tick's delta and each input's arrival stamp; replay feeds them back on its own clock, not
the live delta.

An activation (the action became triggered) is an occurrence, counted by `TriggerCount` and raised as an event. The
published state (`Phase`, value, `IsTriggered`) is how the action stood at the end of the tick. Two taps in one
frame are two activations and one published state. `TryConsumeBufferedTrigger` and `HasBufferedTrigger` read
activations, as their own documentation describes: they need a window, hold only the latest activation, and a
cut-off forgets it unless the action has `KeepBufferedWhenCanceled`.

## Known discrepancy: negative deltas in recordings (#111)

Evaluation counts a negative `Tick` delta as 0, but a recording keeps the delta as it was given, and playback moves
its arrival clock by it, so replayed arrival stamps can go backwards. The contract is that a negative or non-finite
delta counts as 0 everywhere: at the tick, in what is recorded, and when a recording is read (files written before
the fix stay readable and read a negative delta as 0). Only evaluation does this today. The fix is planned for Beta 1
([#111](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/111)); until then, pass deltas of 0 or more
when recording.

## What is not guaranteed

- **The same results across Godot or .NET versions, or across platforms.** Determinism holds within one build: the same
  build, the same input and the same deltas give the same events. Floating-point results (curves, smoothing, springs)
  can differ in the last bits elsewhere. Replays are exact on the build that recorded them.
- **Hardware time.** Godot does not timestamp its own events, so for keyboard, mouse, touch and pads the arrival time
  is when Godot delivered the event. Only backends that pass a timestamp report the moment the hardware saw the change.
- **Rollback.** Restoring an earlier tick is not a feature. See the [rollback integration note](design-notes/rollback-integration.md) for how to build it on top of
  recorded or evaluated input.
