# Public input API: proposal

**Status: reviewed (phase 0 of [architecture.md](architecture.md) §11).** The architectural direction was
approved in the review of 2026-12-06 on PR 21. Section 9 records the review's decisions, and sections 2 and 3
now pin the contracts it asked for. Nothing here is implemented yet. Phase 3 starts once the checks in §8 pass.

Pre-1.0 policy (architecture §6.3): the new API replaces the old one, with no compatibility wrappers,
deprecated aliases or migration of old saved formats. The demo, generated code, docs and tests move to it in
the same change. No new features are added while the API is being stabilized.

## 1. Summary

| Today | Proposed |
|---|---|
| `InputPlayer`: a `Node` per player, owned by the autoload, addressed by index | `InputUser`: a handle to one independent consumer of input. It has no index and is not a scene node. The internal `InputWorld` owns its state. |
| Player 0 always exists, and action shortcuts, generated readers, context nodes and GDScript calls default to it | The explicit API starts with **zero users**. Every read names its user. Optional adapters (§6) do the setup for common scenes. |
| Device ownership through player fields (`AcceptKeyboardMouse`, `JoypadDevices`, `AcceptTouch`, …) and `AttachWindow(window, players)` | One **route** per user: `InputRoute.ForWindow`, `ForDevices` or `Manual`, combinable. Conflicting claims are rejected; sharing and transfer are explicit (§2.2). |
| Users are created through a static entry point or a player list | Users are created on a host instance: `host.CreateUser(route)`. The autoload is the usual host, and standalone hosts use the same path. |
| The same queries on `InputPlayer`, on the action resource (`jump.WasPressed()`), on frame views, and twice in GDScript (`was_pressed`, `was_pressed_for`) | **One vocabulary** on `InputUser` and its two frame views. GDScript uses the same names in snake_case on the same objects. |
| About 200 public members on one class (rebinding, profiles, haptics, prompts, recording, modes, sensors, profiler…) | Core queries and contexts on `InputUser`. Each feature is a sub-object (`user.Rebinding`, `user.Haptics`, …), following the feature modules of phase 2 (§2.3). |
| Each consumer of a binding (runtime, prompts, rebind conflicts, editor, profiler) resolves layouts and overrides on its own | **One effective-binding resolver** that every consumer reads (§2.7) |

## 2. Types

### 2.1 `EnhancedInput`: the host

```csharp
public partial class EnhancedInput : Node
{
    // The main host (the autoload), or null. Only a host with IsMainHost sets it. A convenient reference to the
    // usual host, not a second way to create users: every member below is an instance member.
    public static EnhancedInput Instance { get; }
    [Export] public bool IsMainHost { get; set; } = true;   // false for an editor plugin's, a tool's or a test's own host

    // Users. Every host, main or not, creates and lists users the same way.
    public InputUser CreateUser(InputRoute route, InputUserOptions options = null);   // throws InputRouteConflictException (§2.2)
    public IReadOnlyList<InputUser> Users { get; }                                    // open users, in creation order
    public IReadOnlyList<InputUser> GetDeviceUsers(InputDeviceInfo device);           // the users the device reaches
    public void TransferDevice(InputDeviceInfo device, InputUser to);                 // an intentional move (§2.2)
    public EnhancedInputAction FindAction(string idOrName);                           // in the host's configuration

    [Signal] public delegate void UserCreatedEventHandler(InputUser user);
    [Signal] public delegate void UserClosedEventHandler(InputUser user);
    [Signal] public delegate void UnclaimedDeviceUsedEventHandler(InputDeviceInfo device, InputEvent @event);
    [Signal] public delegate void DeviceConnectionChangedEventHandler(InputDeviceInfo device, bool connected);
    [Signal] public delegate void JoypadReconnectAmbiguousEventHandler(InputDeviceInfo device, Godot.Collections.Array<InputUser> candidates, InputUser chosen);

    public int MaxStepsPerTick { get; set; }   // the world's per-tick step limit (today InputPlayer.MaxStepsPerTick, a constant)

    // Reconnecting stays a world policy (architecture §4; design DEV-5, DEV-7, DEV-8):
    public ReconnectPolicy ReconnectWithoutSerial { get; set; }
    public IReadOnlyList<InputUser> GetReconnectCandidates(InputDeviceInfo device);
    public bool IsJoypadReconnectPending(InputDeviceInfo device);
    public bool ResolveJoypadReconnect(InputDeviceInfo device, InputUser user);

    // Kept as they are today: TickMode, Configuration, GuiPolicy, ResetInputOnFocusLoss, ReleaseStuckInput,
    // StuckInputReleased, DeviceCheckSeconds, StopHapticsWhenInactive, backends, Devices, GetDevice,
    // GetJoypadDevice, GetDeviceForChannel, ConnectedJoypads, VerifyConnectedDevices, NotifyJoypadConnection,
    // ResetAllInput, DescribeState, PublishFrames, DeviceProfiles.
    public bool FeedEvent(InputEvent @event, IntakeStage stage = IntakeStage.Direct);   // routing decides who gets it
    public void Tick(double delta);                                                     // TickMode.Manual
}
```

There is no static `CreateUser` and no `Host` in `InputUserOptions`, so a user's host is never named twice. The
usual C# call is `EnhancedInput.Instance.CreateUser(route)`; a test or a tool calls `CreateUser` on its own
host. GDScript calls `EnhancedInput.create_user(route, null)`: there `EnhancedInput` is the autoload, the same
instance.

**Several hosts.** Each host has its own world: its own users, claims and ticks. A host that listens to
Godot's input (the main host, or an `InputUserNode` with `OwnHost` and `ListenToInput`) routes every event it
receives within its own claims, so two listening hosts both see the same physical event. That is the game's
choice of running two listening hosts. A host that does not listen receives only what is fed to it, and
never polls global input (`InputMap`, `Input`): InputMap polling is a main-host feature (§2.2).

**Main thread.** Hosts, users, routes, frames and feature objects are used from the main thread. Debug builds
check this and throw `InvalidOperationException`.

`InputDeviceInfo` becomes a `RefCounted`, so it can travel in signals and GDScript. `IsJoypad` is new, a
shortcut for `Kind == InputDeviceKind.Joypad`. Its `IsConnected` becomes `IsDeviceConnected` (GDScript
`is_device_connected()`): every Godot object already has an `IsConnected(signal, callable)`.

### 2.2 `InputRoute`: how events reach a user

```csharp
[GlobalClass]
public sealed partial class InputRoute : RefCounted   // immutable: every With… returns a new route
{
    public static InputRoute ForWindow(Window window);               // that window's keyboard, mouse, touch and InputEventAction
    public static InputRoute ForDevices(params InputDeviceInfo[] devices);   // explicit claims
    public static InputRoute ForDevices(DeviceFilter filter);        // a live selection rule
    public static InputRoute Manual();                               // only Feed, Inject and virtual controls on the handle

    public InputRoute WithDevices(params InputDeviceInfo[] devices); // a window plus a pad, for example
    public InputRoute WithoutDevices(params InputDeviceInfo[] devices);
    public InputRoute Replace(InputDeviceInfo from, InputDeviceInfo to);
    public InputRoute WithPointerRegion(Control region);             // split screen: pointer events inside the region
    public InputRoute WithInputMap();                                // poll Godot's InputMap (main host only, one route at a time)
    public InputRoute Shared();                                      // this route's claims may overlap other Shared claims
}

public enum DeviceFilter { AnyJoypad, UnclaimedJoypads, AnyXR, AnyBackendDevice }

public sealed class InputRouteConflictException : InvalidOperationException
{
    public IReadOnlyList<InputRouteConflict> Conflicts { get; }      // each: the device or window, the user holding it, why
}
```

On `InputUser`:

```csharp
public InputRoute Route { get; }
public void SetRoute(InputRoute route);                                  // throws InputRouteConflictException
public bool TrySetRoute(InputRoute route, out IReadOnlyList<InputRouteConflict> conflicts);
```

**Claims.** A route claims what it names. `ForWindow` claims the window's keyboard, mouse, touch and
`InputEventAction` events, as the window receives them (its focus, `GuiPolicy`). `ForDevices(devices)` and
`WithDevices` claim those devices **explicitly**. `ForDevices(filter)` **selects** devices by a rule. A route is
exclusive unless it is `Shared()`.

**Rules.** Routing happens before context consumption.

1. **No silent stealing.** An explicit claim on a device or window that another user claims exclusively is a
   conflict. `CreateUser`, `SetRoute` and `TrySetRoute` are transactional: on a conflict nothing changes (no
   user is created, the route stays as it was), and the conflict names the device or window and the user
   holding it.
2. **Sharing is mutual.** A device or window reaches several users only when every route claiming it is
   `Shared()`. An exclusive claim on a shared device, or a shared claim on an exclusive one, is a conflict.
   Each user evaluates its own contexts and consumption (architecture §6.2).
3. **Transfer is intentional.** `host.TransferDevice(device, to)` moves an explicit claim: the device leaves
   its owner's route and joins `to`'s. The old owner's held input on it ends as cut off with
   `InputEndReason.DeviceReassigned`, and both users raise `RouteChanged`. A `Manual` route cannot take
   devices (`ArgumentException`).
4. **Explicit claims take precedence over filters.** A filter is a live selection rule, re-evaluated when a
   device connects or disconnects and when claims change, never a claim made every tick. `AnyJoypad`
   selects every joypad that no other route claims explicitly; `UnclaimedJoypads` also yields to other
   filters. When an explicit claim takes a device a filter had selected, the filter's user loses it like a
   transfer (cut off with `DeviceReassigned`); that holds for a `Shared()` explicit claim too, since sharing
   is only between routes that are both shared. Two exclusive routes whose filters can select the same devices
   (two `AnyJoypad` routes, say) are a conflict when the second is made; `UnclaimedJoypads` never conflicts.
5. **Hotplug.** A connecting device first goes back to the user that claimed it explicitly before it was lost
   (the reconnect policy of §2.1, design DEV-5 to DEV-8), then to the filters. A device that no route claims
   or selects raises `UnclaimedDeviceUsed` when it is used.
6. **The join event is consumed.** The event that raised `UnclaimedDeviceUsed` reaches no user. A handler that
   creates a user for the device may deliver it with `user.Feed(@event)`, once. `InputJoinAdapter` does that
   when `ConsumeJoinPress` is false.
7. **Pointers.** `WithPointerRegion` routes pointer events inside the region. A press, drag or touch contact
   that starts inside a user's region stays with that user until it is released, even outside the region.
8. **Routing changes from callbacks commit after the step.** A route change, a transfer or a user created
   from an action callback is checked at once, against the committed claims and the claims still pending in
   that step, so two `CreateUser` calls for the same pad in one callback make the second throw. The call
   returns at once (the user is open, `Route` is the new route), and routing follows it when the current
   step's dispatch ends (§2.5). The step in progress is never re-routed.

   *A step* is one input transaction: the time that passes up to one queued event, and that event, evaluated
   together. Evaluating the passing time first (a Hold that completes before the release that follows it) is
   the first part of the same step, not a step of its own: the event already taken from the queue for the step
   finishes with the owner it was taken for. Events fed after the change follow the new route, and events still
   queued for the previous owner on what it lost are dropped. (Decided in the review of 2026-12-07: kept as
   documented.)
9. **Losing a device is never a release.** Closing a user, changing its route or a transfer cuts off the
   input it held on what it loses, with `DeviceReassigned`, `FocusLost` or `Cleared`.
10. **InputMap polling is opt-in.** `WithInputMap` reads global state that bypasses routes and the GUI. Only a
    route of the main host can ask for it, and only one route at a time (design ROB-2); a second is a
    conflict. `Manual()` receives nothing from Godot.

Per-device signals on the user: `DeviceLost(device)` and `DeviceRegained(device)` for each routed device, and
`HasDevices` with `DevicesAvailableChanged(bool)` for "none of its devices is left".

**As built (phase 3, slices 2 and 2b).** Every rule above. Details settled while building:
- **Claims.** `ForDevices` takes joypads and backend devices only; the keyboard, mouse, touch and pen come with a
  window. `AnyXR` and `AnyBackendDevice` overlap (an XR device is a backend device). `UnclaimedJoypads` yields to
  every other filter, so it overlaps only another `UnclaimedJoypads` route, and two of those share the leftover
  pads only when both are shared: sharing stays mutual for fallback routes too.
