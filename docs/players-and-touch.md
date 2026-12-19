# Local players and touch

## Users

Each local player is an `InputUser`, made by a host (the `EnhancedInput` autoload, or a host of your own) with a
route that says where its input comes from. Each user has its own contexts, raw input, action states and
rebinding profile. The game creates each user explicitly, or adds an `InputUserNode` to own it.

Create a window user for keyboard and pointer input, and give the second user a route for its gamepad.
In these examples `pad` is a connected gamepad selected by the lobby, and `gameplay`
is its mapping context. Run the example when the window and pad have no other exclusive claims.

# [C#](#tab/csharp)

```csharp
var host = EnhancedInput.Instance;
var first = host.CreateUser(InputRoute.ForWindow(GetWindow()));
var options = new InputUserOptions { Name = "P2" };
var second = host.CreateUser(InputRoute.ForDevices(pad), options);
var gameplayContext = second.PushContext(gameplay);
```

# [GDScript](#tab/gdscript)

```gdscript
var host = EnhancedInput
var first: InputUser = host.create_user(host.window_route(get_window()), null)
var options := InputUserOptions.new()
options.name = "P2"
var second: InputUser = host.create_user(host.device_route([pad]), options)
var gameplay_context: ContextHandle = second.push_context(gameplay)
```

---

| Route | The user receives |
|---|---|
| `InputRoute.ForWindow(window)` | the window's keyboard, mouse, touch, pen and action events (`.WithInputMap()`: Godot's InputMap state too, on the main host) |
| `InputRoute.ForDevices(devices…)` | those joypads and backend devices |
| `InputRoute.ForDevices(DeviceFilter.AnyJoypad)` (or `UnclaimedJoypads`, `AnyXR`, `AnyBackendDevice`) | the devices the filter selects that no route claims |
| `InputRoute.Manual()` | only what the game feeds or injects |

Routes combine: `ForWindow(w).WithDevices(pad)` gives one user the keyboard and a pad. Claims are exclusive unless
every route claiming the same window or device is `.Shared()`; a conflict throws `InputRouteConflictException`
(`TrySetRoute` reports it instead) and changes nothing. A pad a route names reaches that user only; joypad sources
with device −1 read any pad the user has, so one context works for every user.

Two players on one keyboard (one on WASD, one on the arrow keys) is not supported in this version. The keyboard is
part of the window: one user receives it, or every user whose window route is `.Shared()` receives every key. No
route splits the keys between users.

### Joypads

Given a connected `pad` from the host and a second user with a window route,
transfer the pad, inspect which users receive it, then remove the pad from that route.

# [C#](#tab/csharp)

```csharp
host.TransferDevice(pad, second);
var users = host.GetDeviceUsers(pad);
second.SetRoute(second.Route.WithoutDevices(pad));
```

# [GDScript](#tab/gdscript)

```gdscript
host.transfer_device(pad, second)
var users: Array[InputUser] = host.get_device_users(pad)
second.set_route(second.get_route().without_devices([pad]))
```

---

- A user that loses a window or a device by a route change has what it held there end as cut off
  (`InputEndReason.DeviceReassigned`), never released: no release trigger fires.
- When a pad disconnects, what it held ends as cut off and its user raises `DeviceLost`; the claim stays, so the
  pad works again when it reconnects (`DeviceRegained`). A *different* pad (by its identity) that gets the same
  index never inherits the claim. `DeviceConnectionChanged(device, connected)` on the host reports every pad and
  backend device that comes or goes.
- Two identical pads without serials cannot be told apart: a returning one goes to the user that lost its pad
  first, unless `ReconnectWithoutSerial` is `ReconnectPolicy.Ask` — then the pad waits for
  `ResolveJoypadReconnect(device, user)` (the host raises `JoypadReconnectAmbiguous`).
- Closing a user (`user.Close()`) releases its pads: they are unclaimed again.

### Joining

Attach this script to a lobby node. The callback receives the user and device
so the lobby can create a seat for that user.

# [C#](#tab/csharp)

```csharp
public override void _Ready()
{
    var joining = new InputJoinAdapter { MaxUsers = 4 };
    joining.UserJoined += (user, device) => GD.Print("Player joined");
    AddChild(joining);
}
```

# [GDScript](#tab/gdscript)

```gdscript
func _ready() -> void:
    var joining := InputJoinAdapter.new()
    joining.MaxUsers = 4
    joining.UserJoined.connect(func(_user, _device): print("Player joined"))
    add_child(joining)
```

---

A button pressed on a joypad no route claims or selects raises the host's `UnclaimedDeviceUsed`; the adapter makes a
user for that pad (`InputRoute.ForDevices(device)`), up to `MaxUsers` of its users open at once. With
`ConsumeJoinPress` (on by default) the joining press does not also trigger an action. The users it makes are the
game's: close them when their players leave.

Run `samples/couch_coop/couch_coop.tscn` and press a button on an unassigned
joypad to create another seat. Once all seats are ready, the sample starts its match.

### Split screen

