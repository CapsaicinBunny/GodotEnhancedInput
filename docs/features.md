# Supported features

What this release of Godot Enhanced Input does, how far each part is checked, and what still needs a person with
the hardware. Every "tested" entry has headless tests that run in CI on Windows, Linux and macOS (the
requirement IDs link the [design](design.md) to those tests).

| Mark | Meaning |
|---|---|
| ✅ | Implemented and covered by headless tests |
| 🔌 | Implemented; needs a check on real hardware (see the [checklist](platforms-and-hardware.md#hardware-checklist)) |
| ⚙️ | Implemented as an interface; needs a platform or vendor plug-in (Godot has no API for it) |
| — | Not included |

## Actions and evaluation

| Feature | Status | Notes |
|---|---|---|
| Typed actions: digital, 1D, 2D, 3D, 4D, quaternion, Euler | ✅ | ACT-1, VAL-1…3 |
| Structured actions: integer, enum, 2D and 3D poses, rays, touch contacts, pen samples, skeletons (XR hands and bodies), custom device records — flags apart from numbers, one coherent sample per reading, ownership policies (owners held until the final sample by default), release velocity, partial poses, strict typed conversions, field-targeted modifiers and triggers | ✅ / 🔌 | STV-1…36, [structured values](structured-values.md); real XR, pen and touch-pressure hardware is on the [checklist](platforms-and-hardware.md#hardware-checklist) |
| Accumulation of several bindings (strongest, sum; rotations composed) | ✅ | |
| Binding contexts: priority, per-channel consumption, blocking, ignore-held-until-released | ✅ | CTX-* |
| A key held while hidden counts as held when it returns (no fresh press) | ✅ | EVT-11 |
| 28 modifiers incl. rotation conversion, offset and smoothing | ✅ | [Modifiers](modifiers.md) |
| Triggers incl. chords, tap/hold, multi-tap, toggle, dwell; combos as macros | ✅ | [Triggers](triggers.md) |
| Trigger progress: how far each hold, tap, multi-tap, pulse, dwell, buffer and cooldown trigger has come (time, count, fraction), groups included, allocation-free; custom triggers report their own | ✅ | Tests; [trigger progress](triggers.md#trigger-progress) |
| Pulses missed in a long frame: catch up (default) or skip | ✅ | Tests; `PulseTrigger.MissedPulses` |
| Phases and events (started, ongoing, triggered, completed, canceled) with timings | ✅ | |
| Every input event evaluated in order within its frame; time split at each change | ✅ | EVT-8, EVT-10 |
| Held actions fire once per frame; one-shots stay triggered to the frame's end | ✅ | EVT-9 |
| Evaluation policies: continuous, on change, event-driven, pass-through, tracked | ✅ | API-5 |
| Analog turning points within a frame (thresholds crossed and recrossed) | ✅ | ANA-1 |
| Events carry binding, exact channel, device, timestamp, end reason | ✅ | API-4 |
| Shortcuts on actions, text-path bindings, binding helpers | ✅ | API-1 |
| Stable ids with former ids; input configurations; contexts by id | ✅ | API-2, API-3 |
| Context handles, scopes tied to nodes, per-action enable | ✅ | API-6 |
| Arrival times within a frame | ✅ / 🔌 | Godot gives events no timestamps; times are arrival times, as fine as Godot delivers events (agile event flushing helps) |
| Cut-off input ends canceled with a reason (focus, suspend, disconnect, reassign, context, control scheme, rebind, pause, tracking, system) | ✅ | CUT-1…3 |
| Stuck keys released when Godot no longer holds them | ✅ | CUT-2 |
| Callbacks, polling, event stream, Godot signals, injected input | ✅ | |
| Auto, process, physics and manual ticking | ✅ | GD-2 |
| Allocation-free steady ticks; worst case 32 events/frame over 1000 bindings ≈ 2.5 ms (debug) | ✅ | PRF-1…3 |

## Sources and devices

| Feature | Status | Notes |
|---|---|---|
| Keys (physical, logical, label), mouse buttons, wheel, motion, position | ✅ / 🔌 | Non-QWERTY layouts and high-DPI mice need a check |
| Joypad buttons, axes, sticks, raw indices, half axes | ✅ / 🔌 | |
| Composites, text paths, InputMap actions, `InputEventAction`, virtual controls | ✅ | SRC-* |
| Pen pressure, tilt, eraser | ✅ / 🔌 | |
| Motion sensors (pads, handheld) | ✅ / 🔌 | What Godot reports varies by pad and OS |
| Device registry, roles, device profiles (calibration, inversion, names) | ✅ | DEV-1…2 |
| Persistent identity across reconnects (serial, else model), cable ↔ Bluetooth, ownership by identity | ✅ / 🔌 | DEV-5…9; which pads report serials needs a check |
| Doubtful returns of identical serial-less pads: automatic or ask | ✅ | DEV-8 |
| Device switching with fallback; lost/regained signals | ✅ | DEV-6 |
| Controller families (Xbox, Elite, DualShock, DualSense, Edge, Switch Pro, Joy-Con, Steam Deck, Steam Input) | ✅ / 🔌 | FAM-1; detection by name and USB ids |
| Backend devices with persistent ids, namespaces, replacement | ✅ | BKD-1, BKD-2 |
| Backend contract: work posted from a backend's own thread, hardware timestamps within a tick, device features at connect | ✅ | Tests; [writing a backend](backends.md) |
| Device layouts: control descriptors (path, kind, range, nature, unit, noisy, tracked) | ✅ | API-7 |
| Wheels, pedals, flight sticks, throttles (through profiles or backends) | ✅ / 🔌 | |
| XR controllers and head: poses as position, quaternion, Euler, velocities | ✅ / 🔌 | Simulated trackers in tests |
| XR hand tracking (joints, pinch, grab) and face (eye gaze, blinks, jaw) | ✅ / 🔌 | |
| Tracked values: identity/origin are readings; tracking loss cancels; `user.Read<InputSample>(action)` | ✅ | TRK-1 |
| Desktop eye trackers (Tobii and similar) | ⚙️ | `IEyeTracker` adapter around the vendor SDK; a mouse simulator is included |

## Output

| Feature | Status | Notes |
|---|---|---|
| Rumble, haptic effects (envelopes, repeats, loops), mixing and priorities | ✅ / 🔌 | HAP-1…2 |
| Haptics follow ownership; transfers stop the old owner first; resistance and forces released too | ✅ | HAP-2, HAP-3 |
| Joypad lights (capable pads only) | ✅ / 🔌 | |
| Handheld (phone) vibration | ✅ / 🔌 | One buzz per finite effect, not part of the motor mix |
| XR per-hand vibration with frequency | ✅ / 🔌 | |
| Trigger rumble (impulse triggers) | ⚙️ | `IHapticsOutput.StartTriggers`; only to pads with trigger motors |
| Adaptive trigger resistance (DualSense) | ⚙️ | `IAdaptiveTriggerOutput`; only to pads with adaptive triggers |
| Wheel force feedback | ⚙️ | `InputBackend.SetForceFeedback` or `IForceFeedbackOutput` |

## Users, touch, rebinding, prompts, tools

| Feature | Status | Notes |
|---|---|---|
| Local multiplayer: users and routes, pad claims and reconnection, joining (`InputJoinAdapter`), per-user contexts and profiles | ✅ / 🔌 | PLR-*, phase 3 user tests |
| Touch sources, gestures, on-screen stick, buttons and drag zone, safe area, editable layouts | ✅ / 🔌 | Needs a real touchscreen |
| Rebinding: slots, conflicts, capture, composite parts, named profiles, presets, safe writes | ✅ | MAP-* |
| Rebinding sessions for settings screens: preview, undo, apply, cancel (also when the screen closes) | ✅ | Tests; [settings screens](rebinding.md#settings-screens-apply-undo-cancel) |
| Binding layouts: sparse per-property overrides of bindings and actions, inheritance, added and disabled bindings, switching that keeps unchanged bindings' state, validation; the player's layout kept in their profile; edited in Actions & Layouts, Mappings and Graph | ✅ / 🔌 | LAY-1…10; the editor views not yet all checked by hand |
| Control schemes, player settings, hold-to-toggle, accessibility presets | ✅ | MDE-* |
| Prompts: names in the layout's labels and pad styles; icon sets; glyphs (Kenney, CC0) | ✅ | PRM-6 |
| One signal to refresh prompts from (`InputUserPrompts.Changed`), with a version for polling | ✅ | Tests |
| Menus driven by one user's actions (`InputUIAdapter`): navigate, submit, cancel, scroll; focus per user for split screen; a context that keeps gameplay quiet | ✅ / 🔌 | Tests, with Godot's GUI dispatch; a real split-screen menu not yet tried by hand |
| Text dump and F3 debug overlay | ✅ | DBG-* |
| Recording and replay of input (events, controls, sensors, cut-offs, arrival moments), repeatable under the [stated conditions](recording-and-tools.md#recording-and-replay); not a restore of runtime state | ✅ | REC-1…2 |
| Testing gameplay input: `InputTester` (a host ticked by hand on its own clock, keys, pads, mouse, virtual devices) and immutable frame captures | ✅ | Tests; [testing gameplay input](recording-and-tools.md#testing-gameplay-input) |
| Binding validator | ✅ | EDT-1 |
| Editor dock: edit mappings, drag to reorder or move them between mapping contexts, every action file, config filter, double-click to reveal, problems, live device inspector | ✅ | Checked by hand in the Godot 4.8 editor (grouped mappings, dragging, creating actions, a DualShock 4 in the device inspector) and headless (reveal, moves, undo, file drops) |
| Left / right Shift, Ctrl, Alt and Meta (`key:left_shift`) | ✅ | Tests; listening checked by hand |
| Three creatable assets (action, mapping context, config); Inspector *Add …* menus and typed input paths for everything inside them | ✅ | The grouped *Create New Resource* entry checked by hand in Godot 4.8; the Inspector menus checked in a headless editor |
| Installing the addon into another project | ✅ | Checked by hand in the Godot 4.8 editor |
| Input buffering: `TryConsumeBufferedTrigger`, `HasBufferedTrigger`, `BufferTrigger`, input time | ✅ | Tests |
| Cooldown, direction-sector and release-velocity triggers; double-click distance; a macro's step tolerance | ✅ | Tests |
| Opposing inputs (SOCD rules) on key axes and composites | ✅ | Tests |
| Adaptive deadzone and spring-damper modifiers | ✅ | Tests |
| Fused orientation (`pad:orientation`, `device:orientation`) | ✅ / 🔌 | The filter and the source are tested with fed sensor values; real pads and phones not yet tried (axis signs) |
| Loop frame views (physics / process edges without loss or doubling) | ✅ | Tests |
| Scene-local mapping contexts (`EnhancedInputContextNode`) | ✅ | Tests |
| InputMap importer and output bridge | ✅ / 🔌 | Tests; the dock's import button not yet tried by hand |
| Project settings | ✅ / 🔌 | Registered and applied in tests; the Project Settings page not yet checked by hand |
| Inspector dropdowns for actions, contexts, configs and ids | 🔌 | Editor only; not yet checked by hand |
| Split-screen pointer routing and window routing | ✅ / 🔌 | Tests with controls and a window; real split-screen and native windows not yet tried |
| `InputUserNode` with its own host for editor plugins and tool scripts | ✅ / 🔌 | Runs on its own in tests; not yet tried inside an editor plugin |
| GDScript API | ✅ | Called through Godot in tests |
| Typed C# generated from a config | ✅ / 🔌 | Generator tested; the demo's class compiles and resolves; the editor buttons not yet tried by hand |
| Input profiler: the whole pipeline per tick (raw values, every modifier stage, each trigger's phase, consumed and blocked bindings, context priorities, arrival times, final values, events), opt-in and allocation-free when off; JSON traces | ✅ | TOOL-1…6 |
| Profiler view with an interactive timeline (raw, modified, triggered), in games and in the editor | ✅ / 🔌 | Built and read in tests; drawing and scrubbing not yet checked by hand |
| Live profiling of the running game from the editor's Debugger panel; device report on request | 🔌 | Editor and debugger session only; not yet checked by hand |
| Measured event arrival rates per device (labelled; hardware polling rate and end-to-end latency are not measurable from Godot's events) | ✅ | TOOL-5, TOOL-11 |
| Calibration: sticks, triggers, wheels, pedals, gyroscopes (rest, drift, noise, range, bias) into device profiles, calibration modifiers, deadzones, adaptive deadzones and gyro calibration | ✅ / 🔌 | TOOL-7…10 with fed readings; real worn sticks, wheels and pedals not yet tried |
| Calibration wizard (game settings screen and the dock's Calibration tab) | ✅ / 🔌 | Session and results tested; the screen not yet checked by hand |
| Hardware diagnostics: per-control range, drift, noise, jitter, measured sample rate, findings | ✅ / 🔌 | TOOL-11; real hardware not yet tried |
| Stick plots (trail, outline, circularity error, resolution estimate, drift, measured rate) and value graphs, in the Live input tab and the calibration wizard | ✅ / 🔌 | TOOL-18…20; the Calibration tab checked by hand with a DualShock 4 |
| Live input capture of every device (pads, wheels, pedals, sticks, sensors of pads and phones, mouse, keys, touch, pens) with statistics, graphs (scales, time axis, hover readout) and a sample log exported as CSV or JSON; the dock's Live input tab | ✅ / 🔌 | TOOL-21…24; the tab not yet checked by hand |
| Devices workspace: identification, hardware vs usable capabilities, a live drawing from the device's layout (gamepad, single Joy-Con, remote and nunchuk, handheld, Playdate, arcade stick, wheel, flight stick, XR controllers, generic, keyboard and mouse with rollover, touch, pen), measured drift, circularity and estimated resolution, output testing, every control with measurements, a prompt preview; a catalogue of 35 models previewed without the hardware | ✅ / 🔌 | TOOL-29 (measurements, rollover), TOOL-40 (catalogue); drawings checked in the editor, not each against its hardware |
| Live input: three panels (channels, graphs, statistics) and a collapsible log; shared graph cursor, zoom and pan, freeze, presets, triggered capture, pinning; gap percentiles, RMS, log usage; held keys released on focus loss | ✅ / 🔌 | TOOL-25…28; the tab not yet checked by hand |
| Guided calibration: steps, raw vs corrected preview, validation, apply / revert / reset, incomplete and rejected results, model or name-wide profiles, double-calibration warning | ✅ / 🔌 | TOOL-30…31; the screen not yet checked by hand |
| Profiler tab: live editor input through chosen mapping contexts, numbered pipeline stages, tick processing time, events per tick, input-to-action delay | ✅ / 🔌 | TOOL-32; the tab not yet checked by hand |
| More calibration: accelerometer (six sides), magnetometer (hard and soft iron), pen pressure (activation, hardest press); trigger activation and release hysteresis, pedal saturation, wheel asymmetry | ✅ / 🔌 | TOOL-33…37 with fed readings; real sensors and pens not yet tried |
| Unit device profiles (by serial number) over model profiles | ✅ | TOOL-38 |
| Pad touchpads (Godot 4.8): finger positions, pressure and count as sources, recorded and replayed; in Live input, the Devices drawing and calibration (edges reached) | ✅ / 🔌 | DEV-11…13; not yet tried with a DualShock 4 by hand |
| Godot 4.8's own gyroscope calibration respected (no second correction) | ✅ | DEV-14 |
| Live input: raw / calibrated / both, remembered view, XR trackers (poses, inputs, hands) | ✅ / 🔌 | TOOL-39…40; XR not tried with a headset |
| Output testing: each motor, patterns, ramps, trigger motors, adaptive triggers, lights, handheld vibration | ✅ / 🔌 | TOOL-12…13 with a recording output; real pads not yet tried |
| Recording tools: summaries, readable listings, slicing, trimming, step / seek / play replays with the profiler | ✅ / 🔌 | TOOL-14…15; the dock's Recordings tab not yet checked by hand |
| Shareable diagnostics report (text or JSON; serial numbers left out unless asked for) | ✅ | TOOL-16…17 |

## Platforms

| Platform | Status |
|---|---|
| Windows, Linux, macOS | ✅ CI runs the whole suite headless; 🔌 real devices |
| Android, iOS | 🔌 Expected to work; not yet tried on a device |
| Web | Depends on Godot's C# web export |
| Consoles | Through a porting partner's input layer |

## Not included

| | |
|---|---|
| Sensor fusion (gyro + accelerometer into an orientation) | — (use a platform's fused orientation, or a backend) |
| Network input / rollback | — |
