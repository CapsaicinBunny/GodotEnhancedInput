# Public input API: proposal for review

**Status: proposal (phase 0 of [architecture.md](architecture.md) §11).** Nothing here is implemented yet.
Phase 3 starts once this is reviewed. Names and signatures are open to change, and section 9 lists the open
questions.

Pre-1.0 policy (architecture §6.3): the new API replaces the old one, with no compatibility wrappers,
deprecated aliases or migration of old saved formats. The demo, generated code, docs and tests move to it in
the same change.

## 1. Summary

| Today | Proposed |
|---|---|
| `InputPlayer`: a `Node` per player, owned by the autoload, addressed by index | `InputUser`: a handle to one independent consumer of input. It has no index and is not a scene node. The internal `InputWorld` owns its state. |
| Player 0 always exists, and action shortcuts, generated readers, context nodes and GDScript calls default to it | The explicit API starts with **zero users**. Every read names its user. Optional adapters (§6) do the setup for common scenes. |
| Device ownership through player fields (`AcceptKeyboardMouse`, `JoypadDevices`, `AcceptTouch`, …) and `AttachWindow(window, players)` | One **route** per user: `InputRoute.ForWindow`, `ForDevices` or `Manual`, combinable, with an explicit sharing policy |
| The same queries on `InputPlayer`, on the action resource (`jump.WasPressed()`), on frame views, and twice in GDScript (`was_pressed`, `was_pressed_for`) | **One vocabulary** on `InputUser` and its two frame views. GDScript uses the same names in snake_case on the same objects. |
| About 200 public members on one class (rebinding, profiles, haptics, prompts, recording, modes, sensors, profiler…) | Core queries and contexts on `InputUser`. Each feature is a sub-object (`user.Rebinding`, `user.Haptics`, …), following the feature modules of phase 2 (§2.3). |

## 2. Types

### 2.1 `EnhancedInput` (autoload): users and routing

```csharp
public partial class EnhancedInput : Node
{
    // C# entry points. Static, they use the main host (the autoload) and throw InvalidOperationException
    // when there is none.
    public static InputUser CreateUser(InputRoute route, InputUserOptions options = null);
    public static IReadOnlyList<InputUser> Users { get; }
    public static IReadOnlyList<InputUser> GetDeviceUsers(InputDeviceInfo device);

    // Events are Godot signals on the host instance (C#: EnhancedInput.Instance.UserCreated += …).
    [Signal] public delegate void UserCreatedEventHandler(InputUser user);
    [Signal] public delegate void UserClosedEventHandler(InputUser user);
    [Signal] public delegate void UnclaimedDeviceUsedEventHandler(InputDeviceInfo device, InputEvent @event);
    [Signal] public delegate void DeviceConnectionChangedEventHandler(InputDeviceInfo device, bool connected);
    [Signal] public delegate void JoypadReconnectAmbiguousEventHandler(InputDeviceInfo device, Godot.Collections.Array<InputUser> candidates, InputUser chosen);

    // The same lists for any host, the main one included (an editor plugin's or a test's own host).
    public IReadOnlyList<InputUser> HostedUsers { get; }
    public IReadOnlyList<InputUser> GetHostedDeviceUsers(InputDeviceInfo device);
    public int MaxStepsPerTick { get; set; }   // the world's per-tick step limit (today InputPlayer.MaxStepsPerTick, a constant)

    // Whether this node is the main host. Only the main host sets Instance and serves the static entry points.
    // A second host (an editor plugin, a test, an InputUserNode with OwnHost) sets it false and is passed in
    // InputUserOptions.Host.
    [Export] public bool IsMainHost { get; set; } = true;

    // Reconnecting stays a world policy (architecture §4; design DEV-5, DEV-7, DEV-8):
    public ReconnectPolicy ReconnectWithoutSerial { get; set; }
    public List<InputUser> GetReconnectCandidates(InputDeviceInfo device);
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

The static C# entry points and the GDScript methods (§5) have different names (`CreateUser` and
`create_user`), so they do not clash.

`InputDeviceInfo` becomes a `RefCounted`, so it can travel in signals and GDScript. For example, GDScript
reads `device.IsJoypad` under its C# name, as it reads the rest of the type. `IsJoypad` is new, a
shortcut for `Kind == InputDeviceKind.Joypad`.

### 2.2 `InputRoute`: how events reach a user

```csharp
[GlobalClass]
public sealed partial class InputRoute : RefCounted   // immutable
{
    public static InputRoute ForWindow(Window window);               // that window's keyboard, mouse, touch and InputEventAction
    public static InputRoute ForDevices(params InputDeviceInfo[] devices);
    public static InputRoute ForDevices(DeviceFilter filter);
    public static InputRoute Manual();                               // only Feed, Inject and virtual controls on the handle

