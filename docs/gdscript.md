# GDScript

The plugin is written in C#, and GDScript uses it through snake_case methods. On the classes those methods belong to,
a script reaches only them (and the signals, exported properties and engine callbacks, which keep their C# names): the
C# PascalCase methods and properties are not registered for scripts, since Godot tells overloads apart only by their
number of arguments and a C# overload called from GDScript could run the wrong one. The `EnhancedInput` autoload (the
host) makes users, and a user reads actions, holds contexts, takes subscriptions and input from code, and has a view
per loop. Read actions from the user or its loop view. An action or a context is given as the resource, its
id or its name (an id first, then a name; a name two of them share is an error). Every method takes all its
arguments, `null` for "none": GDScript gets no default arguments from C#.

Pass arguments of the declared types. Godot can coerce arguments before a
typed binding receives them. See [touch layouts](players-and-touch.md#touch-layouts)
for the C# layout capture and apply workflow.

[!include[Read Move and Jump in C# and GDScript](includes/read-move-and-jump.md)]
Create a user for the current window and include all joypads through a device filter.
Keep the user for the session and close it at teardown. See [device routing](users-routing.md)
for conflicts and explicit assignments.

# [C#](#tab/csharp)

```csharp
var host = EnhancedInput.Instance;
var route = InputRoute.ForWindow(GetWindow()).WithDevices(DeviceFilter.AnyJoypad);
var user = host.CreateUser(route);
// At teardown:
user.Close();
```

# [GDScript](#tab/gdscript)

```gdscript
var host = EnhancedInput
var route: InputRoute = host.window_route(get_window()).with_filter("any_joypad")
var user: InputUser = host.create_user(route, null)
# At teardown:
if user != null:
    user.close()
```

---

Read and change these objects through the methods below. Their C# properties are not registered for scripts
(`device.Index` is an error; `device.get_index()` reads it), so a script cannot change the host's bookkeeping by name.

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

**Named values.** Methods that take or return an enum use its number. The `GEI` class
(`addons/godot_enhanced_input/Scripting/gei.gd`) names every one of them, written from the C# enums so they never
drift: pass `GEI.ConflictPolicy.SWAP` to `rebind`, compare `get_phase(action)` with `GEI.TriggerPhase.TRIGGERED`, read
`GEI.ActionValueKind.AXIS_2D`, test a pose's `"tracking"` with `GEI.TrackingFlags.POSITION`. Flags enums (`GEI.ActionEvents`)
combine with `|`. That covers the numbers in dictionaries too (`flags`, `input_edges`, `controllers`, `overridden`).

Rebind the Jump keyboard slot to J. Use the swap policy within the same context.

# [C#](#tab/csharp)

```csharp
var result = user.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J),
    RebindConflictPolicy.Swap, ConflictScope.SameContext);
GD.Print(result.Applied);
```

# [GDScript](#tab/gdscript)

```gdscript
var result: Dictionary = user.rebinding.rebind("jump_key", "key:j",
    GEI.ConflictPolicy.SWAP, GEI.ConflictScope.SAME_CONTEXT)
print(result["applied"])
```

---

| Method | Returns |
|---|---|
| `create_user(route, options)`, `get_users()`, `get_device_users(device)`, `transfer_device(device, user)` | on the host: a new user (null on a conflict), the open users, the users a device reaches, whether the device moved |
| `InputUserOptions.new()`: properties `name`, `profile_id`, `configuration`, `activate_startup_contexts`, `analog_sampling`, `mirrors_to_input_map`, `route_game_action_events` | the options `create_user(route, options)` takes, read and assigned as properties (`options.name = "p1"`), with C#'s defaults; `configuration` is the resource itself; `analog_sampling` is an `AnalogSampling` number, named `GEI.AnalogSampling.LATEST`, `EXTREMES` (the default) or `ALL`, and one the enum cannot hold is an error that leaves the value; `mirrors_to_input_map` makes `create_user` refuse on a host that is not the main one |
| `manual_route()`, `window_route(window)`, `device_route(devices_or_filter)` | on the host: routes. `device_route` takes an array of devices or a filter name: `"any_joypad"`, `"unclaimed_joypads"`, `"any_xr"`, `"any_backend_device"` |
| `get_devices()`, `get_device(id)` | on the host: the known devices, one by its id |
| `find_action(id_or_name)`, `feed_event(event)`, `tick(delta)` | on the host: an action of its configuration (null when none); offers an event to the users its routes give it to (true when a rebinding capture took it); ticks every user (manual ticking) |
| `get_user(id)`, `get_joypad_device(index)`, `get_custom_device(device_type, index)`, `get_stuck_input_released()`, `describe_state(only_active)`, `publish_frames(loop)`, `reset_all_input(reason)`, `verify_connected_devices()`, `notify_joypad_connection(device, connected, guid, serial, name)`, `set_device_control(device_type, index, control, value)`, `set_device_pose(device_type, index, pose_name, pose)` | on the host: the open user whose `get_id()` is `id` (null when none); a device (null when none); how many held inputs the host released as stuck; a text dump; publishes one loop's frames with manual ticking (`loop`: 0 physics, 1 process); ends every user's input (`reason`: an `InputEndReason` as an int or by name, null for Cleared); rechecks which pads are connected; reports a pad's connection (`""` for unknown); sets a backend device's control (a bool, a number, a Vector2/3/4 or a Quaternion) or pose (a dictionary with `get_pose`'s keys, `"present": false` clears it). The changes return false, with an error, for a value they cannot use |
| `is_input_map_mirroring()`, `set_input_map_mirroring(enabled)`, `get_mirrored_strength(action)` | on the host: whether actions are mirrored into Godot's InputMap actions (`InputMapBridge.Enabled`, for every user); turning it on or off (off releases everything it pressed); how strongly a Godot action is pressed through it (0 when released) |
| `get_reconnect_candidates(device)`, `is_joypad_reconnect_pending(device)`, `is_joypad_reconnect_correctable(device)`, `resolve_joypad_reconnect(device, user)` | on the host: the users a returning pad could belong to now; whether it waits for the game (`Ask`); whether where it went on its own can still be corrected (`Automatic`); says whose it is, which closes the question (false when it cannot be that user's) |
| `is_open()`, `get_id()`, `get_name()`, `set_name(name)`, `get_host()`, `get_route()`, `set_route(route)`, `try_set_route(route)`, `has_devices()`, `get_owned_devices()`, `get_usable_devices()`, `feed(event)`, `feed_at_stage(event, stage)`, `close()` | on a user (`feed` and `feed_at_stage` return whether the event was given, not whether a capture took it as C#'s `Feed` does, `stage` 0 direct, 1 early, 2 unhandled; get users from the host: `InputUser.new()` makes one that belongs to no host and reads as closed, and its `process` and `physics` are null); signals `Closed`, `RouteChanged`, `DeviceLost`, `DeviceRegained`, `DevicesAvailableChanged` |
| `is_triggered(action)`, `is_input_down(action)`, `was_pressed(action)`, `was_released(action)`, `was_started(action)`, `was_triggered(action)`, `was_completed(action)`, `was_canceled(action)`, `has_buffered_trigger(action, seconds)`, `try_consume_buffered_trigger(action, within_seconds)`, `get_phase(action)` | on a user, for the latest tick (`get_phase`: 0 idle, 1 ongoing, 2 triggered) |
| `capture_tick()` | on a user: an immutable copy of the whole frame as of the latest tick ([frame captures](recording-and-tools.md#frame-captures)) |
| `get_state(action)`, `get_all_states()` | on a user: a copy of the state as a dictionary: `phase`, `value`, `is_input_down`, `press_count`, `release_count`, `started_count`, `triggered_count`, `completed_count`, `canceled_count`, the ordered `event_log`, `end_reason`, timings and where the input came from |
| `get_trigger_progress(action)` | on a user: how far the action's triggers have come, one dictionary per trigger with a timer or a count: `trigger`, `binding`, `context`, `phase`, `elapsed`, `duration`, `remaining`, `fraction`, `count`, `target` ([trigger progress](triggers.md#trigger-progress)) |
| `get_bool(action)`, `get_float(action)`, `get_int(action)`, `get_option_id(action)`, `get_vector2(action)`, `get_vector3(action)`, `get_vector4(action)`, `get_rotation(action)`, `get_pose(action)`, `get_pose2d(action)`, `get_ray(action)`, `get_touch(action)`, `get_pen(action)`, `get_skeleton(action)`, `get_custom(action)`, `get_sample(action)`, `has_value(action)`, `get_read_status(action)`, `read(action)` | on a user or a frame: values (`get_read_status`: 0 a value, 1 no state, 2 absent, 3 invalid; `has_value` is `get_read_status(action) == 0`) |
| `load_configuration(config, activate_startup_contexts)`, `get_configuration()`, `find_action(id_or_name)`, `find_context(id_or_name)` | on a user: its configuration (its startup contexts are held by it), lookups |
| `push_context(context)`, `push_context_at(context, priority, options)`, `switch_context(handle, to)`, `switch_context_at(handle, to, priority, options)`, `force_switch_context(from, to)`, `force_switch_context_at(from, to, priority, options)`, `force_remove_context(context)`, `clear_all_contexts()`, `set_context_priority(context, priority)`, `get_contexts()`, `get_context_priority(context)`, `refresh_bindings()` | on a user: holds (`push_context_at` takes a priority or null, and options: null asks for none, a Dictionary such as `{"ignore_held_sources_until_released": true}` asks for exactly those, a key left out at its default, so `{}` asks for the defaults); `force_switch_context(c, c)` restarts `c`, ending every hold on it; `switch_context` releases the handle's hold, the `force_` methods and `clear_all_contexts` end activations for every holder; the `_at` forms take the priority and options `push_context_at` takes; a priority that is not a whole number, an options value that is not a Dictionary, an unknown option or a non-bool option is an error; a handle's `get_conflict()` reports a priority or options it asked for and did not get (`ContextConflict` flags), fixed at the push (`set_context_priority` does not change it); signal `ContextsChanged` |
| `on(action, events, callable)`, `on_triggered(action, callable)`, `on_started(action, callable)`, `on_ongoing(action, callable)`, `on_completed(action, callable)`, `on_canceled(action, callable)`, `force_unbind_all(action)`, `create_scope(owner)` | on a user: subscriptions. `events` is a name (`"triggered"`), an array of names or flags; `on` calls with a dictionary (`event`, `action`, `phase`, `value`, `end_reason`, `timestamp`, `device`…), the others with nothing. Signals `ActionStarted`, `ActionOngoing`, `ActionTriggered`, `ActionCompleted`, `ActionCanceled`, `SequenceEvent` |
| `get_emit_action_signals()`, `set_emit_action_signals(emit)`, `set_action_enabled(action, enabled)`, `is_action_enabled(action)` | on a user |
| `inject(action, value)`, `begin_injection(action, value)`, `set_virtual_control(name, value)`, `add_to_virtual_control(name, delta)`, `cancel_virtual_control(name)`, `cancel_virtual_control_with_reason(name, reason)`, `hold_virtual_control(name, value)`, `clear_input()`, `clear_input_with_reason(reason)` | on a user: input from code (a bool, a number, a Vector2/3/4 or a Quaternion; for a pose, 2D pose, ray, touch contact or pen sample, a Dictionary with the keys its getter returns, so a value read can be injected back; missing keys (or nulls) are neutral, a key of the wrong type or an impossible value (a negative timestamp, unknown tracking flags or phase) is an error, `"present": false` is the absent value, `"timestamp"` sets the time in seconds; skeletons and custom payloads come from C#). `begin_injection` and `hold_virtual_control` return a handle that owns the input, so several systems can feed one action or control name without ending each other's input |
| `process`, `physics` | properties of a user: its loop views. On a frame: the readers and getters above, `get_state(action)` with the frame's counts, `has_buffered_trigger(action, seconds)` and `try_consume_buffered_trigger(action, within_seconds)` as of the publication (sharing consumption with the user and the other loop, and never using an activation the frame has not published), `get_user()`, `get_loop()`, `get_epoch()`, `capture()` (an immutable copy of the publication) |
| `layouts`, `prompts`, `control_schemes`, `settings`, `view`, `sensors`, `rebinding`, `profiles`, `ownership`, `haptics`, `recording`, `diagnostics` | properties of a user: its feature objects. Each has `get_user()`, and its C# members have a snake_case form (a property `P` is `get_p` and `set_p`), except the few that `csharpOnly` lists in [the bindings file](bindings/gdscript.json); on a closed user a change reports an error and returns `false` |
| `set_layout(layout)`, `use_base()`, `get_layout()`, `get_id()`, `get_available()`, `get_bindings(context)`, `resolve(context, binding)`, `resolve_action(action)` | on `layouts` (`set_layout`, not `set`: a script method named `set` hides `Object.set` from typed code; `resolve` is the binding as the user reads it, as a dictionary with every field of `ResolvedBinding`: `source` with the rebind applied, `layout_source` before it, `is_rebound`; `resolve_action` the action's settings; their arrays are copies, holding the authored resources); signal `LayoutChanged` |
| `list(action, kind)`, `text(action)`, `icon(action)`, `bbcode(action, height)`, `list_for(action, kind, style)`, `text_for(action, kind, separator)`, `icon_for(action, kind)`, `bbcode_for(action, kind, separator, height)`, `get_icon_set()`, `set_icon_set(icons)`, `get_last_device_kind()`, `get_last_joypad()`, `get_current_device()`, `get_joypad_style()`, `get_joypad_style_override()`, `set_joypad_style_override(style)`, `get_mouse_motion_threshold()`, `set_mouse_motion_threshold(pixels)`, `get_joy_axis_threshold()`, `set_joy_axis_threshold(threshold)`, `get_version()`, `refresh()` | on `prompts` (`kind` −1: the last used device; the `_for` forms take every argument C# does, `style` −1 the detected style); signals `Changed` (anything a prompt is read from changed: at most once per tick) and `InputDeviceChanged` |
| `get_available()`, `get_active()`, `set_active(scheme)`, `get_auto_switch()`, `set_auto_switch(on)`, `is_locked()`, `lock(scheme)`, `unlock()`, `is_binding_active(context, binding)`, `required_devices_available(scheme)` | on `control_schemes` (the devices a user owns and may use are on the user: `get_owned_devices()`, `get_usable_devices()`) (a scheme is an `InputControlScheme` or its name); signal `ControlSchemeChanged` |
| `get_value(name, fallback)`, `get_flag(name, fallback)`, `set_value(name, value)`, `set_flag(name, value)`, `remove(name)`, `set_hold_to_toggle(action, toggle)`, `is_hold_to_toggle(action)` | on `settings`: the user's own named settings, saved with its profile (`remove` returns whether there was one) |
| `get_camera()`, `set_camera(camera)`, `get_basis_override()`, `set_basis_override(basis)`, `get_fov_override()`, `set_fov_override(fov)`, `get_screen_dpi_override()`, `set_screen_dpi_override(dpi)`, `get_pointer_viewport()`, `set_pointer_viewport(viewport)`, `get_viewport_size_override()`, `set_viewport_size_override(size)`, `get_canvas_transform_override()`, `set_canvas_transform_override(transform)`, `resolve_camera()`, `resolve_basis()`, `resolve_fov()`, `resolve_viewport_size()`, `resolve_canvas_transform()` | on `view` (an override is null when unset) |
| `get_poll()`, `set_poll(poll)`, `get_orientation_gravity_rate()`, `set_orientation_gravity_rate(rate)`, `get_orientation(device)`, `reset_orientation(device)` | on `sensors` |
| `get_slots()`, `get_slot(id)`, `find_conflicts(id, source, scope)`, `rebind(id, source, policy, scope)`, `rebind_part(id, part, source, policy, scope)`, `clear(id)`, `reset(id)`, `reset_all()`, `register_context(context)`, `unregister_context(context)`, `get_known_contexts()`, `begin_capture(id, options, part)`, `force_cancel_capture()`, `get_current_capture()`, `begin_session(close_with)`, `get_session()` | on `rebinding` (a source is an `InputSource`, its path or null; slots, conflicts and results are dictionaries; `begin_capture` returns the capture's `RebindCapture` handle, or null (cancel your own capture with its `cancel()`; `force_cancel_capture` ends whichever capture runs); its options take every capture setting: the bools `keyboard`, `mouse`, `joypad`, `any_joypad`, `wait_for_release`, `allow_chords`, the numbers `axis_threshold`, `timeout_seconds`, the enum ints `key_match`, `conflict_policy`, `conflict_scope`, the int arrays `cancel_keys`, `excluded_keys`, `cancel_joy_buttons`, `excluded_joy_buttons`, and `filter`, a Callable returning a bool; an unknown key or a wrong type is an error); signals `BindingsChanged`, `RebindCaptured(rebind_id, source)`, `RebindCaptureCanceled(rebind_id, reason)` (reason: the `GEI.RebindCaptureStatus` it ended with) |
| `is_open()`, `has_changes()`, `get_undo_count()`, `get_changed_slots()`, `undo()`, `commit()`, `cancel()` | on a rebinding session (`begin_session`): rebinds made while it is open can be taken back one by one, kept or put back ([settings screens](rebinding.md#settings-screens-apply-undo-cancel)); signal `Ended(committed)` |
| `get_id()`, `is_id_persistent()`, `get_last_load_status()`, `get_last_load_warnings()`, `get_default_path()`, `get_folder()`, `save(path)`, `load(path)`, `list()`, `save_as(name)`, `load_named(name)`, `delete(name)`, `get_presets()`, `apply_preset(name_or_path, replace)` | on `profiles` (the profile itself, `Profiles.Current`, is C# only; `""` for the default path; `save`, `save_as` and `delete` return Godot's error code; `load`, `load_named` and `apply_preset` return a `ProfileLoadStatus`, 1 when loaded; a preset's `""` or white-space-only name or path is 6, invalid name, as in C#) |
| `select_binding(action, context, binding_id)`, `select_injection(action)`, `clear(action)`, `get_owner(action)` | on `ownership`: the explicit owner of a structured action, by context and binding id (`get_owner`, not `get`: a script method named `get` hides `Object.get` from typed code) |
| `play(effect, strength, loop)`, `play_on(device, effect, strength, loop)`, `bind(action, events, effect, strength)`, `stop(handle)`, `stop_effect(effect)`, `stop_all()`, `get_playing()`, `rumble(weak, strong, seconds)`, `rumble_on(device, weak, strong, seconds)`, `stop_rumble()`, `stop_rumble_on(device)`, `set_light(color)`, `set_light_on(device, color)`, `set_trigger_resistance(side, resistance)`, `set_trigger_resistance_on(device, side, resistance)`, `vibrate_handheld(milliseconds, amplitude)`, `set_force_feedback(force)`, `set_force_feedback_on(device, force)`, `get_vibration_strength_setting()`, `set_vibration_strength_setting(name)`, `get_force_feedback_strength_setting()`, `set_force_feedback_strength_setting(name)`, `get_refresh_seconds()`, `set_refresh_seconds(seconds)` | on `haptics` (a command reaches every device of the user's; its `_on` form one `InputDeviceInfo`, and `null` there is an error; with a device the result says whether the request was accepted for a connected device of the user's, not that the hardware applied it; `play`, `play_on`, `rumble` and `rumble_on` return a `HapticHandle`, or null (also, with an error, for a NaN or infinite `seconds` or an effect whose `Duration`, `Attack`, `Release` or `Gap` is: `Loop` plays until stopped); `get_playing()` lists the handles; resistance and force are dictionaries, null for none) |
| `stop()`, `is_playing()`, `get_strength()`, `set_strength(strength)`, `get_effect()`, `get_device()`, `is_looping()`, `get_time()` | on a `HapticHandle`: one playing instance, stopped or adjusted on its own (`get_device()` is null for every device of the user's); dropping it lets the effect play on, its scope's end, the user's close and a disconnect of its device stop it, and it does not resume when the device comes back |
| `get_id()`, `get_part()`, `get_status()`, `is_waiting()`, `get_source()`, `is_applied()`, `get_timeout_seconds()`, `get_elapsed()`, `get_remaining()`, `cancel()` | on a `RebindCapture`: one capture, owned by the code that began it (`get_status()`: 0 waiting, 1 captured, 2 canceled, 3 timed out, 4 replaced by another capture; `cancel()` is false once it ended, so it never cancels someone else's capture); signals `Completed(source)` and `Canceled(reason)` (reason: the status it ended with, 2 canceled, 3 timed out or 4 replaced) |
| `get_tick()`, `get_input_time()`, `get_delta()`, `is_publication()`, `get_loop()`, `get_epoch()`, `get_state(action)`, `get_actions()`, `to_text()` | on a frame capture: its tick, time and delta, whether it is a loop's publication (and which loop and publication), one action's state or every action's, as `get_state` dictionaries |
| `load_configuration(config)`, `get_step_seconds()`, `set_step_seconds(seconds)`, `tick(ticks)`, `tick_for(seconds)`, `press_key(key)`, `release_key(key)`, `tap_key(key)`, `press_mouse(button)`, `release_mouse(button)`, `move_mouse(relative)`, `press_button(button, pad)`, `release_button(button, pad)`, `set_axis(axis, value, pad)`, `feed(event)`, `add_device(device_type, name, guid)`, `set_control(device, control, value)`, `remove_device(device)`, `get_capture_every_tick()`, `set_capture_every_tick(capture)`, `get_captures()`, `clear_captures()`, `close()` | on an `InputTester` (`InputTester.new()`): deterministic input for tests, with `get_user()` and `get_host()` (null, without an error, once the tester is closed, where C#'s `User` and `Host` throw) ([testing gameplay input](recording-and-tools.md#testing-gameplay-input)) |
| `start(notes)`, `stop(path)`, `replay_file(path)`, `stop_replay()`, `is_recording()`, `is_replaying()`, `get_replay_position()` | on `recording` (recordings travel as files: `stop` saves to `path`, `""` drops it, and returns Godot's error code); signal `ReplayFinished` |
| `describe_state(only_active)`, `is_profiling()`, `start_profiling(capacity)`, `stop_profiling(path)`, `start_hardware_monitor()`, `stop_hardware_monitor()`, `get_tick_count()`, `get_last_delta()`, `get_last_tick_steps()`, `get_plan_compile_count()`, `get_reentrant_ticks_ignored()`, `get_input_time()`, `is_tree_paused()` | on `diagnostics` (it observes, never steers; `stop_profiling` saves the profile as JSON to `path`, `""` drops it; the hardware monitor is C# only, so `start_hardware_monitor` and `stop_hardware_monitor` return true once they ran) |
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
| `get_user()`, `set_user(user)`, `get_host()`, `set_host(host)`, `refresh()`, `get_text()`, `get_history()` | on an `InputDebugOverlay`: the user to show (null: its `UserNode`'s, else every user of the host); the host whose users it shows (null: the autoload) |

Signals keep their C# names (`Closed`, `ActionTriggered`): Godot does not rename them.

### Collections scripts get

Every generated method that returns a Godot collection (an `Array`, an `Array[T]` or a `Dictionary`: the 52 listed
below) gives a new collection on each call, which the script owns: keep it across frames,
store it, change it, pass it to another script, or keep a part of it (one dictionary of a list, an `event_log`, a
`lanes` array) after dropping the rest. Changing it changes neither the plugin nor what another call returns. The
objects in it (devices, users, actions, contexts, bindings, sources) are the plugin's own, shared and never copied: a
user that closes stays in a kept list, closed, until the script drops it.

These methods are GDScript's alone: C# code uses the C# members, below. Godot's script glue leaves a returned
collection's C# wrapper to the .NET finalizer, and the finalizer's release of what the wrapper holds, on its own
thread, can be the release that leaves an object only C# holds (a device, a route, an action or context built in
code) with one reference: Godot then swaps that object's GC handle off the engine thread while the engine uses it,
which shows as "Handle is not initialized" errors, a C# handler missing a signal, or an abort (#169). So each such
method is private, generated for scripts only (Godot registers it all the same), and:

- the plugin releases the collection's wrapper on the main thread once Godot has the collection: at the next such call
  or at the end of the frame, whichever comes first. One wrapper waits at most, and it holds its contents until then;
- the values and nested collections it was built from are released while it is built, before it returns;
- what the script holds is never released by the plugin: only the plugin's own wrapper and temporaries are.

Limits, not changed by this:

- A call from a thread other than the main thread (the plugin is used on the main thread) gives the same answer, but
  its wrapper is left to the finalizer as before: only that thread knows when Godot is done with it.
- What a script passes in is released as [Arguments scripts pass](#arguments-scripts-pass) says; the 31 methods
  below that take an action or a context by name or object release both.
- The defect itself is in Godot's C# glue, which leaves those wrappers to the finalizer; the plugin works around it
  for what it returns. Your own C# methods that return Godot collections to scripts are not covered.

C# code uses the C# members, which return a list or a value the caller owns:

| GDScript | Returns | C# |
|---|---|---|
| `host.get_users()` | Array[InputUser] | `host.Users` |
| `host.get_device_users(device)` | Array[InputUser] | `host.GetDeviceUsers(device)` |
| `host.get_reconnect_candidates(device)` | Array[InputUser] | `host.GetReconnectCandidates(device)` |
| `join.get_users()` | Array[InputUser] | `join.Users` |
| `host.get_devices()` | Array[InputDeviceInfo] | `host.Devices` |
| `handle.get_value()` | Dictionary | `handle.Value` |
| `frame.get_custom(action)` | Dictionary | `frame.Read(action).AsCustom<T>()` |
| `frame.get_pen(action)` | Dictionary | `frame.Read(action).AsPen()` |
| `frame.get_pose(action)` | Dictionary | `frame.Read(action).AsPose()` |
| `frame.get_pose2d(action)` | Dictionary | `frame.Read(action).AsPose2D()` |
| `frame.get_ray(action)` | Dictionary | `frame.Read(action).AsRay()` |
| `frame.get_sample(action)` | Dictionary | `frame.Read<InputSample>(action)` |
| `frame.get_skeleton(action)` | Dictionary | `frame.Read(action).AsSkeleton()` |
| `frame.get_state(action)` | Dictionary | `frame.GetState(action)` |
| `frame.get_touch(action)` | Dictionary | `frame.Read(action).AsTouch()` |
| `frame.read(action)` | Dictionary | `frame.Read(action)` |
| `snapshot.get_actions()` | Array | `snapshot.Actions` |
| `snapshot.get_state(action)` | Dictionary | `snapshot.GetState(action)` |
| `route.get_devices()` | Array[InputDeviceInfo] | `route.Devices` |
| `tester.get_captures()` | Array[InputFrameSnapshot] | `tester.Captures` |
| `user.get_all_states()` | Array | `user.GetAllStates()` |
| `user.get_contexts()` | Array[EnhancedInputMappingContext] | `user.Contexts` |
| `user.get_custom(action)` | Dictionary | `user.Read(action).AsCustom<T>()` |
| `user.get_owned_devices()` | Array[InputDeviceInfo] | `user.GetOwnedDevices()` |
| `user.get_pen(action)` | Dictionary | `user.Read(action).AsPen()` |
| `user.get_pose(action)` | Dictionary | `user.Read(action).AsPose()` |
| `user.get_pose2d(action)` | Dictionary | `user.Read(action).AsPose2D()` |
| `user.get_ray(action)` | Dictionary | `user.Read(action).AsRay()` |
| `user.get_sample(action)` | Dictionary | `user.Read<InputSample>(action)` |
| `user.get_skeleton(action)` | Dictionary | `user.Read(action).AsSkeleton()` |
| `user.get_state(action)` | Dictionary | `user.GetState(action)` |
| `user.get_touch(action)` | Dictionary | `user.Read(action).AsTouch()` |
| `user.get_trigger_progress(action)` | Array | `user.GetTriggerProgress(action)` |
| `user.get_usable_devices()` | Array[InputDeviceInfo] | `user.GetUsableDevices()` |
| `user.read(action)` | Dictionary | `user.Read(action)` |
| `user.try_set_route(route)` | Array[InputRouteConflict] | `user.TrySetRoute(route, out var conflicts)` |
| `user.control_schemes.get_available()` | Array[InputControlScheme] | `user.ControlSchemes.Available` |
| `user.haptics.get_playing()` | Array[HapticHandle] | `user.Haptics.Playing` |
| `user.layouts.get_available()` | Array[InputBindingLayout] | `user.Layouts.Available` |
| `user.layouts.get_bindings(context)` | Array[ActionBinding] | `user.Layouts.GetBindings(context)` |
| `user.layouts.resolve(context, binding)` | Dictionary | `user.Layouts.Resolve(context, binding)` |
| `user.layouts.resolve_action(action)` | Dictionary | `user.Layouts.ResolveAction(action)` |
| `user.ownership.get_owner(action)` | Dictionary | `user.Ownership.Get(action)` |
| `user.prompts.list(action, kind)` | Array[Dictionary] | `user.Prompts.List(action, kind)` |
| `user.prompts.list_for(action, kind, style)` | Array[Dictionary] | `user.Prompts.List(action, kind, style)` |
| `user.rebinding.clear(id)` | Dictionary | `user.Rebinding.Clear(id)` |
| `user.rebinding.find_conflicts(id, source, scope)` | Array[Dictionary] | `user.Rebinding.FindConflicts(id, source, scope)` |
| `user.rebinding.get_known_contexts()` | Array[EnhancedInputMappingContext] | `user.Rebinding.GetKnownContexts()` |
| `user.rebinding.get_slot(id)` | Dictionary | `user.Rebinding.GetSlot(id)` |
| `user.rebinding.get_slots()` | Array[Dictionary] | `user.Rebinding.GetSlots()` |
| `user.rebinding.rebind(id, source, policy, scope)` | Dictionary | `user.Rebinding.Rebind(id, source, policy, scope)` |
| `user.rebinding.rebind_part(id, part, source, policy, scope)` | Dictionary | `user.Rebinding.RebindPart(id, part, source, policy, scope)` |

C# that calls one of these snake_case methods no longer compiles (the four lists of users since Alpha 6, the other 48
since Beta 1). Use the C# member; where a Godot collection is needed (to pass to a script or a signal), make one from
it and dispose it when done:

```csharp
// Before
Godot.Collections.Dictionary state = user.get_state(jump);
Godot.Collections.Array<InputUser> users = host.get_users();

// Now
ActionSnapshot state = user.GetState(jump);
IReadOnlyList<InputUser> users = host.Users;
using var array = new Godot.Collections.Array<InputUser>(host.GetDeviceUsers(pad));
```

A test or tool that has to call the script form itself from C# calls it through Godot, as a script does:
`using var state = user.Call("get_state", "jump");`.

### Arguments scripts pass

Every generated method with a parameter that takes "any value" (a `Variant`: an action or context by name or object,
a value, a reason, a callable, an options dictionary: 145 methods, 31 of the collection methods above and the 114
below) is GDScript's alone too, for the same reason. Godot's script glue hands such a method a C# copy of what the
script passed, which nothing else releases: the finalizer's release of that copy is the same off-thread release, of
the very action or context the script passed. So each such method is private, generated for scripts only, and
releases its copies of those arguments when it returns, whether it did what was asked, refused an argument (an
unknown name, the wrong kind of object, a closed user), or stopped on an error. Its name, parameters, defaults and
what it returns are unchanged.

- Only the plugin's copy is released. The action, context, device or value the script passed stays the script's and
  the game's; what the method keeps from it (a pushed context, an injected value, a subscription's callable) stays
  valid after it returns.
- A method called from inside a handler another method raised releases its own copies; the outer call's are
  released when it returns.
- A call from a thread other than the main thread releases its copies on that thread.
- The three methods that take a typed collection are covered the same way: see
  [Collections scripts pass](#collections-scripts-pass).

C# code uses the C# members, which take the action, context or value itself:

| GDScript | Returns | C# |
|---|---|---|
| `host.device_route(devices_or_filter)` | InputRoute | `InputRoute.ForDevices(devices)`, `InputRoute.ForDevices(filter)` |
| `host.find_action(action)` | EnhancedInputAction | `host.FindAction(action)` |
| `host.reset_all_input(reason)` | bool | `host.ResetAllInput(reason)` |
| `host.set_device_control(device_type, index, control, value)` | bool | `host.SetDeviceControl(deviceType, index, control, value)` |
| `injection.cancel_with_reason(reason)` | bool | `injection.Cancel(reason)` |
| `injection.update(value)` | bool | `injection.Update(value)` |
| `frame.get_bool(action)` | bool | `frame.Read<bool>(action)` |
| `frame.get_float(action)` | float | `frame.Read<float>(action)` |
| `frame.get_int(action)` | int | `frame.Read<int>(action)` |
| `frame.get_option_id(action)` | String | `frame.Read<string>(action)` |
| `frame.get_phase(action)` | TriggerPhase | `frame.GetPhase(action)` |
| `frame.get_read_status(action)` | ReadStatus | `frame.TryRead<T>(action, out value, out status)` |
| `frame.get_rotation(action)` | Quaternion | `frame.Read<Quaternion>(action)` |
| `frame.get_vector2(action)` | Vector2 | `frame.Read<Vector2>(action)` |
| `frame.get_vector3(action)` | Vector3 | `frame.Read<Vector3>(action)` |
| `frame.get_vector4(action)` | Vector4 | `frame.Read<Vector4>(action)` |
| `frame.has_buffered_trigger(action, within_seconds)` | bool | `frame.HasBufferedTrigger(action, withinSeconds)` |
| `frame.has_value(action)` | bool | `frame.TryRead<T>(action, out value)` |
| `frame.is_input_down(action)` | bool | `frame.IsInputDown(action)` |
| `frame.is_triggered(action)` | bool | `frame.IsTriggered(action)` |
| `frame.try_consume_buffered_trigger(action, within_seconds)` | bool | `frame.TryConsumeBufferedTrigger(action, withinSeconds)` |
| `frame.was_canceled(action)` | bool | `frame.WasCanceled(action)` |
| `frame.was_completed(action)` | bool | `frame.WasCompleted(action)` |
| `frame.was_pressed(action)` | bool | `frame.WasPressed(action)` |
| `frame.was_released(action)` | bool | `frame.WasReleased(action)` |
| `frame.was_started(action)` | bool | `frame.WasStarted(action)` |
| `frame.was_triggered(action)` | bool | `frame.WasTriggered(action)` |
| `scope.begin_injection(action, value)` | InjectionHandle | `scope.BeginInjection(action, value)` |
| `scope.hold_virtual_control(name, value)` | VirtualControlHandle | `scope.HoldVirtualControl(name, value)` |
| `scope.on(action, events, callable)` | ActionSubscription | `scope.On(action, events, callback)` |
| `scope.on_canceled(action, callable)` | ActionSubscription | `scope.OnCanceled(action, callback)` |
| `scope.on_completed(action, callable)` | ActionSubscription | `scope.OnCompleted(action, callback)` |
| `scope.on_ongoing(action, callable)` | ActionSubscription | `scope.OnOngoing(action, callback)` |
| `scope.on_started(action, callable)` | ActionSubscription | `scope.OnStarted(action, callback)` |
| `scope.on_triggered(action, callable)` | ActionSubscription | `scope.OnTriggered(action, callback)` |
| `scope.push_context(context)` | ContextHandle | `scope.PushContext(context)` |
| `scope.push_context_at(context, priority, options)` | ContextHandle | `scope.PushContext(context, priority, options)` |
| `tester.set_control(device, control, value)` | bool | `tester.SetControl(device, control, value)` |
| `user.add_to_virtual_control(name, delta)` | bool | `user.AddToVirtualControl(name, delta)` |
| `user.begin_injection(action, value)` | InjectionHandle | `user.BeginInjection(action, value)` |
| `user.cancel_virtual_control_with_reason(name, reason)` | bool | `user.CancelVirtualControl(name, reason)` |
| `user.clear_input_with_reason(reason)` | bool | `user.ClearInput(reason)` |
| `user.force_remove_context(context)` | bool | `user.ForceRemoveContext(context)` |
| `user.force_switch_context(from, to)` | ContextHandle | `user.ForceSwitchContext(from, to)` |
| `user.force_switch_context_at(from, to, priority, options)` | ContextHandle | `user.ForceSwitchContext(from, to, priority, options)` |
| `user.force_unbind_all(action)` | bool | `user.ForceUnbindAll(action)` |
| `user.get_bool(action)` | bool | `user.Read<bool>(action)` |
| `user.get_context_priority(context)` | Variant | `user.GetContextPriority(context)` |
| `user.get_float(action)` | float | `user.Read<float>(action)` |
| `user.get_int(action)` | int | `user.Read<int>(action)` |
| `user.get_option_id(action)` | String | `user.Read<string>(action)` |
| `user.get_phase(action)` | TriggerPhase | `user.GetPhase(action)` |
| `user.get_read_status(action)` | ReadStatus | `user.TryRead<T>(action, out value, out status)` |
| `user.get_rotation(action)` | Quaternion | `user.Read<Quaternion>(action)` |
| `user.get_vector2(action)` | Vector2 | `user.Read<Vector2>(action)` |
| `user.get_vector3(action)` | Vector3 | `user.Read<Vector3>(action)` |
| `user.get_vector4(action)` | Vector4 | `user.Read<Vector4>(action)` |
| `user.has_buffered_trigger(action, within_seconds)` | bool | `user.HasBufferedTrigger(action, withinSeconds)` |
| `user.has_value(action)` | bool | `user.TryRead<T>(action, out value)` |
| `user.hold_virtual_control(name, value)` | VirtualControlHandle | `user.HoldVirtualControl(name, value)` |
| `user.inject(action, value)` | bool | `user.Inject(action, value)` |
| `user.is_action_enabled(action)` | bool | `user.IsActionEnabled(action)` |
| `user.is_input_down(action)` | bool | `user.IsInputDown(action)` |
| `user.is_triggered(action)` | bool | `user.IsTriggered(action)` |
| `user.on(action, events, callable)` | ActionSubscription | `user.On(action, events, callback)` |
| `user.on_canceled(action, callable)` | ActionSubscription | `user.OnCanceled(action, callback)` |
| `user.on_completed(action, callable)` | ActionSubscription | `user.OnCompleted(action, callback)` |
| `user.on_ongoing(action, callable)` | ActionSubscription | `user.OnOngoing(action, callback)` |
| `user.on_started(action, callable)` | ActionSubscription | `user.OnStarted(action, callback)` |
| `user.on_triggered(action, callable)` | ActionSubscription | `user.OnTriggered(action, callback)` |
| `user.push_context(context)` | ContextHandle | `user.PushContext(context)` |
| `user.push_context_at(context, priority, options)` | ContextHandle | `user.PushContext(context, priority, options)` |
| `user.set_action_enabled(action, enabled)` | bool | `user.SetActionEnabled(action, enabled)` |
| `user.set_context_priority(context, priority)` | bool | `user.SetContextPriority(context, priority)` |
| `user.set_virtual_control(name, value)` | bool | `user.SetVirtualControl(name, value)` |
| `user.switch_context(from, to)` | ContextHandle | `user.SwitchContext(from, to)` |
| `user.switch_context_at(from, to, priority, options)` | ContextHandle | `user.SwitchContext(from, to, priority, options)` |
| `user.try_consume_buffered_trigger(action, within_seconds)` | bool | `user.TryConsumeBufferedTrigger(action, withinSeconds)` |
| `user.was_canceled(action)` | bool | `user.WasCanceled(action)` |
| `user.was_completed(action)` | bool | `user.WasCompleted(action)` |
| `user.was_pressed(action)` | bool | `user.WasPressed(action)` |
| `user.was_released(action)` | bool | `user.WasReleased(action)` |
| `user.was_started(action)` | bool | `user.WasStarted(action)` |
| `user.was_triggered(action)` | bool | `user.WasTriggered(action)` |
| `user.control_schemes.is_binding_active(context, binding)` | bool | `user.ControlSchemes.IsBindingActive(context, binding)` |
| `user.haptics.bind(action, events, effect, strength)` | ActionSubscription | `user.Haptics.Bind(action, events, effect, strength)` |
| `user.haptics.set_force_feedback(force)` | bool | `user.Haptics.SetForceFeedback(force)` |
| `user.haptics.set_force_feedback_on(device, force)` | bool | `user.Haptics.SetForceFeedback(device, force)` |
| `user.haptics.set_trigger_resistance(side, resistance)` | bool | `user.Haptics.SetTriggerResistance(side, resistance)` |
| `user.haptics.set_trigger_resistance_on(device, side, resistance)` | bool | `user.Haptics.SetTriggerResistance(device, side, resistance)` |
| `user.layouts.set_layout(layout)` | bool | `user.Layouts.Set(layout)` |
| `user.ownership.clear(action)` | bool | `user.Ownership.Clear(action)` |
| `user.ownership.select_binding(action, context, binding_id)` | bool | `user.Ownership.SelectBinding(action, context, bindingId)` |
| `user.ownership.select_injection(action)` | bool | `user.Ownership.SelectInjection(action)` |
| `user.prompts.bbcode(action, height)` | String | `user.Prompts.BBCode(action, height)` |
| `user.prompts.bbcode_for(action, kind, separator, height)` | String | `user.Prompts.BBCode(action, kind, separator, height)` |
| `user.prompts.icon(action)` | Texture2D | `user.Prompts.Icon(action)` |
| `user.prompts.icon_for(action, kind)` | Texture2D | `user.Prompts.Icon(action, kind)` |
| `user.prompts.set_joypad_style_override(joypad_style_override)` | bool | `user.Prompts.JoypadStyleOverride = …` |
| `user.prompts.text(action)` | String | `user.Prompts.Text(action)` |
| `user.prompts.text_for(action, kind, separator)` | String | `user.Prompts.Text(action, kind, separator)` |
| `user.rebinding.begin_capture(id, options, part)` | RebindCapture | `user.Rebinding.BeginCapture(id, options, part)` |
| `user.rebinding.register_context(context)` | bool | `user.Rebinding.RegisterContext(context)` |
| `user.rebinding.unregister_context(context)` | bool | `user.Rebinding.UnregisterContext(context)` |
| `user.settings.is_hold_to_toggle(action)` | bool | `user.Settings.IsHoldToToggle(action)` |
| `user.settings.set_hold_to_toggle(action, toggle)` | bool | `user.Settings.SetHoldToToggle(action, toggle)` |
| `user.view.set_basis_override(basis_override)` | bool | `user.View.BasisOverride = …` |
| `user.view.set_canvas_transform_override(canvas_transform_override)` | bool | `user.View.CanvasTransformOverride = …` |
| `user.view.set_fov_override(fov_override)` | bool | `user.View.FovOverride = …` |
| `user.view.set_screen_dpi_override(screen_dpi_override)` | bool | `user.View.ScreenDpiOverride = …` |
| `user.view.set_viewport_size_override(viewport_size_override)` | bool | `user.View.ViewportSizeOverride = …` |
| `control.set_safe_area_override(area)` | bool | `control.SafeAreaOverride = …` |
| `held.cancel_with_reason(reason)` | bool | `held.Cancel(reason)` |
| `held.set_value(value)` | bool | `held.SetValue(value)` |

```csharp
// Before
if (user.was_pressed(jump)) Jump();
user.push_context_at(menu, 10, default);

// Now
if (user.WasPressed(jump)) Jump();
user.PushContext(menu, 10);
```

### Collections scripts pass

The three generated methods whose parameter is a typed collection (an `Array` or a `Dictionary`) are GDScript's alone
too: `route.with_devices(devices)`, `route.without_devices(devices)` and
`host.set_device_pose(device_type, index, pose_name, pose)`. Godot's script glue hands such a method a C# wrapper of
the script's array or dictionary, which nothing else releases: the finalizer's release of that wrapper could free a
temporary array (`with_devices([pad])`) off the main thread, and with it the devices it holds. So each is private,
generated for scripts only, and releases that wrapper when it returns, on every path, as above. Names, parameters
and results are unchanged.

- Only the wrapper is released, never the collection. An array or dictionary the script keeps holds the same devices
  and values afterwards, and can be changed and passed again; a temporary one is freed when the call ends.
- The method reads the collection during the call and keeps nothing of it: the route keeps its own list of devices,
  and the pose is copied into the device's sample.

| GDScript | Returns | C# |
|---|---|---|
| `route.with_devices(devices)` | InputRoute | `route.WithDevices(params InputDeviceInfo[] devices)` |
| `route.without_devices(devices)` | InputRoute | `route.WithoutDevices(params InputDeviceInfo[] devices)` |
| `host.set_device_pose(device_type, index, pose_name, pose)` | bool | `host.SetDevicePose(deviceType, index, poseName, in InputPose pose)` |

## Dictionaries

Structured values and records reach GDScript as dictionaries with these keys (an enum is its name as a String where
the table says so, otherwise its int). `ScriptSchemaTests` checks every key and field against the C# value.

| Dictionary | Keys |
|---|---|
| every structured value (`get_pose`, `get_pose2d`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton`, `get_custom`, a value) | `present`, `valid`, `actuated`, `flags` (int), `timestamp` (seconds), and its own keys below |
| a value | `kind` (String), `value` (Vector4), `lanes` (four Vector4) |
| a pose (`get_pose`) | `position`, `rotation` (Quaternion), `linear_velocity`, `angular_velocity`, `tracking` (int flags), `state` (String), `transform` (Transform3D) |
| a 2D pose (`get_pose2d`) | `position`, `heading`, `velocity`, `angular_velocity`, `tracking` (int flags), `transform` (Transform2D) |
| a ray (`get_ray`) | `origin`, `direction`, `has_origin` |
| a touch (`get_touch`) | `finger`, `position`, `delta`, `velocity`, `velocity_valid`, `pressure`, `phase` (String) |
| a pen (`get_pen`) | `position`, `delta`, `pressure`, `tilt`, `eraser`, `in_contact`, `hovering`, `barrel_rotation` |
| a skeleton (`get_skeleton`) | `layout` (String), `root` (Transform3D), `joints` (each `name`, `position`, `rotation`, `radius`, `tracked`) |
| a custom value (`get_custom`) | `type` (String), `lanes`, `payload` |
| a sample (`get_sample`) | `value` (a value), `tracked`, `valid`, `timestamp` |
| an action's state (`get_state`) | `action`, `phase`, `previous_phase`, `end_reason` (Strings), `value` (a value), `is_input_down`, `input_edges`, `events` (int flags), `event_log` (each `event`, `time`, `end_reason`, `binding`, `device`, `device_id`), `press_count`, `release_count`, `started_count`, `triggered_count`, `completed_count`, `canceled_count`, `dropped_event_count`, `event_log_truncated`, `elapsed_seconds`, `triggered_seconds`, `last_triggered_time`, `activation_count`, `binding`, `context`, `device`, `device_id`, `is_tracked` |
| a trigger's progress (`get_trigger_progress`) | `trigger`, `binding`, `context`, `phase` (String), `elapsed`, `duration`, `remaining`, `fraction`, `count`, `target` |
| an event (`on` callbacks) | `user`, `action`, `event`, `phase`, `end_reason` (Strings), `value` (a value), `elapsed_seconds`, `triggered_seconds`, `timestamp`, `binding`, `device` |
| an explicit owner (`ownership.get_owner`) | `kind` (`"none"`, `"binding"`, `"injection"`), `context`, `binding_id` |
| a prompt (`prompts.list`, `list_for`) | `text`, `source_text`, `chord_text`, `icon_key`, `device_kind` (int), `style` (int), `binding`, `context` |
| a rebind slot (`rebinding.get_slots`, `get_slot`) | `id`, `display_name`, `category`, `action`, `default_source`, `current_source`, `is_overridden` |
| a rebind conflict (`find_conflicts`, a result's `conflicts`) | `context`, `binding`, `source`, `rebind_id` |
| a rebind result (`rebind`, `rebind_part`) | `id`, `applied`, `source`, `previous_source`, `conflicts`, `changed_slots`, `failure_reason` |
