# Godot Enhanced Input

Action-based input for Godot 4 .NET games and applications. Code reads typed **actions** and subscribes
to input events. **Binding contexts** decide which keys, buttons, gestures, or other controls drive those
actions. An `InputUser` lets each input consumer have its own routes, contexts, and profile.

## What it does

- **Typed game actions.** Digital (on/off), 1D, 2D, 3D and 4D values, quaternions and Euler angles;
  several bindings per action, combined by strongest value or by sum.
- **Structured values.** Integers, enum options (by stable id: gear selectors, fire modes), 2D and 3D
  poses, rays, touch contacts, pen samples, whole tracked hands and bodies (skeletons) and custom device
  records — each one coherent sample from one device, with presence, tracking and contact phase kept apart
  from the numbers.
- **Binding contexts with priorities.** Add and remove sets of bindings at runtime. A higher
  context can *consume* the keys it uses, or *block* everything below it (pause menus). A context
  can ignore keys that are already held when it opens.
- **Many sources.** Keys (physical, by code or by label), mouse buttons, motion, position and wheel,
  joypad buttons, axes and sticks (also by raw index), motion sensors of pads and phones, touch,
  multi-finger gestures, pen pressure and tilt, InputMap actions, virtual controls, MIDI notes,
  controllers and drums, controls of backend devices, and composites ("Ctrl + S", two-, four-, six-
  and eight-key axes, any-of) — all with a short text form such as `pad:left_stick` or
  `key:ctrl + key:s`. Mouse motion, scrolling and drags are kept apart from held inputs as amounts per
  tick, so one Look action can take a mouse and a stick.