    public InputRoute WithDevices(params InputDeviceInfo[] devices); // a window plus a pad, for example
    public InputRoute WithoutDevices(params InputDeviceInfo[] devices);
    public InputRoute Replace(InputDeviceInfo from, InputDeviceInfo to);
    public InputRoute WithPointerRegion(Control region);             // split screen: pointer events inside the region
    public InputRoute WithInputMap();                                // poll Godot's InputMap (off by default, one user at a time)
    public InputRoute Shared();                                      // let other users route the same devices
}

public enum DeviceFilter { AnyJoypad, UnclaimedJoypads, AnyXR, AnyBackendDevice }
```

Rules (architecture §6.2):

- Routing happens before context consumption. A device that two routes claim reaches both users only when
  both routes are `Shared()`. Otherwise the user that claimed it last owns it, and the other user's held
  input on it ends as cut off with `InputEndReason.DeviceReassigned`.
- `ForWindow` installs the relay that `AttachWindow` installs today. It respects `GuiPolicy` and the
  window's focus. Window-independent devices (pads, XR, sensors, backends) are never implied. Add them with
  `WithDevices` or `ForDevices`.
- InputMap polling is opt-in (`WithInputMap`). It reads global state that bypasses routes and the GUI. Today
  only player 0 polls (design ROB-2). A second route asking for it is refused with an error.
- `Manual()` receives nothing from Godot. Replay users, bots and tool users use it.
- Closing a user, or changing its route, cuts off the input it held on the devices it loses with the
  matching reason (`DeviceReassigned`, `FocusLost` or `Cleared`). That end is never a release.

### 2.3 `InputUser`: one independent consumer

`InputUser` is a `[GlobalClass]` `RefCounted`, so GDScript can hold it, call it and connect to its
signals. The world creates **exactly one handle object per user** and holds it until `Close`, so
connections and equality behave as expected. Dropping every reference does not close the user. The
adapters in §6 call `Close` for the user. The handle reaches its state through a generation-checked id,
so a closed handle never reads a user that later reuses its storage (architecture §4). Because the world
shares that one handle, game code must not dispose it: `InputUser` overrides `Dispose(bool)` so that a
`Dispose()` or `using` on an open user does nothing (with a warning in debug builds), and the world releases
the wrapper itself when the user closes. `Close` is the only way to end a user.

```csharp
[GlobalClass]
public sealed partial class InputUser : RefCounted
{
    // Identity and lifetime
    public InputUserId Id { get; }            // readonly struct: dense index + generation; stable until Close
    public string Name { get; set; }          // for diagnostics and pickers
    public EnhancedInput Host { get; }
    public bool IsOpen { get; }
    public InputRoute Route { get; set; }     // replace to move devices
    public void Close();
    [Signal] public delegate void ClosedEventHandler();
    [Signal] public delegate void RouteChangedEventHandler(InputRoute route);
    [Signal] public delegate void DeviceLostEventHandler(InputDeviceInfo device);      // a routed device disconnected and none is left
    [Signal] public delegate void DeviceRegainedEventHandler(InputDeviceInfo device);

