# Godot integration

## The autoload and ticking

Enabling the plugin adds the `EnhancedInput` autoload. It processes while the tree is paused
(actions decide for themselves with *Trigger when paused*) and ticks its users:

| `TickMode` | When |
|---|---|
| `Auto` (default) | once per frame, right after the frame's input is delivered — before the first physics step and before `_Process`, so both see the same, current input |
| `Process` | in `_Process` |
| `Physics` | in every `_PhysicsProcess` step |
| `Manual` | only when you call `EnhancedInput.Tick(delta)` (then publish the frames with `PublishFrames`, if the host is out of the tree) |

### Project settings

Enable the plugin to register **Project Settings → Enhanced Input**. The
main autoload reads these settings as it enters the running scene tree.

| Setting under `enhanced_input/` | Default | Effect |
|---|---|---|
| `general/config` | Empty | The default `EnhancedInputConfig` resource for new users. A configuration set directly on the host takes precedence. |
| `general/tick_mode` | Auto | Selects when the host evaluates input. |
| `general/gui_policy` | RespectGui | Accepts presses through unhandled input and reads releases early. ReadEverything reads both in early input, including while UI has focus. |
| `general/reset_input_on_focus_loss` | On | Cuts off held input on focus loss or suspension. |
| `input_map/mirror_actions` | On | Enables the output bridge. A main-host user and its action must also opt in to mirroring. |

Configuration changes on the host apply to subsequently created users. Set an
individual user's configuration through its node or creation options.

### Event times

Godot does not give input events timestamps, so a user's runtime stamps each change when it reaches it
(Godot's monotonic clock) and places it within the frame by that time (on for users ticked by a host in real
time, off with `TickMode.Manual`,
where the deltas passed in are not wall-clock time; off, every change counts as arriving at the start
of its frame). Godot usually delivers the input of a frame in one burst before the frame, so arrival
times are only as fine as that: turn on **Project Settings → Input Devices → Buffering → Agile Event
Flushing** for finer times on platforms that support it. Backends and replays can place changes
exactly.

`ReleaseStuckInput` (on by default) compares held keys and buttons with Godot's own state each
tick and releases any whose release never arrived (it went to another window, or an overlay ate
it), for the users whose routes take Godot's input, on a host in the tree. It never presses anything, and leaves
replays and what the game gives a user with `Feed` alone (feed the release too). Turn it off for a test that sends
events through the host that Godot's `Input` never saw.

A host works without the autoload or a scene tree too: make it with `TickMode.Manual`, give a user a manual route,
feed it events with `user.Feed` and call `host.Tick`. That is how the test suite drives it.

## InputMap actions and `InputEventAction`

Two independent paths connect Godot's own action system:

1. **InputMap actions as sources.** An `InputSource` of kind `InputMapAction` reads a Godot action
   by name: from `InputEventAction` events and, for a user whose route polls the InputMap
   (`InputRoute.ForWindow(w).WithInputMap()`, on the main host, one route at a time), from
   `Input.GetActionRawStrength`. So `Input.ActionPress("jump")`, devices bound to the action
   in the Project Settings, and `Input.ParseInputEvent(new InputEventAction { … })` all drive it.
2. **`InputEventAction` drives game actions by name.** When a user's `RouteGameActionEvents`
   (`InputUserOptions`) is on (default), an `InputEventAction` whose `Action` equals the `Name` of an `EnhancedInputAction` in an
   active context injects input into that game action while pressed. Tests and tools can press
   game actions without knowing their keys:

Given a manual host, its manual-route user, and a Pressed Jump action named
`jump` in an active context, feed a Godot action event directly to the user.
Both examples tick the host before reading the result.

# [C#](#tab/csharp)

```csharp
user.Feed(new InputEventAction { Action = "jump", Pressed = true, Strength = 1f });
host.Tick(1.0 / 60.0);
GD.Print(user.WasTriggered(jump));
```

# [GDScript](#tab/gdscript)

```gdscript
var event := InputEventAction.new()
event.action = &"jump"
event.pressed = true
event.strength = 1.0
user.feed(event)
host.tick(1.0 / 60.0)
print(user.was_triggered(jump))
```

---