- **Modifiers** shape values, each with modes rather than near-duplicates: deadzones (axial, radial,
  adaptive) and anti-deadzone; scale (also by screen DPI, field of view or delta time), player
  sensitivity, acceleration (by speed, or turning that ramps up at a look stick's edge); response curves
  (drawn or a power curve, per axis or on a stick's length), remap, clamp, quantize (steps, directions
  with a snap angle, the strongest axis), normalize (or a stick's gate shape); smoothing (average,
  median, low-pass, rate limit, high-pass, adaptive, with prediction; rotations along the shortest arc),
  spring-damper, hysteresis; negate, swizzle, 2D → world axes, view-relative (to the camera or a node),
  field masks; integrate, differentiate, calibration, gyro drift removal; rotation conversion and offset.
  Some read other actions: **combine** (scale, add, blend, gate or block by another action), **branch**
  (run a modifier chain by a condition, one per option of an enum action, or blend two) and **latch**
  (keep the last direction, the recent peak, or a value while another action is held).
- **Triggers** decide when an action fires: down, pressed, released, hold (or charge and release),
  tap (single, double or more, mashing), toggle, pulse (or key-style repeat), threshold (crossing or
  while above), flick, distance, gaze dwell, and conditions — with explicit, implicit and
  blocker roles.
- **Conditions** are their own resources, shared by triggers and modifiers: another action held,
  triggered or above a level, the device or control scheme in use, a context active, a time, a
  setting, a logic rule typed as an expression, code; combined with all of, any of and not. Chords, blockers ("not while aiming") and
  modifier-first chords are conditions on a binding.
- **Macros** are sequences edited as graphs in the dock's Graph tab. A sequence is presses, chords, stick motions
  (quarter circles, rotations, charges), waits and conditions, with alternatives. Markers along the way raise events,
  fire actions or play haptics. A macro can be recorded by performing it, and tested live.
- **A per-tick state machine** turns phases (idle, ongoing, triggered) into events: started,
  ongoing, triggered, completed, canceled — with elapsed and triggered time. Hold and pulse work
  while nothing new arrives. Every change within a frame is evaluated in that frame, in order, so a
  tap or a chord is never lost or late even at low frame rates; input that is cut off (alt-tab, a
  pad unplugged, a menu opening) is canceled with a reason and never looks like a release.
- **Rebinding.** List rebindable slots for a settings menu, capture the next press, rebind one
  part of a composite, and handle conflicts. Save several profiles per user and share presets
  as versioned JSON.
- **Modes, settings and accessibility.** Input modes switch binding groups with the device in use;
  per-player settings (sensitivity, inversion, deadzones, timing scales, vibration strength) live in
  the profile; hold-to-toggle for any action and ready-made accessibility presets.
- **Devices.** A device registry whose identities survive reconnecting, controller families
  (Xbox, Elite, DualShock, DualSense, Switch, Joy-Con, Steam Deck, Steam Input) with their features,
  mappings for one kind of controller only (an Xbox and a PlayStation layout on the same buttons, each
  with its own prompts), device switching with fallback when a pad is lost, device profiles that
  calibrate and name wheels, pedals and flight sticks, pluggable backends for other hardware (MIDI
  included), force feedback for wheels.
- **XR and eye tracking.** Controller and headset poses as quaternions, hand tracking (pinch, grab,
  joints), face and eye gaze, per-hand vibration; mappings for one make of XR controller (Meta Quest,
  Valve Index, Vive, Windows Mixed Reality); desktop eye trackers through a small adapter.
- **Haptics.** Effects with envelopes, repeats and loops, mixed per motor with priorities, scaled by
  the player's vibration setting; joypad lights and handheld vibration.
- **Input routing.** Route input by window, device, or pointer region. Routes can share devices explicitly.
  The optional join adapter lets games add users when a controller button is pressed.
- **Touch.** Touch sources (pressed, position, drag), gestures (pinch, twist, two-finger drag,
  swipe, trackpad pinch) and on-screen controls — a virtual stick, buttons and a drag zone for camera
  look — with multi-touch, safe-area placement and player-editable layouts.
- **Button prompts.** "Press Space" turns into "Press A" when the player picks up a pad: prompts
  follow the last used device, rebinds and chords, name keys as the keyboard layout labels them,
  and name pad buttons in Xbox-, PlayStation- or Nintendo-like styles. Kenney's CC0 input glyphs ship
  with the plugin (`InputGlyphs`), and icon sets can map prompts to them or to your own artwork.
- **Debugging and tools.** A text dump of every player's contexts and actions, an F3 overlay,
  recording and deterministic replay of a player's input, a binding validator, and an editor dock
  that edits bindings in place, with undo: actions; inputs from a searchable list of every device —
  keyboard, mouse, gamepads by make, joysticks and wheels, XR controllers by make, MIDI, eye trackers,
  the project's own inputs — or by typing or listening; an input's parts by its control type (−X/+X …
  −W/+W, colour-coded); groups, controller limits, glyph overrides, and searchable modifier and trigger
  lists. It shows problems, and inspects connected pads live with an input log.
- **Calibration and diagnostics.** An opt-in profiler of the whole pipeline (raw values, every
  modifier and trigger, consumption, context priorities, arrival times) with a timeline view, also
  live from the editor's Debugger panel; a calibration wizard for sticks, triggers, wheels, pedals and
  gyroscopes; per-control drift, noise and measured rates; output testing; recording inspection and
  step-by-step replay; a shareable device report.
- **Compiled bindings.** The runtime reuses a binding plan until its configuration changes.
- **Godot-friendly.** Physical key positions by default; InputMap actions as sources;
  `InputEventAction` drives game actions directly (great for tests); never marks events handled
  and never steals presses from a focused GUI control; C# callbacks, polling and Godot signals.

## Requirements

- Godot 4.8 or later, **.NET edition** (tested with 4.8 rc2; 4.8 adds the joypad touchpad API the plugin uses)
- A C# project (the .NET SDK your Godot version asks for)

## Install

1. Get the `addons/godot_enhanced_input` folder: clone or download this repository, or (once
   releases are published) take the ZIP attached to a GitHub release.
2. Copy it into your project's `addons/` folder. The demo (`addons/godot_enhanced_input_demo`) is
   optional.
3. Build the C# solution once, then enable **Godot Enhanced Input** in
   *Project → Project Settings → Plugins*. Enabling it adds the `EnhancedInput` autoload.

For setup and action examples, see [Getting started](docs/getting-started.md) and the
[GDScript guide](docs/gdscript.md).

## Repository layout

| Path | What |
|---|---|
| `addons/godot_enhanced_input/` | the plugin: `Resources/`, `Runtime/`, `Modifiers/`, `Triggers/`, `Devices/`, `Touch/`, `Prompts/`, `Debug/`, `Diagnostics/`, `Editor/` |
| `addons/godot_enhanced_input_demo/` | the demo scene and its saved actions and contexts |
| `GodotEnhancedInput.Tests/` | the headless test suite |
| `docs/` | setup and feature guides |

## Credits
Input prompt icons by [Kenney](https://kenney-assets.itch.io/input-prompts).

## License

MIT; see [LICENSE](LICENSE).