    // Configuration and contexts
    public EnhancedInputConfig Configuration { get; set; }
    public void LoadConfiguration(EnhancedInputConfig config, bool activateStartupContexts = true);
    public EnhancedInputMappingContext FindContext(string idOrName);
    public EnhancedInputAction FindAction(string idOrName);
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions options = default);
    public ContextHandle PushContext(string idOrName, int? priority = null, ContextOptions options = default);
    public void SwitchContext(EnhancedInputMappingContext from, EnhancedInputMappingContext to, int? priority = null, ContextOptions options = default);
    public bool RemoveContext(EnhancedInputMappingContext context);  // releases every hold on it
    public void ClearContexts();
    public IReadOnlyList<EnhancedInputMappingContext> Contexts { get; }   // by priority
    public int? GetContextPriority(EnhancedInputMappingContext context);
    [Signal] public delegate void ContextsChangedEventHandler();
    public InputScope CreateScope(Node owner = null);                     // subscriptions and contexts released together
    public void RefreshBindings();                                        // after editing an active binding in place

    // The one action-query vocabulary. "This frame" is the latest tick; the frame views cover a process or physics frame.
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
    public ActionValue Read(EnhancedInputAction action);
    public T Read<T>(EnhancedInputAction action);          // §2.4
    public int ReadOption(EnhancedInputAction action);
    public string ReadOptionId(EnhancedInputAction action);
    public InputSample ReadSample(EnhancedInputAction action);
    public TriggerPhase GetPhase(EnhancedInputAction action);
    public ActionSnapshot GetState(EnhancedInputAction action);   // a read-only copy (phase, events, edges, value, times, provenance, explicit owner)
    public IEnumerable<ActionSnapshot> GetAllStates();

    // Frame views: the same vocabulary over what happened since the previous process or physics frame.
    public InputFrame Process { get; }
    public InputFrame Physics { get; }

    // Events
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback);
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback);   // and OnStarted, OnCompleted, OnCanceled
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

    // Per-user switches and the two most frequent feature calls, kept here so C# and GDScript match (§5)
    public void SetActionEnabled(EnhancedInputAction action, bool enabled);
    public bool IsActionEnabled(EnhancedInputAction action);
    public string GetPrompt(EnhancedInputAction action);                      // = Prompts.Text(action)
    public bool SetLayout(string idOrName);                                    // = Layouts.Set(idOrName)
    public string LayoutId { get; }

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
    public InputUserDiagnostics Diagnostics { get; } // module "Profiler & debug"
}
```

The other modules of architecture §5.4 have no sub-object of their own. **Scopes** are `CreateScope` and
the context handles. **Sequences** are the sequence events above. **Structured values** are read with
`Read<T>`. InputMap mirroring, the other half of **Godot output**, is a user option.

`InputUserOptions` holds what is fixed when a user is created: `Host` (null: the main host), `Name`,
`ProfileId`, `Configuration` (null: the host's), `ActivateStartupContexts` (default true),
`MirrorsToInputMap`, `RouteGameActionEvents` and `AnalogSampling`. By default `CreateUser` loads the
host's configuration and activates its startup contexts, as player 0 does today, so id and name lookups
work at once.

`InputFrame` replaces `InputFrameView`. It has these members of `InputUser`: `IsTriggered`, `IsInputDown`,
`WasPressed` through `WasCanceled`, `Read`, `Read<T>`, `ReadOption`, `ReadOptionId`, `GetPhase` and
`GetState`. Consuming a buffered press (`ConsumeTriggered`) stays on the user, because it changes state. The
frame also has `User`, `Loop` and `Frame`. `GetEvents` and `GetInputEdges` move into `GetState`. Polling, frame views and the GDScript
bridge share one lookup and conversion path (architecture §6.1).

### 2.4 One way to read a value

`Read(action)` returns the `ActionValue`. `Read<T>(action)` converts it with the rules of today's
`ReadFloat`, `ReadVector2` and the other typed readers. `T` can be `bool`, `float`, `int`, `Vector2`,
`Vector3`, `Quaternion`, `InputPose`, `InputPose2D`, `InputRay`, `TouchContact`, `PenSample`,
`InputSkeleton`, or a reference type for custom payloads. Other types throw `NotSupportedException`, naming
the action and its kind. An action of another kind gives the absent value of the type asked for, as
GDScript does today. Options keep two readers, `ReadOption` (the index) and `ReadOptionId`.

`Read<T>` replaces 13 typed readers, `ReadBool` through `ReadCustom<T>`, which exist today on
`InputPlayer` and on the action resource. Section 9 asks whether to keep them anyway.

### 2.5 Extension hooks see the user

`TriggerContext`, `ModifierContext`, `ConditionContext`, `SequenceContext`, `RuleScope`, `ActionEventArgs`
and `SequenceEventArgs` carry `InputUser User` instead of `InputPlayer Player`.

A custom trigger, modifier or condition must read other actions **as of the step being evaluated**, or same-step
chords and macros break (architecture §5.2). The user's queries above answer for the latest tick, so the
extension contexts (`TriggerContext`, `ModifierContext`, `ConditionContext`, `SequenceContext` and `RuleScope`)
get the current-step reads: `GetPhaseThisStep`, `GetStateThisStep` and `GetEventsThisStep`. Today these
are `InputPlayer.GetPhaseThisTick`, `GetStateThisTick` and `GetEventsThisTick`, which the conditions,
`RuleScope`, Combine, Latch, Branch and macro steps call. No other hook changes in this proposal. The extension signatures are finalized for 1.0 in phase 6 (architecture §6.3, §11).

## 3. Behavior the API must keep

The behavior comes from [design.md](design.md). Phase 3 rewrites the tests that cover it through the new
API.

- **Same-tick publication.** In `TickMode.Auto` the autoload processes before gameplay code. An event
  admitted before the cutoff is readable in the first update that can process it (architecture §5.5, §7.3).
- **Evaluation.** Steps stay event-accurate. Consumption is decided before evaluation. Acyclic same-step
  reads keep working.
- **Callbacks.** They keep today's order and visibility. A context or binding change made from a callback
  applies for the rest of the tick (design EVT-11 for contexts; bindings, layouts and rebinds made from a callback
  follow the same rule, which phase 3 pins with a test). An injection made from a callback applies from the
  next tick (design AUD-4).
- **Cut-offs.** Focus loss, window detach, user close and device reassignment end held input as cut off,
  with their reasons. None of them counts as a release.
- **A closed `InputUser`.** Queries return the absent or idle answer, and `IsOpen` is false. Calls that
  change state throw `ObjectDisposedException`. A handle never reaches another user.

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
        _input = EnhancedInput.CreateUser(InputRoute.ForWindow(this));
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
    input = EnhancedInput.create_user(EnhancedInput.window_route(self))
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
        // Every other side joins with a pad it presses.
        EnhancedInput.Instance.UnclaimedDeviceUsed += OnUnclaimed;
    }

    private void OnUnclaimed(InputDeviceInfo device, InputEvent @event)
    {
        if (device.IsJoypad && _sides.Count < 4) Add(InputRoute.ForDevices(device));
    }

    private void Add(InputRoute route)
    {
        var input = EnhancedInput.CreateUser(route);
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
`InputRoute.ForWindow(GetWindow()).Shared()`, and each user's context binds its own keys. Each user
evaluates its own contexts and consumption (architecture §6.2).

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
    if device.IsJoypad and sides.size() < 4:
        add_side(EnhancedInput.device_route([device]))

func add_side(route: InputRoute) -> void:
    var input: InputUser = EnhancedInput.create_user(route)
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

Godot keeps a C# signal's name in GDScript, so the signal is `UnclaimedDeviceUsed` there too.

### 4.3 Manual input: a replay, a bot or a test

A manual user receives no Godot events. The host feeds the user, injects input into it or replays a
recording, and ticks the world in manual tick mode, or lets the autoload tick it.

C#:

```csharp
var ghost = EnhancedInput.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "ghost" });
ghost.PushContext(gameplay);
ghost.Recording.StartReplay(InputRecording.Load("user://best_lap.json"));

