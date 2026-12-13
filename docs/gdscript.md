# GDScript

The plugin is written in C#, and GDScript uses it through snake_case methods. (Godot also lets a script call the
C# PascalCase methods, but it tells overloads apart only by their number of arguments, so a C# overload called from
GDScript can run the wrong one: call the snake_case forms.) The `EnhancedInput` autoload (the
host) makes users, and a user reads actions, holds contexts, takes subscriptions and input from code, and has a view
per loop. The host reads no actions and takes no player index. An action or a context is given as the resource, its
id or its name (an id first, then a name; a name two of them share is an error). Every method takes all its
arguments, `null` for "none": GDScript gets no default arguments from C#.

# [C#](#tab/csharp)

```csharp
using Godot;
using GodotEnhancedInput;

public partial class CharacterInput : Node
{
    [Export] public InputUserNode Input { get; set; }
    [Export] public EnhancedInputAction Move { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

    public override void _PhysicsProcess(double delta)
    {
        var frame = Input.User.Physics;
        Vector2 direction = frame.Read<Vector2>(Move);
        bool jump = frame.WasTriggered(Jump);   // honours Jump's triggers (a Hold, a Tap…)
        // Pass direction and jump to your character controller.
    }
}
```

# [GDScript](#tab/gdscript)

```gdscript
extends Node

@export var input: InputUserNode
@export var move: EnhancedInputAction
@export var jump: EnhancedInputAction

func _physics_process(_delta: float) -> void:
    var user: InputUser = input.get_user()
    var direction := user.physics.get_vector2(move)
    var jump_triggered := user.physics.was_triggered(jump)  # honours Jump's triggers
    # Pass direction and jump_triggered to your character controller.
```

---

Routes take a window's keyboard, mouse, touch, pen and action events, joypads and backend devices named explicitly,
or the devices a filter selects:

```gdscript
var pad: InputDeviceInfo = EnhancedInput.get_devices().filter(func(d): return d.is_joypad())[0]
var user: InputUser = EnhancedInput.create_user(EnhancedInput.device_route([pad]), null)   # null when the route conflicts
var bot: InputUser = EnhancedInput.create_user(EnhancedInput.manual_route(), null)      # receives only what it is fed
user.Closed.connect(_on_user_closed)
if not user.set_route(user.get_route().with_devices([other_pad])):   # false, with an error, on a conflict
    pass
EnhancedInput.transfer_device(other_pad, bot)   # false: a manual route takes no devices
bot.inject("jump", true)                         # one tick of input from code
user.close()                # idempotent; the handle stays readable: is_open() is false, get_id() is kept
```

Options fixed at creation are an `InputUserOptions`, whose properties are Godot properties set by name:
`var options := InputUserOptions.new()`, `options.ProfileId = "p1"` (and `Name`, `Configuration`,
`ActivateStartupContexts`, `MirrorsToInputMap`, `RouteGameActionEvents`, `AnalogSampling`), then
`create_user(route, options)`.

Read and change these objects through the methods below. Godot also lets a script write a C# property or field
by name (`device.Index = 7`); that is not supported and can break the host's bookkeeping.

A pad or backend device that no route claims or selects raises the host's `UnclaimedDeviceUsed(device, event)`
when it is used (the event is null for a backend device); that event reaches no user, and a handler that creates a
user for the device may `feed` it to that user once. Split screen: two users share one window
(`window_route(w).shared().with_pointer_region(left)` and `…(right)`), and a press stays with the user whose region
it started in.

Claims are exclusive unless every route claiming the same window or device is `shared()`. A conflict creates no
user and changes no route; `try_set_route(route)` returns the conflicts instead (empty on success). A user that
loses a window or a device has what it held there end as cut off, never released.

A pad that comes back is the same user's again. When it could be one of several users' (two identical pads without
serials), it goes to the one that lost its pad first, unless the host's joypad reconnect policy asks: the host raises
`JoypadReconnectAmbiguous(device, candidates, chosen)`, and with the policy set to ask the pad waits
(`is_joypad_reconnect_pending(device)`) until the game names its user with `resolve_joypad_reconnect(device, user)`.
Without the question, the pad goes to the user who lost one first, and the game can still give it to another candidate
once (`is_joypad_reconnect_correctable(device)`). The candidates are the open users whose routes claim such a missing pad
now: a user that closed or dropped the claim is none, and answering closes the question. With the policy set to ask and
nothing connected to `JoypadReconnectAmbiguous`, the host warns that the pad waits.
The host's `DeviceConnectionChanged(device, connected)` reports every pad and backend device that comes or goes.