Below the [input limits](limits.md#input), no press is lost between ticks. Polling reads Godot's global input state, which ignores device
filters and what the GUI accepted; a route without `WithInputMap()` uses only the events its user receives.

## Focus loss

When the window or application loses focus, or the app is suspended, `EnhancedInput` cuts off every
user's held input (`ResetInputOnFocusLoss`, on by default) and on-screen controls let go of their
fingers, so nothing stays stuck after alt-tab or a phone call. Cut off is not released: held actions
end as `Canceled` with `EndReason` `FocusLost` or `ApplicationSuspended`, and release triggers do not
fire. `ResetAllInput(reason)` does the same on demand.

`InputEventAction`s have no real device, so through a host they reach the users whose routes claim the window
they arrive in. To drive another user in a test, feed the event to that user directly.

## Physical keys

Key sources match `InputEventKey.PhysicalKeycode` by default, so bindings follow key positions
whatever the keyboard layout. Set `KeyMatch` to `Logical` (the key code the layout produces) or
`Label` (the printed label) where the letter matters, e.g. "press I for inventory" menus. When you
build events by hand, set `PhysicalKeycode`.

## GUI focus

Ordinary action evaluation leaves the Godot event available to the scene.
A [rebind capture](rebinding.md#4-capture-the-next-press) marks the captured press
as handled. [On-screen controls](players-and-touch.md#on-screen-controls) also
handle touches and clicks they use. With `GuiPolicy.RespectGui` (default):

- **presses** and movement away from zero are read in `_UnhandledInput` — when a focused `LineEdit`
  or button accepts a key, gameplay does not see it;
- **releases** and movement toward zero are read in `_Input`, before the GUI — so a key held in
  gameplay never sticks when focus moves to a control;
- the mouse **position** is always tracked; mouse **motion** over a GUI control that stops it is
  not counted as look input.

`GuiPolicy.ReadEverything` reads everything in `_Input`, even while a control has focus.

When forwarding events from a Godot callback, pass the matching
[`IntakeStage`](xref:GodotEnhancedInput.IntakeStage). Use `Early` for `_Input`,
`Unhandled` for `_UnhandledInput`, and `Direct` for synthetic events that
should apply in full. In GDScript, use `feed_at_stage(event, stage)` with a
`GEI.IntakeStage` value.

## Menus driven by one user

An `InputUIAdapter` under a menu's `Control` lets one user's actions drive that menu. While the adapter is active (in
the tree, `Active`, its root visible, with a user):

- `Navigate` (a 2D action, up being (0, −1)) moves focus between the root's controls, by Godot's focus neighbors and
  layout, skipping disabled buttons. With nothing focused yet, the first press focuses the first focusable control.
- `Submit` presses the focused control as a click does: a toggle button toggles (a pressed button of a group that
  does not allow unpressing stays pressed), its group and the button raise their signals in a click's order, and the
  button's own `_pressed` runs. A disabled button is left alone. Then the adapter raises `Submitted`, unless a handler
  freed the button or the adapter.
- `Cancel` raises `Canceled`: close the menu, go back.
- `Scroll` scrolls the nearest `ScrollContainer`, once a rendered frame while the action is triggered, by its value
  times `ScrollSpeed` pixels a second, keeping fractions of a pixel for the next frame. Its triggers gate it as they
  gate any action: with a hold, scrolling starts once the hold is met.

`Navigate` must be a 2D action and `Scroll` an axis or a 2D one; another kind is refused with an error. The actions,
`FocusRootPath`, `Context` and `ContextPriority` can change while the adapter listens: it follows at once.

Focus goes only to controls of the root that are visible and take keyboard focus (`FocusMode` All). A focused control
that is hidden or freed is no longer `Focused`; the next navigation or submit focuses the first control again instead
of pressing anything. With `RememberFocus` (default) the focus is kept while the menu is closed and given back, with
Godot's GUI focus, when it reopens; turn it off to start from the first control each time. From code, `MoveFocus(side)`
moves focus a step as `Navigate` does, and `FocusControl(control)` focuses a control of the root (to open a menu on
its default button); `IsListening` says whether the adapter listens now.

Only the adapter's user counts (`User`, or the `InputUserNode` at `UserNode`), so two players' menus never move each
other's focus. Repeat comes from the bindings: give `Navigate` a `PulseTrigger`, and each pulse is one step.

**Gameplay while the menu is open.** Give the adapter a `Context`; it holds it on the user while active, at
`ContextPriority` (100), ignoring keys already held when it opens. A context with *Block Lower Priority* keeps
gameplay quiet until the menu closes. `InputUIAdapter.CreateContext(navigate, submit, cancel, scroll)` makes one:
arrows, the left stick and the D-pad navigate with a repeat (0.4 s, then every 0.1 s, and after a long frame one
step rather than the steps it missed); Enter and the south button
submit; Escape and the east button cancel; the right stick scrolls.

# [C#](#tab/csharp)

```csharp
var adapter = new InputUIAdapter
{
    Navigate = uiNavigate, Submit = uiSubmit, Cancel = uiCancel,
    Context = InputUIAdapter.CreateContext(uiNavigate, uiSubmit, uiCancel),
    User = player,
};
pauseMenu.AddChild(adapter);
adapter.Canceled += () => pauseMenu.Hide();   // hiding the menu releases its context
```

# [GDScript](#tab/gdscript)

```gdscript
var adapter := InputUIAdapter.new()
adapter.Navigate = ui_navigate
adapter.Submit = ui_submit
adapter.Cancel = ui_cancel
adapter.Context = adapter.create_context(ui_navigate, ui_submit, ui_cancel, null)
adapter.set_user(player)
pause_menu.add_child(adapter)
adapter.Canceled.connect(pause_menu.hide)
```

---

**Focus.** A viewport has one GUI focus. With `GrabGuiFocus` (default) the adapter gives the focused control Godot's
focus, so it draws as focused, and a click inside the root moves the adapter's focus too. Use it when each user's
menu has a viewport of its own (a menu per SubViewport in split screen), or for one player. For two users' menus in
one viewport, turn it off: each adapter keeps a focus of its own (`Focused`, `FocusChanged`) and moves its `Highlight`
control over the focused one, following it every frame as the layout moves it or a container scrolls it, and hidden
while nothing can have focus.

**Godot's `ui_*` actions** are untouched: Godot still navigates on them where a control has GUI focus. With
`GuiPolicy.RespectGui` a press Godot acts on is handled and does not reach the user, so one press moves focus once.
With `GuiPolicy.ReadEverything` both act, so one press moves focus twice: bind the UI context to other inputs, or turn
`GrabGuiFocus` off.

The mouse and touch work on the menu as Godot's GUI always does; per-user pointers in split screen come from the
routes' pointer regions ([split screen](#split-screen-and-subviewports)). A virtual cursor (a pointer moved by a
stick) is not part of the adapter.

## Joypads

Joypad sources can name a device or use −1 for any pad the user's route gives it. When a joypad disconnects,
what it held is cut off: its actions end canceled with `DeviceDisconnected`.

## Virtual controls

`user.SetVirtualControl("name", value)` sets a named control that `Virtual` sources read, until
changed. `user.AddToVirtualControl("name", delta)` adds to it for the next tick only (drags,
flicks). Use them for on-screen controls, network or replay input, and tests. The built-in
`VirtualJoystick`, `VirtualButton` and `TouchZone` write virtual controls; see
[users and touch](players-and-touch.md).

## Signals and C# events

`InputUser` signals: `ActionStarted`, `ActionOngoing`, `ActionTriggered`, `ActionCompleted`,
`ActionCanceled` (each with the `EnhancedInputAction`), `SequenceEvent`, `ContextsChanged`, `Closed`,
`RouteChanged`, `DeviceLost`, `DeviceRegained`, `DevicesAvailableChanged`; its feature objects have their own
(`user.Rebinding`: `BindingsChanged`, `RebindCaptured`, `RebindCaptureCanceled`; `user.Prompts`:
`Changed`, `InputDeviceChanged`…). `EnhancedInput` signals: `UserCreated`, `UserClosed`, `DeviceConnectionChanged`,
`UnclaimedDeviceUsed`, `JoypadReconnectAmbiguous`. In C#, the signals are also events
(`user.ActionTriggered += …`), and `user.ActionEvent` streams every event with its full `ActionEventArgs`.

## Testing your game headless

- Make an `EnhancedInput` with `TickMode.Manual` and a user with `InputRoute.Manual()`; drive it with `Feed`,
  `InputEventAction`, `SetVirtualControl` or `Inject`, and call the host's `Tick` yourself.
- Build key events with `PhysicalKeycode`.
- No frames need to run: everything happens inside `Tick`.

## Physics and process frames

Users tick at one rate (see `TickMode`), but game code reads input in two loops at different rates.
Read what happened this frame (an action triggered, an input pressed) through the view of the loop you are in:

Both callbacks use the Jump action resource.

# [C#](#tab/csharp)

```csharp
public override void _PhysicsProcess(double delta)
{
    if (user.Physics.WasTriggered(jumpAction)) Jump();
}
```

# [GDScript](#tab/gdscript)

```gdscript
func _physics_process(_delta: float) -> void:
    if user.physics.was_triggered(jump_action):
        jump()
```

---

A view collects the events of every tick and shows them for exactly one frame of its loop. A short press in a
rendered frame without a physics step is still seen by the next physics step, and a frame with two physics
steps does not see it twice. The autoload starts a new physics frame at each physics step and a new process
frame each rendered frame (an `InputUserNode` with its own host does the same for it; a host out of the tree,
ticked by hand, is published with `PublishFrames`). Values and `IsTriggered` reflect the latest publication of the loop you read. A user's views exist from its creation. Two presses between frames read as one
`WasPressed` (`GetState(jump).PressCount` counts them). `WasPressed` and `WasReleased` are the input's own edges
(`InputEdges`: it went down, it was let go, whatever the triggers do); `WasStarted`, `WasTriggered`, `WasCompleted` and
`WasCanceled` are the triggers' lifecycle.

## Scene-local mapping contexts

Add an `EnhancedInputContextNode` to a scene, pick its mapping context and point *User Node* at the
`InputUserNode` whose user gets it (or set `User` in code): the context is active on that user while the
node is in the tree — a vehicle's controls while you sit in it, a menu's while it is open. With neither set it
holds nothing: there is no default user. It follows the `InputUserNode`'s user when the node makes a new one. With
*Only While Parent Visible* it follows its parent's visibility; *Active* switches it off by hand. Several
nodes may hold the same context; it stays until the last one lets go.

## Godot's InputMap

**Importing.** *Import InputMap* in the Enhanced Input dock turns the project's input actions (Project
Settings → Input Map) into action files and one `input_map.tres` mapping context in a folder you pick:
keys (with Ctrl/Shift/Alt/Meta), mouse buttons, joypad buttons and axis directions, with each action's
deadzone. Godot's built-in `ui_*` actions are left out. Each action keeps its Godot name exactly; its file is named
after it, with characters a file name cannot hold turned into `_` (an empty name becomes `action`, a name Windows
reserves for a device such as `CON` gets a trailing `_`, and a very long name is cut). When that name is taken, the
action gets the next free one: `move left` and `move_left` become `move_left.tres` and `move_left_2.tres`, and `Jump`
and `jump` become `Jump.tres` and `jump_2.tres` on every system, since names that differ only by case are one file on
Windows and macOS. Which action gets which name does not depend on the order of the Input Map. An action file already
there under one of the action's names (`jump.tres`, `jump_2.tres`…) that holds the action of exactly the same name, from
an earlier import, is used as it is, with the changes made to it since; importing again creates no duplicates. Nothing
else is overwritten or merged: another action (one renamed since an earlier import, say), another kind of resource, a
file that does not load or a folder keeps its name, and the action goes beside it. The mapping context gets the first
free name of `input_map.tres`, `input_map_2.tres`… The report counts the actions created and reused and lists the
renamed files and the files left as they were. An action held by more than one of its files stops the import before
anything is written, and the report names every such file. If a save fails part way (a full disk), the import stops and
names the files it created, which are kept; no file that was there before is changed or removed, and importing again
uses them. Mouse buttons keep their modifier keys too. The report lists what was skipped and what was
approximated: modifier keys are matched as held keys (other modifiers held as well do not stop the
mapping), and Command-or-Control becomes the key of the platform importing it. Only Godot's own `ui_*`
actions are left out; a project's action that happens to start with `ui_` is imported. From code:
`InputMapImporter.FromProjectSettings()` or `FromInputMap()`.

**Mirroring back.** Set an action's *Mirror To Input Map* to a Godot action name and that action is pressed
(with the strength) while the enhanced action is triggered, so addons and code that call
`Input.IsActionPressed("jump")` keep working. Missing Godot actions are created at run time. When several
actions or users mirror into the same Godot action, the strongest wins. Turning mirroring off, or
renaming or clearing a target, releases what was pressed. Only the state is set, no events are sent, and
feedback is prevented: an action that reads a Godot action which leads back to its own target —
directly, or through other mirrored actions of any user — does not mirror. Only users of the main host that ask
for it mirror (`new InputUserOptions { MirrorsToInputMap = true }`); a host demoted from main stops their mirroring
and releases what it pressed. Turn it off project-wide with `enhanced_input/input_map/mirror_actions`.

## Project settings

Project Settings → Enhanced Input (added while the plugin is enabled):

| Setting | What |
|---|---|
| `enhanced_input/general/config` | the `EnhancedInputConfig` every user loads (unless its options name another) |
| `enhanced_input/general/tick_mode` | Auto, Process, Physics or Manual |
| `enhanced_input/general/gui_policy` | how input is shared with the GUI |
| `enhanced_input/general/reset_input_on_focus_loss` | release held input when the game loses focus |
| `enhanced_input/input_map/mirror_actions` | the InputMap output bridge |

The autoload applies them when it starts; setting the same properties on it from code still works.

## Picking actions in the Inspector

In any script, a property typed as `EnhancedInputAction`, `EnhancedInputMappingContext` or
`EnhancedInputConfig` gets a dropdown of the project's files of that kind next to the resource picker. A
string property that holds an id gets a dropdown of ids with a hint:

Export a string field and use `interact` as its initial action ID in either language. C# can also set the Inspector placeholder to `EnhancedInputHints.ActionId`. The exported field stores the ID used to resolve the action at runtime.

## Split screen and SubViewports

Two users share a window with pointer regions — usually the `SubViewportContainer` showing each one's view:
`InputRoute.ForWindow(w).Shared().WithPointerRegion(leftView)` and `…(rightView)`. Mouse and touch events then reach
a user only inside its region, with positions converted to it (to the SubViewport's pixels when the container
stretches), and pointer sources and `PointerSpaceModifier` work per user. A mouse button or finger pressed in a
user's region stays with that user — its movement, release and cancel — until it is released, wherever it goes.
Keys reach every user sharing the window; pads go to the routes that claim them.

## More than one window

A native window's events never pass the main window. A user whose route claims it
(`InputRoute.ForWindow(window)`) gets them, in the same GUI-aware way: the host puts a small relay node in that
window — a second screen, a tool window. Focus moving between the game's own windows is not treated as losing
focus. A window that leaves the tree cuts off what was held through it (its claim stays, so it works again when it
comes back); a route that gives the window up removes the relay and cuts off what it held.

## Editor tools and tool scripts

The autoload does not run in the editor. For editor plugins, `@tool` scripts, or a scene that should not
depend on the autoload, use an `InputUserNode` with *Own Host* on: it runs a host of its own (not the main host),
holds its *Contexts* on its user, ticks it in `_Process`, and gives it the events the node receives (or that you
feed it):

Configure the plugin's user node as described in [Editor and headless input](users-routing.md#editor-and-headless-input). Both callbacks forward the event and pass it along. Read evaluated input after the host ticks.

# [C#](#tab/csharp)

```csharp
public override int _Forward3DGuiInput(Camera3D camera, InputEvent inputEvent)
{
    _input.User.Feed(inputEvent);
    return (int)AfterGuiInput.Pass;
}
```

# [GDScript](#tab/gdscript)

```gdscript
func _forward_3d_gui_input(_camera: Camera3D, input_event: InputEvent) -> int:
    input_node.get_user().feed(input_event)
    return EditorPlugin.AFTER_GUI_INPUT_PASS
```

---