// A bot drives the same actions by injection.
var bot = EnhancedInput.CreateUser(InputRoute.Manual());
bot.PushContext(gameplay);
bot.StartInjecting(move, new Vector2(1, 0));
bot.Inject(jump, true);

// A test, with the autoload in TickMode.Manual.
var probe = EnhancedInput.CreateUser(InputRoute.Manual());
probe.PushContext(gameplay);
probe.Feed(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = true });
EnhancedInput.Instance.Tick(1.0 / 60.0);
Debug.Assert(probe.WasStarted(jump));
```

GDScript:

```gdscript
var ghost: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route())
ghost.push_context(gameplay)
ghost.replay_file("user://best_lap.json")

var bot: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route())
bot.push_context(gameplay)
bot.start_injecting(move, Vector2(1, 0))
bot.inject(jump, true)

var probe: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route())
probe.push_context(gameplay)
var space := InputEventKey.new()
space.physical_keycode = KEY_SPACE
space.pressed = true
probe.feed(space)
EnhancedInput.Tick(1.0 / 60.0)
assert(probe.was_started(jump))
```

An editor plugin or `@tool` script has no autoload. It uses an `InputUserNode` with `OwnHost = true`
(§6), which replaces `ToolInputPlayer`, and feeds it the viewport's events as `ToolInputPlayer` does today.

## 5. GDScript bridge

GDScript gets the same vocabulary in snake_case on the same objects. No method takes a player index, and
no method reads a default user. Each snake_case method is declared explicitly in a partial
`*.Scripting.cs` file of its type and delegates to the C# member. Godot exposes C# members under their C#
names and does not rename them.

| On | snake_case members |
|---|---|
| `EnhancedInput` (autoload) | `create_user(route)`, `get_users()`, `window_route(window)`, `device_route(devices)`, `manual_route()`, `find_action(id)`. Route constructors are instance methods because GDScript cannot call a C# class's static methods. |
| `InputRoute` | `with_devices(devices)`, `without_devices(devices)`, `replace(from, to)`, `with_pointer_region(control)`, `with_input_map()`, `shared()`; the autoload's `device_route` also takes a filter name (`"any_joypad"`, …) |
| `InputUser` | `is_triggered`, `is_input_down`, `was_pressed`, `was_released`, `was_started`, `was_triggered`, `was_completed`, `was_canceled`, `consume_triggered`, `get_phase`; the value getters `get_axis`, `get_vector`, `get_vector3`, `get_rotation`, `get_int`, `get_option`, `get_option_id`, `get_pose`, `get_pose_data`, `get_pose2d`, `get_pose2d_data`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton`, `get_joint`, `get_custom`, `is_present`, `is_value_valid`; `push_context`, `remove_context`, `switch_context`, `clear_contexts`, `set_action_enabled`, `is_action_enabled`, `on(action, events, callable)`, `inject`, `start_injecting`, `stop_injecting`, `feed`, `get_prompt`, `set_layout`, `get_layout`, `replay_file(path)`, `close`; properties `process`, `physics` |
| `InputFrame` | the query methods and value getters above, except `consume_triggered` |

Rules:

- An action argument can be the resource, its id or its name. Lookups use the user's active contexts,
  then its configuration.
- GDScript has no generics. Most value getters are the GDScript form of one `Read<T>`: `get_axis` is
  `Read<float>`, `get_vector` is `Read<Vector2>`, and so on. `get_option` and `get_option_id` are `ReadOption`
  and `ReadOptionId`, `get_joint` reads one joint of `Read<InputSkeleton>`, and `is_present` and `is_value_valid`
  read flags of the value. The getters keep today's return types and the
  absent-value rule (a getter for another kind returns `present = false`).
- C# and GDScript share one lookup and one conversion implementation. A parity test calls every
  snake_case method and its C# counterpart on the same user and trace.