**Values.** There is one getter per type C# reads with `Read<T>`: `get_bool`, `get_float`, `get_int` (an Enum action's option index), `get_option_id`, `get_vector2`, `get_vector3`,
`get_vector4`, `get_rotation`, and for
structured values dictionaries with `present`, `valid`, `actuated`, `flags` and `timestamp` (`get_pose` also has its
`transform`). The conversion is strict: `get_vector2` on a button reports an error and returns the neutral value.
`has_value` is whether there is a usable value of the action's kind; `read` is the whole value as a dictionary.

**Frames.** `process` and `physics` are the user's views of its two loops: what happened since the previous
publication (`was_pressed` is true when it happened at least once; `get_state(action)["press_count"]` counts), and
the values as they were at the publication. The host publishes them; with manual ticking the game calls
`publish_frames(loop)`.

**Closed users.** Reads answer idle; a change reports an error and returns `false` or `null`. **Errors.** No method throws into GDScript: a wrong type, an unknown name, an undefined enum value or an unknown dictionary key reports an error naming the method and returns the neutral value (`false`, `null`, `0`, an empty array). Option dictionaries (haptics, capture, context options) never coerce a wrong type to 0. A user's handles,
scopes and subscriptions end when it closes.

**Named values.** Methods that take or return an enum use its number, and so do the dictionaries they return (`read`, `get_state`, `on`'s event: `phase`, `kind`, `event`, `end_reason`…). The `GEI` class
(`addons/godot_enhanced_input/Scripting/gei.gd`) names every one of them, written from the C# enums so they never
drift: pass `GEI.ConflictPolicy.SWAP` to `rebind`, compare `get_phase(action)` with `GEI.TriggerPhase.TRIGGERED`, read
`GEI.ActionValueKind.AXIS_2D`, test a pose's `"tracking"` with `GEI.TrackingFlags.POSITION`. Flags enums (`GEI.ActionEvents`)
combine with `|`. That covers the numbers in dictionaries too (`flags`, `input_edges`, `controllers`, `overridden`).

```gdscript
user.rebinding.rebind("jump_key", "key:j", GEI.ConflictPolicy.SWAP, GEI.ConflictScope.SAME_CONTEXT)
if user.get_phase(jump) == GEI.TriggerPhase.TRIGGERED:
    pass
```

| Method | Returns |
|---|---|
| `create_user(route, options)`, `get_users()`, `get_device_users(device)`, `transfer_device(device, user)` | on the host: a new user (null on a conflict), the open users, the users a device reaches, whether the device moved |
| `manual_route()`, `window_route(window)`, `device_route(devices_or_filter)` | on the host: routes. `device_route` takes an array of devices or a filter name: `"any_joypad"`, `"unclaimed_joypads"`, `"any_xr"`, `"any_backend_device"` |
| `get_devices()`, `get_device(id)` | on the host: the known devices, one by its id |
| `add_backend(kind)`, `remove_backend(kind)`, `get_backends()` | on the host: adds a new built-in backend by its device type, `"xr"` or `"midi"` (false, with an error, for another name; as in C#, each call adds another); removes every backend of that kind and disconnects its devices (false when there was none); the names of the backends added (`"XR"`, `"MIDI"`, a C# backend's own). A backend of your own is a C# class, added from C# |
| `find_action(id_or_name)`, `feed_event(event)`, `tick(delta)` | on the host: an action of its configuration (null when none); offers an event to the users its routes give it to (true when a rebinding capture took it); ticks every user (manual ticking) |
| `get_user(id)`, `get_joypad_device(index)`, `get_custom_device(device_type, index)`, `get_stuck_input_released()`, `describe_state(only_active)`, `publish_frames(loop)`, `reset_all_input(reason)`, `verify_connected_devices()`, `notify_joypad_connection(device, connected, guid, serial, name)`, `set_device_control(device_type, index, control, value)`, `set_device_pose(device_type, index, pose_name, pose)` | on the host: the open user whose `get_id()` is `id` (null when none); a device (null when none); how many held inputs the host released as stuck; a text dump; publishes one loop's frames with manual ticking (`loop`: 0 physics, 1 process); ends every user's input (`reason`: an `InputEndReason` as an int or by name, null for Cleared); rechecks which pads are connected; reports a pad's connection (`""` for unknown); sets a backend device's control (a bool, a number, a Vector2/3/4 or a Quaternion) or pose (a dictionary with `get_pose`'s keys, `"present": false` clears it). The changes return false, with an error, for a value they cannot use |
| `get_reconnect_candidates(device)`, `is_joypad_reconnect_pending(device)`, `is_joypad_reconnect_correctable(device)`, `resolve_joypad_reconnect(device, user)` | on the host: the users a returning pad could belong to now; whether it waits for the game (`Ask`); whether where it went on its own can still be corrected (`Automatic`); says whose it is, which closes the question (false when it cannot be that user's) |
| `is_open()`, `get_id()`, `get_name()`, `set_name(name)`, `get_host()`, `get_route()`, `set_route(route)`, `try_set_route(route)`, `has_devices()`, `get_owned_devices()`, `get_usable_devices()`, `feed(event)`, `feed_at_stage(event, stage)`, `close()` | on a user (`feed` and `feed_at_stage` return whether the event was given, `stage` 0 direct, 1 early, 2 unhandled); signals `Closed`, `RouteChanged`, `DeviceLost`, `DeviceRegained`, `DevicesAvailableChanged` |
| `is_triggered(action)`, `is_input_down(action)`, `was_pressed(action)`, `was_released(action)`, `was_started(action)`, `was_triggered(action)`, `was_completed(action)`, `was_canceled(action)`, `has_buffered_trigger(action, seconds)`, `try_consume_buffered_trigger(action, within_seconds)`, `get_phase(action)` | on a user, for the latest tick (`get_phase`: 0 idle, 1 ongoing, 2 triggered) |
| `capture_tick()` | on a user: an immutable copy of the whole frame as of the latest tick ([frame captures](recording-and-tools.md#frame-captures)) |
| `get_state(action)`, `get_all_states()` | on a user: a copy of the state as a dictionary: `phase`, `value`, `is_input_down`, `press_count`, `release_count`, `started_count`, `triggered_count`, `completed_count`, `canceled_count`, the ordered `event_log`, `end_reason`, timings and where the input came from |
| `get_trigger_progress(action)` | on a user: how far the action's triggers have come, one dictionary per trigger with a timer or a count: `trigger`, `binding`, `context`, `phase`, `elapsed`, `duration`, `remaining`, `fraction`, `count`, `target` ([trigger progress](triggers.md#trigger-progress)) |
| `get_bool(action)`, `get_float(action)`, `get_int(action)`, `get_option_id(action)`, `get_vector2(action)`, `get_vector3(action)`, `get_vector4(action)`, `get_rotation(action)`, `get_pose(action)`, `get_pose2d(action)`, `get_ray(action)`, `get_touch(action)`, `get_pen(action)`, `get_skeleton(action)`, `get_custom(action)`, `get_sample(action)`, `has_value(action)`, `get_read_status(action)`, `read(action)` | on a user or a frame: values (`get_read_status`: 0 a value, 1 no state, 2 absent, 3 invalid; `has_value` is `get_read_status(action) == 0`) |
| `load_configuration(config, activate_startup_contexts)`, `get_configuration()`, `find_action(id_or_name)`, `find_context(id_or_name)` | on a user: its configuration (its startup contexts are held by it), lookups |
| `push_context(context)`, `push_context_at(context, priority, options)`, `switch_context(handle, to)`, `switch_context_at(handle, to, priority, options)`, `force_switch_context(from, to)`, `force_switch_context_at(from, to, priority, options)`, `force_remove_context(context)`, `clear_all_contexts()`, `set_context_priority(context, priority)`, `get_contexts()`, `get_context_priority(context)`, `refresh_bindings()` | on a user: holds (`push_context_at` takes a priority or null, and options: null asks for none, a Dictionary such as `{"ignore_held_sources_until_released": true}` asks for exactly those, a key left out at its default, so `{}` asks for the defaults); `force_switch_context(c, c)` restarts `c`, ending every hold on it; `switch_context` releases the handle's hold, the `force_` methods and `clear_all_contexts` end activations for every holder; the `_at` forms take the priority and options `push_context_at` takes; a priority that is not a whole number, an options value that is not a Dictionary, an unknown option or a non-bool option is an error; a handle's `get_conflict()` reports a priority or options it asked for and did not get (`ContextConflict` flags), fixed at the push (`set_context_priority` does not change it); signal `ContextsChanged` |
| `on(action, events, callable)`, `on_triggered(action, callable)`, `on_started(action, callable)`, `on_ongoing(action, callable)`, `on_completed(action, callable)`, `on_canceled(action, callable)`, `force_unbind_all(action)`, `create_scope(owner)` | on a user: subscriptions. `events` is a name (`"triggered"`), an array of names or `GEI.ActionEvents` flags (none, `0` or `[]`, or a bit that is no event is an error, as C# throws); `on` calls with a dictionary (`event`, `action`, `phase`, `value`, `end_reason`, `timestamp`, `device`…), the others with nothing. Signals `ActionStarted`, `ActionOngoing`, `ActionTriggered`, `ActionCompleted`, `ActionCanceled`, `SequenceEvent` |
| `get_emit_action_signals()`, `set_emit_action_signals(emit)`, `set_action_enabled(action, enabled)`, `is_action_enabled(action)` | on a user |
| `inject(action, value)`, `begin_injection(action, value)`, `set_virtual_control(name, value)`, `add_to_virtual_control(name, delta)`, `cancel_virtual_control(name)`, `cancel_virtual_control_with_reason(name, reason)`, `hold_virtual_control(name, value)`, `clear_input()`, `clear_input_with_reason(reason)` | on a user: input from code (a bool, a number, a Vector2/3/4 or a Quaternion (a bool is 1 or 0 for a virtual control too, which C# sets with `1f`; `add_to_virtual_control` takes no Quaternion); a reason is an `InputEndReason` as an int or by name, in any case; for a pose, 2D pose, ray, touch contact or pen sample, a Dictionary with the keys its getter returns, so a value read can be injected back; missing keys (or nulls) are neutral, a key of the wrong type or an impossible value (a negative timestamp, unknown tracking flags or phase) is an error, `"present": false` is the absent value, `"timestamp"` sets the time in seconds; skeletons and custom payloads come from C#). `begin_injection` and `hold_virtual_control` return a handle that owns the input, so several systems can feed one action or control name without ending each other's input |
| `process`, `physics` | properties of a user: its loop views. On a frame: the readers and getters above, `get_state(action)` with the frame's counts, `has_buffered_trigger(action, seconds)` and `try_consume_buffered_trigger(action, within_seconds)` as of the publication (sharing consumption with the user and the other loop, and never using an activation the frame has not published), `get_user()`, `get_loop()`, `get_epoch()`, `capture()` (an immutable copy of the publication) |
| `layouts`, `prompts`, `control_schemes`, `settings`, `view`, `sensors`, `rebinding`, `profiles`, `ownership`, `haptics`, `recording`, `diagnostics` | properties of a user: its feature objects. Each has `get_user()`, and every C# member has a snake_case form (a property `P` is `get_p` and `set_p`); on a closed user a change reports an error and returns `false` |
| `set_layout(layout)`, `use_base()`, `get_layout()`, `get_id()`, `get_available()`, `get_bindings(context)`, `resolve(context, binding)`, `resolve_action(action)` | on `layouts` (`set_layout`, not `set`: a script method named `set` hides `Object.set` from typed code; `resolve` is the binding as the user reads it, as a dictionary with every field of `ResolvedBinding`: `source` with the rebind applied, `layout_source` before it, `is_rebound`; `resolve_action` the action's settings; their arrays are copies, holding the authored resources); signal `LayoutChanged` |
| `list(action, kind)`, `text(action)`, `icon(action)`, `bbcode(action, height)`, `list_for(action, kind, style)`, `text_for(action, kind, separator)`, `icon_for(action, kind)`, `bbcode_for(action, kind, separator, height)`, `get_icon_set()`, `set_icon_set(icons)`, `get_last_device_kind()`, `get_last_joypad()`, `get_current_device()`, `get_joypad_style()`, `get_joypad_style_override()`, `set_joypad_style_override(style)`, `get_mouse_motion_threshold()`, `set_mouse_motion_threshold(pixels)`, `get_joy_axis_threshold()`, `set_joy_axis_threshold(threshold)`, `get_version()`, `refresh()` | on `prompts` (`kind` null: the last used device; the `_for` forms take every argument C# does, `style` null: the detected style; a prompt dictionary has every field of C#'s `ActionPrompt`); signals `Changed` (anything a prompt is read from changed: at most once per tick) and `InputDeviceChanged` |
| `get_available()`, `get_active()`, `set_active(scheme)`, `get_auto_switch()`, `set_auto_switch(on)`, `is_locked()`, `lock(scheme)`, `unlock()`, `is_binding_active(context, binding)`, `required_devices_available(scheme)` | on `control_schemes` (the devices a user owns and may use are on the user: `get_owned_devices()`, `get_usable_devices()`) (a scheme is an `InputControlScheme` or its name); signal `ControlSchemeChanged` |
| `get_value(name, fallback)`, `get_flag(name, fallback)`, `set_value(name, value)`, `set_flag(name, value)`, `remove(name)`, `set_hold_to_toggle(action, toggle)`, `is_hold_to_toggle(action)` | on `settings`: the user's own named settings, saved with its profile (`remove` returns whether there was one) |
| `get_camera()`, `set_camera(camera)`, `get_basis_override()`, `set_basis_override(basis)`, `get_fov_override()`, `set_fov_override(fov)`, `get_screen_dpi_override()`, `set_screen_dpi_override(dpi)`, `get_pointer_viewport()`, `set_pointer_viewport(viewport)`, `get_viewport_size_override()`, `set_viewport_size_override(size)`, `get_canvas_transform_override()`, `set_canvas_transform_override(transform)`, `resolve_camera()`, `resolve_basis()`, `resolve_fov()`, `resolve_viewport_size()`, `resolve_canvas_transform()` | on `view` (an override is null when unset) |
| `get_poll()`, `set_poll(poll)`, `get_orientation_gravity_rate()`, `set_orientation_gravity_rate(rate)`, `get_orientation(device)`, `reset_orientation(device)` | on `sensors` |
| `get_slots()`, `get_slot(id)`, `find_conflicts(id, source, scope)`, `rebind(id, source, policy, scope)`, `rebind_part(id, part, source, policy, scope)`, `clear(id)`, `reset(id)`, `reset_all()`, `register_context(context)`, `unregister_context(context)`, `get_known_contexts()`, `begin_capture(id, options, part)`, `force_cancel_capture()`, `get_current_capture()`, `begin_session(close_with)`, `get_session()` | on `rebinding` (a source is an `InputSource`, its path or null; slots (with `bindings`: each binding of the slot, by `context` and `binding`), conflicts (with the `action` the conflicting binding drives) and results are dictionaries; `begin_capture` returns the capture's `RebindCapture` handle, or null (cancel your own capture with its `cancel()`; `force_cancel_capture` ends whichever capture runs); its options take every capture setting: the bools `keyboard`, `mouse`, `joypad`, `any_joypad`, `wait_for_release`, `allow_chords`, the numbers `axis_threshold`, `timeout_seconds`, the enum ints `key_match`, `conflict_policy`, `conflict_scope`, the int arrays `cancel_keys`, `excluded_keys`, `cancel_joy_buttons`, `excluded_joy_buttons`, and `filter`, a Callable returning a bool; an unknown key or a wrong type is an error); signals `BindingsChanged`, `RebindCaptured(rebind_id, source)`, `RebindCaptureCanceled(rebind_id, reason)` (reason: `GEI.RebindCaptureCancelReason`) |
| `is_open()`, `has_changes()`, `get_undo_count()`, `get_changed_slots()`, `undo()`, `commit()`, `cancel()` | on a rebinding session (`begin_session`): rebinds made while it is open can be taken back one by one, kept or put back ([settings screens](rebinding.md#settings-screens-apply-undo-cancel)); signal `Ended(committed)` |
| `get_id()`, `is_id_persistent()`, `get_last_load_status()`, `get_last_load_warnings()`, `get_default_path()`, `get_folder()`, `save(path)`, `load(path)`, `list()`, `save_as(name)`, `load_named(name)`, `delete(name)`, `get_presets()`, `apply_preset(name_or_path, replace)`, `get_current_json()`, `set_current_json(json)` | on `profiles` (the profile itself, `Profiles.Current`, crosses as its JSON text: `set_current_json` applies it at once and returns a `ProfileLoadStatus`; `""` for the default path; `save`, `save_as` and `delete` return Godot's error code; `load`, `load_named` and `apply_preset` return a `ProfileLoadStatus`, 1 when loaded; a preset's `""` or white-space-only name or path is 6, invalid name, as in C#) |
| `select_binding(action, context, binding_id)`, `select_injection(action)`, `clear(action)`, `get_owner(action)` | on `ownership`: the explicit owner of a structured action, by context and binding id (`get_owner` returns a dictionary: `kind`, a `GEI.ExplicitOwnerKind`, `context`, null unless a binding, and `binding_id`, `""` unless a binding; an empty dictionary, with an error, for an unknown action. It is `get_owner`, not `get`: a script method named `get` hides `Object.get` from typed code) |
| `play(effect, strength, loop)`, `play_on(device, effect, strength, loop)`, `bind(action, events, effect, strength)`, `stop(handle)`, `stop_effect(effect)`, `stop_all()`, `get_playing()`, `rumble(weak, strong, seconds)`, `rumble_on(device, weak, strong, seconds)`, `stop_rumble()`, `stop_rumble_on(device)`, `set_light(color)`, `set_light_on(device, color)`, `set_trigger_resistance(side, resistance)`, `set_trigger_resistance_on(device, side, resistance)`, `vibrate_handheld(milliseconds, amplitude)`, `set_force_feedback(force)`, `set_force_feedback_on(device, force)`, `get_vibration_strength_setting()`, `set_vibration_strength_setting(name)`, `get_force_feedback_strength_setting()`, `set_force_feedback_strength_setting(name)`, `get_refresh_seconds()`, `set_refresh_seconds(seconds)`, `get_output()`, `set_output(output)` | on `haptics` (a command reaches every device of the user's; its `_on` form one `InputDeviceInfo`, and `null` there is an error; with a device the result says whether the request was accepted for a connected device of the user's, not that the hardware applied it; `play`, `play_on`, `rumble` and `rumble_on` return a `HapticHandle`, or null (also, with an error, for a NaN or infinite `seconds` or an effect whose `Duration`, `Attack`, `Release` or `Gap` is: `Loop` plays until stopped); `get_playing()` lists the handles; resistance and force are dictionaries, null for none; `set_output(output)` sends every command to a script object instead of the hardware, as tests do: it needs `start_joypad`, `stop_joypad`, `set_joypad_light`, `vibrate_handheld`, `start_triggers`, `set_trigger_resistance` and `set_force_feedback` methods; null sends to the devices again; `get_output()` returns that object) |
| `stop()`, `is_playing()`, `get_strength()`, `set_strength(strength)`, `get_effect()`, `get_device()`, `is_looping()`, `get_time()` | on a `HapticHandle`: one playing instance, stopped or adjusted on its own (`get_device()` is null for every device of the user's); dropping it lets the effect play on, its scope's end, the user's close and a disconnect of its device stop it, and it does not resume when the device comes back |
| `get_id()`, `get_part()`, `get_status()`, `is_waiting()`, `get_source()`, `is_applied()`, `get_result()`, `get_timeout_seconds()`, `get_elapsed()`, `get_remaining()`, `cancel()` | on a `RebindCapture`: one capture, owned by the code that began it (`get_result()`: what the rebind of the captured press did, the dictionary `rebind` returns, null before a press; `get_status()`: 0 waiting, 1 captured, 2 canceled, 3 timed out, 4 replaced by another capture; `cancel()` is false once it ended, so it never cancels someone else's capture); signals `Completed(source)` and `Canceled(reason)` (`GEI.RebindCaptureCancelReason`: `CANCEL_INPUT`, `CANCELED_BY_CODE`, `TIMED_OUT`, `REPLACED`, `SESSION_ENDED`, `USER_CLOSED`) |
| `get_tick()`, `get_input_time()`, `get_delta()`, `is_publication()`, `get_loop()`, `get_epoch()`, `get_state(action)`, `get_actions()`, `to_text()` | on a frame capture: its tick, time and delta, whether it is a loop's publication (and which loop and publication), one action's state or every action's, as `get_state` dictionaries |
| `load_configuration(config)`, `get_step_seconds()`, `set_step_seconds(seconds)`, `tick(ticks)`, `tick_for(seconds)`, `press_key(key)`, `release_key(key)`, `tap_key(key)`, `press_mouse(button)`, `release_mouse(button)`, `move_mouse(relative)`, `press_button(button, pad)`, `release_button(button, pad)`, `set_axis(axis, value, pad)`, `feed(event)`, `add_device(device_type, name, guid)`, `set_control(device, control, value)`, `remove_device(device)`, `get_capture_every_tick()`, `set_capture_every_tick(capture)`, `get_captures()`, `clear_captures()`, `close()` | on an `InputTester` (`InputTester.new()`): deterministic input for tests, with `get_user()` and `get_host()` ([testing gameplay input](recording-and-tools.md#testing-gameplay-input)) |
| `start(notes)`, `stop(path)`, `replay_file(path)`, `stop_replay()`, `is_recording()`, `is_replaying()`, `get_replay_position()` | on `recording` (recordings travel as files: `stop` saves to `path`, `""` drops it, and returns Godot's error code); signal `ReplayFinished` |
| `describe_state(only_active)`, `is_profiling()`, `start_profiling(capacity)`, `stop_profiling(path)`, `start_hardware_monitor()`, `stop_hardware_monitor()`, `get_tick_count()`, `get_last_delta()`, `get_last_tick_steps()`, `get_plan_compile_count()`, `get_reentrant_ticks_ignored()`, `get_input_time()`, `is_tree_paused()`, `get_hardware_monitor_text()` | on `diagnostics` (it observes, never steers; `start_profiling` keeps at least one tick, whatever `capacity`; `stop_profiling` saves the profile as JSON to `path`, `""` drops it, and returns Godot's error code; `stop_hardware_monitor` is false when none was running; `get_hardware_monitor_text` is what the running hardware monitor measured (each channel's range, drift and noise), as text, `""` while none runs) |
| `release()`, `is_active()`, `get_context()`, `get_conflict()`, `get_user()` | on a context hold |
| `on(action, events, callable)`, `on_triggered(…)`, `on_started(…)`, `on_ongoing(…)`, `on_completed(…)`, `on_canceled(…)`, `push_context(context)`, `push_context_at(…)`, `begin_injection(…)`, `hold_virtual_control(…)`, `play_haptic(effect, strength, loop)`, `play_haptic_on(device, effect, strength, loop)`, `keep(item)`, `release()`, `is_active()`, `get_user()` | on a scope: released together, and when its owner node leaves the tree (`keep` takes a context hold, haptic handle, subscription, injection or virtual control handle or another scope, and returns it; one kept after the scope ended is released at once) |
| `release()`, `is_active()`, `get_action()`, `get_events()`, `get_user()` | on a subscription (`get_events`: its `ActionEvents` flags as an int) |
| `update(value)`, `get_value()`, `release()`, `cancel()`, `cancel_with_reason(reason)`, `is_active()`, `get_action()`, `get_user()` | on an injection handle: `get_value` is its value as a dictionary like `read`'s; `update` takes a value as `inject` does; `release` lets the input go, `cancel` cuts it off (canceled with Cleared), `cancel_with_reason` with an `InputEndReason` as an int or by name; false from `update` once the handle ended |
| `set_value(value)`, `get_value()`, `release()`, `cancel()`, `cancel_with_reason(reason)`, `is_active()`, `get_control_name()`, `get_user()` | on a virtual control handle (`get_value`: a Vector4): the control gives the strongest value its holders give |
| `with_devices(devices)`, `with_filter(filter)`, `without_devices(devices)`, `replace(from, to)`, `shared()`, `with_pointer_region(control)`, `with_input_map()`, `is_manual()`, `is_shared()`, `get_window()`, `get_devices()`, `get_filter()`, `get_pointer_region()`, `polls_input_map()` | on a route (each change returns a new route) |
| `get_id()`, `get_kind()`, `is_joypad()`, `get_index()`, `get_name()`, `get_display_name()`, `get_guid()`, `get_serial()`, `get_device_type()`, `get_role()`, `is_device_connected()`, `get_previous_index()`, `get_connection_count()`, `get_connected_at_ms()`, `get_model_key()`, `get_profile()`, `get_family()`, `get_style()`, `get_features()`, `get_hardware_features()`, `get_vendor_id()`, `get_product_id()`, `can_vibrate()`, `has_light()`, `has_motion_sensors()` | on a device (feature flags as ints) (`is_connected` is Godot's signal query, hence `is_device_connected`) |
| `get_reason()`, `get_holder()`, `get_device()`, `get_window()`, `get_filter()`, `get_what()`, `get_message()` | on a route conflict |
| `get_user()`, `get_host()` | on an `InputUserNode`: the user it made (null while it is out of the tree), and the host the user belongs to |
| `get_users()`, `get_host()`, `set_host(host)` | on an `InputJoinAdapter`: the users it made that are still open; the host it listens to (set it before the node enters the tree; null: the autoload) |
| `get_user()`, `set_user(user)`, `get_target_user()`, `is_listening()`, `get_focused()`, `get_focus_root()`, `move_focus(side)`, `focus_control(control)`, `create_context(navigate, submit, cancel, scroll)`, `refresh()` | on an `InputUIAdapter`: the user set in code and setting it (null: its `UserNode`'s); the open user whose actions drive the menu now (`get_target_user`, null: none); whether it listens now; the control it focused and the root it moves within; moving focus a step toward a `Side`, or to a control of the root; `create_context(navigate, submit, cancel, scroll)` makes a UI context; signals `FocusChanged`, `Submitted`, `Canceled` ([menus driven by one user](godot-integration.md#menus-driven-by-one-user)) |
| `get_user()`, `set_user(user)`, `get_target_user()`, `is_holding()`, `refresh()` | on an `EnhancedInputContextNode`: the user set in code and setting it (null: its `UserNode`'s); the open user it holds its context on now (`get_target_user`, null: none); whether it holds the context now |
| `get_user()`, `set_user(user)`, `get_target_user()`, `handle_pointer_event(event)`, `release_all()`, `get_safe_area()`, `fit_to_safe_area()`, `get_safe_area_override()`, `set_safe_area_override(area)`, `is_editing()`, `set_editing(editing)` | on a touch control (`VirtualButton`, `VirtualJoystick`, `TouchZone`): the user set in code and setting it; the open user it writes to now (`get_target_user`, null: none); the user to write to (null: its `UserNode`'s); the safe area (empty out of the tree) and its override (a Rect2, null when unset). `VirtualButton` also has `is_pressed()`, `VirtualJoystick` `get_value()` |
| `controls()`, `apply()`, `capture()`, `handle_edit_event(event)` | on a `TouchLayoutRoot`: its child touch controls; places them as its `Layout` says; stores where they are in the layout (making one if it has none) and returns it; in `EditMode`, drags a control with the event (whether it took it). Save a player's layout with `ResourceSaver` |
| `set_callable(callable)` | on a `PredicateCondition` (a condition resource): the Callable that decides: it takes a `RuleScope` and returns a bool (null clears it; anything else is an error and false); set it in code, since a Callable is not saved with the resource |
| `get_user()`, `set_user(user)`, `get_host()`, `set_host(host)`, `refresh()`, `get_text()`, `get_history()` | on an `InputDebugOverlay`: the user to show (null: its `UserNode`'s, else every user of the host); the host whose users it shows (null: the autoload) |

Signals keep their C# names (`Closed`, `ActionTriggered`): Godot does not rename them.

## C# only

These C# members have no snake_case form: they cannot cross into GDScript (a C# event, a delegate, a C# struct, a type
you implement in C#). Each has a GDScript route to the same thing. Every other C# member of these classes has its form.
The list is the `[ScriptIgnore]` entries of `addons/godot_enhanced_input/Scripting/ScriptBindings.cs` (a test checks
that this table names each of them, and no other).

| C# member | Why | In GDScript |
|---|---|---|
| `InputUser.ActionEvent` | a C# event, for every action | `on(action, events, callable)` per action (its dictionary has the event's fields), or the `ActionStarted`…`ActionCanceled` signals |
| `InputUser.SequenceEventRaised` | a C# event | the `SequenceEvent(action, name)` signal |
| `InputUserPrompts.DeviceSwitched` | a C# event | the `InputDeviceChanged(kind, joypad)` signal, then `get_current_device()` |
| `InputUserRebinding.RebindCompleted` | a C# event | the result dictionary `rebind`, `rebind_part` and `clear` return; a capture's `Completed` signal, then its `get_result()` |
| `EnhancedInput.Instance` | static | the `EnhancedInput` autoload, by its name |
| `EnhancedInput.SetDeviceSkeleton` | `InputSkeleton` is a C# object | a skeleton comes from a backend written in C# (as for `inject`) |
| `EnhancedInput.SetDeviceCustom` | a custom payload is a C# object (`ICustomInputPayload`) | `set_device_control(device_type, index, control, value)` for plain values |
| `InputDeviceInfo.Backend` | `InputBackend` is a C# class | `get_device_type()`, and `get_backends()` on the host |
| `InputDeviceInfo.Layout` | `InputDeviceLayout` is a C# object (a device's control list, for tools) | `get_features()`, `get_hardware_features()`, `can_vibrate()`, `has_light()`, `has_motion_sensors()` |
| `InputUserView.PointerRayProjector` | a C# delegate | `set_camera(camera)`, or the overrides: `set_basis_override(basis)`, `set_fov_override(fov)`, `set_pointer_viewport(viewport)`, `set_viewport_size_override(size)` |
| `InputUserDiagnostics.GetModifierMemory` | `ModifierMemory` is the C# state of a custom modifier | `describe_state(only_active)` |
| `InputUserDiagnostics.Profiler` | `InputProfiler` is a C# object (a development tool) | `is_profiling()`; `stop_profiling(path)` saves what it kept as JSON |
| `InputUserDiagnostics.ReadRaw` | `SourceKey` is a C# struct | `describe_state(only_active)`, `get_hardware_monitor_text()` |
| `PredicateCondition.Evaluator` | a C# delegate | `set_callable(callable)` |
| `PredicateCondition.Of` | static, takes a C# delegate | `PredicateCondition.new()`, then `set_callable(callable)` |
| `RuleScope.Allowed` | the actions a rule may read, set by its condition before the rule runs | nothing to set: a rule reads only what its condition allows |
| `TouchControl.MousePointer` | a constant | compare pointer ids with -100 |
