# Godot Enhanced Input

Action-based input for Godot 4 C#. Gameplay code asks for **actions** — Jump, Move, Look — and
**binding contexts** decide which keys, buttons and sticks drive them right now. Every tick each
action gets a typed value and a phase, and raises events your code can subscribe to or poll.

> C# · Godot 4.8+ · configured in the Inspector or in code · works with the InputMap, physical
> keys and GUI focus · testable headless

Status: **0.2.0**, feature-complete for the release and in stabilization. All seven stages of
[the plan](docs/design.md#6-staged-plan) are done: the core, rebinding, local players and touch,
prompts and debugging, the extended feature set (more sources and devices, modes and accessibility,
recording, editor tools), rotations and device handling (quaternions, XR hands and eyes, eye
trackers, haptic effects, reconnection), and stabilization (event-accurate timing, cut-off input,
tracked values, ownership by device identity). What is tested and what still needs real hardware:
[supported features](docs/features.md). Not yet released.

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
- **Player rebinding.** Mark bindings rebindable, list them as slots for a settings menu, rebind
  in code or by capturing the next press (with exclusions, filters, chords and timeouts), rebind one
  part of a composite, handle conflicts (allow, reject, swap, clear), and save each player's profiles
  — several per player, plus shareable presets — as versioned JSON written safely.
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
- **Local multiplayer.** Several players, each with its own contexts and profile; exclusive joypad
  assignment; players join by pressing a button on a new joypad.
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
- **Fast.** Bindings are compiled once and reused; steady-state ticks allocate nothing.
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

## Reading actions at a glance

Input is read through a user: `var user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));`
makes one for the game window's keyboard, mouse and touch ([users](docs/players-and-touch.md#users) cover pads and
local multiplayer).

| You want | Use |
|---|---|
| a stick, mouse look or movement vector | `user.Read<Vector2>(move)` |
| a trigger or throttle amount | `user.Read<float>(throttle)` |
| "pressed this frame" (the input went down, whatever the triggers) | `user.WasPressed(jump)` |
| "held" | `user.IsTriggered(sprint)` |
| "released this frame" (the input was let go) | `user.WasReleased(sprint)` |
| the triggers' lifecycle: started, completed (a Pressed trigger completes while the key is held) | `user.WasStarted(charge)`, `user.WasCompleted(charge)` |
| hold for N seconds, tap, double-press, pulse while held | `.Hold(0.5f)`, `.Tap()`, `.Tap(0.2f, taps: 2)`, `PulseTrigger` |
| only while another action is held, not with a gamepad, only in a context | `.When(ActionHeldCondition.Of(aim))`, `.Unless(new DeviceCondition())` ([conditions](docs/conditions.md)) |
| a callback instead of polling, for as long as a node exists | `user.CreateScope(this).OnTriggered(jump, Jump)` (give Jump a Pressed trigger to fire once per press: Triggered repeats while a continuous action is held) |
| which device or binding did it | `e.Device`, `e.Binding`, `e.Source` in the callback |
| a context for as long as something lasts | `using var _ = user.PushContext(vehicle)` (at its default priority unless given one) |
| a value with its own type from a generated class | `input.Gameplay.ReadMove(user)` is a `Vector2`, `input.Gameplay.ReadJump(user)` a `bool` |
| a press kept for a moment (jump buffering) | `if (IsOnFloor() && user.ConsumeTriggered(jump, 0.15)) Jump();` |
| a cooldown, a direction, a throw | `CooldownTrigger`, `DirectionTrigger`, `ReleaseVelocityTrigger` |
| "pressed" in `_PhysicsProcess` without missing or doubling it | `user.Physics.WasPressed(jump)` |
| a context while a scene node exists | an `EnhancedInputContextNode` in the scene |
| members instead of strings | a generated class: `GameInput.Shared.Gameplay.Jump` ([code generation](docs/code-generation.md)) |
| a prompt such as "Press Space" | `user.Prompts.Text(jump)` |

## Quick start

The plugin adds three assets to *New Resource…*: `EnhancedInputAction`, `EnhancedInputMappingContext`
and `EnhancedInputConfig`. Mappings, modifiers, triggers and the rest are created inside them from the
Inspector's *Add …* menus.

1. An `EnhancedInputAction` "jump" (value kind *Digital*) and an `EnhancedInputAction` "move" (*Axis2D*).
2. An `EnhancedInputMappingContext` "gameplay" with mappings (*Add Mapping*; type the input in *Input*):
   - jump ← `InputSource` *Key* Space, trigger `PressedTrigger`;
   - move ← `InputSource` *KeyAxis2D* W/S/A/D;
   - move ← `InputSource` *JoyStick* Left, modifier `DeadzoneModifier`.

Then in code:

```csharp
using GodotEnhancedInput;

public partial class Hero : CharacterBody3D
{
    [Export] public EnhancedInputMappingContext Gameplay { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }
    [Export] public EnhancedInputAction Move { get; set; }
    private InputUser _user;

    public override void _Ready()
    {
        _user = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(GetWindow()));
        var input = _user.CreateScope(this);   // released when this node leaves the tree
        input.PushContext(Gameplay);
        input.OnTriggered(Jump, () => Velocity += Vector3.Up * 6f);
    }

    public override void _ExitTree() => _user.Close();

    public override void _PhysicsProcess(double delta)
    {
        Vector2 move = _user.Read<Vector2>(Move);   // polling works too
        // ...
    }
}
```

