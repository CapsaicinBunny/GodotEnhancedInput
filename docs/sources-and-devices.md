# Sources and devices

An `InputSource` says what a binding reads. Make one in the Inspector (type a path in a mapping's
*Input* box, or *New Input Source* and set its fields), in code
(`InputSource.ForKey(Key.Space)`, `InputSource.ForJoyStick(JoyStickSide.Left)`…), or from a short
text path (`InputSourcePath.Parse("pad:left_stick")`, see [source paths](#source-paths)).

## Opposing inputs

When both sides of an axis are held — A and D, or left and right on a hitbox — the axis reads 0 by
default. `Opposing` (horizontal, and 1D axes) and `OpposingVertical` choose another rule on key axes
(`KeyAxis1D`, `KeyAxis2D`) and on Axis1D / Axis2D composites:

| Rule | Both held reads |
|---|---|
| `Neutral` | 0 (default) |
| `LastWins` | the side pressed last — hold A, tap D to switch, release D to go back |
| `FirstWins` | the side pressed first; the other is ignored until released |
| `NegativeWins` / `PositiveWins` | always that side; on the vertical, up is the negative side |

The common arcade rule is `Opposing = Neutral`, `OpposingVertical = NegativeWins` (left + right = neutral,
up + down = up). The rule is kept in saved profiles and when a path is typed over the source; it is
set in the Inspector (source paths do not spell it out).

## Fused orientation

`pad:orientation` (or `pad[0]:orientation`) and `device:orientation` read an orientation as a quaternion,
fused by the player each tick from the gyroscope and the accelerometer (pads) or gravity sensor (phones
and tablets): the gyroscope turns it, and gravity slowly pulls its tilt back so it does not drift
(`user.Sensors.OrientationGravityRate`, 1 per second by default; 0 = gyroscope only). It starts level with
the measured tilt; heading has no reference and drifts slowly, so give players a recenter button —
`user.Sensors.ResetOrientation()`. Accelerometer readings far from 1 g (shaking) are not used for the tilt
correction. Use it on a Quaternion action (it counts as tracked input, so it is triggered even at the
identity). The accelerometer is taken to read like
gravity (pointing to the ground at rest).

## Source kinds

| Kind | Reads | Path examples | Value nature |
|---|---|---|---|
| `Key` | one key — physical (default), by key code or by printed label; Shift, Ctrl, Alt and Meta either side or one side (*Key Side*) | `key:space`, `keycode:a`, `keylabel:a`, `key:shift`, `key:left_shift`, `key:right_ctrl` | state |
| `KeyAxis1D` / `KeyAxis2D` | two or four keys as one axis or vector (in the dock: **Compound** next to Listen, which also builds `axis1d` to `axis4d` composites from mouse buttons, pad buttons and stick directions; **Parts** shows the parts of the action's control type and changes one at a time) | `keys:a/d`, `keys:w/s/a/d` | state |
| `MouseButton` | a mouse button, or a wheel notch as a one-tick press | `mouse:left`, `mouse:wheel_up` | state |
| `MouseMotion` | mouse movement in viewport pixels summed over the tick | `mouse:motion` | delta |
| `MouseScreenMotion` | unscaled mouse movement summed over the tick, for captured aim independent of viewport stretch | `mouse:screen_motion` | delta |
| `MousePosition` | pointer position in viewport pixels | `mouse:position` | absolute |
| `MouseWheel` | scrolling summed over the tick (notches and trackpad two-finger pans), down/right positive | `mouse:wheel` | delta |
| `JoyButton` | a joypad button by name or by raw index | `pad:a`, `pad[2]:south`, `pad:button12` | state |
| `JoyAxis` | an axis, a half axis, or an axis by raw index | `pad:left_x`, `pad:left_y-`, `pad:axis7+` | state |
| `JoyStick` | both axes of a stick, read from one pad together | `pad:left_stick` | state |
| `Motion` | a motion sensor of a pad or of the handheld device: accelerometer, gyroscope, gravity, magnetometer | `pad:gyroscope`, `device:gravity` | state |
| `JoyTouchpad` | a pad's touchpad (DualShock 4, DualSense…; Godot 4.8, on Windows, Linux, macOS and iOS): the first or second finger's position (0…1 from the top-left, 0 while lifted), its pressure, how many fingers touch it. The touchpad's click stays a button (`pad:touchpad`) | `pad:touchpad/position`, `pad[0]:touchpad/second_position`, `pad:touchpad/fingers` | position absolute, others state |
| `Touch` | a finger: pressed, position or drag | `touch:pressed`, `touch[1]:drag` | per channel |
| `Gesture` | pinch, twist, two-finger drag or swipe (see [touch](players-and-touch.md#gestures)) | `gesture:pinch` | delta |
| `Pen` | pen pressure, tilt or eraser | `pen:pressure`, `pen:tilt` | state |
| `InputMapAction` | an action of Godot's InputMap | `inputmap:jump` | state |
| `Virtual` | a named value set from code or an on-screen control | `virtual:touch_move` | state |
| `DeviceControl` | a control of a device from a backend (wheels, XR, custom hardware) | `@wheel:steering`, `@xr[1]:trigger` | state |
| `Composite` | other sources combined (below) | `key:ctrl + key:s`, `mouse:left \| pad:rt`, `axis1d(pad:lt, pad:rt)` | from its parts |
| `None` | nothing — e.g. a binding that only carries a macro (a Sequence trigger) | `none` | — |

Joypad sources with device −1 (`pad:a`) read any pad the player owns; `pad[2]:a` reads pad 2 only.
Button and axis names follow Godot's enum names, case- and underscore-insensitive, with position
aliases (`south`, `east`, `west`, `north`) and shoulder aliases (`lb`, `rb`, `lt`, `rt`). A stick
pressed in is `pad:left_stick_press` / `pad:right_stick_press` (or `l3` / `r3`): `pad:left_stick` is
the stick itself.

Joysticks, flight sticks, throttles, wheels and pedals are joypads to Godot too, read by axis and button
number: `pad:axis0` (the same axis as `pad:left_x`), `pad:axis3+`, `pad:button12`. Which control sits on which
number depends on the hardware (a wheel's steering is usually axis 0, a flight stick's twist axis 2 and its
throttle axis 3; a hat reads as the d-pad). Listen in the editor finds the one you move, the Devices workspace
shows them all, and a [device profile](#device-profiles) can name them for prompts. The editor's input list
(`InputControlCatalog`) offers these usual layouts and every axis and button by number.

### Source paths

A path is a source as text: `InputSourcePath.Parse(text)` reads one (a `FormatException` says what is wrong),
`InputSourcePath.Format(source)` writes one. The editor's *Input* boxes and input list, `BindingShortcuts`,
device layouts, the input catalog and the GDScript rebinding methods all take the same paths.

- **Device and control:** `<device>:<control>` — `key:space`, `pad:a`, `mouse:left`, `touch:drag`, `pen:pressure`,
  `gesture:pinch`, `device:gyroscope` (the handheld's own sensor), `inputmap:jump`, `virtual:touch_move`, and
  `@<type>:<control>` for a backend's device (`@wheel:steering`, `@midi:cc/64`).
- **Keys:** `key:` by position, `keycode:` by key code, `keylabel:` by printed label; `key:left_shift`,
  `key:right_ctrl` for one side (only Shift, Ctrl, Alt and Meta have sides: a side on another key, from `ForKey(Key.A, KeyLocation.Left)`
  or left in the Inspector, is no input and the validator's `invalid-source` error). Two or four keys as an axis:
  `keys:a/d`, `keys:w/s/a/d`, and `keycodes:` / `keylabels:` for the other matches; `wasd` and `arrows` are short
  for `keys:w/s/a/d` and `keys:up/down/left/right`. A key with no name of its own (a label such as 'é') is written
  by its code in hexadecimal: `keylabel:0xe9`.
- **Device indices:** in brackets after the device, the same for pads, fingers and backend devices:
  `pad[2]:a`, `touch[1]:drag`, `@xr[1]:trigger`, `@ps5[0]:trigger`. No brackets is any device. A pad's second
  touchpad is part of the control (`pad[0]:touchpad1/fingers`); buttons and axes by number are `pad:button12`,
  `pad:axis7+`, `mouse:button12`.
- **Half axes:** `+` or `-` right after an axis, `pad:left_x+`, `pad:axis3-`.
- **Composites:** `a + b` (held modifiers, then the value), `a | b` (the strongest); `+` binds tighter than `|`,
  and parentheses group: `(key:a | key:b) + key:c`. Every mode also has a function form, named after it:
  `anyof(…)`, `withmodifiers(…)` (written so only with fewer than two parts), `axis1d(…)` to `axis4d(…)`
  (exactly 2, 4, 6, 8 parts), `pose(…)` and `pose2d(…)` (1 to 4), `ray(…)` (1 or 2). `none` is no input, or a
  part not set. `pose(@xr:aim/*)` and `ray(@xr:aim/*)` are every part of a backend pose (`aim/position`,
  `aim/orientation`… as `InputSource.Pose("xr", "aim")` makes them); `pose(@tracker:position)` is a pose of that one
  control. `skeleton(@xr:hand)` is the same as `@xr:hand`.
- **Names:** the words the plugin knows (devices, controls, composites) are Godot's enum names in any case, with or
  without underscores. Names a project chooses — InputMap actions, virtual controls, a backend's device type and
  control — are kept exactly, case included (`@XR:trigger` is not `@xr:trigger`: device types match exactly at run
  time). They are written as they are when they hold only letters, digits and `_ - . /`, and in double quotes
  otherwise, with `\"` for a quote and `\\` for a backslash: `inputmap:"move left"`, `virtual:"a | b"`,
  `@"my rig"[0]:"knob, left"`.
- **Spaces** between the parts are allowed (`key:ctrl+key:s` reads as `key:ctrl + key:s`). `Format` writes one
  canonical spelling: `Format(Parse(text))` gives it back unchanged, aliases (`pad:south`, `pad:lt`, `wasd`)
  become the names they stand for.

A path names what a source reads, not its settings: the opposing-input rules, a contact's selection and release
window and a pose's *Allow Mixed Devices* are set on the resource (typing a path over a source keeps them). For every
valid source, `Parse(Format(source))` reads the same inputs. Sources that are not inputs have no path: Godot's
sentinel buttons and axes (`Invalid`, `SdlMax`, `Max`, also when made with `ForJoyButton` or `ForJoyAxis`), a side on a key
without sides, an index below −1, a composite whose part count does not fit its mode. The validator reports them
(`invalid-source`). `Format` still writes them a text for messages (an index below −1 as it is, `pad[-2]:a`, never
as any device), and that text does not parse.

### Value natures

Each source has a nature: **state** (held buttons, stick positions), **delta** (an amount per tick:
mouse motion, scrolling, drags) or **absolute** (positions). Modifiers use it:
`ScaleModifier` by delta time leaves deltas alone (they are already per tick), `IntegrateModifier` adds
deltas as they are and treats states as rates, `DifferentiateModifier` turns absolutes into movement.
An action's own modifiers see the nature of the bindings that gave the value in that step: mouse motion is a
delta while an idle stick beside it gives nothing, and when both give a value the mix counts as state. Put
such a modifier on each binding when two inputs of different natures must be treated apart.

### Composites

| `CompositeMode` | Parts | Value |
|---|---|---|
| `Axis1D` | negative, positive | positive − negative |
| `Axis2D` | up, down, left, right | a vector (up = −Y) |
| `Axis3D` | −X, +X, −Y, +Y, −Z, +Z | three axes, each positive − negative (for 3D movement: left, right, down, up, forward, back) |
| `Axis4D` | −X, +X, −Y, +Y, −Z, +Z, −W, +W | four axes |
| `WithModifiers` | modifiers…, value | the last part, only while every other part is held (`Ctrl + S`, `Shift + click`) |
| `AnyOf` | any | the strongest part |
| `Pose` | position, orientation, linear velocity, angular velocity (later parts optional) | a [3D pose](structured-values.md), every part from one device |
| `Pose2D` | position, heading, velocity, angular velocity | a 2D pose |
| `Ray` | origin, direction or orientation — or one pointer position | a ray (a pointer is projected through the view camera) |

Skeletons and custom values ride on one backend control (the XR backend commits skeletons when its `Skeletons`
is on): `@xr:hand`, `@xr:body`, `skeleton(@xr[1]:hand)`, or
your backend's `SetSkeleton` / `SetCustom` controls (see [structured values](structured-values.md#skeletons)).

Text forms: `axis3d(key:a, key:d, key:q, key:e, key:w, key:s)`, `axis4d(…)` with eight parts, `none` for a
part not set (`axis2d(key:w, none, key:a, key:d)`), `pose(@xr:aim/*)` (the pose's parts), `pose(<position>, <orientation>, <linear velocity>, <angular velocity>)`,
`pose2d(<position>, <heading>)`, `ray(@xr:aim/*)`, `ray(mouse:position)`. The X, Z and W pairs follow `Opposing` and Y follows
`OpposingVertical` when both of a pair are held.

`CompoundLayout.For(kind)` gives the parts an action of a control type is built from (−X, +X… for axes; pitch,
yaw and roll for `Euler` and `Quaternion`; a pose's or ray's fields), with their names and which way each pushes;
`Place(source, out left)` puts an input's parts in those slots and `Build(parts)` makes the input from them —
for rebinding menus that label each part. Touch and pens also read whole samples: `touch:contact`, `touch[2]:contact`,
`touch:count` (fingers down) and `pen:sample` — see [structured values](structured-values.md).

Use `key:ctrl + key:s` for Save. For gas and brake, use an Axis1D composite with the left trigger as its negative part and the right trigger as its positive part. Enter the sources on the mapping resources. In C#, the equivalent builders are `InputSource.WithModifiers` and `InputSource.Composite`.

Rebinding can replace a single part (`RebindPart`, see [rebinding](rebinding.md#composite-parts)).

## Devices

`EnhancedInput.Devices` lists every device the host knows about as `InputDeviceInfo`: keyboard and
mouse, each joypad (name, GUID, guessed role), touch, pen, and devices added by backends.
Backend devices are known by a persistent id — "type:guid" when the backend gives the hardware's
identity, else "type:index" — separate from the runtime index that bindings and channels use
(`GetCustomDevice(type, index)`). Two backends that use the same type and index are kept apart (the
second gets "type:namespace:index" and another runtime index, `InputBackend.Namespace`), and a
device that reconnects through a replacement backend is taken over by it.

The `DeviceConnectionChanged(device, connected)` signal reports changes; `GetJoypadDevice(index)` and
`GetDevice(id)` look one up. Routes claim pads and backend devices alike ([users](players-and-touch.md#users)):
`GetDeviceUsers(device)` and `TransferDevice(device, user)` work for any device, not only joypads.

### Device layouts

`device.Layout` lists the controls a device offers as `InputControlDescriptor`s: the source path that
reads each (`CreateSource()`), its value kind, range, nature and unit, and hints for tools —
rebindable, noisy (sticks at rest, sensors), tracked (poses, gaze). Built in: gamepads (with what the
family adds: touchpad, back buttons, motion sensors), the keyboard and mouse, touch and pens.
Backends describe their devices by overriding `InputBackend.DescribeDevice` (the XR and eye-tracker
backends do), so tools and rebinding menus can list controls of hardware they have never heard of.

### Analog sampling

Between ticks, analog channels (axes, pressure, backend and virtual controls) keep their **turning
points**: a trigger squeezed from 0.2 to 0.9 and back to 0.2 within one frame is seen at 0.9, so a 0.5
threshold fires. A user's `AnalogSampling` (in `InputUserOptions`) chooses `Extremes` (default), `Latest` (only crossings of zero;
cheapest) or `All` (every sample its own step); a fixed band of 0.02 keeps resting noise from making
steps. Positions, motion sensors and tracked poses always keep their latest value.

### Identity and reconnection

A device's `Id` stays the same when it reconnects, even under another joypad index. A returning pad
is recognised by its **serial number** where the platform reports one (Godot's `serial_number`;
PlayStation and Switch pads usually have one, Xbox pads often do not), and otherwise by its **model**
(`ModelKey`: the USB vendor and product ids, read from Godot or from the GUID, grouped by
[family](#controller-families)). The model ignores how the pad is connected, so a pad that switches
from Bluetooth to a cable — which changes its GUID, and for some Xbox pads its product id — is still
the same pad. Identical pads without serials get ids ending in `#2`, `#3`…

Claims are kept by identity: a route claims a device record, connected or missing, and `user.GetOwnedDevices()`
lists what reaches a user; `user.GetUsableDevices()` adds devices shared
with it. Which devices a user has is the route's business; `user.ControlSchemes` decides which control scheme those devices put the
user in, and `user.Ownership` is about something else: which binding owns a structured action. A claim follows the pad, not the index: a pad that comes back returns to the user whose
route claims it, under whatever index it gets (`PreviousIndex` shows where it was), and the user raises
`DeviceRegained`. A pad of another model that receives a freed index never inherits the claim, and the missing pad
still goes home when it reconnects. A route that gives up a missing pad (`WithoutDevices`) stops it coming back.

**Pads that cannot be told apart.** Without serial numbers, two pads of one model look the same.
When such a pad connects and only one user is missing a pad of that model, it goes to that user.
When several are, `ReconnectWithoutSerial` decides:

| `ReconnectPolicy` | What happens |
|---|---|
| `Automatic` (default) | the pad goes to the user who lost theirs first; `JoypadReconnectAmbiguous(device, candidates, chosen)` fires so the game can ask and correct it |
| `Ask` | no guessing, even with only one candidate: the pad stays unclaimed, its input reaches nobody (not even users whose filters select pads), and `JoypadReconnectAmbiguous` fires with `chosen` null |

Either way, `ResolveJoypadReconnect(device, user)` settles it — for example after "Player 2,
press a button on your controller": the pad takes that user's identity and goes to it, and a user
it had been given to by mistake is missing a pad again (`DeviceLost`).
`GetReconnectCandidates(device)` and `IsJoypadReconnectPending(device)` tell where things stand.

Every few seconds (`DeviceCheckSeconds`) the registry is compared with Godot's list of pads, so a
missed connection signal fixes itself; being told twice that a pad connected is not a reconnection. The
check disconnects only pads Godot had reported, so a pad your game or a test reported with
`NotifyJoypadConnection` stays until you report it gone (`VerifyConnectedDevices()`, called yourself, drops it).

### What a user is using

`user.Prompts.CurrentDevice` is the device the user last gave deliberate input with — a pad, the keyboard
and mouse, touch, or a backend device (a button or axis pushed past halfway; poses and sensors do not
count). `DeviceSwitched` reports changes; prompts and [input modes](modes-and-accessibility.md)
follow it. When the device in use disconnects, the user falls back to another one it can use
(another pad, then keyboard and mouse, then touch). When a user loses a pad, it raises
`DeviceLost(device)` — pause and show "reconnect your controller" — and `DeviceRegained` when it is back;
`DevicesAvailableChanged` tells when it has no device left at all.

### Controller families

Each pad gets a `Family` from its name and USB vendor and product ids (`ControllerDetection`):

| Family | Recognised as |
|---|---|
| `Xbox360`, `XboxOne`, `XboxSeries`, `XboxElite` | Xbox pads; Elite with back paddles |
| `PlayStation3`, `PlayStation4`, `PlayStation5`, `PlayStation5Edge` | DualShock 3/4, DualSense, DualSense Edge |
| `SwitchPro`, `JoyConLeft`, `JoyConRight`, `JoyConPair`, `NintendoOther` | Nintendo pads |
| `SteamDeck`, `SteamController`, `SteamVirtual` | Valve hardware and Steam Input's virtual pad |
| `WebStandard` | a pad the browser maps to the standard layout (web exports) |
| `Generic`, `Unknown` | anything else / not yet known |

`device.DisplayName` ("DualSense", "Steam Deck"), `device.Style` (the prompt style: Steam Deck pads
show L1/R1, L4/L5/R4/R5 for the back buttons), `device.HardwareFeatures` (what the hardware has:
`Rumble`, `TriggerRumble`, `AdaptiveTriggers`, `Light`, `MotionSensors`, `Touchpad`, `BackButtons`,
`Trackpads`, `Microphone`, `ShareButton`, `HDHaptics`) and `device.Features` (what Godot can use on this
platform now) follow from it. Control schemes can require features and roles (`InputControlScheme.RequiredFeatures`,
`RequiredRoles` — e.g. a wheel **and** pedals as separate devices).

### Mappings for one kind of controller

A `pad:` input reads any pad: `pad:a` is the bottom face button of an Xbox pad, a DualSense or a Switch Pro
alike. To give each make its own mapping (an Xbox profile and a PlayStation profile that put different
actions on the same button), limit the mapping with `ActionBinding.Controllers`:

Set both bindings' source to `pad:a`. Set Jump's controller filter to PlayStation and Dodge's to Xbox. The filters correspond to `ControllerSets.PlayStation` and `ControllerSets.Xbox` in C#.

- `ControllerFamilies` is a set of `ControllerFamily` values, one flag per recognised controller with the same
  name (`PlayStation5`, `PlayStation4`, `XboxSeries`, `SwitchPro`, `JoyConLeft`, `SteamDeck`…), `SteamVirtual` for
  Steam Input's virtual pad and `Generic` for the rest; `None` (the default) is any controller.
  `ControllerFamily` is one pad and `ControllerFamilies` a set of them: the names match but the numbers do not, so
  never cast one to the other (test a pad against a set with `ControllerSets.Allows(set, family)`). The flag numbers
  are what saved resources store, and they do not change.
  `ControllerSets.Xbox`, `PlayStation`, `Nintendo` and `Steam` are predefined sets for filters and prompts (Xbox
  includes the Steam Input pad, which presents itself as one).
- XR controllers have flags too: `MetaTouch`, `ValveIndex`, `ViveController`, `MixedReality` (`ControllerSets.XR`).
  The XR backend tells them by their OpenXR interaction profile (`ControllerDetection.FromXRProfile`, kept up to date
  when the runtime switches controllers), so an `@xr:` mapping limited to a Valve Index reads only Index
  controllers, lists its prompt while an Index is in use, and draws the Index glyphs (`InputGlyphs.GetGlyphNames`
  with the mapping's controllers).
- While the mapping is read, pads of other types are skipped: sticks, composites and parts too, and an
  explicit `pad[1]:a` reads nothing when pad 1 is another make. Keys, mouse, touch and other devices are not
  affected (the validator notes a limit on an input that reads no pad).
- Its prompts are listed only for the pad in use (or the style asked for, or `JoypadStyleOverride`); with no
  pad known yet, each limited mapping is listed in its own family's style.
- A capture for a slot whose mappings are all limited takes only those pads' input.
- Two mappings of one button to different actions are not reported as a conflict when their controllers do
  not overlap.
- A recording keeps each pad's kind (`InputRecording.Pads`), so a replay limits mappings the same way.

In the editor, choosing an input under **Gamepad → Xbox**, **PlayStation**, **Nintendo Switch** or **Steam Deck** in
the input list limits the mapping to that make (every controller of it: the sections list the newest controller's
buttons, which the older ones share), and one under **XR → Meta Quest**, **Valve Index**, **Vive** or **Windows Mixed
Reality** to that VR controller; the **Generic** sections take any controller. **Any controller** under the
mapping's input lifts the limit.

### Device profiles

A `DeviceProfile` (in `EnhancedInput.DeviceProfiles`) matches devices by GUID or by part of their
name and adjusts them before any binding sees their input:

| Field | Use |
|---|---|
| `Guids`, `NameContains` | which devices it applies to |
| `Serials` | single units it is for, by serial number (a unit's profile wins over its model's; only devices that report a serial can match) |
| `Role` | what the device is (gamepad, wheel, pedals, flight stick, throttle…) |
| `DisplayName` | the name shown in menus |
| `AxisCalibration` | per axis: rest, centre and full readings, mapped to −1…1 or 0…1 |
| `InvertedAxes` | axes that read the wrong way round |
| `ButtonNames`, `AxisNames` | names used by prompts ("Paddle Shift Up" instead of "Button 12") |

### Backends

Hardware Godot does not expose as a joypad can be added with an `InputBackend`: override `Name`,
`Poll(delta)` (and `Rumble` if the device has motors), call `AddDevice(type, index, name, guid)` /
`RemoveDevice(type, index)` when devices come and go and `SetControl(type, index, control, value)`
when they change. Bind its controls with
`DeviceControl` sources (`@wheel:steering`). Register it with `EnhancedInput.AddBackend`. [Writing a
backend](backends.md) is the contract: threads (`Post` for a backend's own threads), hardware timestamps, units,
device ids, features, discovery and teardown.

### XR

`XRInputBackend` follows Godot's XR trackers (VR, AR and mixed reality alike) and makes each a device of
type `xr`:

| Tracker | Controls |
|---|---|
| Controllers and the head | every button, trigger and stick by its XR name (`trigger`, `grip`, `primary`, `ax_button`…; the device's `Family` says which controller it is, from its OpenXR interaction profile); each pose (`default`, `aim`, `grip`, `palm`, `eye_gaze_pose`) as `<pose>/position`, `<pose>/orientation` (quaternion), `<pose>/rotation` (Euler), `<pose>/linear_velocity`, `<pose>/angular_velocity` |
| Hands (hand tracking) | `hand/tracked`, `hand/<joint>/position` and `/orientation` for wrist, palm and fingertips, `hand/pinch` and `hand/grab` (0…1; ranges in `PinchRange`, `GrabRange`) |
| Face | `eyes/gaze` (−1…1, right and down positive), `eyes/closed_left`, `eyes/closed_right`, `eyes/wide`, `jaw_open` |

Register the XR backend in the project's C# integration using `EnhancedInput.Instance.AddBackend(new XRInputBackend())`. Once the aim action is bound to `@xr:aim/orientation`, both gameplay scripts read its quaternion.

# [C#](#tab/csharp)

```csharp
Quaternion rotation = user.Read<Quaternion>(aim);
```

# [GDScript](#tab/gdscript)

```gdscript
var rotation: Quaternion = user.get_rotation(aim)
```

---

Haptics played on an XR controller go to that hand only, at the effect's `Frequency`.

### Eye trackers

Godot has no desktop eye-tracker API, so a few lines of adapter around the vendor SDK (Tobii and
similar) implement `IEyeTracker` (`IsAvailable`, `TryGetGaze`, `IsUserPresent`, `TryGetHead`), and
`EyeTrackerBackend` does the rest: a device of type `eye` with `gaze` (0…1 screen),
`gaze_pixels`, `gaze_centered` (−1…1), `gaze_valid`, `present`, `head/position`,
`head/orientation` and `head/rotation`. The device disconnects while the tracker is unavailable.
`MouseGazeSimulator` follows the mouse, for building gaze features without the hardware. Pair
`@eye:gaze` with a [`DwellTrigger`](triggers.md) for look-to-select.

### MIDI

`MidiInputBackend` opens Godot's MIDI inputs (`OS.OpenMidiInputs`; set `OpenInputs = false` when the game opens
them itself) and makes each a device of type `midi`:

Register a `MidiInputBackend` through `EnhancedInput.Instance.AddBackend` in the project's C# integration. GDScript can then read the configured MIDI-backed actions using the same getters as other actions.

| Control | Value |
|---|---|
| `note/<0…127>` | the key's velocity, 0…1, while held (middle C is `note/60`, "C4") |
| `note/<n>/pressure` | that key's pressure (polyphonic aftertouch), 0…1 |
| `cc/<0…127>` | a controller — knob, fader, pedal (`cc/1` mod wheel, `cc/64` sustain pedal) — 0…1 |
| `pitch_bend` | the pitch wheel, −1…1, 0 at rest |
| `pressure` | the channel's pressure (aftertouch), 0…1 |
| `program` | the last program (preset) chosen, 0…127 |

Each reads any channel; `ch1/…` to `ch16/…` read one (`@midi:ch10/note/38` is a General MIDI snare). `@midi[1]:` is
the second MIDI input. Prompts name them as musicians do ("C4", "Sustain Pedal", "Snare (ch 10)"), and the input
list has them under **MIDI**: notes by octave, controllers, the drums of channel 10, pitch bend, pressure and
program. MIDI events reach the backend before the players (`InputBackend.HandleEvent`), and are recorded and
replayed as device controls.

### Tracked values

Poses, tracked positions and gaze are **tracked** controls: while they have a value they are input,
even at the origin or the identity rotation, and when tracking is lost they have no value at all
rather than "zero". Backends set them with `SetTrackedControl` and remove them with `ClearControl`
(the XR and eye-tracker backends do both). An action reading one is triggered while it is tracked
(`ActionSnapshot.IsTracked`), ends canceled with `InputEndReason.TrackingLost` when tracking is lost,
and `user.Read<InputSample>(action)` gives its value, tracking, validity and last change time:

# [C#](#tab/csharp)

```csharp
var sample = user.Read<InputSample>(aim);
if (sample.IsValid)
    hand.Quaternion = sample.Value.AsQuaternion();
```

# [GDScript](#tab/gdscript)

```gdscript
if user.read(aim)["valid"]:
    hand.quaternion = user.get_rotation(aim)
```

---

### Haptics and lights

Use the same user's haptics object. Every command has two forms: without a device it reaches all of the user's
devices; with the `InputDeviceInfo` the routing API gives you, passed first, only that device (it follows a pad that comes back under
another index, and skips a disconnected one, one the user may not use, or another host's). In GDScript the device form
is the method's `_on` variant, and a `null` device there is an error, so a failed lookup never reaches every device.
The handheld pulse uses the platform's default amplitude.

# [C#](#tab/csharp)

```csharp
user.Haptics.Rumble(0.3f, 0.8f, 0.25f);           // every device of the user's
user.Haptics.Rumble(device, 0.3f, 0.8f, 0.25f);   // one InputDeviceInfo of the user's
var engine = user.Haptics.Play(engineEffect, loop: true);
engine.Strength = revs;                           // adjust or stop this instance alone
engine.Stop();
user.Haptics.VibrateHandheld(200, -1f);
```

# [GDScript](#tab/gdscript)

```gdscript
user.haptics.rumble(0.3, 0.8, 0.25)             # every device of the user's
user.haptics.rumble_on(device, 0.3, 0.8, 0.25)   # one InputDeviceInfo of the user's
var engine: HapticHandle = user.haptics.play(engine_effect, 1.0, true)
engine.set_strength(revs)                         # adjust or stop this instance alone
engine.stop()
user.haptics.vibrate_handheld(200, -1.0)
```

---

A `HapticEffect` resource describes a pattern: `Weak` and `Strong` motor strengths, `Duration`,
`Attack` and `Release`, an optional `Envelope` curve, `Repeats` with a `Gap`, `Loop`, a `Frequency`
(XR controllers), `TriggerLeft` / `TriggerRight` (trigger motors, for outputs that support them) and
whether it also buzzes the handheld device. Presets: `Tap`, `Click`, `Bump`, `Thud`, `Heartbeat`,
`Explosion`, `Engine`, `Constant`. Effects play per device and end on their own; several on one device
mix per motor by their `Blend` — `Max` (default: the strongest wins), `Add`, or `Override`
(silences lower `Priority` effects while it plays). `Play(device, effect)` targets one device;
effects only ever reach devices the user owns or may use. Each play returns a `HapticHandle`, one playing instance in
C# and GDScript alike: two systems playing the same effect stop or adjust their own (`StopEffect(effect)` stops every
instance). `scope.PlayHaptic(effect, loop: true)` stops the effect when the scope ends, so a looping effect never
outlives the node that started it.

A handle's lifetime:

| What happens | The playback |
| --- | --- |
| `handle.Stop()` | stops (once; again, or after it ended, nothing happens) |
| `handle.Dispose()` (C#, `using`) | stops, and the wrapper is disposed: every member of the handle then throws `ObjectDisposedException`, as on other handles |
| the reference is dropped | goes on (a one-shot can ignore its handle; a loop plays until something stops it) |
| the `InputScope` that keeps it ends | stops |
| the user closes | stops |
| its device disconnects | stops: an effect aimed at the device ends (`IsPlaying` false); one for every device of the user's leaves that device out and goes on on the others |
| the device reconnects | does not resume: start the effect again if it should go on |

Durations are finite: `Rumble(weak, strong, seconds)` with a NaN or infinite `seconds`, or an effect whose `Duration`,
`Attack`, `Release` or `Gap` is NaN or infinite, throws `ArgumentOutOfRangeException` in C# (in GDScript: an error,
and null). An effect plays until stopped only through `Loop` (or a `Duration` of 0).

Everything scales by the player's `vibration_strength` setting, running effects included (0 turns
haptics off; see [control schemes and accessibility](modes-and-accessibility.md)). Backends receive rumble for
their devices. Swap `user.Haptics.Output` for a test double or another output.

Haptics follow ownership: an effect aimed at a device stops when the device goes to another player,
and the old owner stops its motors at the moment of the transfer (before the new owner commands
them) and never commands them again. `StopRumble(device)` stops what is aimed at one device (a pad or a backend
device) and leaves it out of effects playing on all the user's devices. Motor commands are repeated every `user.Haptics.RefreshSeconds`, each lasting a little
longer, so motors stop on their own if the game stalls; small changes are sent once they add up.
Lights only go to connected pads that have one. Handheld (phone) vibration is a one-off buzz per
effect of finite length, not part of the per-motor mix.

**Trigger rumble and adaptive triggers are different things.** `HapticEffect.TriggerLeft/Right` drive
trigger motors (Xbox impulse triggers) and go only to pads whose hardware has
`ControllerFeatures.TriggerRumble`. `user.Haptics.SetTriggerResistance(side, TriggerResistance.Weapon(…))`
sets adaptive trigger resistance (DualSense: steady, weapon-click or vibrating) on pads with
`ControllerFeatures.AdaptiveTriggers`, through an output that implements `IAdaptiveTriggerOutput`
(Godot has no API for either; plug in the platform's).

### Force feedback

For wheels: `user.Haptics.SetForceFeedback(new ForceFeedback { Spring = 0.5f, Damper = 0.2f, Constant = slip })`
each physics step (or `ForceFeedback.Centering()`, `ForceFeedback.None` to release). It reaches the
player's backend devices (`InputBackend.SetForceFeedback`) and pads whose `user.Haptics.Output` implements
`IForceFeedbackOutput`, scaled by the `force_feedback_strength` setting.

### What a command's result means

Every output command answers the same question: did the command go to at least one output that reports the
capability? It never says that the hardware applied it, because no platform confirms that.

| Command | `true` (or a handle) when | `false` (or null) when |
|---|---|---|
| `Play`, `Rumble` | always a handle without a device (the effect reaches devices as the user gets them); with one, a handle when it is a connected pad or backend device of the user's | the device form only: the device cannot be reached |
| `SetLight` | at least one pad that reports a light got the color | none of the user's pads reports a light, or there is no output |
| `SetTriggerResistance` | at least one pad with adaptive triggers got it, through an `IAdaptiveTriggerOutput` | no such pad, or the output does not implement it |
| `SetForceFeedback` | at least one backend device or `IForceFeedbackOutput` pad got it | no device of the user's takes force feedback |
| `VibrateHandheld` | the user has the touchscreen and the vibration strength is above 0 | it has no touchscreen, vibration is off, or there is no output |

The device form is false as well for a device that is disconnected, owned by another user or another host's. In
GDScript the results are the same bools; a `null` device on an `_on` form is an error.

