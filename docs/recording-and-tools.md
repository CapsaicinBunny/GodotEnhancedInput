# Recording, tools and performance

Contents: [recording and replay](#recording-and-replay) · [inspecting recordings](#inspecting-and-replaying-captured-sessions) ·
[profiler](#input-profiler) · [what is measured](#what-is-measured-and-what-is-not) ·
[hardware diagnostics](#hardware-diagnostics) · [live input](#live-input-capture) · [calibration](#calibration) · [output testing](#output-testing) ·
[diagnostics report](#diagnostics-report) · [editor dock](#editor-dock) · [validation](#validation) ·
[performance](#performance) · [safety](#safety)

## Recording and replay

A player can record everything it receives — events, virtual controls, injections — together with
each tick's time step, and play it back so the same action values, phases and events happen on the
same ticks. Use it for bug reports, automated tests of gameplay code, demos and attract modes.

A replay repeats the recorded **input**; it does not restore the runtime's state. It reproduces the recorded action
values, phases and events only when the replaying user starts from the same conditions:

- the same configuration, mapping contexts and priorities, control scheme, profile and user settings;
- the same device availability and routing: a recorded pad's input goes nowhere, and an automatic control scheme switch
  does not happen, on a host where that pad is not connected or not routed to the user;
- the same effective input operations: context and control scheme changes made by game code are not recorded, and
  Godot's InputMap state is neither recorded nor polled during a replay;
- the same external conditions the game's own code depends on (its callbacks run again, with whatever they read).

Known limit: an injection into an action that is in no active context is not replayed (#156). Restoring the input
evaluator itself to an earlier tick (rollback) is not part of 1.0 ([rollback note](rollback-integration.md)).

Both versions record the same scenario, save it to the same path, and replay that file. C# exposes the recording object. GDScript's recording facade saves and loads the file directly.

# [C#](#tab/csharp)

```csharp
const string Path = "user://replays/bug_1234.json";
user.Recording.Start("level 3, seed 42");
// Play the scenario, then stop and save:
user.Recording.Stop().Save(Path);
user.Recording.StartReplay(InputRecording.Load(Path));
```

# [GDScript](#tab/gdscript)

```gdscript
const PATH = "user://replays/bug_1234.json"
user.recording.start("level 3, seed 42")
# Play the scenario, then stop and save:
user.recording.stop(PATH)
user.recording.replay_file(PATH)
```

---

- Recordings are JSON format 3: structured injections keep every field, flag, phase, sample and record,
  committed poses, skeletons and custom values are one entry each, each enum action's selection is stored at
  the start, and pointer rays are recorded as projected. Custom records need their reader registered
  (`CustomPayloads.Register`); unknown ones are skipped with a warning. A recording of another format, or without a format number, is refused with a warning. Replayed
  samples are stamped with their recorded moments.
- During a replay the recorded time step replaces the one the player is ticked with, and live
  input (events, on-screen controls, injections from code, backend devices, and live cut-offs such
  as focus loss or an unplugged pad) is ignored.
- Everything goes through one ordered stream: events, virtual controls, injections, backend device
  controls (with whether they are tracked), motion sensor samples (polled before the frame is
  closed, so they replay in the same frame), and cut-offs with their reasons (focus lost, device
  lost, tracking lost, `ClearInput`). The cut-offs of one loss (a pad unplugged, a window's input given to
  another user) share a number (`Sequence`, the optional `seq` of a `cancel` entry) and replay in one step, as they
  happened; a recording without it cuts them one at a time. The number is a whole number from 1 to 4294967295 and only
  joins cut-offs that follow each other in one tick; a cut-off on its own has none. A `seq` that is not such a number
  makes the entry malformed (skipped with a warning, as any malformed entry). The field is optional: the format stays 3. Each input also keeps the moment within its tick it
  arrived (`At`), so time-based triggers replay the same.
- Raw input is cleared when a replay starts, and whatever the replay still holds is released (as
  `InputEndReason.Replay`) when it ends or is stopped. For an exact match, start recording while
  nothing is held (a level start, a menu) and replay into a player with the same contexts, control scheme,
  profile and settings. Context and control scheme changes made by game code are not recorded.
- Godot's InputMap state, which the player polls itself, is not recorded and not polled during a
  replay.
- `recording.ReplayInto(player)` plays a whole recording at once (tests).
- `StopReplay()` ends early. `IsRecording`, `IsReplaying` and `ReplayPosition` report progress.
- A recording stops growing at 32 MiB (it keeps its whole ticks, warns once and stays the recording until stopped), so
  it can always be saved and read back. See [size budgets](support-policy.md#size-budgets).

The file is compact JSON: one entry per tick with its time step and inputs.

## Testing gameplay input

`InputTester` gives a test deterministic input. It has a host of its own, ticked by hand in fixed steps
(`StepSeconds`, 1/60 by default), and one user that receives only what the test gives it. Nothing reaches it from the
real keyboard or pads, and nothing depends on the wall clock: the user's clock is the tester's own, moved on only by
the steps ticked, so the same calls give the same actions, event timestamps and recordings on every run. The tester's
host is not the main host, so nothing it does reaches Godot's InputMap (an action's `MirrorToInputMap` is ignored),
and several testers run side by side without touching each other or the game's own host.

For the example, load a config with a startup context that binds **C** to
`charge_attack` through a 0.5-second one-shot Hold trigger. Check the recent
trigger after 0.6 seconds, when the one-shot phase may already have ended.

# [C#](#tab/csharp)

```csharp
using var tester = new InputTester(config);   // the configuration's startup contexts are active
tester.Press(Key.C).TickFor(0.6);
Assert.True(tester.User.HasBufferedTrigger(chargeAttack, 0.2));
tester.Release(Key.C).Tap(Key.Space);

var wheel = tester.AddDevice("wheel", "Test Wheel");
tester.SetControl(wheel, "steering", -0.5f).Tick();
```

# [GDScript](#tab/gdscript)

```gdscript
var tester := InputTester.new()
tester.load_configuration(config)
tester.press_key(KEY_C)
tester.tick_for(0.6)
assert(tester.get_user().has_buffered_trigger(&"charge_attack", 0.2))
tester.release_key(KEY_C)
tester.tap_key(KEY_SPACE)

var wheel: InputDeviceInfo = tester.add_device("wheel", "Test Wheel", "")
tester.set_control(wheel, "steering", -0.5)
tester.tick(1)
tester.close()
```

---

- **Keys, mouse and pads**: `Press` / `Release` (a `Key`, a `MouseButton`, or a `JoyButton` and a pad), `Tap(key)`,
  `SetAxis(axis, value, pad)`, `MoveMouse(relative)` and `Feed(event)` for any other event.
- **Virtual devices**: `AddDevice(type, name, guid)` connects one of a backend of the tester's own, `SetControl(device,
  control, value)` sets a control (`@type:control` sources read it), `RemoveDevice(device)` unplugs it.
- **Values**: inject them on the user (`tester.User.Inject(action, value)`), as in a game.
- **Time**: `Tick(n)` and `TickFor(seconds)` step it. Changes made between two ticks all count from the start of the
  next tick, so a press and release fed together are a tap; tick between them to hold. A negative count, or a time
  that is negative, not a number or infinite, throws. Each tick stands for one rendered frame with one physics step:
  the user's `Process` and `Physics` views are published after it.
- `Close()` (or disposing it) frees the host; from a callback during a tick, once that tick returns. For a user of the game's own host, drive it with `user.Feed`,
  `user.Inject` and a [recording](#recording-and-replay).

### Frame captures

`user.CaptureTick()` (GDScript `user.capture_tick()`) returns an `InputFrameSnapshot`: an immutable copy of the whole
frame as of the latest completed tick, with its `Tick`, `InputTime`, `Delta` and an `ActionSnapshot` per action (`GetState(action)`,
`Actions`, `ToText()`). Later ticks never change it, and its lists are read-only. It is taken between ticks: from a
callback during a tick, when the frame is only partly evaluated, it throws (GDScript: null and an error). With `tester.CaptureEveryTick`, the tester keeps one per tick in
`Captures`, to assert over time or compare two runs; `ClearCaptures()` empties it.

A loop's frame is a live view: `user.Physics` keeps showing the latest physics publication, and the next one changes
it. `user.Physics.Capture()` (GDScript `user.physics.capture()`) copies that publication instead of the latest tick: what
the frame reads, with the events and counts since the publication before it, its `Loop` and `Epoch`, and
`IsPublication` true. The two differ when ticks ran since the loop last published (several ticks in a rendered frame,
or manual ticking): sample the physics capture for network input or a deterministic check of what physics code saw,
and `CaptureTick()` for the runtime's latest state. The actions it lists are the publication's too: those the user
held a state for when the loop published (before its first publication: none for a user), in that order. A context
pushed or removed, or an action retired, since then changes neither the list nor a value until the loop publishes
again, and the frame reads an action its publication did not hold as having no state. The physics and process
captures are independent: each lists its own loop's publication.

A capture's GDScript `get_state` takes an action, its id or its name and looks it up among the captured actions with
the user's rules (`find_action`): an exact id first, then a former id, then a name; a name two captured actions share
is an error (null), reported as the user reports it.

A capture is opt-in and allocates; the ordinary reads (`IsTriggered`, `Read`, a frame's `WasPressed`…) do not and
need none of it. It records what the actions were and does not restore them: a game that rolls back keeps its own
state, and replays input (a recording) to reach the same actions again.

## Inspecting and replaying captured sessions

`RecordingInspector` reads a recording without playing it. In C#,
`Summarize` reports duration, event counts, devices and delta range. `ToText`
prints the ordered input, `Slice` keeps an interval such as ticks 120–240, and
`Trim` removes leading and trailing idle ticks with an optional margin.
The [Recordings workspace](reference/editor/recordings.md) shows a summary
and lets you replay the file through selected contexts.

Cut where nothing is held: input held before the first kept tick is not in a slice.

`RecordingPlayback` replays a recording into a user under control (`new RecordingPlayback(user, recording)`;
give it a user with a manual route and the recording's contexts): `Restart`, `Step` (one tick),
`Play` / `Pause` with `Update(delta)` and a `Speed`, and `Seek(tick)`. Seeking back replays from the start;
under the conditions [above](#recording-and-replay) a replay gives the same input each time, so a tick ends in the
same state. Profile the user (below) to see the
pipeline of every replayed tick. The dock's **Recordings** tab does all of this in the
editor: open a recording, pick the mapping contexts it was recorded with, step, play or seek, and inspect
each tick in the profiler view.

## Input profiler

The profiler records a user's **whole pipeline**, tick by tick, not just the raw device state:

- every input event the tick evaluated on its own, with the moment it reached the user (its arrival
  time, and where in the tick it was placed) and the channels it changed;
- for each action and each step (time passing up to an event, the event, the end of the frame): every
  binding's raw source value, its value after **each** modifier, **each** trigger's phase and the
  combined phase, whether it fired, its mapping context and that context's priority;
- bindings that were left out and why: `Blocked` (and by which context), `Consumed` (and by which
  context), `IgnoredUntilReleased`, `Paused`, `Disabled`;
- the action's own modifiers and triggers, whether it consumes its input, injected input, the final value,
  phase, the events raised, and the end reason of input that was cut off.

Start the profiler before reproducing the issue and stop it afterward. Both examples
retain up to 600 ticks and print whether profiling is active after it stops.

# [C#](#tab/csharp)

```csharp
user.Diagnostics.StartProfiling(600);
// Reproduce the issue before stopping.
var trace = user.Diagnostics.StopProfiling();
GD.Print(user.Diagnostics.IsProfiling);
```

# [GDScript](#tab/gdscript)

```gdscript
user.diagnostics.start_profiling(600)
# Reproduce the issue before stopping.
user.diagnostics.stop_profiling("")
print(user.diagnostics.is_profiling())
```

---

C# gets the profiler object back. Use `Latest.Final("move")` to inspect the
final step for Move, `GetTimeline("jump")` for Jump over time, or `ToJson()`
to serialize the trace. Pass a file path to GDScript's `stop_profiling(path)`
to save the trace and receive a Godot error code. An empty path discards it.

Each profiled tick names its user (`ProfiledFrame.User`, the id, and `UserName`). An `InputProfilerView` shows a
profiler; set its `User` to profile a user and show it.

Profiling is **opt-in**. While no profiler is attached (the default) the pipeline does no tracing work and
allocates nothing for it: the tracing hooks are skipped behind a null check, and the allocation benchmark
(`StressTests.ManyActionsAndContexts_TickQuickly_WithoutGarbage`, 0 bytes per tick) and `ProfilerTests.Profiling_Disabled_AddsNoAllocationsToATick`
keep it that way. While attached, the profiler allocates its records, so use it in development builds.
`profiler.Enabled = false` pauses it and keeps what it holds; `IncludeIdle` records idle actions too;
`IncludeSuppressedBindings` (on by default) records left-out bindings.

**Seeing it.** `InputProfilerView` is a control for a game's debug screen or a tool: set its `User` (or
`Profiler`), pick an action, and scrub its **timeline** (three lanes: *raw input*, *modified* value and
*triggered* phase, with a mark where events were raised) by clicking or dragging. The moment under the
cursor shows as bars: each raw component, the value after each modifier and the final value, with the
context priority, whether the action consumes input, the events and every binding's details. **Copy**
puts the action's recorded ticks on the clipboard as text.

**From the editor.** With the plugin enabled, the Debugger panel has an **Enhanced Input** tab. Run the
project, press **Start profiling**, and every user's pipeline in the running game is profiled and sent
to the editor in batches, shown in the same view. Type action names to profile only those. **Device
report** asks the game for a diagnostics report (below); **Save trace…** writes the received ticks as JSON.
Nothing is profiled until you press start; the game only listens for the request when it runs under the
editor's debugger.

## What is measured (and what is not)

Three things are easily confused; Godot's event delivery can measure only the first:

| | What it is | Measured here? |
|---|---|---|
| **Event arrival rate** | How often input events *reached the user* (per device, from their arrival times on the user's clock) | ✅ `InputProfiler.Arrivals` (`EventArrivalStats`), and per control `ControlStatistics.SampleRate` |
| **Hardware polling rate** | How often the device reports to the computer (125 Hz, 1000 Hz…) | ❌ Not visible: Godot sends a joypad axis only when it changes, coalesces events per frame unless `input_devices/buffering/agile_event_flushing` is on, and does not expose the operating system's report rate. The measured arrival rate is at most a lower bound of it. |
| **End-to-end latency** | Time from a physical press to a visible reaction | ❌ Not visible: events carry no hardware timestamp. Measure it with external equipment (a high-speed camera or a light sensor). |

Every rate the tools show (the profiler, the hardware monitor, the device report, the Debugger tab) is
labelled as a measured arrival rate.

## Hardware diagnostics

`InputChannelMonitor` watches every value a player's devices write and keeps statistics per control:

Use the device diagnostics view to watch a control's center, range, noise and sample rate. In C#, start with `StartHardwareMonitor`, select a source such as the left stick's X axis with `Get`, and use `Findings()` to report anomalies across channels.

- **Range**: the smallest and largest value per component.
- **Drift**: the average value while at rest (near zero, within `RestRadius`, and still, moving no more
  than `JitterBand`); **noise**: the standard deviation at rest; **jitter**: the average small change.
- **Rate**: changed values per second and the fastest gap between two (a measured arrival rate, see
  above); `Arrivals` counts distinct moments (a stick crossing sides writes zero and the new value in one event).
- **Findings**: a drifting or noisy control at rest, an axis that never reached its ends.

**Sticks.** `StickAnalyzer` measures a two-axis stick from its readings, and `StickVisualizer` draws it.
The plot shows the unit circle, a fading trail of recent positions, the outline reached in each direction,
the resting point and a deadzone ring. Under it are the measurements:

- the axes' current values;
- the **circularity error**: how far the outline the stick reaches is from a circle, as the average of
  |1 − radius| over the directions where it reached its edge (rotate the stick around its edge to measure it);
- a **resolution** estimate in bits, from the smallest step either axis reported over −1…1 (move the stick
  slowly to find it; a lower bound when the movement was coarse);
- **drift** and noise at rest (let go of the stick);
- the measured arrival **rate** of changed readings (see [what is measured](#what-is-measured-and-what-is-not)).

`AxisHistoryPlot` graphs one to four values over time (triggers, pedals, a wheel, a gyroscope's three axes)
with each channel's current value, range and resting value. The dock's Live input tab shows the sticks and
triggers of every pad in these views ([live input capture](#live-input-capture)), and the
[calibration wizard](#calibration) uses them too.

`user.Diagnostics.StopHardwareMonitor()` detaches it. Without a player (an editor tool), feed it events with
`monitor.Observe(inputEvent, Time.GetTicksUsec())`. Like the profiler it is opt-in:
no observer is attached by default, which costs one null check per value.

## Live input capture

![Live Input workspace showing its channel monitor](assets/editor/workspace-live-input.png)

`InputCapture` records raw input from every kind of device into per-channel statistics and a log of samples
with their arrival times:

| Device | Channels |
|---|---|
| Joypads, wheels, pedals, flight sticks | `pad0/LeftX`… and `pad1/axis 7` for axes past the standard six; both sticks as pairs (`pad0/Left Stick`, `pad0/Right Stick`); every button |
| Motion sensors | `pad0/gyroscope` (rad/s), `pad0/accelerometer` (m/s²) of pads that have them; `device/gyroscope`, `accelerometer`, `gravity`, `magnetometer` of a phone or handheld |
| Mouse and touchpad | `mouse/motion` (viewport px), `mouse/screen_motion` (unscaled px), `velocity` (px/s), `position`, `wheel`, buttons, touchpad pan and magnify |
| Keyboard, touch, pen | `keyboard/W`…; `touch/finger 1`, `touch/drag 1`; `pen/pressure`, `pen/tilt` |

Each channel keeps its last value, range, mean, standard deviation, sample count and rate. For event
channels that rate is the measured arrival rate; sensors are polled once a frame, so theirs is the polling
rate and is marked "polled".

Use the **Live input** tab to record events and sensors and save CSV. In a C# tool, call `InputCapture.Observe` for events and `PollMotionSensors` each frame, passing `Time.GetTicksUsec()` to both. Each exported row includes time, channel interval, device, control, components and unit.

`InputScopeView` shows it live, in a game's debug screen and in the dock's **Live input** tab, in three
resizable panels above a collapsible event log:

- **Channels**: every channel grouped by device, filterable, with its value and arrival rate. Check one to
  graph it, select one to inspect it, pin the ones to keep at the top (of the list and of the graphs).
  Readings that have not changed for a few seconds are greyed out, and when the window loses focus held keys
  and buttons are recorded as released (their releases go to another window).
- **Graphs**: a lane per checked channel (sticks get a stick plot next to their graph). Every graph shares
  one clock, window, cursor and view (`PlotGroup`): hovering shows every graph at the same moment, Ctrl +
  wheel zooms the time, dragging pans back through the last minute (and freezes), double-click returns to
  live. **Freeze** stops the graphs while capturing goes on. The scale is each control's own range (−1…1
  sticks, 0…1 triggers and pressure), fitted to the data, or set by hand. **Presets** graph the channels of
  a controller, the mouse, the keyboard, motion sensors, racing, flight or XR hardware — now and as they
  appear. **Raw**, **Calibrated** or **Raw + calibrated** shows pad axes and sticks as the hardware reports
  them, after their device's calibration (`DeviceProfiles`: per-axis calibration and inversion, as the runtime
  applies them; the dock uses the project's device profiles and what the Calibration tab applied), or both
  overlaid. A **trigger** freezes the graphs when the selected channel rises above or falls
  below a threshold, with that moment marked in the middle.
- **Statistics** of the selected channel, since capture started: value, minimum, maximum, mean, standard
  deviation, RMS, arrival rate (labelled as events reaching Godot, or as the polling rate for sensors),
  samples, how long ago the last one came, and the gaps between arrivals: minimum, median, P95, P99 and
  maximum (`CaptureChannel.Gaps()`).
- The **event log**: the newest samples (time, gap since the channel's previous sample, channel, value),
  filterable, following the latest or held still to read.

Summary cards show the devices, channels, samples (with how full the log is and how many samples it
overwrote — `LogTotal`, `Overwritten`) and capture time. **Capture** sets what is captured (listen, motion
sensors (and pad touchpads: the number of fingers, each finger's position and pressure), keys, XR trackers — poses, controller inputs and hand tracking, polled once a frame, devices named
`xr:<tracker>`); **Export** saves the log as CSV or JSON or copies a summary. `ShowChannels`,
`ShowStatistics` and `ShowLog` show or hide the panels. `SaveState()` and `RestoreState()` keep the view —
panel sizes, the channels graphed and pinned (they open again when they next appear), preset, window,
scale, values, device filter, selected channel and collapsed groups; the dock keeps it per project.

## Calibration

![Calibration workspace with its device and target selectors](assets/editor/workspace-calibration.png)

`CalibrationSession` guides one control through two steps. **Rest**: leave it alone; its resting value
and noise are measured, and touching it starts the step again. **Range**: move it to its ends until the
range is covered (or `Finish()` accepts what was reached). Targets: `Stick` (the rest point, that is the
drift, and the edge in every direction), `Trigger`, `Pedal` (resting value, often 1 or −1, and full
travel), `Wheel` (centre and both locks), `Gyroscope` (the bias while lying still; rest step only), any
other `Axis`, `Touchpad` (a pad's touchpad: the edges a finger really reaches, mapped to 0 and 1 with a
`RemapModifier`; touches only — lifting the finger is not a reading), `Accelerometer` (lying still, then each of its six sides facing down: offset and scale per
axis, gravity at rest, the axis gravity points along), `Magnetometer` (handheld; turned every way: the
hard-iron offset and soft-iron scale per axis) and `PenPressure` (hovering, the lightest touch that
registers and the hardest press; it waits for `Finish()`). Triggers and pedals also give an
`ActivationPoint` and a `ReleaseHysteresis`, pedals the raw end where they saturate, wheels their
`Asymmetry`. Sensors and pens are calibrated on their bindings, not in device profiles (`CreateModifiers()`): an
accelerometer or magnetometer gets a `RemapModifier` applying the offset and scale the wizard previews, keeping
the sensor's unit (m/s² stays m/s²) and not limiting readings beyond the range turned through
(`SensorCorrection()`); a pen a `CalibrationModifier` plus a `DeadzoneModifier` at its activation point.

C# tools can drive the session directly. To calibrate without code, open
[Calibration](reference/editor/calibration.md) in the Enhanced Input dock.

```csharp
var session = new CalibrationSession(CalibrationTarget.Pedal, device: 0, axes: 2);
session.Start();
// every frame:
session.UpdateFromJoypad(delta);             // or UpdateFromUser(user, delta), or Update(reading, delta)
label.Text = session.Instructions;           // "Take your foot off the pedal." …
bar.Value = session.Progress;
if (session.Stage == CalibrationStage.Done)
{
    CalibrationResult result = session.Result;
    result.ApplyTo(deviceProfile);           // per-axis (min, centre, max); pedals that read downwards are inverted
    ResourceSaver.Save(deviceProfile, "user://input/pedals.tres");
}
```

A `CalibrationResult` (rest, noise, min, max, coverage, drift, `SuggestedDeadzone`, `Inverted`,
`GyroBias`) writes into the existing calibration pieces:

| Into | How |
|---|---|
| `DeviceProfile` | `result.ApplyTo(profile)`: per-axis calibration (and inversion), applied to every event from a matching device before anything else sees it |
| `CalibrationModifier` | `result.ApplyTo(modifier)` or `result.CreateModifiers()` (plus a `NegateModifier` for pedals that read downwards) |
| `DeadzoneModifier` | `result.ApplyTo(deadzone)`: `Lower` = drift + 4 × noise + a margin |
| `DeadzoneModifier` with `Adaptive` | `result.ApplyTo(modifier, user, binding)`: seeds the learned centre and jitter and sets `FreezeLearning` |
| `GyroCalibrationModifier` | `result.ApplyTo(modifier, user, binding)`: seeds the bias, so the first reading is already corrected |

The seeding writes the live memory of the modifier on the user's binding (with the action, the memory of that
action's use of a shared binding). `user.Diagnostics.GetModifierMemory(binding, modifier, action)` gives a copy to
look at: diagnostics observe, never steer.

`CalibrationWizard` is a guided screen around a session, in five steps — **select** the device, target and
control; **rest**; **range**; **validate**; **save** — with the step, its instructions, progress and a
checklist on the left, the raw reading next to the **corrected preview** in the middle, and the results on
the right: what was measured next to what is proposed (centre offset, range, drift, noise, circularity,
coverage, estimated resolution, inversion, deadzone), with the inner and outer deadzone to preview.
Validation passes when the corrected preview rests at the centre and reaches its full range (a stick: its
edge in 95 % of the directions). **Apply**, **Revert** and **Reset** manage what is applied (`AutoApply`
applies a finished calibration at once, as games usually want); the dock's **Save to device profile…**
writes it into a `DeviceProfile` matching this controller only (its serial number, when it reports one —
`DeviceProfile.Serials`; a unit's profile wins over its model's), the model (its GUID) or every device with
its name, replacing the axes' earlier calibration, and warns when a mapping also calibrates those axes with
a `CalibrationModifier` (it would apply twice). Sensor and pen results are applied on bindings instead:
**Copy** gives the result with the modifiers to use.

Results that are not trustworthy say so: a stick that reached its edge in fewer than 95 % of the directions
is **incomplete** — only its centre is corrected and its circularity is not reported as a measurement
(`RangeMeasured`, `Warning`); a gyroscope that moved while it should have been still is **rejected**
(`Rejected`); a pad's gyroscope that Godot already calibrates (its automatic calibration, on by default in
Godot 4.8) says so (`EngineCalibrates`, `EngineGyroOffset`) and proposes no `GyroCalibrationModifier`, which
would correct it twice; an accelerometer needs all six sides and a magnetometer 90 % of each axis, else they are
incomplete and apply nothing; moving during the rest step restarts it, so deliberate motion never counts as
drift; the resolution is labelled as an estimate (the driver does not report it). The device menu lists the
connected controllers by name (sticks, triggers, wheels, pedals, axes, gyroscope, accelerometer and — on pads
that report one — the touchpad), this
device's own motion sensors (`SourceKey.Handheld`: a phone's or tablet's gyroscope, accelerometer and
magnetometer) and a pen (its pressure; mouse drags, which Godot reports with pressure 1, are not taken for
it). The keyboard and mouse and the touchscreen are listed but greyed out, and hovering one says why: keys
are on or off, the mouse reports movement rather than a position with a resting point, and touches are
screen positions. Pick the **control** too: the left or right stick, the left or right trigger, or any axis by index
(wheels, pedals and throttles often use axes past the standard six). Sticks are shown in stick plots;
triggers, pedals, wheels, axes, sensors and pen pressure in scrolling graphs. `Completed` gives the result, and a
`Profile` set on it is filled in when the result is applied. Add it to a settings menu (it reads `User`'s
raw input when set — the device profile is then already applied, so calibrate raw input to avoid
correcting twice — else Godot's `Input`).

## Output testing

`OutputTester` exercises a device's outputs and logs every command it sends.
The [Devices workspace](reference/editor/devices.md) provides output testing
in the editor. C# tools can also call the tester directly.

```csharp
var tester = new OutputTester();                         // to Godot's Input (or any IHapticsOutput)
tester.Rumble(0, weak: 1f, strong: 0f, seconds: 0.5f);  // one motor at a time
tester.PlayDirect(OutputTester.Pattern("Ramp up"), 0);  // patterns: each motor, both, ramp, pulses, the presets
tester.CycleLight(0);                                    // the light around the colour wheel
// every frame: tester.Update(delta);
tester.SetTriggerResistance(0, TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.5f, 1f)); // false without adaptive triggers
tester.Play(user, HapticEffect.Thud());                  // through a user: its strength setting and routing apply
```

Trigger motors and adaptive triggers reach only outputs that implement them (`IHapticsOutput.StartTriggers`,
`IAdaptiveTriggerOutput`); Godot's own output has neither, and the tester says so in its log. Wheel force
feedback goes through the player (`user.Haptics.SetForceFeedback`) to a backend or `IForceFeedbackOutput`.

## Diagnostics report

`DiagnosticsReport` describes the input setup for a bug report: engine, OS and plugin versions; every device
(name, kind, role, family and prompt style, USB ids, GUID, hardware and usable features, rumble, light,
motion sensors, owner, profile, and every control of its layout with value kind, nature, range and unit);
players with their contexts and priorities; and, when attached, hardware statistics and findings,
calibration results and measured event arrival rates.

Use **Diagnostics Report** to capture the current devices and optional hardware statistics, add notes, and export the report. C# tools can create the same report with `DiagnosticsReport.Capture`, assign `Notes` and `Hardware`, and call `Save` or `ToText`.

Serial numbers identify a person's unit and are left out (also from device ids) unless
`Capture(includeSerials: true)`. The dock's Devices tab exports the same report (**Export report…**,
**Copy report**), and the Debugger tab asks a running game for one.

## Editor dock

With the plugin enabled, the **Enhanced Input** dock sits in the bottom panel. Its top bar names the config
shown (all mapping contexts, or one `EnhancedInputConfig`'s — with **C#** to write its typed class), counts the
project's mapping contexts, actions and configs, shows the error and warning counters (click one to open
Problems), rescans the project and opens a short help. Under it, a strip of workspaces; each has a toolbar and
panes (a list, the main view, an inspector) whose widths you can drag and that are kept per project. Colours come
from the editor theme, so the dock follows dark and light themes and the accent colour.

- **Mappings** — every `EnhancedInputMappingContext` (or one, with the context filter) as a tree: the context
  (its action count and priority, or "Blocks lower contexts"), each action (its mapping count and value kind),
  then each mapping — its input, its [source path](sources-and-devices.md) and [glyphs](prompts-and-debugging.md#glyphs),
  and its modifiers (pink) and triggers (green) as tags, apart from the value kinds (blue); mappings with
  problems are coloured. Search by action, input, group,
  rebind id or modifier; **Expand all** / **Collapse**. The **mapping inspector** edits the selected mapping: its
  action (any action file in the project, or **+** for a new one, saved next to the mapping context); the action's
  **Action type** — *Button* (on or off), *Value* (a value that changes) or *Pass-through* (every input event on
  its own, not only the strongest) — and **Control type**, the shape of its value (Axis1D, Axis2D, Quaternion,
  Pose3D…; a button is Digital). Both change the action itself: a button is the `Digital` value kind,
  pass-through is the `PassThrough` evaluation. Then the binding name (shown in rebinding menus) and the input:
  its path (checked as you type); **▾** beside it opens every input in a list grouped by device — keyboard key
  by key, mouse, any gamepad, joysticks and wheels (a flight stick's stick, twist, throttle and hat; a wheel's
  steering and pedals; every axis and button by number, since which is which depends on the hardware), touch,
  pen, the device's sensors, XR, an eye tracker, MIDI (notes by octave, controllers, drums, pitch bend; with
  `MidiInputBackend`), and this project's own Input Map actions and virtual controls;
  **Gamepad** holds **Generic** (any pad, by position) and one section per make — **Xbox** (the Series X|S
  controller's buttons, with the Elite's paddles), **PlayStation** (the DualSense's: Cross, L2, Create, the
  touchpad, Mute, the Edge's back buttons), **Nintendo Switch** (the Switch 2 Pro Controller's: B at the bottom,
  ZR, C, GL and GR) and **Steam Deck** — whose buttons every controller of that make shares, so a mapping chosen
  there works on all of them (a DualShock 4 as a DualSense, a Joy-Con pair as a Switch 2 pad) and on that make's
  pads only: an Xbox and a PlayStation mapping can put different actions on one button. **XR** likewise holds
  **Generic** (any XR controller, poses, hands) and one section per VR controller — **Meta Quest**, **Valve
  Index**, **Vive**, **Windows Mixed Reality** — with its controls under their own names (a Vive's trackpad, an
  Index's A, B and grip force; Godot's default OpenXR action map), each limited to that controller. A limited
  mapping's glyphs and name follow its controller;
  a stick holds its four directions and two axes, the d-pad its buttons and the wheel its notches (the arrow
  opens them, a click chooses the control itself) — with a search (names from every controller family work:
  *cross*, *lt*, *zr*, *steering*, *hat*; a word matches the start of a word, so *stick* finds no joystick) and
  **Listen** at the top; a path typed into the search that the list lacks (`pad[2]:a`, `key:ctrl + key:s`) is
  offered as is. **Listen** (press a key or button or move a stick; Esc cancels;
  double-clicking a mapping does the same), **Compound** and **Clear** sit beside the label. Clear asks first
  (in a dialog that names the input and says the mapping stays, with no input, and that Ctrl+Z undoes it), and
  can remove the mapping's triggers and modifiers too. Under the input, its
  **Parts** follow the action's control type as soon as it is chosen, one input each: −X and +X for Axis1D, then
  −Y, +Y, −Z, +Z, −W and +W up to Axis4D (two to eight parts); −Pitch, +Pitch, −Yaw, +Yaw, −Roll and +Roll for
  Euler and Quaternion; Position, Orientation, Velocity and Angular velocity for a pose (Heading for a 2D one);
  Origin and Direction for a ray. Each part is tagged in its axis's colour (X red, Y green, Z blue, as the
  Inspector colours vectors, and W purple; a pose's or ray's fields in their own), shows its input and glyph or
  *Not set*, and its tooltip says which way it pushes (−Y is up on a 2D axis, down in 3D; −Z is forward). Click
  one to choose its input from the list, which then offers only what fits it (a button or one axis for −X, an
  orientation for Orientation), Listen there for it, or **Clear** it there (leave it not set). Setting a part of an input that is not compound yet (a
  stick, say) builds the input from parts instead, and the row says so; parts of another shape that have no
  place (the Z parts when the action becomes 2D) are dropped when a part is set. A quaternion's parts give
  pitch, yaw and roll, so the first one set also adds a Rotation Convert modifier (Euler → quaternion), in the
  same undo step. Compound offers presets that fit the control type in one click — WASD, the arrow keys, IJKL
  for two axes; A / D, Left / Right, Down / Up for one; WASD with Q / E or Ctrl / Space for three; the arrows or
  IJKL to look with Q / E or U / O to lean for a rotation; an XR aim or grip pose; an XR aim ray or the mouse
  pointer's ray — or every part one after another, by listening (keys, mouse buttons and the wheel, pad buttons,
  a stick pushed one way) or chosen from the list. Plain keys on one or two axes give `keys:a/d` or
  `keys:w/s/a/d`; anything else the composite (`axis1d(…)` to `axis4d(…)`, `pose(…)`, `ray(…)`), with `none`
  for a part not set yet. What to press is shown under the input. Then groups and the rebind id,
  — a mapping chosen under a make says so under its input ("PlayStation controllers only", with **Any controller**
  to lift it) and is tagged in orange in the tree —
  and three sections, folded until you open them (the choice is kept per project): **Triggers** and **Modifiers**
  as cards (numbered in green and pink, as their tags) — each with its settings in a line, moved up or down or
  removed with its buttons, edited in the Inspector with a click — with **Add modifier** and **Add trigger**: a
  list grouped by category (deadzones and calibration, response curves, scale and sensitivity, smoothing, axes
  and space, position and movement, rotation; press and release, timing, several actions, motion and pointing,
  code; your own last), a line on what each does, a search by name or by purpose (*drift*, *double tap*) and a
  category filter. Modifiers are those that work on the action's control type. Then **Glyph
  selection** (below and in [glyphs](prompts-and-debugging.md#glyphs)), in two parts: *Preview in this editor*
  (pack, layout family, preview size, style, tint: only how the dock draws glyphs) and *Saved on this mapping*
  (its glyph override, tint and flair, which the game's prompts use). Selecting a context
  or an action shows its summary and **+ Mapping**. Drag an input to reorder it, into another action's group to
  give it that action, or onto a mapping context to move it there; drag an action's row to move all its inputs
  at once. Drop an action file from the FileSystem dock (or a row of Actions) on a mapping to set its action, or
  on a mapping context or an action's row to add a mapping for it. Delete removes the selected mapping. The
  toolbar adds actions, mapping contexts and mappings and imports the Input Map.
- **Actions** — the action library: every action with its type (*Button*, *Value · Axis2D*, *Pass-through ·
  Axis2D*…), how many mappings use it, in which mapping contexts, and its evaluation. The **action inspector**
  edits its display name, stable id (the name code, recordings and saved settings use), action type and control
  type (as in the mapping inspector), evaluation, *Consume input* and *Trigger when paused*, the settings its
  value kind adds (ownership for structured kinds; a summary of an enum's options and an
  integer's rounding), and lists **Used in mappings**, each a jump to the mapping. **+ Mapping** maps the
  selected action in the chosen mapping context.
- **Problems** — what `BindingValidator` finds (below): filters for all, errors, warnings, info and
  *Intentional*; counts; a table of severity, rule, resource and context. **Issue details** show the message and
  where it is, **Go to mapping**, and **Mark intentional**: the issue is still checked but kept out of the way —
  listed under *Intentional* and left out of the counters — and the mark is saved in its mapping context
  (`IntentionalIssues`; for an action's own issue, in the action), so it travels with the project. **Restore**
  undoes it.

Double-clicking an action, mapping context or config in the FileSystem dock (or opening a mapping in
the Inspector) shows it in the dock. Edits made in the Inspector show up in the dock at once, and every
change in the dock can be undone and is saved at once.

- **Devices** — hardware identification, capabilities and output testing. The list on the left has the
  joypads connected now, then every model of the **device catalogue** (`DeviceCatalog`: gamepads, handhelds,
  desktop and touch, specialty, XR — searchable and filtered by group; a model connected now is marked). A
  connected device is measured live; a model that is not connected is **previewed** at rest — its drawing, what
  the model has, its controls and its glyphs (a connected model opens the connected pad). Pick a device for its
  name, device index, USB ids and prompt style (hover for the GUID and the role guessed from its name), its
  status (Connected, Not connected, or an available class), a **live drawing** of it
  (`DeviceVisualizer`, drawn from what its layout describes: a controller silhouette whose sticks, triggers
  and buttons follow the hardware — face buttons in the pad's own style, a touchpad and back buttons only
  when it has them —, a wheel with its pedals, a flight stick with twist, throttle and hat, every axis and
  button for anything else; the keys held and the most held at once (a rollover test), the mouse buttons,
  movement and wheel; touches; a pen's pressure, tilt and eraser), its **capabilities** with what the
  hardware has next to what the driver lets Godot use here, the **measured** drift and circularity of each
  stick and the estimated resolution (circularity stays "incomplete" until 95 % of the directions are
  reached), **output testing** (each motor with its level, duration, patterns, stop, light colours and a
  colour cycle), the **Report** menu, and — under **Controls** — every control of its layout
  (`InputDeviceLayout`: path, value kind, range and unit) with what was measured for it (arrival rate, rest,
  noise, range; see [hardware diagnostics](#hardware-diagnostics)). Double-click a control to use its path
  for the selected mapping. **Prompt preview** shows a glyph family's glyphs as prompts draw them. The drawing
  also has single Joy-Cons, a remote with its nunchuk, handhelds (a screen between the controls, trackpads when
  there are some), a Playdate, an arcade stick and XR controllers; a pad with a light gets a light bar in the
  colour last sent to it.
- **Live input** — real-time readings of every channel and raw event inspection
  ([live input capture](#live-input-capture)). The dock remembers which panels are shown, per project.
- **Calibration** — the guided [calibration wizard](#calibration).
- **Profiler** — why the game reacted: switch on **Profile live input**, pick mapping contexts on the left, and
  use any device. The editor's input runs through those contexts in a player of its own, recorded tick by tick
  ([input profiler](#input-profiler)). The actions recorded are listed under them; pick one. Stat cards show the
  ticks recorded, events per tick, the evaluation time and the worst input-to-action delay; the **action
  timeline** shows its raw input, modified value and triggers over time (scrub it; *Follow* keeps the newest
  tick); **evaluation events** lists the ticks where it raised events, newest first; and **selected
  evaluation**, on the right, shows the pipeline at the chosen moment as numbered stages
  (`InputPipelineView`) — the raw source (after the
  device profile), each binding modifier with its output, the binding's triggers, context arbitration (context,
  priority, the bindings left out and why), the action's modifiers and triggers, and the action with its phase,
  events and end reason. *Clear* forgets the ticks; *Copy trace* copies the action's as text. Off until switched on.
- **Recordings** — open a recording (its ticks, duration and inputs on the left, with the ticks that had input:
  double-click one to replay up to it), pick mapping contexts, and replay it — restart, step, play at 0.25× to
  4×, or seek — with every replayed tick profiled, in the same layout as the Profiler
  ([above](#inspecting-and-replaying-captured-sessions)).

The Debugger panel's **Enhanced Input** tab profiles the running game ([input profiler](#input-profiler)).

## Validation

`BindingValidator.Validate(contexts)` checks a set of contexts together and returns issues as
errors, warnings or notes:

- bindings without an action or input, empty modifier and trigger slots;
- condition triggers (chords, blockers) and macro steps that point to no action or condition, or to actions bound nowhere;
- one input driving two plain actions in the same context;
- a rebind id used by two different actions in one context;
- actions without a name, or two different actions with the same name;
- a one-axis input bound to a 2D or 3D action without a swizzle;
- a composite input nesting composites deeper than players read (`source-too-deep`; it cannot be saved either);
- an input that is not one (`invalid-source`): a sentinel joypad button or axis (`Invalid`, `SdlMax`, `Max`), a side
  on a key that has none, an index below −1, a composite whose part count does not fit its mode — it has no
  [source path](sources-and-devices.md#source-paths);
- resources that hold themselves: a composite input among its own parts (`source-cycle`; it reads nothing), a
  Branch modifier in its own chains (`modifier-cycle`; met inside itself it passes its value through), a macro
  inside itself (`sequence-nested-cycle`), a condition inside itself (`condition-cycle`), a trigger group inside
  itself (`trigger-group-cycle`; it stays idle) — each with the path;
- a trigger group with no enabled trigger (`empty-trigger-group`; it acts as an empty set, triggered whenever its value
  is non-zero, and a blocker group never blocks), with the triggers inside a
  group checked as a set's are;
- action events that fire their own action again when it starts, triggers, completes or is canceled
  (`action-event-loop`; players skip the event that closes the
  loop). `InputBindingLayout.Validate` checks the same with each layout's own events, and runs these checks on
  each layout's resolved bindings, reporting what the layout brings on the binding it concerns;
- actions that read each other in a loop (`action-read-cycle`, a note): within the loop one sees the other as it
  was at its previous evaluation;
- a stage of the project's own that throws when the validator reads it (`stage-threw`, an error): its `Role`,
  `ReadsOtherActions`, `CollectActions`, `SupportedFieldsFor`, `Describe` and the like. The binding is reported once,
  with what threw, in place of what its walk had found; the other bindings are still checked. Players leave such a
  binding out until it compiles ([when a stage of your own fails](modifiers.md#when-a-stage-of-your-own-fails)).

A binding fired by a macro needs no input of its own. Bindings are compared with the others of their
context only where they read a common channel, so validating hundreds of bindings stays quick.

Running it in a test keeps a project's contexts clean:

Run the dock's **Problems** validation on the Gameplay and Menu resources and fix error entries. The equivalent C# test calls `BindingValidator.Validate` with both resources and asserts that none of the issues have severity `IssueSeverity.Error`.

## Performance

- **Compiled bindings.** A player reads its active bindings once — action, effective source, the
  channels the source reads, modifier and trigger lists — and reuses that until something changes:
  contexts added or removed, a priority change, rebinding, a control scheme switch, or bindings added to or
  removed from an active context, and any edit to an action, binding, source or built-in modifier or trigger
  in use, made in place or by replacing it (see [ownership and live edits](ownership.md)). After editing a
  condition, a macro's steps or a trigger group's list in place, call `user.RefreshBindings()`.
- **Selective evaluation.** An event evaluates actions that read its channels and their dependents. Timers, custom extensions and mutable resource stages continue to run when needed. Settled actions can skip evaluation until affected input or policy changes wake them. Each tick processes up to 128 queued event steps before the final sample. Remaining changes stay queued. See the [runtime architecture](architecture.md#6-verification-and-performance) for benchmark results.
- **Profiling and diagnostics are opt-in.** Without a profiler or hardware monitor attached the pipeline
  does no tracing work and allocates nothing for it (checked by the allocation benchmark above and
  `ProfilerTests.Profiling_Disabled_AddsNoAllocationsToATick`).
- **Signals.** Set `user.EmitActionSignals = false` when the user only needs C# subscriptions through `user.On` or the `user.ActionEvent` stream. Those callbacks still run.

## Safety

- `Tick` called from inside a tick — from a trigger, modifier or event callback — is ignored (once
  with a warning; counted in `user.Diagnostics.ReentrantTicksIgnored`), so state never advances half-way through an
  evaluation.
- A chord cycle (A waits for B, B waits for A) cannot hang: each action sees the other's previous
  phase, so neither fires.
- Timers use the tick's delta: holds and taps take the same real time at 4 or 1000 ticks per
  second; zero or negative deltas do not advance them.