- **The commit point (rule 8).** Claims change at once: a second conflicting call in the same callback throws,
  and the next event is routed by the new claims. What a user loses is cut when the current evaluation step
  ends: the step in progress is never re-routed, and the next step sees the cut. Losing a claim also drops what
  was queued for the user on it and not evaluated yet, so stale events start nothing more for the previous
  owner, and they are not handed to the new one either. A claim given back before the step ends is not cut. A
  physical loss (a disconnect, a claimed window leaving the tree) is always cut, after the events that really
  happened before it; the device's index is taken when it is lost, so a pad that comes back elsewhere before
  the step ends keeps its new input. A change made while time passes before an event (the first part of a step)
  commits after that event: the event, already taken from the queue for this step, belongs to the step in progress
  and reaches the previous owner (pinned by a Hold that completes before a release and transfers its pad). An event
  fed from that callback is routed by the new claims and reaches the new owner; only the cut of what the previous
  owner held waits for the step's end.
- **Windows.** A window other than the host's own gets a relay node; a window attached for players already hands
  its events to users. Through a relay, users get only that window's events (keyboard, mouse, touch, pen,
  gestures) and its game action events: Godot gives pad and MIDI events to every window, and those reach users
  through the host only. Losing a window cuts what it gave, raw or injected. A claimed window that leaves the
  tree cuts with `FocusLost` and keeps the claim.
- **Hotplug (rule 5).** `DeviceLost` and `DeviceRegained` are raised for devices that reach the user, claimed or
  selected. `HasDevices` is true while the user's window, the InputMap or a connected device it claims or selects
  gives it input (a window while it is in the tree); `DevicesAvailableChanged` is raised when that flips. A returning pad without a serial goes, among
  the missing pads of its model that users claim, to the one lost first. The question form of that choice is the
  users' since slice 4e: `GetReconnectCandidates`, `IsJoypadReconnectPending`, `ResolveJoypadReconnect(device, user)`
  and `JoypadReconnectAmbiguous(device, candidates, chosen)`.
- **Joining (rule 6).** `UnclaimedDeviceUsed` is raised for a joypad button press or a stick or trigger pushed past
  half (once until it comes back), and for a backend device's control set past half (with a null event; tracked
  streams such as poses never count). The event reaches no user, at either of Godot's input stages. It is a
  host-wide signal; `InputJoinAdapter` listens to it and makes a user for the pad.
- **Pointer regions (rule 7).** A region narrows only its window's pointer events. Two users splitting one window
  share it: both routes are `Shared()`. A region that is freed or out of the tree takes no pointer events. A
  pressed pointer stays with its user within the window it was pressed in: a pointer is its window, device and id,
  so the same touch index in two windows is two pointers. A pointer held in a region that is freed or leaves the
  tree is cut off (`FocusLost`) at its next event, never left waiting for a release that will not reach its user.
- **InputMap (rule 10).** The main host is the one with `IsMainHost` that is `EnhancedInput.Instance`. Losing the InputMap
  is a cut like any other loss. Polled actions and a window's game action events share their channels, so a user
  that has both and loses one has those actions cut either way.

### 2.3 `InputUser`: one independent consumer

```csharp
[GlobalClass]
public sealed partial class InputUser : RefCounted
{
    // Identity and lifetime (below)
    public InputUserId Id { get; }            // kept after Close
    public string Name { get; set; }          // a label for diagnostics and pickers; settable after Close too
    public EnhancedInput Host { get; }        // null once the host is gone
    public bool IsOpen { get; }
    public void Close();                      // idempotent
    [Signal] public delegate void ClosedEventHandler();

    // Routing (§2.2)
    public InputRoute Route { get; }
    public void SetRoute(InputRoute route);
    public bool TrySetRoute(InputRoute route, out IReadOnlyList<InputRouteConflict> conflicts);
    public bool HasDevices { get; }
    [Signal] public delegate void RouteChangedEventHandler(InputRoute route);
    [Signal] public delegate void DeviceLostEventHandler(InputDeviceInfo device);
    [Signal] public delegate void DeviceRegainedEventHandler(InputDeviceInfo device);
    [Signal] public delegate void DevicesAvailableChangedEventHandler(bool available);

    // Configuration and contexts (below)
    public EnhancedInputConfig Configuration { get; }
    public void LoadConfiguration(EnhancedInputConfig config, bool activateStartupContexts = true);
    public EnhancedInputMappingContext FindContext(string idOrName);
    public EnhancedInputAction FindAction(string idOrName);
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions options = default);
    public ContextHandle PushContext(string idOrName, int? priority = null, ContextOptions options = default);
    public ContextHandle SwitchContext(ContextHandle from, EnhancedInputMappingContext to, int? priority = null, ContextOptions options = default);
    public ContextHandle SwitchContext(EnhancedInputMappingContext from, EnhancedInputMappingContext to, int? priority = null, ContextOptions options = default);
    public bool RemoveContext(EnhancedInputMappingContext context);  // ends the activation for every holder
    public void ClearContexts();
    public IReadOnlyList<EnhancedInputMappingContext> Contexts { get; }   // by priority
    public int? GetContextPriority(EnhancedInputMappingContext context);
    [Signal] public delegate void ContextsChangedEventHandler();
    public InputScope CreateScope(Node owner = null);                     // subscriptions and contexts released together
    public void RefreshBindings();                                        // after editing an active binding in place

    // The one action-query vocabulary, for the latest tick. The frame views (§2.5) cover a process or physics frame.
    public bool IsTriggered(EnhancedInputAction action);
    public bool IsInputDown(EnhancedInputAction action);
    public bool WasPressed(EnhancedInputAction action);    // input edges, whatever the triggers do
    public bool WasReleased(EnhancedInputAction action);
    public bool WasStarted(EnhancedInputAction action);    // trigger lifecycle
    public bool WasTriggered(EnhancedInputAction action);
    public bool WasCompleted(EnhancedInputAction action);
    public bool WasCanceled(EnhancedInputAction action);
    public bool WasTriggeredWithin(EnhancedInputAction action, double seconds);
    public bool ConsumeTriggered(EnhancedInputAction action, double withinSeconds = 0.0);
    public ActionValue Read(EnhancedInputAction action);                       // §2.4
    public T Read<T>(EnhancedInputAction action);
    public bool TryRead<T>(EnhancedInputAction action, out T value);
    public TriggerPhase GetPhase(EnhancedInputAction action);
    public ActionSnapshot GetState(EnhancedInputAction action);                // an immutable copy (§2.9)
    public IReadOnlyList<ActionSnapshot> GetAllStates();

    public InputFrame Process { get; }                                         // §2.5
    public InputFrame Physics { get; }

    // Events
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback);
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback);   // and OnStarted, OnCompleted, OnCanceled
    public void UnbindAll(EnhancedInputAction action);                        // every subscription to one action
    public event Action<ActionEventArgs> ActionEvent;
    [Signal] public delegate void ActionStartedEventHandler(EnhancedInputAction action);  // and Ongoing, Triggered, Completed, Canceled
    [Signal] public delegate void SequenceEventEventHandler(EnhancedInputAction action, StringName name);
    public event Action<SequenceEventArgs> SequenceEventRaised;
    public bool EmitActionSignals { get; set; }

    // Input that does not come from a route
    public bool Feed(InputEvent @event, IntakeStage stage = IntakeStage.Direct);   // any route; the only intake of a Manual route
    public void Inject(EnhancedInputAction action, ActionValue value);             // one tick
    public void StartInjecting(EnhancedInputAction action, ActionValue value);     // until StopInjecting
    public void StopInjecting(EnhancedInputAction action);
    // Inject and StartInjecting both have overloads for bool, float, Vector2, Vector3, Vector4 and Quaternion.
    public void SetVirtualControl(string name, Vector4 value);                     // with today's overloads, AddToVirtualControl, CancelVirtualControl
    public void ClearInput(InputEndReason reason = InputEndReason.Cleared);

    public void SetActionEnabled(EnhancedInputAction action, bool enabled);
    public bool IsActionEnabled(EnhancedInputAction action);

    // Feature sub-objects, one per feature module of phase 2. Each holds the existing API, moved (§7.1).
    public InputUserLayouts Layouts { get; }         // module "Layouts"
    public InputUserRebinding Rebinding { get; }     // module "Rebinding & profiles": slots, rebinding, capture
    public InputUserProfiles Profiles { get; }       // module "Rebinding & profiles": the profile, files, presets
    public InputUserModes Modes { get; }             // module "Modes"
    public InputUserPrompts Prompts { get; }         // module "Prompts"
    public InputUserHaptics Haptics { get; }         // module "Haptics"; also force feedback
    public InputUserSensors Sensors { get; }         // module "Sensors"
    public InputUserRecording Recording { get; }     // module "Recording & replay"
    public InputUserView View { get; }               // the view half of module "Godot output"
    public InputUserOwnership Ownership { get; }     // module "Structured values": explicit owners (§2.6)
    public InputUserDiagnostics Diagnostics { get; } // module "Profiler & debug": observes, never steers
}
```

Operations live in one place. `InputUser` has no shortcuts into its feature objects (no `GetPrompt` or
`SetLayout`): those are `user.Prompts.Text(action)` and `user.Layouts.Set(idOrName)`, in C# and GDScript.
The other modules of architecture §5.4 have no sub-object of their own. **Scopes** are `CreateScope` and the
context handles. **Sequences** are the sequence events above. **Structured values** are read with `Read<T>`.
InputMap mirroring, the other half of **Godot output**, is a user option.

Each feature sub-object keeps today's members with `InputPlayer` replaced by `InputUser` (§7.1). Their exact
signatures are written out in the API snapshot (§8) before phase 3, not frozen here.