Everything can also be built in code, from short text paths:

```csharp
var jump = EnhancedInputAction.Button("jump");
var move = EnhancedInputAction.Axis2D("move");
var gameplay = EnhancedInputMappingContext.Create("gameplay")
    .Bind(move, "wasd", "pad:left_stick")
    .Bind(jump, "key:space", "pad:a");
gameplay.Add(jump, "pad:rt").Hold(0.4f);
```

Or put the whole game's input in one `EnhancedInputConfig` resource — actions, contexts, control
schemes, default settings — set it on the autoload, and switch contexts by id:
`player.ActivateContext("vehicle")`.

The demo in `addons/godot_enhanced_input_demo` shows chords, tap-versus-hold on one key, a combo (a macro),
pulses, a blocking pause menu with a rebinding panel, joining with a second joypad and on-screen
touch controls (F2 on desktop). Open `demo.tscn` and press F6.

## Documentation

| Guide | Covers |
|---|---|
| [Supported features](docs/features.md) | everything the plugin does, what is tested, what needs hardware or a platform plug-in |
| [Getting started](docs/getting-started.md) | install, first actions and context, using them, a menu on top |
| [Structured values](docs/structured-values.md) | integers, enum options, poses, rays, touch contacts, pen samples, skeletons, custom records: fields, flags, owners, modifiers and triggers on fields |
| [Concepts](docs/concepts.md) | actions and values (incl. rotations), sources, contexts, the tick and event timing, phases and events, cut-off input, injected input |
| [Sources and devices](docs/sources-and-devices.md) | every source kind and its text form, composites, the device registry, identity and reconnection, controller families, device profiles, backends, XR, eye trackers, tracked values, haptics, force feedback |
| [Modifiers](docs/modifiers.md) | every modifier, recipes, writing your own |
| [Triggers](docs/triggers.md) | every trigger, roles, chords, combos as macros, tap versus hold, writing your own |
| [Sequences and macros](docs/sequences.md) | macros as graphs of presses, chords, stick motions, waits and events; the Graph tab, recording and testing |
| [Conditions](docs/conditions.md) | conditions shared by triggers and modifiers: other actions, device, control scheme, context, time, settings, code; All of, Any of, Not |
| [Rebinding](docs/rebinding.md) | rebindable bindings, slots, conflicts, capture, composite parts, named profiles and presets |
| [Binding layouts](docs/layouts.md) | alternate layouts (southpaw, one-handed, accessibility): sparse overrides, inheritance, switching at runtime, editing them in the dock |
| [Modes and accessibility](docs/modes-and-accessibility.md) | input modes, player settings, hold-to-toggle, accessibility presets |
| [Users and touch](docs/players-and-touch.md) | users and routes, local multiplayer, pads, joining, touch sources, gestures, on-screen controls, safe area, touch layouts |
| [Prompts and debugging](docs/prompts-and-debugging.md) | button prompts, joypad styles, icon sets, text dump, F3 overlay |
| [Recording, tools and performance](docs/recording-and-tools.md) | recording and replay, the profiler, calibration, hardware diagnostics, output testing, the device report, the editor dock, validation, performance and safety notes |
| [Platforms and hardware](docs/platforms-and-hardware.md) | platform support table and a hardware test checklist |
| [Godot integration](docs/godot-integration.md) | ticking, event times, stuck input, InputMap and `InputEventAction`, focus loss, physical keys, GUI focus, signals, headless tests |
| [GDScript](docs/gdscript.md) | `EnhancedInput.create_user(…)`, `user.was_pressed("jump")` and the rest of the GDScript API |
| [Typed C# for a config](docs/code-generation.md) | generated classes: `input.Gameplay.Jump` instead of strings |
| [Design and requirements](docs/design.md) | requirements with their tests, architecture, the staged plan |

## Repository layout

| Path | What |
|---|---|
| `addons/godot_enhanced_input/` | the plugin: `Resources/`, `Runtime/`, `Modifiers/`, `Triggers/`, `Devices/`, `Touch/`, `Prompts/`, `Debug/`, `Diagnostics/`, `Editor/` |
| `addons/godot_enhanced_input_demo/` | the demo scene and its saved actions and contexts |
| `GodotEnhancedInput.Tests/` | the headless test suite |
| `docs/` | the guides above |

## Tests

```powershell
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug
```

801 tests run against a real headless Godot 4.8 through [2dog](https://github.com/outfox/2dog), one or
more per requirement in the [design](docs/design.md); see [the test README](GodotEnhancedInput.Tests/README.md).
The same suite runs in CI on Windows, Linux and macOS. Real hardware is covered by the
[checklist](docs/platforms-and-hardware.md#hardware-checklist).

## Releasing the addon

1. Update `version` in `addons/godot_enhanced_input/plugin.cfg` and merge the change into `main`.
2. In GitHub, open **Actions → Release addon → Run workflow** and select `main`.
3. After the build succeeds, download `godot_enhanced_input-<version>.zip` from the GitHub Release.
   Extract it at the root of a Godot .NET project to install the addon. The same ZIP can be uploaded
   to the Godot Asset Store.

The workflow tags the commit it built as `v<version>`. A version like `0.2.0-rc.1` creates tag
`v0.2.0-rc.1` and marks the GitHub Release as a prerelease. Pushing a matching version tag also runs
the workflow.

## License

MIT; see [LICENSE](LICENSE).