- Feature sub-objects (`user.Rebinding`, `user.Haptics`, …), `InputDeviceInfo` and the other types are
  used from GDScript under their C# names, as `InputPlayer`'s members are today. Section 9 asks whether
  they should get snake_case too.

## 6. Optional adapters

Adapters keep host and player policies out of the action API (architecture §6.3). Each is a node with
Inspector properties, built only on the public API above.

| Adapter | Replaces | Does |
|---|---|---|
| `InputUserNode` | `EnhancedInput.DefaultPlayer`, `ToolInputPlayer` (`Contexts`, `TickInProcess`, `ListenToInput`) | Creates a user on enter and closes it on exit. Exported: route kind (`MainWindow`, `ParentWindow`, `Devices`, `Manual`), startup contexts and configuration. Exposes `User` and forwards the action signals. With `OwnHost = true` it runs its own host (`IsMainHost = false`, ticking in `_Process`, listening to `_Input` when asked), for `@tool` scripts and editor plugins. |
| `EnhancedInputContextNode` | its `PlayerIndex` and `Player` | Holds a context on the `InputUserNode` it points to (a `NodePath`), or on a `User` set in code |
| `InputJoinAdapter` | `JoinMode`, `MaxPlayers`, `ConsumeJoinPress`, `PlayerJoined` | Listens to `UnclaimedDeviceUsed` and creates users, up to a limit. It only handles joining: reconnecting stays in the world (§2.1). |
| `TouchControl` | its `PlayerIndex` and `TargetPlayer` | Targets an `InputUserNode` or a `User` |
| `InputDebugOverlay` | its `PlayerIndex` (−1 means all players) | Shows one `User`, or every user when none is set |
| Calibration wizard, profiler view, recording playback, output tester, diagnostics report | `CalibrationWizard.Player`, `InputProfilerView.Player`, `RecordingPlayback.Player`, `OutputTester.Play(player, …)`, `DiagnosticsReport` player entries | Take an `InputUser`; pickers list `EnhancedInput.Users` |

Generated input classes take the user explicitly, for example `GameInput.Shared.Gameplay.Push(user)` and
`GameInput.Shared.ReadMove(user)` (a `Vector2`). Nothing in generated code defaults to a user.

## 7. Mapping from today's API

### 7.1 Renamed or moved (same behavior)

