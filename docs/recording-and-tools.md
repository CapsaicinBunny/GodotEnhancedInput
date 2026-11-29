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

```csharp
player.StartRecording(notes: "level 3, seed 42");
// … play …
InputRecording recording = player.StopRecording();
recording.Save("user://replays/bug_1234.json");

var loaded = InputRecording.Load("user://replays/bug_1234.json");
player.StartReplay(loaded);                 // each tick now plays one recorded tick
player.ReplayFinished += () => GD.Print("done");
```

- During a replay the recorded time step replaces the one the player is ticked with, and live
  input (events, on-screen controls, injections from code, backend devices, and live cut-offs such
  as focus loss or an unplugged pad) is ignored.
- Everything goes through one ordered stream: events, virtual controls, injections, backend device
  controls (with whether they are tracked), motion sensor samples (polled before the frame is
  closed, so they replay in the same frame), and cut-offs with their reasons (focus lost, device
  lost, tracking lost, `ClearRawInput`). Each input also keeps the moment within its tick it arrived
  (`At`), so time-based triggers replay the same.
- Raw input is cleared when a replay starts, and whatever the replay still holds is released (as
  `InputEndReason.Replay`) when it ends or is stopped. For an exact match, start recording while
  nothing is held (a level start, a menu) and replay into a player with the same contexts, mode,
  profile and settings. Context and mode changes made by game code are not recorded.
- Godot's InputMap state, which the player polls itself, is not recorded and not polled during a
  replay.
- `recording.ReplayInto(player)` plays a whole recording at once (tests).
- `StopReplay()` ends early. `IsRecording`, `IsReplaying` and `ReplayPosition` report progress.

The file is compact JSON: one entry per tick with its time step and inputs.

## Inspecting and replaying captured sessions

`RecordingInspector` reads a recording without playing it:

```csharp
RecordingSummary summary = RecordingInspector.Summarize(recording);
GD.Print(summary);                                  // ticks, duration, inputs, per device, dt range
GD.Print(RecordingInspector.ToText(recording));     // every tick with input: "key Space down", "joypad 1 LeftX 0.5"…
var bug = RecordingInspector.Slice(recording, 120, 240);    // ticks 120…240 as a new recording
var tight = RecordingInspector.Trim(recording, margin: 10); // drop the empty ticks before and after
```

Cut where nothing is held: input held before the first kept tick is not in a slice.

`RecordingPlayback` replays a recording into a player under control: `Restart`, `Step` (one tick),
`Play` / `Pause` with `Update(delta)` and a `Speed`, and `Seek(tick)`. Seeking back replays from the start;
replays are deterministic, so a tick always ends in the same state. Attach a profiler to the player
(below) to see the pipeline of every replayed tick. The dock's **Recordings** tab does all of this in the
editor: open a recording, pick the mapping contexts it was recorded with, step, play or seek, and inspect
each tick in the profiler view.

## Input profiler

The profiler records a player's **whole pipeline**, tick by tick, not just the raw device state:

- every input event the tick evaluated on its own, with the moment it reached the player (its arrival
  time, and where in the tick it was placed) and the channels it changed;
- for each action and each step (time passing up to an event, the event, the end of the frame): every
  binding's raw source value, its value after **each** modifier, **each** trigger's phase and the
  combined phase, whether it fired, its mapping context and that context's priority;
- bindings that were left out and why: `Blocked` (and by which context), `Consumed` (and by which
  context), `IgnoredUntilReleased`, `Paused`, `Disabled`;
- the action's own modifiers and triggers, whether it consumes its input, injected input, the final value,
  phase, the events raised, and the end reason of input that was cut off.

```csharp
InputProfiler profiler = player.StartProfiling(capacity: 600);   // keeps the last 600 ticks
profiler.Actions = new HashSet<string> { "move", "jump" };        // optional: only these
// … play …
ProfiledFrame tick = profiler.Latest;
ProfiledAction move = tick.Final("move");
foreach (var binding in move.Bindings)
    GD.Print(binding.Source, " raw ", binding.RawValue, " → ", string.Join(" → ", binding.Modifiers.Select(m => m.Output)));
List<ProfilerSample> timeline = profiler.GetTimeline("jump");     // input, value and phase over input time
GD.Print(profiler.ToText("jump"));                                // readable, one tick after another
string trace = profiler.ToJson();                                 // a shareable trace (InputProfiler.FromJson reads it)
player.StopProfiling();
```