`InputUserOptions` holds what is fixed when a user is created: `Name`, `ProfileId`, `Configuration` (null: the
host's as it is at creation; the user does not follow a later change), `ActivateStartupContexts` (default
true), `MirrorsToInputMap` (default false: a user never presses Godot's InputMap actions unless asked),
`RouteGameActionEvents` and `AnalogSampling`. By default `CreateUser` loads the host's configuration and activates its startup contexts,
as player 0 does today, so id and name lookups work at once.

#### Identity

`InputUserId` is an opaque `readonly struct` made of the host world's identity, a storage slot and a
generation. Two users are equal only when all three match, so users of two hosts never compare equal even when
their slots and generations do. It is stable for the user's life and kept after `Close`. It is not a player
number, a profile id or a network peer id, and it is not saved: a game that needs a lasting identity keeps its
own. `ToString()` gives a short form for logs.

#### Lifetime

Three layers, each with its own lifetime:

| Layer | What it is | Lives |
|---|---|---|
| `InputUser` | The public handle: a `RefCounted` that C# and GDScript hold, with the API and the signals. It keeps no state of its own, only a reference to the user's state. | As long as anything holds it (Godot's rules) |
| User state (internal) | Managed, owned by the world: the identity, the lifecycle (`Open`, `Closing`, `Closed`), the generation, the name, the last route, and what a closed user answers. | Held by the world while open; after `Close`, until the last handle is gone |
| `InputWorld` (internal) | Storage, evaluation and routing of every open user. | The host's life |

- **One handle per user, while it is valid.** The world hands out the same `InputUser` object for a user
  every time, so equality, signal connections and dictionary keys behave in both languages. Its feature
  sub-objects are created once and are stable too. Comparing `Id` is always safe.
- **Disposing is Godot's, not the user's.** `InputUser` does not override `Dispose`. Disposing a handle ends
  that wrapper only: the user stays open, and the next API that returns it (`host.GetUser(id)`, a signal)
  makes a fresh wrapper over the same state. A disposed handle is no way to the user: every member throws
  `ObjectDisposedException`, reads included. So there are three cases: a valid handle of an open user, a valid
  handle of a closed user (the tombstone below), and a disposed handle, which supports nothing. Signal connections belong to the disposed wrapper and go with
  it. A handle a script may hold must not be disposed: Godot then strips the script's reference (§8). Nothing
  in the API asks for `Dispose`; `Close()` is the supported way to end a user.
- **Dropping every reference does not close a user.** The world holds the state of an open user. Adapters
  (§6) call `Close` for the user they made.

**Closing.** The lifecycle is `Open → Closing → Closed`, one way. `IsOpen` is false from the moment `Close()`
starts.

1. `Close()` on an open user enters `Closing`. On a user that is `Closing` or `Closed` it does nothing, so a
   handler cannot close it again.
2. While `Closing`, every mutation is rejected as on a closed user (`ObjectDisposedException`; GDScript: an
   error and a neutral result). A handler of a cut event therefore cannot push a context, inject input,
   change the route or select an owner. Reads answer as they would after the step that ends each action:
   the action a cut event is for reads as just canceled, and the others as they were.
3. Input the user was given but has not evaluated yet is dropped. Its held input is cut off: each ongoing
   action ends with `Canceled` and reason `Cleared`, so subscribers hear the end of what they were tracking.
   No physical release is made up.
4. Its ownership selections, claims and routing are released. A user closed from a callback evaluates no
   further step, keeps its claims until its evaluation of the tick ends (§2.5), and receives no further
   callbacks.
5. Its context handles, scopes and subscriptions are released. Its world storage is released, and its slot
   gets a new generation, so the state never reaches a later user of that slot.
6. The state becomes `Closed`. Only then is `Closed` raised on the user, and `UserClosed` on the host (also
   when no handle of the user is held: the host's handlers get a fresh tombstone). Their handlers see a
   tombstone, with `Host == null`. `Closed` is raised once, so its connections end with it.

**The closed handle is a tombstone.** It stays a valid object for as long as anything holds it. `IsOpen` is
false; `Id`, `Name` and `Route` stay readable; reads return the idle or absent answer (§2.4); mutations throw
`ObjectDisposedException` in C#. In GDScript a mutation reports an error (`push_error`) and returns `false`,
`null` or the neutral value of its return type. Feature sub-objects follow the same contract through their
user. A tombstone answers from managed state only, never through a freed Godot object. When the host is
freed, its users close first (each through `Closing`); their handles then read as closed with `Host == null`.

**One lifecycle contract for every feature object.** Before slice 4 adds `Layouts`, `Rebinding`, `Profiles`,
`Modes`, `Prompts`, `Haptics`, `Sensors`, `Recording`, `View`, `Ownership` and `Diagnostics`, each is held to the
contract `InputUser` follows, so the lifetime problem is solved once:
- **A handle over the user's state.** A feature object holds the user's internal state, never the runtime or
  another Godot object of the user's, so keeping one past close keeps nothing alive and never reaches a later
  user of the slot.
- **Closed user.** Reads give the idle or absent answer; changes throw `ObjectDisposedException` (GDScript: an
  error and the neutral value).
- **Disposed handle.** A disposed feature object, like a disposed `InputUser`, throws on every member; the user
  hands out a fresh one.
- **Host destroyed.** Its users close first, so its feature objects read as closed.
- **Signals.** Every signal a feature object declares has its connections ended when the user closes, with every
  engine copy released at once (a GDScript lambda left to the .NET finalizer crashes the process at exit). One
  test ties that list to the signals each type declares.
- **Outputs.** Rumble, force feedback, lights and other device outputs stop when a user closes or loses the
  device, through the world's ownership of the device, not because a feature object remembered to.
- **One test fixture for all.** A shared lifecycle test runs over every feature type: closed user, disposed handle,
  freed host, signal cleanup, a reference kept past close, and a GDScript lambda on each signal.

**As built (phase 3, slice 4, first batch).** `Layouts`, `Prompts`, `Modes`, `View` and `Sensors`. Each is a sealed
`RefCounted` that reaches its user through one internal helper (`FeatureAccess`, composition, not a public base class):
a disposed handle throws on every member; reads go through the user's state and answer idle or absent once it is
closed; changes go through an open user only (C#: `ObjectDisposedException`; GDScript: an error and `false` or
null). Each lists the signals it declares; the host ends their connections when the user closes, and again after
`UserClosed` (a handler of it may connect to the closed user's features). Connecting to a closed user, or to one of
its features, later than that is not supported: nothing is raised on them any more. A feature handed out again on a
closed user has such connections ended at once, but one a script keeps and connects to is left to the .NET finalizer. The
runtime's signals reach the feature handle a script holds, never once the user is closed. The shared fixture
(`InputUserFeatureLifecycleTests`) finds the feature types on `InputUser`: every public method is marked as a read or
a change, and with real arguments every read answers on a closed user, every change is rejected, every member of a
disposed handle throws, every C# member has its snake_case form, and a GDScript lambda on every feature signal,
connected while open and from `UserClosed`, is let go. Names settled: `Layouts.Set`, `UseBase` (`Reset` stays free for
editing an override, §2.7), `Id`, `Available`, and the effective-binding reads take a context; `Prompts.List`, `Text`,
`Icon`, `BBCode`, `IconSet`; `Modes.Available`, `Active`, `AutoSwitch`, `Lock`, `Unlock`, `IsLocked`; `View.Camera` and
the overrides, `ResolveCamera`, `ResolveBasis`, `ResolveFov`, `ResolveViewportSize`, `ResolveCanvasTransform`;
`Sensors.Poll`. GDScript: `user.layouts.set_layout("left_handed")`, not `set`: a script method named `set` hides
Godot's own `Object.set(property, value)` from statically typed code. `View.PointerRayProjector` (a delegate) and
`Prompts.DeviceSwitched` (a C# event; GDScript has the `InputDeviceChanged` signal) are C# only.

**As built (phase 3, slice 4, second batch).** `Rebinding`, `Profiles` and `Ownership`, on the same `FeatureAccess`
and held by the same fixture. Names settled: `Rebinding.GetSlots`, `GetSlot`, `FindConflicts`, `Rebind`, `RebindPart`,
`Clear`, `Reset`, `ResetAll`, `RegisterContext`, `UnregisterContext`, `GetKnownContexts`, `GetEffectiveSource` (a
context is required, §2.7), `StartCapture`, `CancelCapture`, `IsCapturing`, `CaptureId`, `CapturePart`,
`LastCaptureTimedOut`, the `RebindCompleted` event and the signals `BindingsChanged`, `RebindCaptured`,
`RebindCaptureCanceled`; `Profiles.Current` (C# only: an `InputProfile` is not a Godot object; a user's settings are
written through `Modes.SetSetting`, `SetFlag` and `RemoveSetting`, in GDScript too), `Id`, `DefaultPath`,
`Folder`, `Save`, `Load`, `List`, `SaveAs`, `LoadNamed`, `Delete`, `ImportPreset`, `GetPresets`, `ApplyPreset`,
`Export`; `Ownership.SelectBinding`, `SelectInjection`, `Clear` and `Get`, which returns an `ExplicitOwner` (`Kind`:
`None`, `Binding` or `Injection`, and the `BindingAddress`), also on `ActionSnapshot.ExplicitOwner`. The runtime
matches a user's explicit owner by its address: the same binding resource listed by two contexts owns only as the
selected context has it; a binding a layout of the configuration adds to a context can be selected too, before its
layout is chosen. GDScript: `ownership.get_owner(action)`, not `get` (it would hide `Object.get` from typed
code); sources are an `InputSource`, its text path or null.

**As built (phase 3, slice 4, third batch).** `Haptics`: `Play`, `PlayOn`, `Bind`, `Stop`, `StopAll`, `Playing`,
`Rumble`, `StopRumble`, `StopRumbleOn`, `SetLight`, `SetTriggerResistance`, `VibrateHandheld`, `SetForceFeedback`,
`Output` (C# only: an interface), `VibrationStrengthSetting`, `ForceFeedbackStrengthSetting`, `RefreshSeconds`,
`OwnedCustomDevices`. GDScript stops an effect's instances together (`stop(effect)`) or everything: a single playing
instance is a C# `HapticHandle`. The world's ownership of devices reaches the user's runtime: whenever routes or
devices change, and before `RouteChanged`, `DeviceLost` or `DeviceRegained` is raised, the host gives each user's
runtime the devices its route gives it: the connected pads and backend devices that reach it (for haptics, force
feedback, sensors), the keyboard, mouse, pen and touch with a window, and as its owned devices those it claims,
connected or not, plus those its filter selects. So a user's haptics, sensors and modes follow its route: a pad that
goes to another user stops at once (an effect on all of a user's pads goes on, with that pad left out), closing the
user stops its outputs, and a mode that needs a pad needs one of the user's own. Before this, a user's runtime saw no
device for these (`Modes` and `Sensors` of the first batch included). This bookkeeping follows a change at once, also
from a callback, while the cut of what the user held waits for the step's end (rule 8): later callbacks of that step
already find the pad gone.

**As built (phase 3, slice 4, fourth batch).** `Recording`: `Start`, `Stop`, `StartReplay`, `StopReplay`,
`IsRecording`, `IsReplaying`, `ReplayPosition`, signal `ReplayFinished`; `InputRecording.ReplayInto(user)`. GDScript
records and replays through files (`recording.start(notes)`, `stop(path)`, `replay_file(path)`): an `InputRecording`
is a C# object. `Diagnostics`: `DescribeState`, `Profiler`, `IsProfiling`, `StartProfiling`, `StopProfiling`,
`HardwareMonitor`, `StartHardwareMonitor`, `StopHardwareMonitor`, `GetModifierMemory`, the counters (`TickCount`,
`LastDelta`, `LastTickSteps`, `PlanCompileCount`, `ReentrantTicksIgnored`, `InputTime`, `IsTreePaused`) and
`ReadRaw(key)`, a read-only look at one raw channel in place of the runtime's mutable raw state (listing every held
channel is left for later). `GetModifierMemory` gives a copy: diagnostics observe, never steer. A replay played at
once (`ReplayInto`) finishes a close asked for in its callbacks, as the host's tick does. GDScript has the text,
the counters and the switches; the profiler, the monitor and a modifier's memory are C# objects (`stop_profiling(path)`
saves the profile as JSON). Every feature module of §2.3 now has its object; the explicit owner a user selected is
observed through `ActionSnapshot.ExplicitOwner`.

#### Configuration and contexts

- `Configuration` is read-only. `LoadConfiguration` is the only way to change it, so assigning and loading
  can never differ.
- **Startup holds.** `LoadConfiguration(config, activateStartupContexts: true)` pushes the configuration's
  startup contexts as holds owned by the configuration. Loading another configuration releases those holds
  and only those: contexts the game pushed stay, as long as the new configuration still contains them.
- **Holds are counted.** Pushing an active context adds a hold on the existing activation and keeps its
  priority and options (today's behavior). The context stays active until every hold is released.
- **A handle releases one hold.** `ContextHandle.Release()` (GDScript `release()`) releases its own hold,
  once; releasing it again, or after the context was removed another way, does nothing. `ContextHandle`,
  `InputScope` and `ActionSubscription` are small `RefCounted` objects that keep no state the world needs:
  in C# their `Dispose` calls `Release()` and then always the base, so `using` works and Godot's lifetime
  rules apply to them unchanged. `RemoveContext` and `ClearContexts` end the
  activation for every holder: their handles report `IsActive == false`.
- **SwitchContext is atomic and returns the new handle.** `SwitchContext(handle, to)` releases that handle's
  hold and pushes `to` in one change: no step sees both or neither. If other holds keep the old context
  active, it stays. `SwitchContext(context, to)` removes the old context for every holder, as today.
- **Handles and scopes belong to their user.** Passing another user's handle, or a handle of a closed user,
  throws `ArgumentException` (GDScript: an error and a null result). An `InputScope` owns the handles and
  subscriptions made through it and releases them on `Release()`, or when its owner node leaves the tree.
  `ActionSubscription.Release()` is idempotent. Closing the user releases them all.

**Lookups by id or name.** `FindAction`, `FindContext` and the GDScript calls that take a string search the
user's active contexts, then its configuration: an exact id first, then a name. A name that matches several
different actions or contexts is an error (`ArgumentException`; GDScript: an error and null), and the
configuration validator reports duplicate names.

**As built (phase 3, slice 3).** Every member of the core above, except the feature sub-objects (slice 4).
Details settled while building:
- **Handles.** `ContextHandle`, `InputScope` and `ActionSubscription` are `RefCounted` (`ActionSubscription` is top
  level). Until slice 4 retires the players they also serve players' calls: `User` is null there and `Player` is set,
  and for a user's handle the other way round. Closing a user releases its scopes, holds and subscriptions.
- **Configuration.** The startup holds belong to the configuration. Loading another configuration releases them,
  except on startup contexts the new one also starts (reloading the same configuration changes nothing), and a
  context the game pushed that the new configuration does not contain is removed for every holder. `ContextsChanged`
  is raised when the set of active contexts differs, once per call; releasing a scope raises it once too.
- **Lookups.** An action is found through an index of the user's effective bindings (layout overrides included) and
  its configuration, so reading by name from GDScript neither scans nor allocates.
- **Closing.** While a user is `Closing`, every read answers as it did before the close (its contexts and frames too);
  once `Closed`, they answer empty.
- **Counts and the event log** count dispatched events: a held action's steady events count once per tick, as
  callbacks hear them. `PressCount` and `ReleaseCount` count input edges.
- **Errors.** A null action is an `ArgumentNullException`; `NotSupportedException` and `InvalidCastException` from
  `Read<T>` are type errors and are thrown on a closed user too (a custom payload of another type is an
  `InvalidCastException`). A binding without an id has no address
  (`BindingAddress.IsValid` is false). `ActionSnapshot.ExplicitOwner` comes with `Ownership` in slice 4.
- **GDScript.** `push_context(context)` and `feed(event)` take one argument, as in §4; `push_context_at(context,
  priority, options)` gives a priority (null for the default) and options (null or a Dictionary). A script callable
  given to `on` and the like is kept as a connection of a signal of its subscription, never in C#, and the Variant
  GDScript passed it in is disposed at once: a lambda left to the .NET finalizer crashes the process at exit. Every
  signal of `InputUser` (now also `ContextsChanged` and the action signals) has its connections ended on close.
- **Frames.** A frame captures each action's value, phase, timings and provenance at its publication: the device is
  resolved then (`InputProvenance.Device`, with its stable `DeviceId`), so a pad that reconnects under the same index
  later never changes a published snapshot. Players' frame views use the same `InputFrame` until slice 4.
- **Handles after Dispose.** A disposed `ContextHandle`, `ActionSubscription` or `InputScope` throws
  `ObjectDisposedException` on every member, like a disposed `InputUser` or `InputFrame` (its `ToString` says so
  instead). Disposing releases first, and Godot's own disposal runs whatever happens. Releasing a scope releases every
  item even when one throws, then throws the errors together (`AggregateException`); a scope disposed, or released
  because its node left the tree or its user closed, reports them as errors instead (`Dispose` never throws).

### 2.4 Reading values

```csharp
public ActionValue Read(EnhancedInputAction action);
public T Read<T>(EnhancedInputAction action);
public bool TryRead<T>(EnhancedInputAction action, out T value);
```

`Read` gives the `ActionValue`. `Read<T>` converts it strictly and throws when the conversion makes no sense.
`TryRead<T>` never throws for a conversion: it returns `false` when there is no usable value.

| `T` | Action kinds it reads | Notes |
|---|---|---|
| `bool` | `Digital`, `Axis1D` … `Axis4D`, `Integer` | Non-zero |
| `float` | `Digital` (0 or 1), `Axis1D`, `Integer` | |
| `int` | `Integer`, `Enum` | An `Enum` reads its option index: the selected one (held or latched), else the default option. `TryRead` is `false` while only the default stands in. |
| `string` | `Enum` | The option id |
| `Vector2` | `Axis1D`, `Axis2D` | Narrower kinds widen with zeros; wider kinds are incompatible |
| `Vector3` | `Axis1D` … `Axis3D`, `Euler` | An `Euler` action reads its angles in radians (YXZ) |
| `Vector4` | `Axis1D` … `Axis4D` | |
| `Quaternion` | `Quaternion`, `Euler` | Positions are never read as rotations |
| `InputPose`, `InputPose2D`, `InputRay`, `TouchContact`, `PenSample`, `InputSkeleton` | their own kind | |
| a reference type `T` | `Custom` whose payload is a `T` | Payloads are immutable reference types (`ICustomInputPayload`), read by reference |
| `InputSample` | every kind | The value with its tracked, valid and timestamp flags (§2.9) |

Rules:

| Situation | `Read<T>` | `TryRead<T>` |
|---|---|---|
| A value, zero included (a stick at rest, an idle button) | the value | `true` |
| A structured or option value that is not there (not present, not valid, not tracked) | the absent value of `T` | `false` |
| A closed user, or an action this user has no source for | the neutral value of `T` | `false` |
| `T` not in the table | `NotSupportedException` naming `T` | `false` |
| The action's kind does not convert to `T` | `InvalidCastException` naming the action and its kind | `false` |

Neutral values: `false`, zero, `Quaternion.Identity`, the default option index or id, the absent structured
value (`present = false`), `null` for custom payloads. The same table and rules serve the frame views and the
GDScript getters (§5): one lookup and one conversion implementation (architecture §6.1).

`Read<T>` and `TryRead<T>` replace `GetValue`, `GetSample` and the 15 typed readers (`ReadBool` …
`ReadCustom<T>`, `ReadOption`, `ReadOptionId`) on `InputPlayer` and on the action resource. There are no
`ReadVector2`-style members.

### 2.5 Frames, snapshots and callback visibility

| Object | What it is |
|---|---|
| `InputUser` | The live handle. Its queries answer for the latest tick. |
| `InputFrame` (`user.Process`, `user.Physics`) | A reusable live view of the **latest publication** of its loop. Holding it does not freeze it. |
| `ActionSnapshot` | An immutable copy of one action's state, made by `GetState` |
| `InputSample` | An immutable value with its flags |
| `ActionEventArgs` | An immutable record of one dispatched event |

**Publications.** A frame view shows what happened between two publications of its loop. The host publishes
`Process` once per rendered frame, after it ticks and before gameplay's `_process` (it processes first), and
`Physics` at the start of every physics step. A frame with no physics step publishes no physics frame; the
next physics step sees everything since the last one, so a short press is never lost. A frame with several
physics steps publishes several times, so a press is seen by one step only. With manual ticking the game
publishes. `InputFrame.Epoch` counts publications: a view read after three physics steps shows the third.

**What a view distinguishes.**

- **Tick edges**: the user's own queries (`user.WasPressed`) answer for the latest tick.
- **Frame-accumulated edges and events**: `frame.WasPressed` and the other queries are true when it happened
  at least once since the previous publication.
- **Counts and order**: `frame.GetState(action)` gives the counts since the previous publication
  (`PressCount`, `ReleaseCount`, `StartedCount`, `TriggeredCount`, `CompletedCount`, `CanceledCount`) and the
  ordered `EventLog` (event, time, end reason, provenance); `Events` holds the same events as flags. Three taps in one frame read as `WasPressed`,
  `PressCount == 3`, and the final `IsInputDown == false`.
- **Latest value**: `frame.Read<T>` reads the value at the publication.

**Creation and consumption.** A user created mid-frame has empty views (epoch 0) until its first publication.
`ConsumeTriggered` belongs to the user, not to a loop: a buffered activation consumed in physics is gone for
process too.

**Snapshots own their data.** `GetState` copies the state, including structured payloads (a skeleton's joints,
a custom payload's reference as it was) and provenance, so a retained snapshot never changes. Copying
allocates: hot-path queries (`WasPressed`, `Read<T>`) do not.

**Callback visibility and commit points.** Callbacks keep today's order. Inside a tick:

- A context, binding, layout or rebind change made from a callback applies for the rest of the tick (design
  EVT-11; phase 3 pins bindings, layouts and rebinds with tests).
- An injection made from a callback applies from the next tick (design AUD-4).
- A route change, a device transfer or a user created from a callback is checked and returns at once, and its
  routing commits when the current step's dispatch ends (§2.2 rule 8). A new user receives input from the
  next step.
- `Close()` from a callback takes effect at once: the user enters `Closing` (§2.3), rejects mutations and
  receives no further callbacks after the current one and its own cut events. It evaluates no step after
  the current one: input of that tick it has not evaluated is dropped, and its held input is cut off as of
  that step. The cut, the release of its claims and `Closed` come when its evaluation of the tick ends. The
  dispatch in progress iterates a stable list, so no iteration is invalidated.
- Extension hooks keep their current-step reads (§2.8).

### 2.6 Explicit ownership

Choosing which binding owns a structured action is production behavior, not a diagnostic: it is how a game
says which hand holds the tool or which pen draws.

```csharp
public sealed partial class InputUserOwnership : RefCounted
{
    public void SelectBinding(EnhancedInputAction action, BindingAddress binding);
    public void SelectInjection(EnhancedInputAction action);
    public void Clear(EnhancedInputAction action);
    public ExplicitOwner Get(EnhancedInputAction action);     // None, Binding (with its address) or Injection
}

public readonly struct BindingAddress   // a binding as one context of one configuration has it
{
    public BindingAddress(EnhancedInputMappingContext context, string bindingId);
    public static BindingAddress Of(EnhancedInputMappingContext context, ActionBinding binding);   // uses binding.Id
}
```

- **The address is context-qualified.** One `ActionBinding` resource can be listed by several contexts and
  resolved differently in each under a layout, so the address is the context plus the binding's stable `Id`,
  never the resource or its rebind id alone.
- **Validation.** `SelectBinding` throws `InvalidOperationException` when the action's ownership policy is
  not `BindingOwnership.Explicit` (today a warning), and `ArgumentException` when the address is not a
  binding of that action in the user's configuration. A binding of an inactive context is accepted: the
  selection waits for it.
- **When the owner goes away**, the selection stays: it is the game's decision. While the selected binding
  is not effective for the user (its context removed or outranked, a layout or rebind changed it, its device
  left the route), the action has no value. Its activation ends with the reason that took the binding away
  (`Blocked`, `LayoutChanged`, `BindingChanged`, `DeviceReassigned`), never as a release. When the binding is
  effective again it owns again, starting a new activation.
- Selections are not recorded, as today: a replay sets them again. `ActionSnapshot.ExplicitOwner` shows the
  selection, and `user.Diagnostics` only observes it.

### 2.7 One effective-binding resolver

The runtime, rebind conflicts, prompts and glyphs, diagnostics, the profiler and the editor must agree on what
a binding is for a user. One resolver produces the **effective binding**, and every consumer reads it.

Three identities are kept apart, because each is shared differently:

| Identity | What it names | Editing it changes |
|---|---|---|
| Binding resource | The authored `ActionBinding`, which several contexts may hold | Every context that holds it |
| Binding address | One occurrence: a context plus the binding id (§2.6) | That address only |
| Rebind id | A slot players rebind, which several bindings may share on purpose | Every binding whose effective rebind id it is |

Each field of the effective binding (source, rebind id, modifiers, triggers, enabled, groups, controllers,
prompt glyph) comes from the first of these that sets it, highest first:

```
the user's profile    a rebind for the binding's effective rebind id (the source only)
the selected layout   its override for this address (context + binding id)
its parent layouts    their overrides for the same address, nearest first
the base binding      the authored resource
```

A layout override is local to its address: an override for the same binding in another context never applies,
and the layout's editing methods (`Set…`, `GetOverride`, `Reset`) read, make and remove overrides for the address
they are given only (design RTV-13). Changing several addresses together is an explicit edit of each one.

It is keyed by the address of §2.6. Consumers may cache or present the result differently, but none resolves
on its own. Phase 1 routes the runtime, rebind slots, conflicts and prompts through one internal resolver
(the layout- and context-aware `GetEffective*` path of `InputPlayer`); the editor and the profiler follow in
phase 3, which must not add a second resolver.

### 2.8 Extension hooks see the user

`TriggerContext`, `ModifierContext`, `ConditionContext`, `SequenceContext`, `RuleScope`, `ActionEventArgs`
and `SequenceEventArgs` carry `InputUser User` instead of `InputPlayer Player`.

A custom trigger, modifier or condition must read other actions **as of the step being evaluated**, or
same-step chords and macros break (architecture §5.2). The user's queries answer for the latest tick, so the
extension contexts get the current-step reads: `GetPhaseThisStep`, `GetStateThisStep` and
`GetEventsThisStep`. Today these are `InputPlayer.GetPhaseThisTick`, `GetStateThisTick` and
`GetEventsThisTick`, which the conditions, `RuleScope`, Combine, Latch, Branch and macro steps call. No other
hook changes in this proposal. The extension signatures are finalized for 1.0 in phase 6 (architecture §6.3,
§11).

### 2.9 Core value types

```csharp
public readonly struct InputUserId : IEquatable<InputUserId> { /* opaque: world, slot, generation */ }

public sealed class ActionSnapshot   // immutable
{
    public EnhancedInputAction Action { get; }
    public TriggerPhase Phase { get; }
    public TriggerPhase PreviousPhase { get; }
    public ActionValue Value { get; }                  // structured payloads copied
    public bool IsInputDown { get; }
    public InputEdges InputEdges { get; }
    public ActionEvents Events { get; }                // as flags
    public IReadOnlyList<ActionEventRecord> EventLog { get; }   // ordered: event, time, end reason, provenance
    public int PressCount { get; }                     // and ReleaseCount, StartedCount, TriggeredCount, CompletedCount, CanceledCount
    public InputEndReason EndReason { get; }
    public double ElapsedSeconds { get; }
    public double TriggeredSeconds { get; }
    public double LastTriggeredTime { get; }
    public ulong ActivationCount { get; }              // today's TriggerCount
    public InputProvenance Provenance { get; }         // binding address, source, device, pass-through
    public bool IsTracked { get; }
    public ExplicitOwner ExplicitOwner { get; }
}

public readonly struct InputSample { ActionValue Value; bool IsTracked; bool IsValid; double Timestamp; }
```

For the user's own `GetState`, counts and the event log cover the latest tick; for a frame view's, the frame.

`ActionEventArgs` keeps its fields (`User`, `Action`, `Event`, `Value`, `Phase`, `ElapsedSeconds`,
`TriggeredSeconds`, `EndReason`, `Binding`, `Source`, `Device`, `Timestamp`) and gains the binding's
`BindingAddress`. It is immutable and valid after the callback returns.

`InputFrame` has the query vocabulary of `InputUser` except what changes state (`ConsumeTriggered`):
`IsTriggered`, `IsInputDown`, `WasPressed` through `WasCanceled`, `Read`, `Read<T>`, `TryRead<T>`,
`GetPhase`, `GetState`, and `User`, `Loop` and `Epoch`.

**Errors.** C# throws: `ArgumentNullException` for a null action, `ArgumentException` for another user's
handle, an unknown or ambiguous name or an invalid address, `ObjectDisposedException` for a mutation on a
closed user, `InputRouteConflictException` for a route conflict, `NotSupportedException` and
`InvalidCastException` for reads (§2.4). GDScript never throws: it reports the same errors with `push_error`
and returns a neutral result.

**Mutability.** Routes, snapshots, samples, event args and binding addresses are immutable. Action, context,
binding and layout resources can be edited; an edit to a binding of an active context takes effect after
`RefreshBindings` (or the next recompile).

## 3. Behavior the API must keep

The behavior comes from [design.md](design.md). Phase 3 rewrites the tests that cover it through the new
API.

- **Same-tick publication.** In `TickMode.Auto` the host processes before gameplay code. An event admitted
  before the cutoff is readable in the first update that can process it (architecture §5.5, §7.3).
- **Evaluation.** Steps stay event-accurate. Consumption is decided before evaluation. Acyclic same-step
  reads keep working.
- **Callbacks.** They keep today's order, with the visibility and commit points of §2.5.
- **Cut-offs.** Focus loss, window detach, user close, device reassignment and a hidden binding end held
  input as cut off, with their reasons. None of them counts as a release (design RTV-8 for numeric values,
  RTV-12 for structured ones).
- **A closed `InputUser`.** The tombstone contract of §2.3: reads idle, mutations rejected, `Close`
  idempotent, `Id` and `IsOpen` readable, and a handle never reaches another user.

## 4. The three phase-0 scenarios

These run in a project with no demo assets. The project has the plugin, one config resource
(`res://input/game_input.tres`), and the actions and contexts that config lists.

### 4.1 A document window owns its input

C#:

```csharp
public partial class DocumentWindow : Window
{
    [Export] public EnhancedInputMappingContext EditorCommands;
    [Export] public EnhancedInputAction SaveDocument;
    [Export] public EnhancedInputAction Pan;

    private InputUser _input;

    public override void _Ready()
    {
        _input = EnhancedInput.Instance.CreateUser(InputRoute.ForWindow(this));
        _input.PushContext(EditorCommands);   // the handle can be ignored: the context lives as long as the user
    }

    public override void _Process(double delta)
    {
        if (_input.WasPressed(SaveDocument)) Save();
        ScrollBy(_input.Read<Vector2>(Pan) * (float)delta);
    }

    public override void _ExitTree() => _input.Close();   // held input ends as cut off (Cleared), never as a release
}
```

A second `DocumentWindow` uses the same action and context resources with a user of its own. Each user
receives only its own window's events, so a shortcut pressed in one window never reaches the other.

GDScript:

```gdscript
extends Window

@export var editor_commands: EnhancedInputMappingContext
@export var save_document: EnhancedInputAction
@export var pan: EnhancedInputAction

var input: InputUser

func _ready() -> void:
    input = EnhancedInput.create_user(EnhancedInput.window_route(self), null)
    input.push_context(editor_commands)

func _process(delta: float) -> void:
    if input.was_pressed(save_document):   # a resource, an id or a name
        save()
    scroll_by(input.get_vector(pan) * delta)

func _exit_tree() -> void:
    input.close()
```

### 4.2 Several independent users

Several players share the same actions and contexts, and each user has its own devices. The game decides
which device goes to which user, and nothing uses a player index.

C#:

```csharp
public partial class Match : Node
{
    [Export] public EnhancedInputMappingContext Gameplay;
    [Export] public EnhancedInputAction Move, Jump;

    private readonly List<(InputUser Input, Fighter Body)> _sides = new();

    public override void _Ready()
    {
        // Keyboard and mouse for the first side, from the main window.
        Add(InputRoute.ForWindow(GetWindow()));
        // Every other side joins with a pad it presses. The joining press reaches no one.
        EnhancedInput.Instance.UnclaimedDeviceUsed += OnUnclaimed;
    }

    private void OnUnclaimed(InputDeviceInfo device, InputEvent @event)
    {
        if (device.IsJoypad && _sides.Count < 4) Add(InputRoute.ForDevices(device));   // the joining press is not delivered
    }

    private void Add(InputRoute route)
    {
        var input = EnhancedInput.Instance.CreateUser(route);
        input.PushContext(Gameplay);
        _sides.Add((input, SpawnFighter()));
    }

    public override void _PhysicsProcess(double delta)
    {
        foreach (var (input, body) in _sides)
        {
            body.Steer(input.Physics.Read<Vector2>(Move));
            if (input.Physics.WasStarted(Jump)) body.Jump();
        }
    }

    public override void _ExitTree()
    {
        EnhancedInput.Instance.UnclaimedDeviceUsed -= OnUnclaimed;
        foreach (var (input, _) in _sides) input.Close();
    }
}
```

Two users can share one keyboard if both routes say so: each uses
`InputRoute.ForWindow(GetWindow()).Shared()`, and each user's context binds its own keys. Without `Shared()`
on both, the second `CreateUser` throws `InputRouteConflictException` and creates nothing.

GDScript:

```gdscript
extends Node

@export var gameplay: EnhancedInputMappingContext
@export var move: EnhancedInputAction
@export var jump: EnhancedInputAction

var sides: Array = []   # [input, body] pairs

func _ready() -> void:
    add_side(EnhancedInput.window_route(get_window()))
    EnhancedInput.UnclaimedDeviceUsed.connect(_on_unclaimed)

func _on_unclaimed(device: InputDeviceInfo, _event: InputEvent) -> void:
    if device.is_joypad() and sides.size() < 4:
        add_side(EnhancedInput.device_route([device]))

func add_side(route: InputRoute) -> void:
    var input: InputUser = EnhancedInput.create_user(route, null)
    input.push_context(gameplay)
    sides.append([input, spawn_fighter()])

func _physics_process(_delta: float) -> void:
    for side in sides:
        var input: InputUser = side[0]
        side[1].steer(input.physics.get_vector(move))
        if input.physics.was_started(jump):
            side[1].jump()

func _exit_tree() -> void:
    EnhancedInput.UnclaimedDeviceUsed.disconnect(_on_unclaimed)
    for side in sides:
        side[0].close()
```

Godot keeps a C# signal's declared name in GDScript, so the signal is `UnclaimedDeviceUsed` there too (§5).

### 4.3 Manual input: a replay, a bot or a test

A manual user receives no Godot events. The host feeds the user, injects input into it or replays a
recording, and ticks the world in manual tick mode, or lets the host tick it.

C#:

```csharp
var host = EnhancedInput.Instance;
var ghost = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "ghost" });
ghost.PushContext(gameplay);
ghost.Recording.StartReplay(InputRecording.Load("user://best_lap.json"));

// A bot drives the same actions by injection.
var bot = host.CreateUser(InputRoute.Manual());
bot.PushContext(gameplay);
bot.StartInjecting(move, new Vector2(1, 0));
bot.Inject(jump, true);

// A test on a host of its own, in TickMode.Manual: the same calls as on the autoload.
var testHost = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
var probe = testHost.CreateUser(InputRoute.Manual());
probe.PushContext(gameplay);
probe.Feed(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = true });
testHost.Tick(1.0 / 60.0);
Debug.Assert(probe.WasStarted(jump));
```

GDScript:

```gdscript
var ghost: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route(), null)
ghost.push_context(gameplay)
ghost.recording.replay_file("user://best_lap.json")

var bot: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route(), null)
bot.push_context(gameplay)
bot.start_injecting(move, Vector2(1, 0))
bot.inject(jump, true)

# A test, with the autoload set to TickMode.Manual (GDScript cannot make a host of its own: the autoload's
# name hides the class).
var probe: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route(), null)
probe.push_context(gameplay)
var space := InputEventKey.new()
space.physical_keycode = KEY_SPACE
space.pressed = true
probe.feed(space)
EnhancedInput.tick(1.0 / 60.0)
assert(probe.was_started(jump))
```

An editor plugin or `@tool` script has no autoload. It uses an `InputUserNode` with `OwnHost = true`
(§6), which replaces `ToolInputPlayer`, and feeds it the viewport's events as `ToolInputPlayer` does today.

## 5. GDScript bridge

GDScript gets the same vocabulary in snake_case on the same objects, for the core and for every supported
feature module. No method takes a player index, and no method reads a default user. Each snake_case member is
declared explicitly in a partial `*.Scripting.cs` file of its type and delegates to the C# member. Godot also
exposes the C# members under their C# names; those are not a second supported API.

| On | snake_case members |
|---|---|
| `EnhancedInput` (the host) | `create_user(route, options)`, `get_users()`, `get_device_users(device)`, `transfer_device(device, user)`, `window_route(window)`, `device_route(devices_or_filter)`, `manual_route()`, `find_action(id)`, `feed_event(event)`, `tick(delta)`. Route constructors are host methods because GDScript cannot call a C# class's static methods. |
| `InputRoute` | `with_devices(devices)`, `without_devices(devices)`, `replace(from, to)`, `with_pointer_region(control)`, `with_input_map()`, `shared()`; `device_route` takes a filter name (`"any_joypad"`, …) |
| `InputUser` | `is_open`, `get_id`, `get_name`, `set_name`, `get_host`, `close`; `get_route`, `set_route`, `try_set_route` (returns the conflicts, empty on success); `is_triggered`, `is_input_down`, `was_pressed`, `was_released`, `was_started`, `was_triggered`, `was_completed`, `was_canceled`, `was_triggered_within`, `consume_triggered`, `get_phase`, `get_state` and `get_all_states` (`Dictionary` values); the value getters `get_bool`, `get_axis`, `get_int`, `get_option_id`, `get_vector`, `get_vector3`, `get_vector4`, `get_rotation`, `get_pose`, `get_pose2d`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton`, `get_custom`, `get_sample`, `has_value`, `read` (the `ActionValue` as a `Dictionary`); `load_configuration`, `find_action`, `find_context`, `push_context`, `switch_context`, `remove_context`, `clear_contexts`, `get_contexts`, `get_context_priority`, `create_scope`, `refresh_bindings`, `set_action_enabled`, `is_action_enabled`; `on(action, events, callable)`, `on_triggered`, `on_started`, `on_completed`, `on_canceled`, `unbind_all`; `inject`, `start_injecting`, `stop_injecting`, `set_virtual_control`, `add_to_virtual_control`, `cancel_virtual_control`, `feed`, `clear_input`; `has_devices`; properties `process`, `physics`, `layouts`, `rebinding`, `profiles`, `modes`, `prompts`, `haptics`, `sensors`, `recording`, `view`, `ownership`, `diagnostics` |
| `InputFrame` | the query methods and value getters above, except `consume_triggered` |
| Feature objects | their C# members in snake_case (`user.layouts.set_layout("left_handed")`, `user.prompts.text(jump)`, `user.recording.replay_file(path)`) |
| `InputDeviceInfo` | its members in snake_case (`is_joypad()`, `get_kind()`, `get_name()`, `get_guid()`, …; `is_device_connected()`, since `is_connected` is Godot's signal query) |

Every public C# member of §2 has its snake_case form; the table names them for the core types and gives the rule
for the others. Godot keeps exposing the C# names too, but only the snake_case forms are the supported GDScript API.
Godot's C# binding also lets a script write any property that has a setter, `internal` included, and any field by
name (`device.Index = 7`, `route.set("_built", false)`); C# cannot hide them. Writing them is not supported: the
snake_case members read, and the objects' own methods change.

Rules:

- An action argument can be the resource, its id or its name, with the lookup rule of §2.3.
- No default arguments: Godot matches a C# method by its argument count, so a C# default never reaches
  GDScript. A snake_case member takes every argument, `null` (or the neutral value) for "none":
  `create_user(route, null)`.
- GDScript has no generics, so the value getters are the GDScript form of `Read<T>`, one per `T` of §2.4:
  `get_axis` is `Read<float>`, `get_int` is `Read<int>` (an option index for an `Enum` action),
  `get_option_id` is `Read<string>`, and so on. `has_value` is `TryRead`'s answer. They are documented as
  the language's equivalents, not a second runtime: they call the same conversion.
- An incompatible kind or an unsupported type reports an error and returns the neutral value (§2.4).
- Types are Variant-compatible: `InputUser`, `InputRoute`, `InputDeviceInfo`, the feature objects and the
  structured values travel as objects or `Dictionary`, lists as `Array`, callbacks as `Callable`.
- **Signals keep their declared names in both languages.** Godot does not rename a C# signal, and declaring
  each twice would make two signals, so `Closed`, `RouteChanged`, `UnclaimedDeviceUsed` and the rest are
  PascalCase in GDScript too. This is the one naming exception.
- A parity test runs real GDScript on the engine: every snake_case member and its C# counterpart on the same
  user and trace, including feature objects, signals, closed handles and structured values (§8).

## 6. Optional adapters

Adapters keep host and player policies out of the action API (architecture §6.3). Each is a node with
Inspector properties, built only on the public API above. They are the convenience layer, not a different
runtime.

| Adapter | Replaces | Does |
|---|---|---|
| `InputUserNode` | `EnhancedInput.DefaultPlayer`, `ToolInputPlayer` (`Contexts`, `TickInProcess`, `ListenToInput`) | Creates a user on enter and closes it on exit. Exported: route kind (`MainWindow`, `ParentWindow`, `Devices`, `Manual`), `Shared`, startup contexts and configuration. Exposes `User` and forwards the action signals. With `OwnHost = true` it runs its own host (`IsMainHost = false`, ticking in `_Process`, listening to `_Input` when `ListenToInput` is set), for `@tool` scripts and editor plugins. A single-player game puts one in its main scene; the docs show that minimal setup. |
| `EnhancedInputContextNode` | its `PlayerIndex` and `Player` | Holds a context on the `InputUserNode` it points to (a `NodePath`), or on a `User` set in code |
| `InputJoinAdapter` | `JoinMode`, `MaxPlayers`, `ConsumeJoinPress`, `PlayerJoined` | Listens to `UnclaimedDeviceUsed` and creates users, up to a limit. With `ConsumeJoinPress = false` it feeds the joining event to the new user, once. It only handles joining: reconnecting stays in the world (§2.1). |
| `TouchControl` | its `PlayerIndex` and `TargetPlayer` | Targets an `InputUserNode` or a `User` |
| `InputDebugOverlay` | its `PlayerIndex` (−1 means all players) | Shows one `User`, or every user of a host when none is set |
| Calibration wizard, profiler view, recording playback, output tester, diagnostics report | `CalibrationWizard.Player`, `InputProfilerView.Player`, `RecordingPlayback.Player`, `OutputTester.Play(player, …)`, `DiagnosticsReport` player entries | Take an `InputUser`; pickers list `host.Users` |

Generated input classes take the user explicitly, for example `GameInput.Shared.Gameplay.Push(user)` and
`GameInput.Shared.ReadMove(user)` (a `Vector2`). Nothing in generated code defaults to a user.

**As built (phase 3, slice 4d, first part).** `EnhancedInput.IsMainHost` (on by default): only a main host becomes
`Instance` when it enters the tree, takes the project settings and answers the debugger, and only its routes can poll
the InputMap; turning it off while it is `Instance` gives that up. Until players are retired (4e), the player a host
still makes for itself neither polls nor mirrors the InputMap on a host that is not the main host, and takes no pad
nobody gave it. `InputUserNode` creates its user when it enters the
tree and closes it when it leaves (a re-entered node has a new user). Exported: `Route` (`InputUserNodeRoute`:
`MainWindow`, `ParentWindow`, `Devices`, `Manual`), `Devices` (the filter of a `Devices` route), `Shared`,
`Configuration` (null: the host's; its startup contexts are pushed), `Contexts` (pushed after them), `ProfileId`,
`OwnHost`, `TickInProcess`, `ListenToInput`; the user is named after the node. It exposes `User` and `Host`, raises
`UserCreated`, and forwards `ActionStarted` … `ActionCanceled`. A route the host refuses (a conflict) or a missing
main host leaves the node without a user and says so with an error. Its own host (`IsMainHost` off) is an internal
child that the node ticks in `_Process`, publishes frames for, and feeds from `_Input`/`_UnhandledInput` by the host's
`GuiPolicy` as the main host does: the host's own callbacks are off, so the same code runs in the editor, where only
tool scripts get callbacks. `InputJoinAdapter` listens to its host's `UnclaimedDeviceUsed` while in the tree (`Host`,
else `Instance`); a button pressed on an unclaimed joypad creates a user with `InputRoute.ForDevices(pad)` while fewer
than `MaxUsers` of its users are open, then raises `UserJoined(user, device)`. With `ConsumeJoinPress` off the new user
is fed the press, once, before `UserJoined`. `JoinMode.Manual` turns joining off. A stick, or a backend device, joins
nobody: a press does. The users are the game's: leaving the tree does not close them.

**As built (phase 3, slice 4d, second part).** The scene adapters act on a user: `User` set in code, else the
`InputUserNode` that their exported `UserNode` path points to; with neither they act on nobody (no default user, no
index). `EnhancedInputContextNode` loses `PlayerIndex` and `Player`: it finds an `InputUserNode` later in the scene once
the scene is ready, follows the new user that node makes each time it enters the tree (its `UserCreated`), moves its
hold when its target changes, and reports `TargetUser` and `IsHolding` (GDScript: `get_user`, `set_user`, `is_holding`).
`TouchControl` (and so `VirtualButton`, `VirtualJoystick`, `TouchZone`) loses `PlayerIndex` and `TargetPlayer` for
`UserNode`, `User` and `TargetUser`; a press writes to the user it started on until its last pointer is up, and a
target changed mid-press cuts off what the old user held (`DeviceReassigned`), never a release (GDScript: `get_user`,
`set_user`). `InputDebugOverlay` loses `PlayerIndex` and `System` for `UserNode`, `User` and
`Host`: one user, or every user of the host (the autoload by default) when none is set; a closed target shows
"No open user", never another user. Its event history names the user. A user's `Diagnostics.DescribeState` names
the user instead of a player index. The overlay's GDScript forms are `get_user`, `set_user`, `get_host`, `set_host`.

**As built (phase 3, slice 4d, review of 2026-12-07).** Adapters keep a user by its host and `InputUserId`, never by a
handle: a disposed handle is not a closed user, so `InputUserNode` still closes its user when it leaves the tree (and
forwards its events through the user's `ActionEvent`, which outlives a handle), `InputJoinAdapter` still counts it
against `MaxUsers`, and the context node, the touch controls and the overlay give the user's current handle. **One
output owner per shared device:** several users may read a pad or a backend device; the first of them in creation
order drives its outputs (motors, lights, trigger resistance, force feedback). Another user's effects on it are kept
but not sent (they start when it becomes the owner), its stops never touch the owner's motors, and its trigger
resistance and force feedback on that device do nothing. An owner that stops reading the device, or closes, stops
what it left running there, so the next owner starts from nothing; an owner displaced by an older user reading the
device stops too, and its effects aimed at that device end with it (as when it loses the device; the effects it starts
there afterwards wait, unsent, until it is the owner again). Nothing tells a waiting effect from a sent one. Vibrating
the handheld device is not owned: every user whose window gives it touch may. Stopping a displaced owner's outputs is
never thrown out of a close, a route change or a hotplug: a failure is reported with `push_error`. **Closing never
stops halfway:** every teardown step runs and `Closed` and `UserClosed` are raised
even when an output or backend throws (also in the cut-off tick); the failures are reported after the close, with
`push_error`. Releasing a device's outputs follows the host teardown of #26: every stop is tried, a failed one is reported and retried on the same connection only, never on a device that took its index since. **A host
that stops being the main host** cuts off the InputMap polling of its routes (`DeviceReassigned`, the route kept) and
polls again if made the main host again (with two main hosts in the tree, as with `Instance`, the game keeps one). **A window leaving the tree** forgets its held pointers, so back in the tree
its first press goes by region.

**As built (phase 3, rebased on #26 and #27).** A host that leaves the tree or is deleted releases what its users
started on their devices, as it does for its players, and a closing user retries a failed stop once more before its
runtime goes. The output owner of a shared device (the review of 2026-12-07) gates #26's commands and retries: a stop
is retried only by the user that still drives the device. The runtime retires the state of an action no active
context binds (#27) and keeps it, weakly, while the action resource is held: a user's snapshot, typed read, frame and
explicit owner read the retired state as they read a live one (`WasTriggeredWithin`, `LastTriggeredTime`,
`ActivationCount`, the selected binding address), a frame publication captures it, and a context that comes back finds
the action's history. Reading a retired state leaves it retired. A frame keeps a retired action's facts from the
moment it retired (they cannot change until the state comes back, and then a publication captures it again), so
publishing walks the live states only and allocates nothing in steady state, however many actions have retired. The
host's `DeviceConnected`, `DeviceDisconnected` and `DeviceConnectionChanged` are raised after the users' devices follow
the change. **Touch controls end a press as it ended:** a finger
lifted or the mouse let go is a release; a contact the system cancels is cut off with `SystemCanceled` (unless another
finger still holds the control), and a control hidden or removed from the tree is cut off with `Cleared`, as are
`DeviceReassigned` (target changed), `FocusLost` and `ApplicationSuspended`.

**As built (phase 3, slice 4d, third part: the tools).** The tools take a user, kept by its host and id:
`CalibrationSession.UpdateFromUser`/`ReadUser` (through `Diagnostics.ReadRaw`; a closed user reads zero),
`CalibrationResult.ApplyTo(modifier, user, binding)` for an adaptive `DeadzoneModifier` or a `GyroCalibrationModifier`
(it seeds the user's live modifier memory, since `Diagnostics.GetModifierMemory` gives a copy; a closed user throws:
the one tool that changes a user's live state, deliberately, as calibrating is applying a result),
`CalibrationWizard.User`, `InputProfilerView.User` (it starts the user's profiler), `RecordingPlayback(user, recording)`
(each step ticks that user alone, as `InputRecording.ReplayInto` does; its host must not tick it meanwhile, and a step
that finds it was ticked stops the playback with an error), `OutputTester.Play(user, effect, device)` (the
user's haptics, its output-owner rule included; null for a closed user). A profiled frame names its user
(`ProfiledFrame.User`, its id as text, and `UserName`; JSON `user` and `user_name`, trace format 2). The report's
JSON is format 2 (users instead of players). A user ticked alone (`TickUser`, the tools' path) does not update its
haptics, which only the host's tick sends: enough for the tools, to revisit if that path is ever offered beyond them.
Report arrival rates are merged across users, as before across players. `DiagnosticsReport` lists users
(`UserReportEntry`: id, name, route, contexts, mode, last device kind, the ids of its devices) and, per device, the
users it reaches (`DeviceReportEntry.Users`); a serial number is left out of device ids and route text alike unless
serials are included. The debugger's profile stream covers the host's users as well as its players. The editor dock's
live profiler and recording replay run on users of a host of its own (not the main host, ticked and fed by the dock).

**As built (phase 3, slice 4e, first part: the host on users).** The host's player API is gone: no default player,
no player list, no joining, assignment, attached windows or per-player GDScript readers on the host, no action
shortcuts, no `ToolInputPlayer` (an `InputUserNode` with `OwnHost`). Users are the only runtimes a host ticks, feeds,
releases on focus loss and publishes. The host keeps `FindAction` (its configuration), `FeedEvent(event, stage)`
(routes it to users), `Tick`, `ResetAllInput`, `ReleaseStuckInput` (for the users whose routes take Godot's input,
on a host in the tree), `DeviceConnectionChanged(device, connected)` and the reconnection questions above.
`InputUserOptions` gained `MirrorsToInputMap` (main host only; a host demoted from main stops it and releases what was
pressed), `RouteGameActionEvents` and `AnalogSampling`. A device that disconnects makes each user it reached fall back,
for prompts, to another device it can use. A user's frame views are always on; a publication keeps an action's
latest 256 events, so a host nobody publishes stays bounded.

**As built (phase 3, slice 4e, second part: the runtime internal).** `InputPlayer` is internal: no public type,
member, parameter, event or base names it, and a test holds the API snapshot to that.
- **Extension contexts.** `TriggerContext`, `ModifierContext`, `ConditionContext` and `SequenceContext` give the
  `User` (null for a context made in a test or a tool) and read other actions as of the step being evaluated:
  `Read`, `Read<T>`, `TryRead<T>` (the conversion of `InputUser.Read<T>`), `GetPhase`, `GetEvents`, `IsInputDown`,
  `GetSetting`. An action not evaluated yet in the step is evaluated first, whatever order the bindings are listed in;
  in a dependency cycle the action being evaluated answers with its last evaluation. The evaluator and its state
  stay internal. Their public constructors make a context with no user, whose reads are neutral.
- **Helpers on users.** `InputCondition.Evaluate(user, action)`, `BranchModifier.Holds`/`CaseIndex`/`BlendWeight(user)`,
  `CooldownTrigger.Remaining(user, action)`; `TriggerSet.Evaluate` without a user; `InputSequence.Stepped` gives the
  user; a `PredicateCondition`'s callable gets the user; `RuleScope` reads its actions as of the step.
- **Gone from the public API:** the handles', frames' and event arguments' `Player`, `ActionEventArgs`'s and
  `SequenceEventArgs`'s public constructors, `InputDeviceInfo.Owner`, `InputRecording.ReplayInto(InputPlayer)`.
- **Frames:** a frame's started, triggered, completed and canceled counts are exact however many events it holds;
  past the 256 it keeps (a fixed ring, newest last), `ActionSnapshot.DroppedEventCount` and `EventLogTruncated` say what
  the log left out (also in the GDScript snapshot: `dropped_event_count`, `event_log_truncated`).
- **Reconnect questions.** The candidates are the open users whose routes claim a missing pad of the model now: a
  candidate that closes, drops the claim or has it transferred away is none any more, and the new holder is; a pad
  another question gave back drops out. Two cases are told apart: a pad that waits (`IsJoypadReconnectPending`,
  `ReconnectPolicy.Ask`) and a pad that went back on its own and can still be given to another candidate
  (`IsJoypadReconnectCorrectable`, `Automatic`). `ResolveJoypadReconnect` answers either, once: it closes the question.
  With `Ask` and nothing connected to `JoypadReconnectAmbiguous`, the host warns that the pad waits.

## 7. Mapping from today's API

### 7.1 Renamed or moved (same behavior)

| Today | Proposed |
|---|---|
| `InputPlayer` | `InputUser` (a handle, not a `Node`) |
| `InputPlayer.ActionSubscription` (nested type) | `ActionSubscription` (top level) |
| `InputPlayer.Configuration` (settable), `LoadConfiguration` | `Configuration` (read-only), `LoadConfiguration` |
| `FindContext`, `FindAction` | the same on `InputUser` |
| `AddContext(ctx, priority, options)` | `PushContext(ctx, priority, options)`. For a context that lives as long as the user, ignore the handle. **Not the same behavior on an active context:** `AddContext` changed its priority and options and held it until `RemoveContext`, while `PushContext` adds a hold and keeps them. To re-prioritize, `RemoveContext` then `PushContext`. |
| `ActivateContext(idOrName, …)`, `DeactivateContext(idOrName)` | `PushContext(idOrName, …)`, `RemoveContext(FindContext(idOrName))` |
| `SwitchContext(from, to, …)` (returns nothing) | `SwitchContext(from, to, …)` returning the new handle, plus `SwitchContext(handle, to, …)` |
| `GetContexts()`, `HasContext(ctx)` | `Contexts`, `Contexts.Contains(ctx)` |
| Signals `ContextAdded`, `ContextRemoved` | `ContextsChanged` (one event for pushes, removals and switches) |
| `GetValue(action)` | `Read(action)` |
| `ReadBool` … `ReadCustom<T>`, `ReadOption`, `ReadOptionId` on `InputPlayer` | `Read<T>(action)` and `TryRead<T>` (`Read<int>` and `Read<string>` for options) |
| `GetSample(action)` | `Read<InputSample>(action)` |
| `GetState(action)`, `GetAllStates()` (the mutable `ActionState` class) | `GetState`, `GetAllStates` returning the immutable `ActionSnapshot` |
| `GetEvents(action)`, `GetInputEdges(action)` | `GetState(action).Events`, `.InputEdges`, `.EventLog` |
| `ActionState.TriggerCount` | `ActionSnapshot.ActivationCount` |
| `GetFrame(loop)`, `ProcessFrame`, `PhysicsFrame`, `InputFrameView` (`GetEvents`, `GetInputEdges`, `Player`) | `Process`, `Physics`, `InputFrame` (`GetState` with counts and the event log, `User`, `Epoch`) |
| `InputFrameView.Publish()` | internal (the host publishes frames) |
| `Bind(action, events, callback)`, `Unbind`, `UnbindAll(action)` | `On(action, events, callback)`, `subscription.Release()`, `UnbindAll(action)` |
| `ActionEventRaised` | `ActionEvent` |
| `InjectInput(action, …)` | `Inject(action, …)` |
| `FeedEvent(event)`, `FeedEvent(event, stage)` on a player | `user.Feed(event, stage)` |
| `ClearRawInput(reason)` | `ClearInput(reason)` |
| `RefreshBindings`, `SetActionEnabled`, `IsActionEnabled`, `CreateScope`, `ClearContexts`, `GetContextPriority`, `SequenceEvent`, `SequenceEventRaised`, `EmitActionSignals` | the same on `InputUser` |
| `SetBindingOwner(action, binding)`, `SetInjectedInputOwner(action)`, `ActionState.ExplicitOwner`, `ExplicitOwnerIsInjection` | `user.Ownership.SelectBinding(action, address)`, `SelectInjection(action)`, `Clear(action)`, `Get(action)`, `ActionSnapshot.ExplicitOwner` (§2.6) |
| Layouts: `Layout`, `SetLayout(InputBindingLayout)`, `SetLayout(string)`, `LayoutId` (no longer also on the user), `ResetLayout`, `GetLayouts`, `ResolveBinding`, `GetBindings`, `GetEffectiveTriggers`, `GetEffectivePromptGlyph`, `GetEffectiveRebindId`, `GetEffectiveGroups`, `GetEffectiveControllers`, `GetEffectiveActionSettings`, signal `LayoutChanged` | `user.Layouts.*` (`Set`, `Id`, …); the effective-binding reads take a context (§2.7) |
| Rebinding: `GetRebindSlots`, `GetRebindSlot`, `FindConflicts`, `Rebind`, `RebindPart`, `ClearRebind`, `ResetRebind`, `ResetAllRebinds`, `RegisterRebindContext`, `UnregisterRebindContext`, `GetKnownContexts`, `GetEffectiveSource`, `StartCapture`, `CancelCapture`, `IsCapturing`, `CaptureId`, `CapturePart`, `LastCaptureTimedOut`, `RebindCompleted`, signals `RebindCaptured`, `RebindCaptureCanceled`, `BindingsChanged` | `user.Rebinding.*` |
| Profiles: `Profile`, `ProfileId`, `DefaultProfilePath`, `SaveProfile`, `LoadProfile`, `ProfileFolder`, `ListProfiles`, `SaveProfileAs`, `LoadProfileNamed`, `DeleteProfile`, `ImportPreset`, `GetPresets`, `ApplyPreset`, `ExportProfile` | `user.Profiles.*`; the initial `ProfileId` comes from `InputUserOptions` |
| Modes: `Modes` (the list of modes), `ActiveMode`, `AutoSwitchModes`, `LockMode`, `UnlockMode`, `IsModeLocked`, `IsBindingActive`, `GetOwnedDevices`, `OwnedDeviceIds`, `GetUsableDevices`, `RequiredDevicesAvailable`, `GetSetting`, `GetFlag`, `SetHoldToToggle`, `IsHoldToToggle`, signal `ModeChanged` | `user.Modes.*` (the list becomes `user.Modes.Available`) |
| `InputPlayer.ToggleSettingName` (static) | `AccessibilityPresets.ToggleSettingName`, beside `RelaxedTiming`, `NoVibration` and `HoldToToggle`, which stay where they are |
| Prompts: `GetPrompts`, `GetPromptText` (no longer also on the user), `GetPromptIcon`, `GetPromptBBCode`, `PromptIcons`, `LastDeviceKind`, `LastJoypad`, `CurrentDevice`, `DeviceSwitched`, `JoypadStyle`, `JoypadStyleOverride`, `HasOtherJoypad`, `MouseMotionThreshold`, `JoyAxisThreshold`, signal `InputDeviceChanged` | `user.Prompts.*` (`Text`, `Icon`, `BBCode`, …) |
| Haptics: `Haptics` (`PlayerHaptics`), `PlayHaptic`, `PlayHapticOn`, `BindHaptic`, `StopHaptic`, `StopAllHaptics`, `Rumble`, `StopRumble`, `StopRumbleOn`, `SetJoypadLight`, `SetTriggerResistance`, `VibrateHandheld`, `HapticsOutput`, `PlayingHaptics`, `VibrationStrengthSetting`, `HapticRefreshSeconds`, `OwnedCustomDevices`, `UpdateHaptics`, `ReleaseAllHapticOutputs`, `SetForceFeedback`, `ForceFeedbackStrengthSetting` | `user.Haptics.*`; `UpdateHaptics` becomes internal (the host updates outputs) |
| Sensors: `PollMotionSensors`, `ResetOrientation`, `GetOrientation`, `OrientationGravityRate`, `MayUseJoypad` | `user.Sensors.*` (`FuseStep` stays a static helper) |
| Recording: `StartRecording`, `StopRecording`, `StartReplay`, `StopReplay`, `IsRecording`, `IsReplaying`, `ReplayPosition`, signal `ReplayFinished` | `user.Recording.*`; `InputRecording.ReplayInto(player)` becomes `ReplayInto(user)` |
| View: `ViewCamera`, `ViewBasisOverride`, `ViewFovOverride`, `ScreenDpiOverride`, `PointerViewport`, `ViewportSizeOverride`, `CanvasTransformOverride`, `PointerRayProjector`, `GetViewCamera`, `GetViewBasis`, `GetViewFov`, `GetViewportSize`, `GetCanvasTransform` | `user.View.*` |
| Diagnostics: `DescribeState`, `Profiler`, `IsProfiling`, `StartProfiling`, `StopProfiling`, `HardwareMonitor`, `StartHardwareMonitor`, `StopHardwareMonitor`, `GetModifierMemory`, `TickCount`, `LastDelta`, `LastTickSteps`, `PlanCompileCount`, `ReentrantTicksIgnored`, `InputTime`, `IsTreePaused`, `Raw` (read-only view) | `user.Diagnostics.*` |
| `MaxStepsPerTick` | `host.MaxStepsPerTick` (the world's limit) |
| `GetPhaseThisTick`, `GetStateThisTick`, `GetEventsThisTick` | `GetPhaseThisStep`, `GetStateThisStep`, `GetEventsThisStep` on the extension contexts (§2.8) |
| `PointerRegion`, `HasPointerRegion`, `TryLocalizePointer`, `ToRegion` | `InputRoute.WithPointerRegion(control)` (localizing becomes internal) |
| `MirrorsToInputMap`, `RouteGameActionEvents`, `AnalogSampling` | `InputUserOptions` |
| `.Player` on `ContextHandle`, `InputScope`, `ActionEventArgs`, `SequenceEventArgs`, `TriggerContext`, `ModifierContext`, `ConditionContext`, `SequenceContext`, `RuleScope` | `.User` |
| `InputDeviceInfo.Owner` | `host.GetDeviceUsers(device)` (a route may share a device) |
| `EnhancedInput.AttachWindow(window, players)`, `DetachWindow`, `AttachedWindows` | `InputRoute.ForWindow(window)`. Closing the user or changing its route detaches the window. |
| `EnhancedInput.AssignDevice(player, device)`, `AssignJoypad(player, device[, guid])` | `user.SetRoute(user.Route.WithDevices(device))`, or `host.TransferDevice(device, user)` to move a claimed device |
| `EnhancedInput.UnassignJoypad(device)` | `user.SetRoute(user.Route.WithoutDevices(device))` |
| `EnhancedInput.GetDeviceOwner`, `GetJoypadOwner` | `host.GetDeviceUsers(device)` |
| `EnhancedInput.Players`, `GetPlayer(index)`, `AddPlayer()`, `RemovePlayer(player)` | `host.Users`, `host.CreateUser(route)`, `user.Close()` (no numeric lookup; any user can be closed, and none is special) |
| `EnhancedInput.PlayerAdded`, `PlayerRemoved` | `UserCreated`, `UserClosed` |
| `EnhancedInput.JoypadAssigned`, `JoypadUnassigned` | `InputUser.RouteChanged` |
| `EnhancedInput.PlayerDeviceLost`, `PlayerDeviceRegained` | `InputUser.DeviceLost`, `DeviceRegained` (per device), `DevicesAvailableChanged` |
| `EnhancedInput.JoypadConnectionChanged` (a signal with a device index), `DeviceConnected`, `DeviceDisconnected` (C# events), `DeviceConnectionChanged(string deviceId, bool)` | `DeviceConnectionChanged(InputDeviceInfo device, bool connected)`: the same name, with the device instead of its id |
| `EnhancedInput.JoypadReconnectAmbiguous`, `GetReconnectCandidates`, `IsJoypadReconnectPending`, `ResolveJoypadReconnect` (with players and device indices) | the same, with users and `InputDeviceInfo` |
| `EnhancedInput.FeedEvent(event, stage, onlyPlayers)` | `host.FeedEvent(event, stage)` (routing decides) or `user.Feed(event, stage)` |
| `WindowInputRelay` and its `Players` | internal |
| `CalibrationSession.UpdateFromPlayer`, `ReadPlayer`, `BranchModifier.Holds`, `CaseIndex`, `BlendWeight`, `CooldownTrigger.Remaining`, `InputCondition.Evaluate`, `TriggerSet.Evaluate` (the overloads with a player), `InputSequence.Stepped` | the same members taking or reporting an `InputUser` |
| `InputProfiler.Player` (an index), `DiagnosticsReport.PlayerReportEntry.Index`, `FromPlayer`, `DeviceReportEntry.Owner` (an index) | the user's `Id` and `Name` |

### 7.2 Removed

| Removed | Use instead | Why |
|---|---|---|
| `EnhancedInput.DefaultPlayer` and the always-present player 0 | `InputUserNode`, or a user the game creates | No implicit target (architecture §6.3), and no setting that creates one |
| `InputPlayer.PlayerIndex` | `user.Id`, or the game's own list | An index changed when another player left |
| `InputPlayer.AcceptKeyboardMouse`, `JoypadDevices`, `AcceptTouch`, `ReceivesUnownedJoypads`, `AcceptActionEvents`, `PollInputMap`, `Accepts(event)` | the user's `InputRoute` (`WithInputMap` for polling) | One routing model |
| `EnhancedInput.JoinMode`, `MaxPlayers`, `ConsumeJoinPress`, `PlayerJoined`, and the project settings `enhanced_input/players/join_mode` and `enhanced_input/players/max_players` | `InputJoinAdapter`, or `UnclaimedDeviceUsed` in game code | Joining is a game policy. Reconnecting is not (§2.1). |
| Action shortcuts on `EnhancedInputAction`: `IsTriggered`, `WasTriggered`, `WasPressed`, `WasReleased`, `WasStarted`, `WasCompleted`, `WasCanceled` (with and without `InputLoop`), `ConsumeTriggered`, `WasTriggeredWithin`, `Read`, `ReadBool` … `ReadCustom<T>`, `ReadOption`, `ReadOptionId`, `ReadSample`, `On`, `OnTriggered`, `OnStarted`, `OnCompleted`, `OnCanceled` | the same query on a user | One vocabulary, and nothing defaults to player 0. The factories `Button`, `Axis`, `Axis2D` and the rest stay. |
| `InputPlayer.WasOngoing` | `GetPhase(action) == TriggerPhase.Ongoing` | `Ongoing` is a phase, read as one; the event vocabulary keeps `Started` … `Canceled` |
| `InputPlayer.EnableFrameViews` | always on | Frame views are part of the vocabulary |
| `InputPlayer.Tick(delta)` on a player, `UseEventTimes`, `Clock` | `host.Tick` in manual mode. The clock and event timing belong to the host or the test adapter. | The world ticks its users together |
| `InputPlayer()` constructor and the `Node` lifecycle of a player | `host.CreateUser` | A user is not a node |
| `ToolInputPlayer` | `InputUserNode` with `OwnHost = true` | One adapter |
| Every GDScript `*_for` method on the autoload: `is_triggered_for`, `was_pressed_for`, `was_released_for`, `was_started_for`, `was_completed_for`, `was_triggered_for`, `was_pressed_in_physics_for`, `was_released_in_physics_for`, `get_axis_for`, `get_vector_for`, `get_vector3_for`, `get_rotation_for`, `consume_triggered_for`, `activate_context_for`, `deactivate_context_for`, `get_prompt_for`, `set_layout_for`, `get_layout_for`, `get_int_for`, `get_option_for`, `get_option_id_for`, `get_pose_for`, `get_pose_data_for`, `get_pose2d_for`, `get_pose2d_data_for`, `get_ray_for`, `get_touch_for`, `get_pen_for`, `get_skeleton_for`, `get_joint_for`, `get_custom_for`, `is_present_for`, `is_value_valid_for` | the getter of §5 with the same meaning on an `InputUser` (`get_option` → `get_int`, `get_pose_data` → `get_pose`, `is_present` and `is_value_valid` → `has_value` or `get_sample`, `get_joint` → `get_skeleton(…).get_joint(…)`) | No index, one getter per `Read<T>` |
| The player-0 GDScript methods on the autoload: `is_triggered` … `is_value_valid`, `activate_context`, `deactivate_context`, `get_prompt`, `set_layout`, `get_layout`, `was_pressed_in_physics`, `was_released_in_physics`, `get_player` | the same methods on an `InputUser` or its feature objects; `user.physics.was_pressed(…)` for the physics variants | No default user. `find_action` stays on the host. |
| `EnhancedInputContextNode.PlayerIndex`, `TouchControl.PlayerIndex`, `InputDebugOverlay.PlayerIndex` | a `NodePath` to an `InputUserNode`, or `User` in code | No index |
| Generated `Push(InputPlayer player = null, …)`, `Activate(InputPlayer player = null, …)`, `Deactivate(InputPlayer player = null)`, `Read…(InputPlayer player = null)` | the same members with a required `InputUser` | No default |

### 7.3 Unchanged

These stay as they are:

- Action, context, binding, source, layout, profile, recording and config resources, and their saved
  formats.
- Triggers, modifiers, conditions and sequences, except for the `User` property in §2.8.
- Backends, and the haptics, adaptive-trigger and force-feedback output interfaces.
- `TickMode`, `GuiPolicy`, `IntakeStage` and `InputEndReason`. No new reasons are added.
- The diagnostics docks.

## 8. Before phase 3

Done in phase 1 (`GodotEnhancedInput.Tests/Spikes/HandleLifetimeSpikeTests.cs`, Godot 4.8 RC2), with a
scripted C# `RefCounted` of the plugin assembly standing in for `InputUser`:

- A handle passed to GDScript and back is the same managed object.
- A handle held only by a script survives managed collection with its state, and comes back as the same
  object.
- A signal emitted before release reaches GDScript, which can still read the handle.
- A handle that outlives its host answers reads that touch managed state only.
- Disposing a scripted handle while a script holds it strips the script from the script's reference and
  leaks the object (pinned as an opt-in test). Hence §2.3: nothing in the API asks for `Dispose`.
- A wrapper with no `Dispose` override needs no lifetime work: once nothing holds it, it is finalized and its
  native object released (100 of 100 unscripted probes, by a shared finalizer counter and a Godot `WeakRef` each;
  100 of 100 scripted stand-ins, by `WeakRef`).
- A disposed wrapper reads as invalid (`IsInstanceValid` is false) while its managed members still answer, so
  the world can tell it is gone and hand out a fresh wrapper over the same state.
- The rejected design, kept as an opt-in test: a `Dispose(bool)` override that ignores the call leaves the
  object with no finalizer, because `GodotObject.Dispose()` suppresses finalization after `Dispose(true)`
  returns. None of 100 probes is ever released. Keeping one shared wrapper alive through `Dispose` would need
  a finalizer workaround, so the design keeps the state out of the wrapper instead (§2.3).

The release facts are counted per probe. Godot's global object count is not used: other objects freed during
a test move it both ways (a first version of this check failed on CI at −3 and −37), and it could hide a leak.
The probes are unscripted subclasses (the test assembly has no Godot source generators).

To check before phase 3:

- **The wrapper on the real type.** Repeat the wrapper facts on `InputUser` itself (scripted, with signals),
  counted per object: a dropped handle is released, a disposed one is replaced by a fresh wrapper over the
  same state, retained feature objects, slot reuse, and a clean exit with handles still held by scripts.
- **Closing.** Expected-result tests for §2.3: `Close()` from a `Closed` handler and from a cut-event handler
  does nothing; `PushContext`, `Inject`, `SetRoute` and ownership selection from those handlers are
  rejected; held input ends with `Canceled`/`Cleared` before `Closed` is raised; a user closed from a
  callback evaluates nothing after that step (a release later in the same tick is never heard) and raises
  `Closed` when its tick's evaluation ends; host teardown closes every user the same way.
- **Lifecycle cases carried forward.** The device and window lifecycle regressions pinned before phase 3
  (`RuntimeLifecycleTests`: backends removed and their instances released, a window's relay closed and reattached,
  `TreeExiting` disconnected, XR tracker signals removed, virtual controls canceled, reused and cut past the step
  limit) are rewritten through users in slice 4, and the feature-object lifecycle fixture of §2.3 runs for every
  feature type.
- **GDScript parity grows with each slice.** The frame-by-frame fixture moves to the user API as reads land
  (slice 3) and covers every feature object's snake_case members as they land (slice 4).
- **Godot interop.** `[GlobalClass]` C# `RefCounted` types (`InputUser`, `InputRoute`, `InputDeviceInfo`, the
  feature objects) as typed GDScript variables, signal arguments and array elements; typing a variable with a
  host method's result (`var input: InputUser = …`).
- **The API snapshot.** Started on the phase 3 branch: `Tests/Api/PublicApi.txt` lists today's whole public API
  and fails on any change that is not written back on purpose (`GEI_WRITE_API=1`), so every replacement in
  phase 3 shows as a diff of that file. Each new type of §2 joins it as it lands.
- **GDScript parity.** Started on the phase 3 branch: a GDScript compiled at run time reads the same frames as
  the C# API and must agree value for value, and the documented GDScript methods must match the ones Godot
  exposes (`Tests/Api/GdscriptParityTests.cs`, against today's host facade). The user's snake_case API of §5
  moves onto it as it lands.
- **Expected-result tests for the contracts**, written against today's runtime where they apply and kept for
  the comparison of both runtimes: two hosts with reused slots, closing a user and transferring a device from
  a callback, shared and filter ownership, retained frames and handles, counts within one frame, GDScript
  parity on real engine execution. Structured cancellation is done (design RTV-12: ownership decides, a pose
  hands over without a break, a contact or pen stroke ends and the other starts its own activation).
- **The effective-binding resolver.** Prompts, glyphs and rebind conflicts read the layout- and
  context-aware path (done in phase 1, §2.7); the editor and the profiler follow in phase 3.

Phase 3 stays a semantic and API cutover. Dense storage and other optimization belong to phase 4, compared on
warmed, optimized builds under the same conditions as the phase 1 baseline (architecture §9.1).

## 9. Decisions (review of 2026-12-06)

| Question | Decision | Where |
|---|---|---|
| 1. Typed readers | `Read`, `Read<T>` and `TryRead<T>` only, with strict conversion and `Vector4`; no `ReadVector2`-style members | §2.4 |
| 2. GDScript for feature objects | snake_case for every supported feature module; typed getters are GDScript's form of `Read<T>`; signals keep their declared names | §5 |
| 3. Reads on a closed handle | Reads return idle or absent, mutations throw (GDScript: an error and a neutral result), `Close` is idempotent, `Id` and `IsOpen` stay readable; the handle is a wrapper over world-owned state | §2.3 |
| 4. A startup user | None, and no setting that creates one; `InputUserNode` and a minimal single-player example | §6 |
| 5. Explicit owners | Production behavior on `user.Ownership`, addressed by a context-qualified binding id; diagnostics only observes | §2.6 |
| 6. Entry points | Host-instance methods only; no static `CreateUser`, no `Host` option | §2.1 |
| 7. Sub-objects or a flat surface | Sub-objects, stable per user, with the user's lifetime contract and no duplicate shortcuts on `InputUser` | §2.3 |

The review also changed the routing default (conflicting exclusive claims are rejected instead of the latest
claimant winning, §2.2), asked for the frame and snapshot contract (§2.5) and for one effective-binding
resolver (§2.7), and set the merge order of the open pull requests (#19, then #20, then this one).

The follow-up review (second review of 2026-12-06) settled three more points:

| Question | Decision | Where |
|---|---|---|
| Handle lifetime | No `Dispose` override or finalizer workaround: `InputUser` wraps world-owned state; `Close()` is the supported operation; lifecycle `Open → Closing → Closed`, with `Closed` raised after teardown | §2.3, §8 |
| Layout overrides on a binding several contexts share | Local to their address (context + binding id): no cross-context fallback when resolving, editing or resetting; a rebind id is the deliberate way to share | §2.7, design RTV-13 |
| Pen handover | Pinned like touch: the old stroke ends `Canceled`/`Blocked`, never as a release, and the other pen starts its own activation | design RTV-12 |