| Today | Proposed |
|---|---|
| `InputPlayer` | `InputUser` (a handle, not a `Node`) |
| `InputPlayer.ActionSubscription` (nested type) | `ActionSubscription` (top level) |
| `InputPlayer.Configuration`, `LoadConfiguration`, `FindContext`, `FindAction` | the same on `InputUser` |
| `AddContext(ctx, priority, options)` | `PushContext(ctx, priority, options)`. For a context that lives as long as the user, ignore the handle. |
| `ActivateContext(idOrName, …)`, `DeactivateContext(idOrName)` | `PushContext(idOrName, …)`, `RemoveContext(FindContext(idOrName))` |
| `GetContexts()`, `HasContext(ctx)` | `Contexts`, `Contexts.Contains(ctx)` |
| Signals `ContextAdded`, `ContextRemoved` | `ContextsChanged` (one event for pushes, removals and switches) |
| `GetValue(action)` | `Read(action)` |
| `ReadBool` … `ReadCustom<T>` on `InputPlayer` | `Read<T>(action)`. `ReadOption` and `ReadOptionId` stay. |
| `GetSample(action)` | `ReadSample(action)` |
| `GetState(action)`, `GetAllStates()` (the mutable `ActionState` class) | `GetState`, `GetAllStates` returning the read-only `ActionSnapshot` |
| `GetEvents(action)`, `GetInputEdges(action)` | `GetState(action).Events`, `.InputEdges` |
| `GetFrame(loop)`, `ProcessFrame`, `PhysicsFrame`, `InputFrameView` (`GetEvents`, `GetInputEdges`, `Player`) | `Process`, `Physics`, `InputFrame` (`GetState`, `User`) |
| `InputFrameView.Publish()` | internal (the host publishes frames) |
| `Bind(action, events, callback)`, `Unbind`, `UnbindAll(action)` | `On(action, events, callback)`, `subscription.Dispose()`, `UnbindAll(action)` (kept: it drops every subscription to one action, which a scope does not) |
| `ActionEventRaised` | `ActionEvent` |
| `InjectInput(action, …)` | `Inject(action, …)` |
| `FeedEvent(event)`, `FeedEvent(event, stage)` on a player | `user.Feed(event, stage)` |
| `ClearRawInput(reason)` | `ClearInput(reason)` |
| `RefreshBindings`, `SetActionEnabled`, `IsActionEnabled`, `CreateScope`, `SwitchContext`, `ClearContexts`, `GetContextPriority`, `SequenceEvent`, `SequenceEventRaised`, `EmitActionSignals` | the same on `InputUser` |
| `GetPromptText(action, …)`, `SetLayout(string)`, `LayoutId` | `InputUser.GetPrompt`, `SetLayout`, `LayoutId` (shortcuts, also in `Prompts` and `Layouts`) |
| Layouts: `Layout`, `SetLayout(InputBindingLayout)`, `ResetLayout`, `GetLayouts`, `ResolveBinding`, `GetBindings`, `GetEffectiveTriggers`, `GetEffectivePromptGlyph`, `GetEffectiveRebindId`, `GetEffectiveGroups`, `GetEffectiveControllers`, `GetEffectiveActionSettings`, signal `LayoutChanged` | `user.Layouts.*` |
| Rebinding: `GetRebindSlots`, `GetRebindSlot`, `FindConflicts`, `Rebind`, `RebindPart`, `ClearRebind`, `ResetRebind`, `ResetAllRebinds`, `RegisterRebindContext`, `UnregisterRebindContext`, `GetKnownContexts`, `GetEffectiveSource`, `StartCapture`, `CancelCapture`, `IsCapturing`, `CaptureId`, `CapturePart`, `LastCaptureTimedOut`, `RebindCompleted`, signals `RebindCaptured`, `RebindCaptureCanceled`, `BindingsChanged` | `user.Rebinding.*` |
| Profiles: `Profile`, `ProfileId`, `DefaultProfilePath`, `SaveProfile`, `LoadProfile`, `ProfileFolder`, `ListProfiles`, `SaveProfileAs`, `LoadProfileNamed`, `DeleteProfile`, `ImportPreset`, `GetPresets`, `ApplyPreset`, `ExportProfile` | `user.Profiles.*`; the initial `ProfileId` comes from `InputUserOptions` |
| Modes: `Modes` (the list of modes), `ActiveMode`, `AutoSwitchModes`, `LockMode`, `UnlockMode`, `IsModeLocked`, `IsBindingActive`, `GetOwnedDevices`, `OwnedDeviceIds`, `GetUsableDevices`, `RequiredDevicesAvailable`, `GetSetting`, `GetFlag`, `SetHoldToToggle`, `IsHoldToToggle`, signal `ModeChanged` | `user.Modes.*` (the list becomes `user.Modes.Available`) |
| `InputPlayer.ToggleSettingName` (static) | `AccessibilityPresets.ToggleSettingName`, beside `RelaxedTiming`, `NoVibration` and `HoldToToggle`, which stay where they are |
| Prompts: `GetPrompts`, `GetPromptText`, `GetPromptIcon`, `GetPromptBBCode`, `PromptIcons`, `LastDeviceKind`, `LastJoypad`, `CurrentDevice`, `DeviceSwitched`, `JoypadStyle`, `JoypadStyleOverride`, `HasOtherJoypad`, `MouseMotionThreshold`, `JoyAxisThreshold`, signal `InputDeviceChanged` | `user.Prompts.*` |
| Haptics: `Haptics` (`PlayerHaptics`), `PlayHaptic`, `PlayHapticOn`, `BindHaptic`, `StopHaptic`, `StopAllHaptics`, `Rumble`, `StopRumble`, `StopRumbleOn`, `SetJoypadLight`, `SetTriggerResistance`, `VibrateHandheld`, `HapticsOutput`, `PlayingHaptics`, `VibrationStrengthSetting`, `HapticRefreshSeconds`, `OwnedCustomDevices`, `UpdateHaptics`, `ReleaseAllHapticOutputs`, `SetForceFeedback`, `ForceFeedbackStrengthSetting` | `user.Haptics.*`; `UpdateHaptics` becomes internal (the host updates outputs) |
| Sensors: `PollMotionSensors`, `ResetOrientation`, `GetOrientation`, `OrientationGravityRate`, `MayUseJoypad` | `user.Sensors.*` (`FuseStep` stays a static helper) |
| Recording: `StartRecording`, `StopRecording`, `StartReplay`, `StopReplay`, `IsRecording`, `IsReplaying`, `ReplayPosition`, signal `ReplayFinished` | `user.Recording.*`; `InputRecording.ReplayInto(player)` becomes `ReplayInto(user)` |
| View: `ViewCamera`, `ViewBasisOverride`, `ViewFovOverride`, `ScreenDpiOverride`, `PointerViewport`, `ViewportSizeOverride`, `CanvasTransformOverride`, `PointerRayProjector`, `GetViewCamera`, `GetViewBasis`, `GetViewFov`, `GetViewportSize`, `GetCanvasTransform` | `user.View.*` |
| Diagnostics: `DescribeState`, `Profiler`, `IsProfiling`, `StartProfiling`, `StopProfiling`, `HardwareMonitor`, `StartHardwareMonitor`, `StopHardwareMonitor`, `GetModifierMemory`, `TickCount`, `LastDelta`, `LastTickSteps`, `PlanCompileCount`, `ReentrantTicksIgnored`, `InputTime`, `IsTreePaused`, `Raw` (read-only view) | `user.Diagnostics.*` |
| `MaxStepsPerTick` | `EnhancedInput.MaxStepsPerTick` (the world's limit) |
| `GetPhaseThisTick`, `GetStateThisTick`, `GetEventsThisTick` | `GetPhaseThisStep`, `GetStateThisStep`, `GetEventsThisStep` on the extension contexts (§2.5) |
| `PointerRegion`, `HasPointerRegion`, `TryLocalizePointer`, `ToRegion` | `InputRoute.WithPointerRegion(control)` (localizing becomes internal) |
| `MirrorsToInputMap`, `RouteGameActionEvents`, `AnalogSampling` | `InputUserOptions` |
| `.Player` on `ContextHandle`, `InputScope`, `ActionEventArgs`, `SequenceEventArgs`, `TriggerContext`, `ModifierContext`, `ConditionContext`, `SequenceContext`, `RuleScope` | `.User` |
| `InputDeviceInfo.Owner` | `EnhancedInput.GetDeviceUsers(device)` (a route may share a device) |
| `EnhancedInput.AttachWindow(window, players)`, `DetachWindow`, `AttachedWindows` | `InputRoute.ForWindow(window)`. Closing the user or changing its route detaches the window. |
| `EnhancedInput.AssignDevice(player, device)`, `AssignJoypad(player, device[, guid])` | `user.Route = user.Route.WithDevices(device)` |
| `EnhancedInput.UnassignJoypad(device)` | `user.Route = user.Route.WithoutDevices(device)` |
| `EnhancedInput.GetDeviceOwner`, `GetJoypadOwner` | `EnhancedInput.GetDeviceUsers(device)` |
| `EnhancedInput.PlayerAdded`, `PlayerRemoved` | `UserCreated`, `UserClosed` |
| `EnhancedInput.JoypadAssigned`, `JoypadUnassigned` | `InputUser.RouteChanged` |
| `EnhancedInput.PlayerDeviceLost`, `PlayerDeviceRegained` | `InputUser.DeviceLost`, `DeviceRegained` |
| `EnhancedInput.JoypadConnectionChanged` (a signal with a device index), `DeviceConnected`, `DeviceDisconnected` (C# events) | `DeviceConnectionChanged` (one signal with the device) |
| `EnhancedInput.JoypadReconnectAmbiguous`, `GetReconnectCandidates`, `IsJoypadReconnectPending`, `ResolveJoypadReconnect` (with players and device indices) | the same, with users and `InputDeviceInfo` |
| `EnhancedInput.FeedEvent(event, stage, onlyPlayers)` | `EnhancedInput.FeedEvent(event, stage)` (routing decides) or `user.Feed(event, stage)` |
| `WindowInputRelay` and its `Players` | internal |
| `CalibrationSession.UpdateFromPlayer`, `ReadPlayer`, `BranchModifier.Holds`, `CaseIndex`, `BlendWeight`, `CooldownTrigger.Remaining`, `InputCondition.Evaluate`, `TriggerSet.Evaluate` (the overloads with a player), `InputSequence.Stepped` | the same members taking or reporting an `InputUser` |
| `InputProfiler.Player` (an index), `DiagnosticsReport.PlayerReportEntry.Index`, `FromPlayer`, `DeviceReportEntry.Owner` (an index) | the user's `Id` and `Name` |

### 7.2 Removed

| Removed | Use instead | Why |
|---|---|---|
| `EnhancedInput.DefaultPlayer` and the always-present player 0 | `InputUserNode`, or a user the game creates | No implicit target (architecture §6.3) |
| `EnhancedInput.Players`, `GetPlayer(index)`, `AddPlayer()`, `RemovePlayer(player)` | `EnhancedInput.Users`, `CreateUser`, `user.Close()` | No numeric lookup. Any user can be closed, and none is special. |
| `InputPlayer.PlayerIndex` | `user.Id`, or the game's own list | An index changed when another player left |
| `InputPlayer.AcceptKeyboardMouse`, `JoypadDevices`, `AcceptTouch`, `ReceivesUnownedJoypads`, `AcceptActionEvents`, `PollInputMap`, `Accepts(event)` | the user's `InputRoute` (`WithInputMap` for polling) | One routing model |
| `EnhancedInput.JoinMode`, `MaxPlayers`, `ConsumeJoinPress`, `PlayerJoined`, and the project settings `enhanced_input/players/join_mode` and `enhanced_input/players/max_players` | `InputJoinAdapter`, or `UnclaimedDeviceUsed` in game code | Joining is a game policy. Reconnecting is not (§2.1). |
| Action shortcuts on `EnhancedInputAction`: `IsTriggered`, `WasTriggered`, `WasPressed`, `WasReleased`, `WasStarted`, `WasCompleted`, `WasCanceled` (with and without `InputLoop`), `ConsumeTriggered`, `WasTriggeredWithin`, `Read`, `ReadBool` … `ReadCustom<T>`, `ReadOption`, `ReadOptionId`, `ReadSample`, `On`, `OnTriggered`, `OnStarted`, `OnCompleted`, `OnCanceled` | the same query on a user | One vocabulary, and nothing defaults to player 0. The factories `Button`, `Axis`, `Axis2D` and the rest stay. |
| `InputPlayer.WasOngoing` | `GetPhase(action) == TriggerPhase.Ongoing` | Not part of the event vocabulary the other queries use |
| `InputPlayer.EnableFrameViews` | always on | Frame views are part of the vocabulary |
| `InputPlayer.Tick(delta)` on a player, `UseEventTimes`, `Clock` | `EnhancedInput.Tick` in manual mode. The clock and event timing belong to the host or the test adapter. | The world ticks its users together |
| `InputPlayer()` constructor and the `Node` lifecycle of a player | `EnhancedInput.CreateUser` | A user is not a node |
| `ToolInputPlayer` | `InputUserNode` with `OwnHost = true` | One adapter |
| Every GDScript `*_for` method on the autoload: `is_triggered_for`, `was_pressed_for`, `was_released_for`, `was_started_for`, `was_completed_for`, `was_triggered_for`, `was_pressed_in_physics_for`, `was_released_in_physics_for`, `get_axis_for`, `get_vector_for`, `get_vector3_for`, `get_rotation_for`, `consume_triggered_for`, `activate_context_for`, `deactivate_context_for`, `get_prompt_for`, `set_layout_for`, `get_layout_for`, `get_int_for`, `get_option_for`, `get_option_id_for`, `get_pose_for`, `get_pose_data_for`, `get_pose2d_for`, `get_pose2d_data_for`, `get_ray_for`, `get_touch_for`, `get_pen_for`, `get_skeleton_for`, `get_joint_for`, `get_custom_for`, `is_present_for`, `is_value_valid_for` | the method with the same base name on an `InputUser` | No index |
| The player-0 GDScript methods on the autoload: `is_triggered` … `is_value_valid`, `activate_context`, `deactivate_context`, `get_prompt`, `set_layout`, `get_layout`, `was_pressed_in_physics`, `was_released_in_physics`, `get_player` | the same methods on an `InputUser`; `user.physics.was_pressed(…)` for the physics variants | No default user. `find_action` stays on the autoload. |
| `EnhancedInputContextNode.PlayerIndex`, `TouchControl.PlayerIndex`, `InputDebugOverlay.PlayerIndex` | a `NodePath` to an `InputUserNode`, or `User` in code | No index |
| Generated `Push(InputPlayer player = null, …)`, `Activate(InputPlayer player = null, …)`, `Deactivate(InputPlayer player = null)`, `Read…(InputPlayer player = null)` | the same members with a required `InputUser` | No default |

### 7.3 Undecided

`InputPlayer.SetBindingOwner` and `SetInjectedInputOwner` have no counterpart yet. Section 9, question 5,
asks what to do with them. Until that is answered, `ActionSnapshot.ExplicitOwner` and
`ExplicitOwnerIsInjection` stay readable.

### 7.4 Unchanged

These stay as they are:

- Action, context, binding, source, layout, profile, recording and config resources, and their saved
  formats.
- Triggers, modifiers, conditions and sequences, except for the `User` property in §2.5.
- Backends, and the haptics, adaptive-trigger and force-feedback output interfaces.
- `TickMode`, `GuiPolicy`, `IntakeStage` and `InputEndReason`. No new reasons are added.
- The diagnostics docks.

## 8. Before phase 3

- Check, in Godot 4.8, that `[GlobalClass]` C# `RefCounted` types (`InputUser`, `InputRoute`,
  `InputDeviceInfo`) work as typed GDScript variables, signal arguments and array elements. Also check that
  typing a variable with a C# autoload method's result (`var input: InputUser = …`) behaves.
- Check that overriding `GodotObject.Dispose(bool)` on `InputUser` keeps the shared wrapper usable after game
  code disposes it, and that Godot's own release of the wrapper still works when the user closes.
- Write the parity test (§5) and the public API fixtures of architecture §7.2 against this surface first.

## 9. Open questions for the review

1. **Typed readers.** Keep only `Read<T>` (proposed), or keep `ReadVector2`-style members as well?
   Generated classes already give a typed reader per action.
2. **GDScript for feature sub-objects.** Should `user.Rebinding`, `user.Haptics` and the rest get
   snake_case members too (consistent, but a larger surface), or stay under their C# names (proposed)?
3. **Reads on a closed handle.** Return idle (proposed, safe in the frame a window closes), or throw like
   writes do?
4. **A startup user.** Should a project setting make the autoload create one main-window user for quick
   prototypes? The proposal says no: use `InputUserNode`, so nothing is implicit.
5. **Explicit owners.** Keep `SetBindingOwner` and `SetInjectedInputOwner` on the user, move them to
   `user.Diagnostics`, or remove them?
6. **Entry points.** Static `EnhancedInput.CreateUser` for the main host plus `InputUserOptions.Host` for
   other hosts (proposed, matching architecture §6.2), or instance methods only?
7. **Sub-objects or a flat surface.** `user.Rebinding.Rebind(…)` (proposed) or flat `user.Rebind(…)`?
   Sub-objects follow the module boundaries of phase 2 and keep the core surface small.