Profiling is **opt-in**. While no profiler is attached (the default) the pipeline does no tracing work and
allocates nothing for it: the tracing hooks are skipped behind a null check, and the allocation benchmark
(`StressTests.ManyActionsAndContexts_TickQuickly_WithoutGarbage`, 0 bytes per tick) and `ProfilerTests.Profiling_Disabled_AddsNoAllocationsToATick`
keep it that way. While attached, the profiler allocates its records, so use it in development builds.
`profiler.Enabled = false` pauses it and keeps what it holds; `IncludeIdle` records idle actions too;
`IncludeSuppressedBindings` (on by default) records left-out bindings.

**Seeing it.** `InputProfilerView` is a control for a game's debug screen or a tool: set its `Player` (or
`Profiler`), pick an action, and scrub its **timeline** (three lanes: *raw input*, *modified* value and
*triggered* phase, with a mark where events were raised) by clicking or dragging. The moment under the
cursor shows as bars: each raw component, the value after each modifier and the final value, with the
context priority, whether the action consumes input, the events and every binding's details. **Copy**
puts the action's recorded ticks on the clipboard as text.

**From the editor.** With the plugin enabled, the Debugger panel has an **Enhanced Input** tab. Run the
project, press **Start profiling**, and every player's pipeline in the running game is profiled and sent
to the editor in batches, shown in the same view. Type action names to profile only those. **Device
report** asks the game for a diagnostics report (below); **Save trace…** writes the received ticks as JSON.
Nothing is profiled until you press start; the game only listens for the request when it runs under the
editor's debugger.

## What is measured (and what is not)

Three things are easily confused; Godot's event delivery can measure only the first:

| | What it is | Measured here? |
|---|---|---|
| **Event arrival rate** | How often input events *reached the player* (per device, from their arrival times on the player's clock) | ✅ `InputProfiler.Arrivals` (`EventArrivalStats`), and per control `ControlStatistics.SampleRate` |
| **Hardware polling rate** | How often the device reports to the computer (125 Hz, 1000 Hz…) | ❌ Not visible: Godot sends a joypad axis only when it changes, coalesces events per frame unless `input_devices/buffering/agile_event_flushing` is on, and does not expose the operating system's report rate. The measured arrival rate is at most a lower bound of it. |
| **End-to-end latency** | Time from a physical press to a visible reaction | ❌ Not visible: events carry no hardware timestamp. Measure it with external equipment (a high-speed camera or a light sensor). |

Every rate the tools show (the profiler, the hardware monitor, the device report, the Debugger tab) is
labelled as a measured arrival rate.

## Hardware diagnostics

`InputChannelMonitor` watches every value a player's devices write and keeps statistics per control:

```csharp
InputChannelMonitor monitor = player.StartHardwareMonitor();
// … let the player use the pad …
ControlStatistics x = monitor.Get(SourceKey.ForJoyAxis(JoyAxis.LeftX, 0));
GD.Print(x.Drift, " ", x.Noise, " ", x.Min.X, "…", x.Max.X, " ", x.SampleRate, "/s measured");
foreach (var finding in monitor.Findings()) GD.Print(finding);   // "joypad #0 axis LeftX drifts: rests at 0.08…"
```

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

`player.StopHardwareMonitor()` detaches it. Without a player (an editor tool), feed it events with
`monitor.Observe(inputEvent, Time.GetTicksUsec())`. Like the profiler it is opt-in:
`RawInputState.Observer` is null by default and costs one null check per value.

## Live input capture

`InputCapture` records raw input from every kind of device into per-channel statistics and a log of samples
with their arrival times:

| Device | Channels |
|---|---|
| Joypads, wheels, pedals, flight sticks | `pad0/LeftX`… and `pad1/axis 7` for axes past the standard six; both sticks as pairs (`pad0/Left Stick`, `pad0/Right Stick`); every button |
| Motion sensors | `pad0/gyroscope` (rad/s), `pad0/accelerometer` (m/s²) of pads that have them; `device/gyroscope`, `accelerometer`, `gravity`, `magnetometer` of a phone or handheld |
| Mouse and touchpad | `mouse/motion` and `velocity` (px, px/s), `position`, `wheel`, buttons; touchpad pan and magnify |
| Keyboard, touch, pen | `keyboard/W`…; `touch/finger 1`, `touch/drag 1`; `pen/pressure`, `pen/tilt` |

Each channel keeps its last value, range, mean, standard deviation, sample count and rate. For event
channels that rate is the measured arrival rate; sensors are polled once a frame, so theirs is the polling
rate and is marked "polled".

```csharp
var capture = new InputCapture();
public override void _Input(InputEvent e) => capture.Observe(e, Time.GetTicksUsec());
public override void _Process(double delta) => capture.PollMotionSensors(Time.GetTicksUsec());
// …
GD.Print(capture.Summary());
capture.Save("user://input_capture.csv");   // one row per sample: time, gap since the channel's previous sample, device, control, x, y, z, unit
```

`InputScopeView` shows it live, in a game's debug screen and in the dock's **Live input** tab:

- a channel list grouped by device with each channel's value, rate and sample count; check a channel to
  graph it;
- a lane per graphed channel. Sticks get a stick plot next to their graph; sticks, triggers, wheel and pedal
  axes and sensors open a lane on their own as they appear. Each graph has a value scale, a time axis, a
  readout of every channel under the mouse, and per channel its current value, range, mean, σ, sample count
  and rate. Sensors, the mouse and touch fit their scale to the data;
- a log of the newest samples (time, gap since the channel's previous sample, channel, value), with a
  filter.

One toolbar row holds Pause (graphs and log stop; capturing goes on), Clear, the time window, a
**Capture** menu (listen, motion sensors, keys), an **Export** menu (**Save log…** as CSV or JSON, **Copy
summary**), toggles that show or hide the **Channels**, **Graphs** and **Log** (`ShowChannels`,
`ShowGraphs`, `ShowLog`), and the channel and sample counts. Collapsed device groups stay collapsed.

## Calibration

`CalibrationSession` guides one control through two steps. **Rest**: leave it alone; its resting value
and noise are measured, and touching it starts the step again. **Range**: move it to its ends until the
range is covered (or `Finish()` accepts what was reached). Targets: `Stick` (the rest point, that is the
drift, and the edge in every direction), `Trigger`, `Pedal` (resting value, often 1 or −1, and full
travel), `Wheel` (centre and both locks), `Gyroscope` (the bias while lying still; rest step only) and any
other `Axis`.

```csharp
var session = new CalibrationSession(CalibrationTarget.Pedal, device: 0, axes: 2);
session.Start();
// every frame:
session.UpdateFromJoypad(delta);             // or UpdateFromPlayer(player, delta), or Update(reading, delta)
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
| `AdaptiveDeadzoneModifier` | `result.ApplyTo(modifier, player.GetModifierMemory(binding, modifier))`: seeds the learned centre and jitter and sets `FreezeLearning` |
| `GyroCalibrationModifier` | `result.ApplyTo(modifier, player.GetModifierMemory(binding, modifier))`: seeds the bias, so the first reading is already corrected |

`player.GetModifierMemory(binding, modifier)` returns the memory of a modifier on an active binding (or,
with a null binding and the action, of the action's own modifier).

`CalibrationWizard` is a ready-made screen around a session: pick the target and the device, follow the
instructions, and watch the reading. The device menu lists the connected controllers by name and this
device's own motion sensors (`SourceKey.Handheld`: a phone's or tablet's gyroscope, whose bias can be
calibrated). The keyboard and mouse, touchscreen and pen are listed but greyed out, and hovering one says
why: they have nothing to calibrate (keys are on or off, the mouse reports movement rather than a position
with a resting point, touches are screen positions, and pen pressure is shaped on a binding with a
`CurveModifier`). Pick the **control** too: the left or right stick, the left or right trigger, or any axis by index
(wheels, pedals and throttles often use axes past the standard six). Both sticks are shown side by side:
the one calibrated has the bright ring, the other follows live for comparison, and clicking a stick picks
it. A stick is shown in a stick plot; triggers, pedals, wheels, axes and
gyroscopes are shown in a scrolling graph. Both follow the device before you press Start, and mark the
measured rest point when the calibration ends. `Completed` gives the result, and a `Profile` set on it is filled in. Add
it to a settings menu (it reads `Player`'s raw input when set, else Godot's `Input`). The dock's
**Calibration** tab uses it and saves results into a `DeviceProfile` resource.

## Output testing

`OutputTester` exercises a device's outputs and logs every command it sends:

```csharp
var tester = new OutputTester();                         // to Godot's Input (or any IHapticsOutput)
tester.Rumble(0, weak: 1f, strong: 0f, seconds: 0.5f);  // one motor at a time
tester.PlayDirect(OutputTester.Pattern("Ramp up"), 0);  // patterns: each motor, both, ramp, pulses, the presets
tester.CycleLight(0);                                    // the light around the colour wheel
// every frame: tester.Update(delta);
tester.SetTriggerResistance(0, TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.5f, 1f)); // false without adaptive triggers
tester.Play(player, HapticEffect.Thud());                // through a player: its strength setting and routing apply
```

Trigger motors and adaptive triggers reach only outputs that implement them (`IHapticsOutput.StartTriggers`,
`IAdaptiveTriggerOutput`); Godot's own output has neither, and the tester says so in its log. Wheel force
feedback goes through the player (`player.SetForceFeedback`) to a backend or `IForceFeedbackOutput`.

## Diagnostics report

`DiagnosticsReport` describes the input setup for a bug report: engine, OS and plugin versions; every device
(name, kind, role, family and prompt style, USB ids, GUID, hardware and usable features, rumble, light,
motion sensors, owner, profile, and every control of its layout with value kind, nature, range and unit);
players with their contexts and priorities; and, when attached, hardware statistics and findings,
calibration results and measured event arrival rates.

```csharp
var report = DiagnosticsReport.Capture();       // the running EnhancedInput (in the editor: Godot's joypads)
report.Notes = "Stick drifts after an hour of play";
report.Hardware = player.HardwareMonitor;
report.Save("user://input_report.json");        // JSON; any other extension saves text
GD.Print(report.ToText());
```

Serial numbers identify a person's unit and are left out (also from device ids) unless
`Capture(includeSerials: true)`. The dock's Live input tab exports the same report (**Export report…**,
**Copy report**), and the Debugger tab asks a running game for one.

## Editor dock

With the plugin enabled, the **Enhanced Input** dock in the bottom panel shows:

- **Mappings** — every `EnhancedInputMappingContext` in the project with its mappings grouped by action
  (one row per action, its inputs under it): action, input
  (as a [source path](sources-and-devices.md), with a device icon), modifiers, triggers, groups and
  rebind id; mappings with problems are coloured. Search by action, input, group, rebind id or
  modifier. The side panel edits the selected mapping: pick its action (any action file in the
  project) or create a new one (saved next to the mapping context), type an input path (checked as you
  type) or press **Listen** and press a key or button or move a stick (Esc cancels), set groups and the
  rebind id, and add, remove or reorder modifiers and triggers (double-click one to tune it in the
  Inspector). Drag an input to reorder it, into another action's group to give it that action, or onto
  a mapping context to move it there; drag an action's row to move all its inputs at once. Drop an
  action file from the FileSystem dock (or a row of the Actions tab) on a mapping to set its action, or
  on a mapping context or an action's row to add a mapping for it. With an action's row selected,
  **+ Mapping** adds another input for that action; double-clicking the row opens the action. The toolbar adds actions, mapping contexts and mappings,
  and when the project has `EnhancedInputConfig`s, shows only one config's mapping contexts. Every
  change can be undone and is saved at once.
- **Actions** — every action file in the project with its value kind, how many mappings use it and in
  which mapping contexts (or "not mapped yet").

Double-clicking an action, mapping context or config in the FileSystem dock (or opening a mapping in
the Inspector) shows it in the dock. Edits made in the Inspector show up in the dock at once.
- **Problems** — what `BindingValidator` finds (below). Double-click one to jump to its binding.
- **Calibration** — the [calibration wizard](#calibration); results are listed and written into a new or
  existing `DeviceProfile` resource.
- **Live input** — every channel of every device, graphed and logged
  ([live input capture](#live-input-capture)): stick plots, graphs of triggers, wheels, pedals and sensors,
  and the log. The toolbar's **Channels**, **Graphs**, **Log** and **Devices** toggles show only what you
  need (the log starts hidden), and the dock remembers them per project. **Devices** shows the device
  inspector under the graphs: pick a device (the joypads connected now, the keyboard and mouse, touch or
  pen) for a one-line summary (hover it for the family, name, GUID, USB ids and features) and every
  **control** it offers (`InputDeviceLayout`: path, value kind and nature, range and unit, noisy, tracked,
  fixed) with what was measured for it while the tab is open (measured arrival rate, rest, noise, range;
  see [hardware diagnostics](#hardware-diagnostics)) and the findings; **Output testing** (a toggle) for
  pads: each motor with levels and duration, patterns, stop, the light colour and a colour cycle; the
  **Report** menu: **Export report…** and **Copy report**. Double-click a control to use its path for the selected binding (or use **Listen** in
  the toolbar to assign whatever you press next).
- **Recordings** — open a recording, pick mapping contexts, and replay it step by step with the profiler
  ([above](#inspecting-and-replaying-captured-sessions)).

The Debugger panel's **Enhanced Input** tab profiles the running game ([input profiler](#input-profiler)).

## Validation

`BindingValidator.Validate(contexts)` checks a set of contexts together and returns issues as
errors, warnings or notes:

- bindings without an action or input, empty modifier and trigger slots;
- chord, chord-blocker and combo triggers that point to no action, or to actions bound nowhere;
- one input driving two plain actions in the same context;
- a rebind id used by two different actions in one context;
- actions without a name, or two different actions with the same name;
- a one-axis input bound to a 2D or 3D action without a swizzle.

Running it in a test keeps a project's contexts clean:

```csharp
var contexts = new[] { GD.Load<EnhancedInputMappingContext>("res://input/gameplay.tres"), GD.Load<EnhancedInputMappingContext>("res://input/menu.tres") };
Assert.DoesNotContain(BindingValidator.Validate(contexts), i => i.Severity == IssueSeverity.Error);
```

## Performance

- **Compiled bindings.** A player reads its active bindings once — action, effective source, the
  channels the source reads, modifier and trigger lists — and reuses that until something changes:
  contexts added or removed, a priority change, rebinding, a mode switch, or bindings added to or
  removed from an active context. After changing a binding **in place** while its context is active
  (its source, modifiers, triggers or groups), call `context.NotifyBindingsChanged()` or
  `player.RefreshBindings()`.
- **No garbage per tick.** Steady-state ticks allocate nothing, including while actions fire their
  events. The test suite checks this with 1000 bindings over 500 actions (about 0.5 ms per tick in a
  debug build on a desktop machine).
- **Busy frames.** Each input event re-evaluates only the actions that read its channels (plus those
  whose triggers read other actions). The worst-case benchmark — 32 key events and mouse motion in
  every frame over the same 1000 bindings — runs at about 2 ms per frame, with intake under 1 µs
  per event (debug build). A tick evaluates at most `MaxStepsPerTick` (128) events one by one; more
  wait for the next tick.
- **Profiling and diagnostics are opt-in.** Without a profiler or hardware monitor attached the pipeline
  does no tracing work and allocates nothing for it (checked by the allocation benchmark above and
  `ProfilerTests.Profiling_Disabled_AddsNoAllocationsToATick`).
- **Signals.** Each action event is also emitted as a Godot signal. If you only use `Bind` and
  `ActionEventRaised`, set `EmitActionSignals` off to skip that work.

## Safety

- `Tick` called from inside a tick — from a trigger, modifier or event callback — is ignored (once
  with a warning; counted in `ReentrantTicksIgnored`), so state never advances half-way through an
  evaluation.
- A chord cycle (A waits for B, B waits for A) cannot hang: each action sees the other's previous
  phase, so neither fires.
- Timers use the tick's delta: holds and taps take the same real time at 4 or 1000 ticks per
  second; zero or negative deltas do not advance them.