Two users can share one window: `ForWindow(w).Shared().WithPointerRegion(leftView)` and `…(rightView)`. A mouse or
touch press goes to the user whose region it starts in, in that region's own coordinates, and stays with it until
released. View-dependent modifiers use each user's own view: set `user.View.Camera` (or `BasisOverride`) per user.
Rebinding profiles are per user too; the default file is `user://input/<ProfileId>.json`, with the profile id given
in `InputUserOptions` when the user is made. Each user's menu can follow only that user's input with an
`InputUIAdapter` ([menus driven by one user](godot-integration.md#menus-driven-by-one-user)).

## Touch

### Touch sources

An `InputSource` of kind `Touch` reads a finger:

| `TouchChannel` | Value |
|---|---|
| `Pressed` | 1 while the finger is down (no tap is lost between ticks) |
| `Position` | the finger's position in viewport pixels |
| `Drag` | the finger's movement in pixels, summed over the tick |

`TouchIndex` picks a finger by Godot's touch index, or −1 for any: *pressed* is any finger down,
*position* is the lowest-numbered finger that is down, *drag* is the sum of all fingers. Touch
follows the same GUI rules as the mouse: touches a GUI control accepts are not gameplay input, and
releases are always seen.

Note that Godot's *Emulate Mouse From Touch* project setting (on by default) also sends a mouse
event for each touch, so mouse sources react to touches too unless you turn it off.

### On-screen controls

![VirtualJoystick settings in the Godot Inspector](assets/editor/VirtualJoystick.png)

Three `Control` nodes write to [virtual controls](godot-integration.md#virtual-controls), which you
bind like any other source:

| Control | Writes | Bind with |
|---|---|---|
| `VirtualJoystick` | a 2D value, length up to 1, up is −Y (like a real stick); zero on release. `Floating` centres the stick where the finger lands. | `InputSource.ForVirtual("touch_move")` on an `Axis2D` action |
| `VirtualButton` | 1 while any finger that started on it is down, else 0 | `ForVirtual("touch_jump")` + `PressedTrigger` (or any trigger) |
| `TouchZone` | the drag of a finger that started inside it, per tick, × `Sensitivity`; optionally 1 to `PressedControlName` while touched | `ForVirtual("touch_look")` on an `Axis2D` look action |

Common settings: `ControlName` (the virtual control), `UserNode` (the `InputUserNode` whose user it writes to;
or `User` in code; with neither it writes nowhere; a press stays with the user it started on, and changing the
target mid-press cuts the old user's control off),
`AcceptMouse` (drive it with the left mouse button for desktop testing; touch-emulated clicks are
ignored), `Visibility` (`Always` or `TouchscreenOnly`).

Lay them out with anchors like any GUI, for example a floating stick on the left half of the
screen and a `TouchZone` on the right half for camera look. Each control follows fingers that start
inside it, so several work at once. They read `_Input` and mark the events they use as **handled**,
so a finger on the stick is not also a gameplay touch or a mouse click; touches elsewhere pass
through. Hiding a control releases whatever it was holding.

Assign `virtual:touch_move`, `virtual:touch_look` and `virtual:touch_jump` to the Move, Look and Jump bindings in the Inspector. Scale Look's X and Y by 0.2 and give Jump a Pressed trigger. Both languages then read the same actions.

Controls that share a name each hold it through a handle of their own: two jump buttons give the
press until both are up, and hiding one cuts off only what it held.

Your own widgets can do the same with `user.HoldVirtualControl(name, value)` (a handle that holds a value until it is
released or canceled), `user.SetVirtualControl(name, value)` (a held value with no owner) and
`user.AddToVirtualControl(name, delta)` (values for the next tick only), or by deriving from `TouchControl`, whose
`HoldControl(name, value)` and `LetGoControl(name)` keep a handle per name for the control.

### Gestures

`Gesture` sources read the fingers together (and a laptop trackpad's pinch):

| `GestureChannel` | Value (per tick) | Path |
|---|---|---|
| `Pinch` | relative change of the distance between two fingers (+1 = twice as far apart); trackpad pinch adds `factor − 1` | `gesture:pinch` |
| `Rotate` | change of the angle between two fingers, in radians | `gesture:rotate` |
| `TwoFingerDrag` | movement of the two fingers' midpoint, in pixels | `gesture:two_finger_drag` |
| `Swipe` | for one tick after a quick one-finger flick: the unit direction (X or Y) | `gesture:swipe` |

A swipe needs a travel of 60 px and a release speed of 400 px/s; slower
movement is a drag. Long press and double tap are ordinary triggers on a touch source:
`touch:pressed` with a `HoldTrigger` or a `TapTrigger` with two taps. Laptop two-finger scrolling arrives as
`mouse:wheel`.

### Safe area

On-screen controls keep clear of notches, rounded corners and system bars: with `KeepInSafeArea`
(on by default) a control moves — and shrinks if it must — into the display's safe area when it
appears. Call `FitToSafeArea()` after changing layout; `GetSafeArea()` gives the area in viewport
pixels, and `SafeAreaOverride` sets it by hand (tests, custom frames).

### Touch layouts

Put on-screen controls under a `TouchLayoutRoot` to let players move, resize and fade them:

Assign a saved layout to the `TouchLayoutRoot` and apply it. In the C# JSON workflow, `TouchLayout.LoadJson` reads a file, with `Capture()` as a fallback when no layout exists (or the file is no layout this version reads: not JSON, or of another format number). Enable `EditMode` for drag editing, then disable it and save the new snapshot using `Capture().SaveJson(path)`.

The capture and apply workflow uses the C# API. GDScript projects can set up
the layout and on-screen controls in the Inspector.

A `TouchLayout` stores each control's rect by node name as fractions of the screen, so it survives
resolution and orientation changes, plus a `Scale` for every control (bigger buttons) and an
`Opacity`. The fractions are of the root's size, or of the viewport's while the root has none. Out of the scene
tree a root with no size has neither: `Apply` then sets only the opacity (the layout is applied again when the root
enters the tree), and `Capture` records nothing.
