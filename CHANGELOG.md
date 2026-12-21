# Changelog

All notable changes to Godot Enhanced Input are documented here. Versions follow
[Semantic Versioning](https://semver.org/); 0.x releases may change the API.

## [Unreleased]

### Changed (API)
- **Breaking (C#):** the other 48 generated snake_case methods that return a Godot `Array` or `Dictionary` are now GDScript's alone, like the four lists of users since Alpha 6: private, generated for scripts only, and each returned collection's C# wrapper is released on the main thread once Godot has it (at the next such call or at the end of the frame), and everything it was built from before it returns (#169). Before, the .NET finalizer released them, and its release of a device, route, action or context only C# holds could swap that object's GC handle on its own thread while the engine used it ("Handle is not initialized"). GDScript is unchanged: the same names, parameters, defaults, return types, dictionary keys and values. C# that called them no longer compiles; each has a C# member with the same answer ([migration table](docs/gdscript.md#collections-scripts-get)): `EnhancedInput.get_devices`, `InjectionHandle.get_value`, `InputFrame` and `InputUser` `read`, `get_state`, `get_sample`, `get_pose`, `get_pose2d`, `get_ray`, `get_touch`, `get_pen`, `get_skeleton`, `get_custom`, `InputFrameSnapshot.get_actions` and `get_state`, `InputRoute.get_devices`, `InputTester.get_captures`, `InputUser.get_all_states`, `get_contexts`, `get_owned_devices`, `get_usable_devices`, `get_trigger_progress` and `try_set_route`, `control_schemes.get_available`, `haptics.get_playing`, `layouts.get_available`, `get_bindings`, `resolve` and `resolve_action`, `ownership.get_owner`, `prompts.list` and `list_for`, and `rebinding.clear`, `find_conflicts`, `get_known_contexts`, `get_slot`, `get_slots`, `rebind` and `rebind_part`. The binding generator makes every such method private by rule (a script property returning a collection is `SB057`), each is an entry of the approved list, and its new `SB059` check rejects a builder of these collections that leaves a Variant or a nested collection to the finalizer. Not fixed: a call from another thread is still released by the finalizer ([limits](docs/gdscript.md#collections-scripts-get)).
- **Breaking (C#):** the other 114 generated snake_case methods that take a `Variant` argument (an action or context by name or object, a value, a reason, a callable, options) are now GDScript's alone too: private, generated for scripts only, and each releases the C# copies Godot's glue made of its `Variant` arguments when it returns, whether it ran, refused an argument or stopped on an error; the 31 collection methods that take one do the same (#169). Before, the .NET finalizer released those copies, and with them, on its own thread, the very action or context a script passed. Only the glue's copy is released: what the script passed, and what the method keeps from it (a pushed context, a subscription's callable), stays the game's. GDScript is unchanged: the same names, parameters, defaults and return types. C# that called them no longer compiles; each has a C# member that takes the action, context or value itself ([migration table](docs/gdscript.md#arguments-scripts-pass)): `EnhancedInput` `device_route`, `find_action`, `reset_all_input`, `set_device_control`; `InjectionHandle` `cancel_with_reason`, `update`; `InputFrame` `get_bool`, `get_float`, `get_int`, `get_option_id`, `get_phase`, `get_read_status`, `get_rotation`, `get_vector2`, `get_vector3`, `get_vector4`, `has_buffered_trigger`, `has_value`, `is_input_down`, `is_triggered`, `try_consume_buffered_trigger`, `was_canceled`, `was_completed`, `was_pressed`, `was_released`, `was_started`, `was_triggered`; `InputScope` `begin_injection`, `hold_virtual_control`, `on`, `on_canceled`, `on_completed`, `on_ongoing`, `on_started`, `on_triggered`, `push_context`, `push_context_at`; `InputTester` `set_control`; `InputUser` `add_to_virtual_control`, `begin_injection`, `cancel_virtual_control_with_reason`, `clear_input_with_reason`, `force_remove_context`, `force_switch_context`, `force_switch_context_at`, `force_unbind_all`, `get_bool`, `get_context_priority`, `get_float`, `get_int`, `get_option_id`, `get_phase`, `get_read_status`, `get_rotation`, `get_vector2`, `get_vector3`, `get_vector4`, `has_buffered_trigger`, `has_value`, `hold_virtual_control`, `inject`, `is_action_enabled`, `is_input_down`, `is_triggered`, `on`, `on_canceled`, `on_completed`, `on_ongoing`, `on_started`, `on_triggered`, `push_context`, `push_context_at`, `set_action_enabled`, `set_context_priority`, `set_virtual_control`, `switch_context`, `switch_context_at`, `try_consume_buffered_trigger`, `was_canceled`, `was_completed`, `was_pressed`, `was_released`, `was_started`, `was_triggered`; `control_schemes` `is_binding_active`; `haptics` `bind`, `set_force_feedback`, `set_force_feedback_on`, `set_trigger_resistance`, `set_trigger_resistance_on`; `layouts` `set_layout`; `ownership` `clear`, `select_binding`, `select_injection`; `prompts` `bbcode`, `bbcode_for`, `icon`, `icon_for`, `set_joypad_style_override`, `text`, `text_for`; `rebinding` `begin_capture`, `register_context`, `unregister_context`; `settings` `is_hold_to_toggle`, `set_hold_to_toggle`; `view` `set_basis_override`, `set_canvas_transform_override`, `set_fov_override`, `set_screen_dpi_override`, `set_viewport_size_override`; `TouchControl` `set_safe_area_override`; `VirtualControlHandle` `cancel_with_reason`, `set_value`. A scope's script methods now call its user's by name, as a script does. The binding generator makes every such method private by rule (a script property assigned a `Variant` is `SB057`), and each is an entry of the approved list. The three methods that take a typed collection are the next entry.
- **Breaking (C#):** the three generated snake_case methods that take a typed Godot collection, `InputRoute.with_devices(devices)` and `without_devices(devices)` (an `Array` of devices) and the host's `set_device_pose(device_type, index, pose_name, pose)` (a `Dictionary`), are GDScript's alone too: private, generated for scripts, and each disposes the C# wrapper Godot's glue makes for the script's collection when it returns, on every path, so the finalizer no longer frees a temporary array, and the devices it holds, off the main thread (#169). The collection and its elements stay the script's. GDScript calls them as before. C# that called them no longer compiles; use `WithDevices(params InputDeviceInfo[])`, `WithoutDevices(params InputDeviceInfo[])` and `SetDevicePose(deviceType, index, poseName, in InputPose)` ([migration](docs/gdscript.md#collections-scripts-pass)). The binding generator releases any script form's collection parameter this way, and its `SB060` check also refuses an adapter that disposes such a parameter itself.

### Fixed
- A backend that removes itself (or another backend) inside `HandleEvent` no longer makes `FeedEvent` throw `InvalidOperationException`, which skipped the other backends and kept the event from the users (#162). An event goes to the backend attachments current when it came: a backend removed meanwhile gets no more events, one added meanwhile, or removed and added again, starts with the next event, and the others and the users still get it. A backend that removes itself and returns true still takes the event; one that removes itself and then throws is logged, and its failure is not kept for a later attachment. While no backend is added or removed, events and ticks allocate nothing for this: the first event or tick after an add or remove allocates one new attachment snapshot.
- A backend that removes itself from `Poll` and then throws no longer leaves a fault record behind. The record kept the removed backend alive, one more for each such backend, and if the same backend was added again it hid the new attachment's first `Poll` failure from the log. The failure is now logged and kept for no attachment; the once-per-run logging of a backend that stays attached is unchanged.
- A backend added to the host during a tick (from another backend's `Poll` or a posted action), or removed and added again, is no longer polled in that same tick, and the actions posted to its new attachment no longer run before that tick is over. A tick polls the backend attachments current when it began, the same rule as for events: the new attachment is first polled next tick, with that tick's `delta`.
- A modifier or trigger list assigned to a binding (`binding.Triggers = list`) and then edited through the caller's own reference now takes effect at the next tick, like an edit through a list the getters handed out. Before, such an edit reached the binding's list but no user noticed it until something else made it compile again. Lists assigned to a context's `Bindings` or an action's `Modifiers` and `Triggers` were already watched this way.
- Every signal the add-on declares is now emitted through a generated emitter that releases the temporary native arguments it makes on the emitting thread, before it returns, even when a handler throws (#169). Before, a signal that passed a device, route, captured source, context, control scheme or action (`UnclaimedDeviceUsed`, `DeviceConnectionChanged`, `DeviceLost`, `DeviceRegained`, `RouteChanged`, `ContextAdded`, `ContextRemoved`, both `ControlSchemeChanged`, both `RebindCaptured`, `RebindCapture.Completed`, `SequenceEvent`, the user node's action signals, `CalibrationFinished` and others) left them to the .NET finalizer, which could swap the GC handle of an object only C# holds on its own thread while the engine thread handed it to handlers ("Handle is not initialized"). A `PredicateCondition` callable's scope is released the same way. Signal names, argument types, order and values are unchanged; the emitters are internal and not visible to scripts. The binding generator's `SB058` check rejects any add-on signal emitted another way.
- A user's or player's cached action signal argument (the one `Variant` of each action it reuses so its action signals don't allocate) is released when the user is closed or its host freed, on the thread that frees it, for live and dormant actions alike (#169). Before, the .NET finalizer released it later, and with it, on its own thread, the reference to an action the game keeps. The action itself stays the game's, and emitting during normal play is unchanged. A signal still emitted while the user is being freed (a handler that closed it) uses its own argument, released before it returns.
- In exported release games, a C# listener of `RebindCapture.Completed` could rarely receive `null` while a GDScript listener of the same emission received the captured source (seen about once in 2,000 captures, only under heavy garbage collection) (#169). The generated signal emitters now keep each object, collection and name argument reachable until the signal has been emitted and its temporary argument released, so a fresh copy that only the emitter holds can't be collected in between. Signals, argument types, order and ownership are unchanged, and nothing more is allocated.

## [1.0.0-alpha.6] — Alpha 5 API review

Alpha 6 is a pre-release. The API can still change before stabilization.

- Generated GDScript bindings reduce drift from C#. Strict surface checks and independent behavioral parity tests cover the supported members. Wrong-type GDScript values (#105) and the `TouchLayoutRoot` scripting gap (#163) remain open.
- The [controlled Step 7 comparison](https://github.com/CapsaicinBunny/GodotEnhancedInput/actions/runs/49725471835) measured about 6–9% additional multi-user workload cost on Ubuntu and Windows and 3–14% on macOS, with noisier macOS results and no corresponding allocation increase. The earlier 25–35% estimate was unconfirmed. Live-edit detection, consumption and recording-accounting costs are separate Beta 1 optimization work.
- Known defects deferred to Beta 1 include replay of injections outside any context (#156), a missed polled InputMap press on failover (#157), and buffered presses that can outlive their window by up to a frame (#159). In the editor, each C# rebuild from the Build button leaves about 300 nodes that are not freed, as it also did before the #172 fix (#174). Restarting the editor frees them. Where they come from is still being narrowed down.
- Updating the add-on from an earlier alpha while the editor is open, after a C# rebuild in that session, can leave the Enhanced Input dock broken (#176). Turn the plugin off and on once in Project Settings, or restart the editor. A fresh start is not affected.
- Godot 4.8 defects that Alpha 6 works around or reduces, and does not fix ([support policy](docs/support-policy.md#known-engine-defects)):
  - The C# script lifetime abort (`script.is_null()`, godotengine/godot#109711). From the first add-on object of a session, the add-on keeps the scripts of its own classes and of a game's subclasses of them loaded. A game's own C# classes stay exposed.
  - Godot can abort (`!rc_owner`) when the first add-on object of a session is made by a background resource load: 1 to 4 sessions in 100 on Linux in our runs, none seen on Windows. Make the first add-on object on the main thread before any background load. Setting **Project Settings › Enhanced Input › General › Config** makes the `EnhancedInput` autoload do so; in our runs that avoided it on Linux and Windows, which is an observed absence, not proof.
  - Loading a C# resource again soon after nothing held it can abort the game (`gchandle.is_released()`, godotengine/godot#83762). Alpha 5 hid this by accident through a leak that Alpha 6 fixes (#169), so a game that loads the same configuration again and again can now reach it. Repeated background loads that bypass the resource cache reach the same abort, more often with scripts kept loaded. Keep and reuse the configuration and contexts you load. This reduces the risk; it is not a guaranteed workaround.
- Rebuilding C# in the editor can still abort the editor or log engine errors, most of all with live Enhanced Input users in the editor (a `[Tool]` script's host, the dock's live profiler or replay) and after turning the add-on off and on in a running editor. Save first; closing the editor around a build reduces the risk. A host that survives a rebuild loses its users, and its join adapter stops joining; create them again ([docs](docs/support-policy.md#rebuilding-c-in-the-editor)). After a rebuild the previous inspector plugin can stay alive, inert, until .NET collects it.

One more alpha of breaking API changes before beta, from a review of the alpha 5 API: one way to do each thing,
conversions that follow an action's kind, explicit API tiers down to members, results that say what happened, and
backend threads that cannot outlive their attachment. Files saved by alpha 5 and earlier pre-releases are not
guaranteed to load: names those alphas saved are no longer read under their old names, and there is no migration for
retired alpha formats. The current saved formats are pinned by committed fixtures, and the guarantee that saved files
keep loading starts at 1.0.0-rc.1 ([support policy](docs/support-policy.md#files-saved-by-earlier-releases)).
Godot 4.8 (.NET edition) is still the minimum.

### Changed
- **Breaking (behaviour):** consumption takes only the input a binding is using, while it uses it. A consuming action's binding takes a key from lower-priority contexts while the key is pressed, a key with modifiers while every key of it is held, a key axis or composite part by part, a stick, pose or pen as a whole, a finger while it is down, and on any device only the device its reading uses. Before, a context hid every input its bindings named, pressed or not, so a Ctrl + S above hid S and Ctrl below. Input moving between contexts is handed over without a press or a release: the action below ends as `Blocked` and gets the input back as held all along ([docs](docs/concepts.md#handing-input-over)). Two trace expectations change with it and are not re-recorded in this change (see the alpha 6 recovery report).
- **Breaking (GDScript):** ten internal methods that GDScript could still call are gone, since Godot ignores C# access. Use the public API: `host.get_devices()` (or `Input.get_connected_joypads()`) for `get_connected_joypads`; `user.get_owned_devices()` and `user.get_usable_devices()` for the `control_schemes` and `haptics` device lists; `rebinding.get_current_capture()` (null when idle) with its `get_id()`, `get_part()` and `get_status()` for `is_capturing`, `get_capture_id`, `get_capture_part` and `get_last_capture_timed_out`; `user.get_usable_devices()` for `sensors.may_use_joypad`.
- **Breaking (GDScript):** scripts no longer reach the add-on's C# PascalCase methods and properties. Alpha 5 and earlier registered every public C# member of the add-on's Godot classes for scripts under its C# name, beside the snake_case API (`user.Close()`, `device.Index`, `action.GetDisplayName()`), so a script could run a C# overload other than the one it meant (Godot tells overloads apart only by their number of arguments) or write a property the host keeps track of (`device.Index = 7`). On those classes scripts now reach the snake_case methods, the signals, the exported properties and the engine callbacks; signals and exported properties keep their C# names (`ActionTriggered`, `action.DisplayName`). To migrate, call the snake_case form (`user.close()`, `device.get_index()`): [docs/bindings/gdscript.json](docs/bindings/gdscript.json) gives, for every script method, the C# member it stands for (`member`), and lists under `csharpOnly` the members that have no script form. Resources and the other classes outside the [GDScript API](docs/gdscript.md) (actions, mapping contexts, configs, bindings, modifiers, triggers, conditions, layouts) keep their exported properties but no longer expose methods to scripts: read the property, ask the user or host (`user.find_action(id_or_name)`), or call a small C# helper of your own. A script that still uses a PascalCase member fails with Godot's `Nonexistent function` or `Invalid access` error, at the latest when that line runs, so exercise the paths your scripts take after updating.
- **Breaking (C#):** the host's `get_users()`, `get_device_users(device)` and `get_reconnect_candidates(device)` and `InputJoinAdapter.get_users()` are GDScript's alone: private, generated for scripts, and the add-on releases each array they return on the main thread (#169). C# that called them no longer compiles; use `Users`, `GetDeviceUsers`, `GetReconnectCandidates` and the join adapter's `Users` ([docs](docs/gdscript.md#collections-scripts-get)).
- **Breaking:** one injection path. `InputUser.BeginInjection(action, value)` returns an `InjectionHandle` that holds the value until it is released; `StartInjecting` and `StopInjecting` are internal, and GDScript `start_injecting`/`stop_injecting` are gone (use `begin_injection` and the handle's `update` and `release`). `inject(action, value)` injects for one tick.
- **Breaking:** `ActionValue` has no implicit conversions (to `bool`, `float`, `Vector2`, `Vector3`, `Vector4`, `Quaternion`). `AsFloat`, `AsInt`, `AsVector2`, `AsVector3` and `AsVector4` follow the value's kind and throw `InvalidOperationException` for a kind that does not fit (a rotation read as a float, a 3D value read as a `Vector2`); `AsInt` reads only an `Integer` value or an `Enum` option index, as `Read<int>` does; `Raw` is the unchecked four components. `ActionValue.FromInt` clamps to ±2^24, the range an Integer action keeps exactly.
- **Breaking:** every API tier is an explicit list (`Runtime/ApiTier.Gameplay.cs` for Gameplay), and a public type no list names is Unsupported, with a test that fails until it is classified. Members can sit in a lower tier than their type (`[ApiTier]` on a member); each tier's baseline lists them. Editor helpers on gameplay types (`InputSource.WouldCycle`, `FindPartCycle`, `CompositeDepth`, `ActionBinding.NewId`, `BranchModifier.FindCycle`, the mapping context's layout helpers) are Tooling; the stage helpers on `ActionValue` are Extension. `InputSequence.Step`, `InputUserPrompts.HasOtherJoypad` (and GDScript `has_other_joypad`) and the debugger capture settings on `EnhancedInput` are internal. `ConditionGraph` is Tooling.
- **Breaking:** haptics commands take the device first in C#: `Play(device, effect, …)`, `Rumble(device, weak, strong, seconds)`, `SetLight(device, color)`, `SetTriggerResistance(device, side, resistance)`, `SetForceFeedback(device, force)`. `SetLight`, `SetTriggerResistance`, `SetForceFeedback` and `VibrateHandheld` return whether the command went to at least one device that reports the capability (they returned nothing, or true when the output merely existed), in GDScript too ([docs](docs/sources-and-devices.md#what-a-commands-result-means)). `InputScope.PlayHaptic` and `OutputTester.Play` follow the same order.
- **Breaking:** rebinding has one capture path. `InputUserRebinding.BeginCapture` returns the `RebindCapture` handle; `StartCapture` is internal and GDScript `start_capture` is gone. `CancelCapture` is `ForceCancelCapture` (GDScript `force_cancel_capture`): it ends whichever capture runs, where a handle's `Cancel` ends only its own. `InputUser.UnbindAll` is `ForceUnbindAll` (GDScript `force_unbind_all`).
- **Breaking:** `Rebind`, `RebindPart` and capture options default to the `Reject` conflict policy (it was `Allow`, which left two slots on one source without asking). Pass `Allow` to keep the old behaviour.
- **Breaking:** input modes are control schemes: `InputMode` is `InputControlScheme`, `InputUserModes` is `InputUserControlSchemes` (`user.ControlSchemes`, GDScript `user.control_schemes`), its `ModeChanged` signal is `ControlSchemeChanged`, `InputEndReason.ModeChanged` is `ControlSchemeChanged`, the configuration's `Modes` and `DefaultMode` are `ControlSchemes` and `DefaultControlScheme`, and `BranchModifier`'s `InputMode` branch is `ControlScheme`. Files saved by earlier alphas under the old names are not read under them (files saved by alphas and betas are not kept compatible; compatibility starts at 1.0.0-rc.1).
- **Breaking:** a user's settings have their own object, `user.Settings` (`InputUserSettings`, GDScript `user.settings`): `GetValue`, `GetFlag`, `SetValue`, `SetFlag`, `Remove`, `SetHoldToToggle`, `IsHoldToToggle`. They were `GetSetting`, `SetSetting`, `RemoveSetting` and the flag and toggle methods on the modes object.
- **Breaking:** `InputFrameCapture` is `InputFrameSnapshot`, and `InputUser.CaptureFrame()` is `CaptureTick()` (GDScript `capture_tick`), which says what it copies: the latest completed tick. `InputFrame` keeps its name.
- **Breaking:** backends hand readings over through their attachment. `InputBackend.Attachment` is the `BackendAttachment` for the current host (null while detached); a thread posts through the attachment it was given, and once the backend is removed that attachment refuses posts (`Post` returns false), so a late reading never reaches a later attachment. `Post` returns whether it was queued; `PostLatest(key, action)` keeps only the newest waiting reading per key; at most `MaxPendingPosts` (65,536 by default) wait, and refused posts are counted in `RefusedPosts`.
- **Breaking:** a member-by-member pass over the public surface hides what only the plugin, its editor or its tests used. Now internal: `EnhancedInput.ConnectedJoypads` (it handed out the host's own list) and `GetDeviceForChannel`; `EnhancedInputAction.ToInteger`, `DefaultOwnershipFor`, `GetOption`, `IndexOfOption`, `DefaultOptionIndex`; `ActionBinding.EnsureId`, `HasOwnId`, `CopyBinding`, `HasPromptTint`; the layout override helpers (`IsFor`, `IsEmpty`, `Overrides`, `InputBindingLayout.Chain`, `HasCycle`, `IsTooDeep`, `MaxDepth`, `Signature`, `Version`, `ForContext`, `ContextOverride`, `GetOverride`, `GetActionOverride`: read overrides with `FindOverride`/`FindActionOverride`, change them with the `Set…` methods); `EnhancedInputMappingContext.Version`; `InputMapBridge.ReleaseAll` (turning `InputMapBridge.Enabled` off releases what the bridge pressed; `Enabled` and `GetMirroredStrength` stay public); `EnhancedInputSettings.Register`/`ApplyTo`; `HapticEffect.Sample`; `FieldMaskModifier.ApplyTo`; `BranchModifier.Holds`, `CaseIndex`, `BlendWeight`, `Chains`, `UsesAction`; `ActionStatusCondition.Holds`, `TryParse`, `AppliesTo`, `StatusWords`; `CooldownTrigger.Remaining` (use `user.GetTriggerProgress`), `DirectionTrigger.InSector`, `CalibrationModifier.Map`, `ConditionTrigger.RequiredAction`; `InputDeviceInfo.GuessJoypadRole`; `DeviceProfile.Matches`, `Find`, `SerialOf`, `AdjustAxis`, `IsForUnits`; `ControllerDetection.ReadIds`, `TryParseGuid`, `ModelKey`, `FromIds` and the vendor ids; the unused `ControllerTypeSets` helpers; `InputSource.EffectiveJoyAxis`/`EffectiveJoyButton`; `InputPrompts.Snake`, `EventName`, `LayoutLabelsSupported`; the glyph path helpers on `InputGlyphs`; `ActionPrompt`'s constructor and init setters; `ActionValue.AsOptionIndex` (use `AsInt`); `ModifierMemory.Copy`; `InputSkeleton.ToJson`/`FromJson`; `MidiInputBackend.PitchBend`, `XRInputBackend.IndexOf`, `PromptIconSet.Escape`, `MotionNode.DirectionName`, `PressNode.WaitsForEvents`, `RuleCondition.MaxNesting`; `RuleScope.Allowed`'s setter; `InputUserSensors.MayUseJoypad`, `InputUserHaptics.OwnedCustomDevices`; and the device lists on `user.ControlSchemes` that repeated the user's own `GetOwnedDevices`/`GetUsableDevices`. GDScript loses the matching snake_case forms.
- **Breaking:** the source-reading internals are no longer an extension point: `ISourceReader`, `IChannelMask`, `StructuredReadMemory`, `InputSource.Read`, `ReadSample` and `CollectKeys` are internal (no context a custom stage gets ever handed one out). `SequenceRun`, `InputSequence.Stepped`, `SequenceStages`, `TriggerSet` and `TrackingStates` are internal; a game follows a sequence's steps with its Event steps (the user's `SequenceEvent` signal and `SequenceEventRaised`, with `Moment` and `Step`). `NodeRun` keeps `Elapsed`, `Timer` and `Armed` and gains `GetCustom<T>()`/`TryGetCustom<T>()` for a custom node's own state; its other fields are internal. `SequenceNode`'s graph properties `IsInstant`, `IsStep`, `Parts` and `ReadsUnsupportedValue` can no longer be overridden outside the plugin, and `InputStepNode` is for the built-in steps only; a custom step still declares `TakesValue` and `StepValueKind` to take modifier nodes wired into its value, which `Modify` runs.
- **Breaking:** one way to read a binding under a layout. `InputUserLayouts.Resolve(context, binding)` returns the binding as the user reads it (every field the layout sets, then the profile), and `ResolveAction(action)` an action's settings; `ResolvedBinding.LayoutSource` is the layout's source before a rebind (what a reset goes back to). They replace `ResolveBinding`, `ResolveEffectiveBinding`, `GetEffectiveTriggers`, `GetEffectivePromptGlyph`, `GetEffectiveRebindId`, `GetEffectiveGroups`, `GetEffectiveControllers`, `GetEffectiveActionSettings` and `InputUserRebinding.GetEffectiveSource`, where "effective" meant before the profile for some and after it for others. GDScript: `resolve(context, binding)` and `resolve_action(action)` return dictionaries with every field of the C# results (`is_rebound`, `layout_source`, `overridden`, `inherited`, `added_by`, `is_changed`; actions also `events`).
- **Breaking:** profiles have one call per job: `InputUserProfiles.Export(path)` is gone (`Save(path)` writes anywhere) and so is `ImportPreset` (`ApplyPreset` takes a preset's name or a path). GDScript: `export` and `import_preset` are gone.
- **Breaking:** the running rebind capture is one handle: `InputUserRebinding.CurrentCapture` (GDScript `get_current_capture()`) replaces `IsCapturing`, `CaptureId`, `CapturePart` and `LastCaptureTimedOut` (and `is_capturing`, `get_capture_id`, `get_capture_part`, `get_last_capture_timed_out`); a timeout is the handle's `Status`.
- **Breaking:** names and arguments that say what they do: `InputBackend.System` is `Host`; `HapticHandle.Loop` is `IsLooping`; `DirectionTrigger.Once` is `OneShot` and `ActionBinding.Hold(seconds, oneShot)` matches it; `InputSourcePath.TryParse` is `ParseOrNull`, since it returns the path or null; `HasBufferedTrigger`'s window parameter is `withinSeconds` (GDScript `within_seconds`); it and `TryConsumeBufferedTrigger` both require the window (`TryConsumeBufferedTrigger` no longer defaults it to 0).
- **Breaking:** `InputUserControlSchemes.IsBindingActive(context, binding)` (GDScript `is_binding_active`) takes the context first, like every other per-binding call.
- **Breaking:** in GDScript, `get_user()` on `EnhancedInputContextNode`, `InputUIAdapter` and `TouchControl` returns the user set in code (C# `User`, null when unset); `get_target_user()` returns the open user the node uses now (C# `TargetUser`: `User`, else its `UserNode`'s, or null).
- **Breaking:** controller names agree. `ControllerTypes` is `ControllerFamilies`, a set of `ControllerFamily` values whose flags have the same names (`DualShock3`/`DualShock4`/`DualSense`/`DualSenseEdge` are `PlayStation3`/`PlayStation4`/`PlayStation5`/`PlayStation5Edge`, `SteamInput` is `SteamVirtual`, `OtherPads` is `Generic`); `ControllerTypeSets` is `ControllerSets` (`Xbox`, `PlayStation`, `Nintendo`, `Steam`, `XR`: predefined sets for filters and prompts, not brands). `ControllerFamily` (one pad) and `ControllerFamilies` (a set) share member names but not numbers, so do not cast between them; the flag numbers saved resources store are unchanged. Flag values are unchanged, so saved filters load as they were.
- **Breaking:** the resource an action runs at its moments is `ActionEventEffect` (was `ActionEvent`), so it no longer shares a name with the `ActionEvents` flags and the `InputUser.ActionEvent` stream. Saved resources keep loading (the script keeps its uid).
- **Breaking:** `ActionValue.IsNonZero` is internal: it was the same as `IsActuated`.
- **Breaking:** GDScript `EnhancedInput.get_connected_joypads()` is gone, like C# `ConnectedJoypads` (Godot's `Input.get_connected_joypads()` gives the same list).
- **Breaking:** source paths have one unambiguous grammar ([source paths](docs/sources-and-devices.md#source-paths)), so `InputSourcePath.Parse(Format(source))` reads the same inputs for every valid source and `Format` writes one canonical spelling. Device indices go in brackets for pads, fingers and backend devices alike: `pad[2]:a`, `touch[1]:drag`, `@xr[1]:trigger` (`pad2:a` was ambiguous with a backend type ending in a digit, `@ps5:trigger`, and is no longer read). Backend device types keep their case (`@XR:x` is type "XR"; matching is exact at run time). Key axes keep their key match (`keycodes:a/d`, `keylabels:w/s/a/d`). Parentheses group composites (`(key:a | key:b) + key:c`), and `anyof(…)` / `withmodifiers(…)` write ones with fewer than two parts. Names a project chooses are quoted when they hold anything but letters, digits and `_ - . /` (`inputmap:"move left"`, with `\"` and `\\`). Keys and mouse buttons without a Godot name are written by number (`keylabel:0xe9`, `mouse:button12`). The backend-pose shorthand is `pose(@xr:aim/*)` / `ray(@xr:aim/*)`; `pose(@xr:aim)` is a one-part pose of that control. Old spellings are not read.
- **Breaking:** a layout's resolution cannot change what it resolves. `ResolvedBinding.Modifiers`, `Triggers` and `Groups` and `ResolvedAction.Modifiers`, `Triggers` and `Events` are `IReadOnlyList<T>` copies taken when `Resolve`/`ResolveAction` is called (on a layout or on `user.Layouts`); they were the authored Godot arrays (and `string[]`) themselves, so `resolved.Triggers.Clear()` emptied the binding's or the layout's own list. GDScript `layouts.resolve` and `resolve_action` hold arrays of their own. The elements are still the authored resources ([what a read hands out](docs/api-tiers.md#what-a-read-hands-out)).
- **Breaking:** a capture that ends without a press says how on the user's signal too: `InputUserRebinding.RebindCaptureCanceled(rebindId, reason)` (GDScript too) carries the `RebindCaptureStatus` it ended with (`Canceled`, `TimedOut` or `Replaced`), as the handle's `RebindCapture.Canceled(reason)` already did; no new enum, and the status values are unchanged ([how each way of ending maps](docs/rebinding.md)). The handle's `Status` is final before either signal, and its `Result` before `RebindCaptured` and `RebindCompleted`; a capture still waiting when its user closes now raises the handle's `Canceled`.
- Moved to the Tooling tier (still public, may change in a minor version): `EnhancedInput.DescribeState`, `StuckInputReleased`; `InputUser.Diagnostics`; `DeadzoneModifier.CurrentDeadzone`, `LearnedCenter`, `Reset`; `InputRecording.Ticks`, `ReplayInto`, and `RecordedInput`, `RecordedTick`, `RecordedInputKind`; `DeviceCatalog`, `DeviceModel`, `DeviceGroup`; layout validation and id tools (`Validate`, `IssuesOf`, `SeparateSharedIds`, `PinId`, `InheritsFrom`, `OverrideCount`); the glyph browser (`GetFamilies`, `GetFlairs`, `GetGlyphsIn`, `GlyphExists`); `RuleCondition.ActionNames`, `HasDynamicActionNames`; `InputSequence.CollectActions`, `CollectInputs`; `EnhancedInputAction.IntentionalIssues`. Moved to Extension: `EnhancedInput.NotifyJoypadConnection` and `SetDevice…`, and `ActionValue`'s raw constructors (`ActionValue.From` is the gameplay way to build one). `SourceKey` and `RawKind` are Gameplay (events hand them out).
- **Behaviour:** a project's own modifier, trigger, condition (a `PredicateCondition`'s predicate too) or sequence node that throws, or gives a value it may not (a component that is not finite from a finite value, a phase or node result outside its enum), no longer throws out of the player's tick and freezes every action of its user: the binding is refused for that evaluation, through the cut a binding that nests too deep gets. It gives nothing, its memories start over (custom state included), an action it carried ends canceled with `BindingChanged` unless another binding carries it, the input it consumed before the failure stays consumed while held (it consumes nothing new until it evaluates again), and once it evaluates again held input starts the action as held all along, with no new press. The other bindings, actions and users go on. A property that throws when bindings compile (`Role`, `ReadsOtherActions`, `SupportedFieldsFor`, `CollectActions` and the like) leaves that binding out until it compiles, and the validator reports it (`stage-threw`). Each such failure is logged once when it starts and once when it recovers ([docs](docs/modifiers.md#when-a-stage-of-your-own-fails)). `InputEndReason.BindingChanged` says so; no new enum value.
- **Behaviour:** a backend's `HandleEvent` that throws has not taken the event (the other backends and the users get it); a `DescribeDevice` that throws leaves the device not described; a haptics command to a backend or to a `HapticsOutput` that throws (rumble, trigger rumble, force feedback, adaptive trigger resistance, light, handheld vibration) counts as not sent, where it threw out of `Rumble`, `SetForceFeedback` and the others and out of every haptics refresh of the tick. A `DeviceSwitched` handler that throws is logged and no longer stops the input that switched the device. Backend and output failures are logged once per run too, per backend or output and operation ([docs](docs/backends.md#when-a-backend-call-fails)).
- **Behaviour:** the host ticks every user when one user's tick throws (a failure of the plugin's own code): once all have ticked, the first exception is thrown again as it was and any later one in the same tick is logged. A failed tick is not rolled back: what it changed stays, and an event it did not raise is not raised later.

### Added
- A [security policy](SECURITY.md): how to report a vulnerability, which inputs may come from an untrusted source, what the plugin guarantees for them and for outputs, and the tests that check it.
- GDScript `InputScope.play_haptic_on(device, effect, strength, loop)`, the form of C# `InputScope.PlayHaptic(device, effect, strength, loop)`.
- `GEI`, a GDScript class of named values for every enum the GDScript API takes or returns (`GEI.ConflictPolicy.SWAP`, `GEI.TriggerPhase.TRIGGERED`), written from the C# enums by a test so it cannot drift ([docs](docs/gdscript.md)).
- A [support and compatibility policy](docs/support-policy.md): Godot 4.8 (.NET) is the minimum for every 1.x release (the add-on is built against it; newer Godot versions are tested as they come), .NET 10 (`net10.0`, a .NET 10.0 SDK), the platforms CI tests on (checked by a test against the project and CI files); what saving promises and does not (no power-loss guarantee; Windows and macOS verification required before 1.0.0-rc.1); what later releases promise about saved files from 1.0.0-rc.1 on; and where the API stands (the freeze is intended at beta 1, beta 2 at the latest; it is not frozen yet). Mobile and web exports are not verified.
- Committed fixtures of every saved type and format as they are now (`GodotEnhancedInput.Tests/Compatibility/Fixtures/current-format`, locked by checksums) and a corpus of damaged JSON files, read on every test run; from 1.0.0-rc.1 each release adds a folder of what its own code saved.
- The release and weekly package checks also export the clean project as a Linux release game (Godot's .NET export templates, SHA-512 checked) and run the C# and GDScript smoke tests in the exported game, loading the newest captured fixtures. Each release run captures the fixtures of what it saves, by the release's own code, as an artifact to commit; from 1.0.0-rc.1 on, a release cannot be prepared until the earlier releases' fixtures are committed.

- Contract pages, each checked against the code by a test: [time and determinism](docs/timing.md) (the clocks, steps and ticks, what a frame publishes, and one test per guarantee), [ownership and live edits](docs/ownership.md), [workload limits](docs/limits.md) (every limit, what happens past it, and the workload sizes that are tested) and [rollback and networking](docs/rollback-integration.md) (using evaluated actions as commands). The [backend guide](docs/backends.md) says how a backend reports a failing device.

### Fixed
- Freeing the host now tears each backend down as `RemoveBackend` does (#153): its devices are disconnected (`DeviceConnectionChanged` with `false`), its attachment ends before `Detached` is called (the token is canceled and every later post through it is refused), what it posted and the host had not run is dropped, and `Host` is cleared. Before, freeing the host only called `Detached`, so a reader thread that stops on its token, joined in `Detached` as the backend guide shows, never stopped, and the free waited forever. A backend whose `Detached` throws is logged and the others are still torn down.
- Under the default `GuiPolicy.RespectGui`, an event a backend took (`HandleEvent` returned true) reached the users anyway when Godot offered it again unhandled by the GUI, so a key a backend claimed still pressed the users' actions (#154). It now reaches no user.
- A backend adding a device that is already connected raised `DeviceConnectionChanged` a second time although nothing connected (#155). It now raises nothing; a device that really reconnects is announced as before.
- While the editor's debugger streamed the live profiler, a custom payload whose `ToJson` threw made the host's `_Process` throw each time a message was due, and nothing more was sent until the payload recovered (#158). The frame that cannot be written is now refused and counted as dropped, the failure is logged once while it lasts and once when it works again, and the other frames are sent.
- Editor dock resource saves verify a backup before overwriting `.tres` or `.res` with Godot's saver, keeping resource paths, UIDs, formats and references (#120). The dock verifies the saved resource and reports failures. On failure it attempts to restore the old bytes or remove the incomplete new file. If restoration fails, the editor Output names the retained backup. Power-loss durability remains unverified and deferred.
- After a C# rebuild in the editor, the Enhanced Input dock threw errors and stopped working until the plugin was turned off and on again (#172, since alpha 4). The plugin now rebuilds its dock, inspector plugin and debugger tab after a rebuild, as turning it off and on does, so the dock's selection and open tab reset. In the editor, a `CalibrationWizard` keeps receiving joypad connections across rebuilds; games are unchanged.
- Undoing or redoing a dock edit after a C# rebuild changed the value in the editor but no longer saved the file, so what the editor showed and what the game loaded silently differed (since the #172 fix, which rebuilds the dock; dock edits made before a rebuild were affected). Undo and redo save again: the dock's undo steps call the plugin, which outlives a rebuild, and it passes them to the current dock. The undo history and its labels are unchanged.
- On Windows, a dock save to a file that another program holds open for reading only, or that is marked read-only, said the file could not be put back and left a `.gei-save-backup` beside it, though the file was never changed (#173). When the backup cannot be renamed back, the dock now reads the file again: if it holds its original bytes, the backup is removed and Output says the file was left unchanged; if it differs or cannot be read, the backup is kept and named as before. Every failed save now says that the resource as the editor holds it is not saved; the edit is not undone, and Godot's own temporary files are left alone. A check mismatch is described in words instead of only as `FileCorrupt`. Error codes are unchanged.
- A `CalibrationWizard` kept open in a `[Tool]` scene of your own lost its two deadzone sliders after a C# rebuild in the editor, until the scene was closed and opened again (#175). The sliders now connect to methods of the wizard, which Godot restores after a rebuild. Games are unchanged.
- Fixed the GDScript controls-menu sample's declarations so Godot 4.8 can parse it (#168).
- Removed the add-on's CS0649 warning in consumer builds while keeping the extension test switch thread-local and off by default (#170).
- User notifications release their temporary native signal arguments on the emitting thread (#169). This prevents the add-on's temporary references from triggering Godot's managed handle swap on the finalizer thread during typed C# callback delivery.
- Closing a user could disconnect its own bridge to its C# event handlers when Godot read the bridge's target back as null or as another wrapper of the same object, and the user's later disposal or finalization then logged "Attempt to disconnect a nonexistent connection". Closing now keeps the owner's own bridge, recognised by what it is, and still ends every other connection (#169).
- *Import InputMap* no longer merges or overwrites: two actions whose file names collide (`move left` and `move_left`, or `Jump` and `jump` on any system) each get their own file (`move_left.tres`, `move_left_2.tres`), an earlier import's file is reused only for the action of exactly the same name, and a file of another kind, or one that does not load, is left as it is. Every path is checked before anything is written; an action held by more than one file stops the import before it writes, and a save failing part way names the files it created ([docs](docs/godot-integration.md#godots-inputmap)). When Godot gives nothing back for an action file it still holds in its cache (a Godot 4.8 resource-lifetime defect), the import stops before writing, and says to save, restart the editor and import again.
- A recording measured each custom payload as it recorded it, so a payload whose `TypeId` or `ToJson` threw, or whose JSON could not be written, threw out of the tick and stopped live input for the recorded user and, through a shared backend, for others. The recording now stops there, as at its size budget: the tick being recorded is dropped whole, the ticks before it are kept, an error naming the payload's type is logged once, and input goes on. Saves refuse a payload whose JSON cannot be written with `Error.InvalidData`, naming its type, where they threw.
- A file read Godot could not finish (its buffer allocation failed, when memory ran out) was taken for the end of the file, so a profile could load cut short and a save's backup could keep a cut copy. Such a read now fails, as a file that cannot be opened does.
- A live profiler message to the editor's debugger held every frame due, up to 120, as one text, which reached millions of characters with large custom payloads or many actions. When memory was short, Godot's copy of such a message could fail and abort the game. Each message now holds at most `EnhancedInput.MaxMessageChars` (1 Mi characters), with frames sent whole in as many messages as they need; a frame too large on its own is dropped whole, counted and logged once until profiling starts again. The Debugger tab shows the frames dropped since profiling started and how many of them were too large ([limits](docs/limits.md)).
- After a C# rebuild in the editor, a host in the tree (a tool host, a host a scene named, the dock's own) was renamed `EnhancedInput`, set running and given default priorities, since Godot runs its C# constructor again. A host in the tree now keeps them. The plugin also releases its previous inspector plugin when it takes it down, where one stayed alive after every rebuild and, after a plugin toggle, held the disposed plugin, which the next reload failed to save (`ObjectDisposedException`).
- A profile or touch layout whose JSON key holds half of a UTF-16 surrogate pair (`"\ud800"`) threw `InvalidOperationException` out of `FromJson`, and so did a profile's name holding one (#141): every saved format now refuses such a file as text that is not JSON. A whole pair (an emoji) still reads.
- A game handler on `InputProfile.Changed` that threw, added before the profile was given to the user, kept the user from rebuilding its bindings: the new override was not used until something else rebuilt them. The runtimes that use a profile now hear of a change before every `Changed` handler (every user sharing the profile), and stop listening when the profile is replaced or the user closes. The handler's exception still reaches the call that changed the profile.
- An `InputProfiler.FrameRecorded` handler that threw escaped the user's tick (the host rethrew it every tick). It is logged once while it keeps failing and once when it works again; the frame and the following ones are recorded, and the tick and the other users go on. `AddFrame`, called by the game, still gets the exception.
- A custom payload whose `ToJson()` threw made saving a recording or a profiler trace throw too. The save is now refused (`Error.InvalidData`, with an error naming the payload's type) before anything is written, so a file already there is untouched, and it works once the payload writes itself. A payload whose `ToVariant()` throws refuses the script's `get_custom` call, on a user or a frame (an error, and null), instead of throwing into the script.
- A raw input observer (`IRawInputObserver`) that threw stopped the channel write it was told of: the device was not listed, so the input went unevaluated, and the throw reached `Feed` or the tick. It is logged once while it keeps failing and once when it works again, and the input is written, evaluated and recorded as without it.
- A buffered activation of a binding cut for its nesting depth ended `Completed` with `Released`; it ends canceled with `BindingChanged`, as a held one does.
- After a tick that a failure of the plugin ended part way, the next tick raised the events of the actions evaluated in the failed step twice (Started, Triggered); they are raised once. An action evaluated earlier in the failed step keeps its new phase without that step's events (a known limit).
- Sources that are not inputs are reported: a side on a key other than Shift, Ctrl, Alt or Meta (`ForKey(key, side)`; it was never pressed), Godot's sentinels (`Invalid`, `SdlMax`, `Max`) and other unnamed values in `ForJoyButton` and `ForJoyAxis`, negative indices and composites whose part count does not fit their mode read no input, and the validator reports them (`invalid-source`); the factories do not throw. Paths naming a sentinel (`pad:invalid` read as an axis) no longer parse, and a device or finger index below −1 is written as it is (`pad[-2]:a`), so it does not parse either instead of reading back as any device. The Inspector keeps showing a side left on a key without sides. Events from buttons and axes past the named ones become numbered sources (`pad:button40`). The input catalog and the editor's picker compare paths exactly, so names that differ only in case are told apart.
- Layouts: `user.Layouts.ResolveAction` (and GDScript `resolve_action`) right after switching or editing the layout answered with the settings the bindings were last compiled with, until the next tick; it now answers for the layout as it is, as `Resolve` does for a binding.
- Saving never destroys the last saved file: every save (profiles, recordings, touch layouts, profiler traces, input captures, diagnostics reports, the debugger tab's exports, the editor's generated classes) writes a new temporary file beside the target, checks every byte, and only then moves it over the old one. A save that fails part way (a full disk) returns `Error.FileCantWrite` instead of `Ok`, and leaves the old file and no temporary file behind; before, it reported success and left an empty or cut file. A blank path, a blank file name or a path holding a NUL character is `Error.InvalidParameter` for every save (touch layouts, recordings, captures and reports used to write a file named by the blank or cut name). Where a rename cannot replace a file, the old one is moved aside and put back on failure, never deleted first. Saves are not flushed to the disk device, so a power loss right after a save is not covered.
- Every saved JSON file the plugin reads back (profiles, recordings, touch layouts, profiler traces) is checked the same way first: JSON, an object of its kind with no repeated key, and a whole format number this version reads. Touch layouts and profiler traces used to read any format number (a layout saved by a later version, or `{}`, loaded as a layout); a recording without a format number is now refused instead of being taken as format 1.
- Saving a profile, recording, touch layout or profiler trace over a file this version cannot read (written by a later version, or damaged) keeps that file first, byte for byte, as `<file>.format<N>.bak` or `<file>.unreadable.bak` (`.2.bak` ... `.100.bak` for different content; the same content is kept once; backups are never written over or deleted). A backup that cannot be written refuses the save and leaves the file as it was; so does a file with 100 backups of other content. Before, such a file was overwritten.
- A profile that gives one override id twice still keeps the last entry, and now says so in a warning (it was silent).
- A profiler trace read back keeps the event arrival counts it was saved with; before, they were dropped, so a trace opened and saved again said no event had arrived.
- Loading never throws on a damaged file: a repeated JSON key, a null vector component, or a number too large for its type is reported, and the profile, recording, trace, touch layout or debugger message is refused or that entry skipped. Godot's JSON whole numbers written as floats are read. A recording or trace that holds NaN is refused by `Save` (`Error.InvalidData`) instead of throwing.
- Runtime: Switching control scheme while a binding is held ends the action as `ControlSchemeChanged`, not `Released`, and fires no release trigger. A key held while its binding was hidden (consumed, blocked, action disabled) is not a fresh press when the binding is shown again (pressed, threshold, direction, tap). A buffered press survives removing a context while another active context still binds the action. A one-shot keeps its triggered state to the frame end; fired again in that frame (a macro performed twice), it raises `Triggered` and counts a second activation. Injected input no longer names an idle binding as its source. Pulse with Skip keeps its interval after a long frame ending on a beat. Dwell and Distance treat a NaN or infinite sample as no position.
- Rebinding: `BeginCapture` for a part of a slot with no source returns null. A part rebind is judged by its part, and a swap trades only the parts involved. The `RebindCaptured` docs say the press may still be refused by the conflict policy.
- Haptics: the vibration and force-feedback strength settings follow the control scheme's and the configuration's defaults like every other setting.
- Rebind conflicts are judged by what one press fires, not by any shared channel: the default `Reject` policy no longer refuses Ctrl + S while another slot uses Ctrl alone (or Ctrl alone while Ctrl + S is bound). A chord's main input is its last part; two sources conflict when they are the same input (Ctrl + Shift and Shift + Ctrl too) or their main inputs overlap and the modifiers of one are among the other's (S and Ctrl + S, Ctrl + S and Ctrl + Shift + S conflict; Ctrl + S and Shift + S do not). `FindConflicts`, `Rebind`, `RebindPart`, captures and a swap's choice of part all use it.
- The binding validator's "input drives two actions" warning follows the same rule as rebind conflicts: Ctrl alone and Ctrl + S in one context no longer warn; S and Ctrl + S still do.
- Rebind capture with `AllowChords`: releasing one of several held modifiers before any other key binds every modifier held (Ctrl, Shift held, Shift released: "Ctrl + Shift"), not the released one alone while the others are still held; a mouse button pressed with modifiers held binds the chord ("Ctrl + click"), not the click alone.
- `EnhancedInputConfig.FindControlScheme`, `FindHapticEffect` and `FindTouchLayout` never match a blank name. `EnhancedInput.FindAction` follows the user's rules (id first, null with an error for a shared name). `InputRoute.WithDevices` with a new filter no longer keeps the single-player yield. `DeviceProfile` and prompt names don't throw on lists or control names set to null in code.
- GDScript: `user.inject` with plain numbers on a structured action is an error, as `begin_injection` is. Enum ints past 32 bits and unknown event flags (`haptics.bind`) are errors, not cut to their low bits. GEI names 14 more enums the script API returns or takes.
- Touch: a `TouchZone` drag keeps the name it began with when renamed. `TouchLayoutRoot`'s edit mode ignores the mouse Godot emulates from touch and skips hidden controls.
- Text: values, states, validator messages, step and condition descriptions and editor read-outs no longer depend on the machine's locale. Device layouts list paths in canonical form, so the device visualizer draws paddles. The code generator compiles for actions named like the types it calls. `InputUIAdapter` reads a 3D Navigate or Scroll action by its first two axes. `RecordingPlayback.Update` stops when a step stops playback, and ignores a NaN or infinite time.
- Docs and samples: control scheme wording, links to members that are now internal, ActionValue conversions, event and buffer descriptions, code samples that called internal members, and the controls menu sample's use of the internal `is_capturing()`.
- Public doc comments no longer link to the internal player type or cite the design proposal's section numbers, and say "user" for the user API's concept: 28 links now point at the user API that does the job (`InputUserSettings.GetValue`, `InputUserView.BasisOverride`, `InputUserLayouts.Set`…).
- The concepts page no longer says that pushing an active context again changes its priority: it shares the activation and keeps the priority (`SetContextPriority` changes it).
- Modifier memory: a stateful modifier (smoothing, spring-damper, integrate, differentiate, gyro calibration…) switched off and on again starts from a fresh memory instead of resuming its old history (an exponential smoothing read 0.82 for a centred stick on the first tick back); `InputModifier.Run` clears the memory of a disabled modifier. A `BranchModifier` chain chosen again after another chain ran starts afresh. A binding a layout disables while held is cut off as `LayoutChanged` (`BindingChanged` for a live layout edit), not released, and its modifiers start afresh when it is enabled again.
- Input buffering: a second press inside a `BufferTrigger`'s window is a new activation (`TriggerCount`/`ActivationCount` go up although the action stays triggered), so `TryConsumeBufferedTrigger` and `HasBufferedTrigger` see it once, live and through a loop's frame; before, a press after the first was consumed could never be taken.
- Cut-offs are not releases: removing a context while one of its bindings is held ends the action as `ContextRemoved` (not `Released`, no release trigger or release-fired charge) also when another active context still binds the action to other input. A held structured action (a contact, a pose…) whose owning binding leaves with the control scheme, is disabled by a layout or goes with its context ends as cut off with that reason (a contact gives its final sample as Canceled) instead of completing as released. Checked and already right: consumption, a disabled action, focus loss, clearing input, a pause, a device unplugged, a user closed.
- Non-finite input: a NaN or infinite value given from code is an error at every injection entry point (`Inject`, `BeginInjection`, `InjectionHandle.Update`, `SetVirtualControl`, `AddToVirtualControl`, `HoldVirtualControl`, `VirtualControlHandle.SetValue`, `InputScope.BeginInjection`): it is refused with an error and nothing is injected or recorded (no exception in C#: a handle comes back inactive, `Update` and `SetValue` return false; GDScript returns false or null). Before, an injected NaN made a triggered action reading zero, and an infinity a triggered action reading infinity. A device sample that is not finite (a joypad axis event, mouse, touch, pen, gesture or sensor reading, a backend control or pose part) is dropped where it comes in: a control keeps its last valid value and a movement adds nothing, so a broken sample never ends a held action or fires a release, tap, press, hold or release-velocity trigger; a NaN joypad axis event no longer throws from `Feed`.
- `IdleTrigger` with `OneShot` fires once per pause also when its binding is hidden and shown again within the pause (a menu consuming the input, the action disabled): hiding reset its memory, so it fired a second time without any input.
- Live edits take effect at the next tick without `RefreshBindings` ([docs](docs/ownership.md)): replacing a binding's action, source, modifiers or triggers, editing its lists in place, changing its groups or controllers, moving a source's keys or a composite's parts in place, and replacing or reordering a context's bindings through the list it handed out. Before, a replaced binding kept firing on its old key until a refresh (#124). `RefreshBindings` is still needed after editing a condition, a sequence, a trigger group's list or a curve in place.
- Waiting input stays bounded: a channel holds at most 256 waiting changes and a tick evaluates at most 128, and past either the oldest waiting input events are merged, whole and in order, keeping each channel's final state, releases and cut-offs, with a warning. Before, a flood piled up without limit and was replayed for hundreds of ticks (#125). A backend whose post was refused writes its controls' current state at the next poll, as its guide now says, so a refused release does not stay held (#126).
- Deep resource graphs no longer crash: trigger groups, branch modifiers and macros nested more than 64 deep give nothing, with a warning, and the binding validator reports them (`nesting-too-deep`). Before, a deep enough graph overflowed the stack (#127).
- Graphs that reach a stage many ways no longer stall a tick: one evaluation (a binding's stages, or an action's own) enters at most 16,384 trigger groups, macros and branch modifiers, and past that gives nothing, with a warning, like a graph nested too deep. A group holding the next group twice 40 levels deep, or macros nested 16 deep, took seconds to forever per tick (#128, #129). The budget bounds that cost; it does not remove it: a graph within the budget is still evaluated once per path, and nested macros still step about twice per level, so both issues stay open for Beta 1 performance work. The binding validator estimates the worst case of the same count from a graph's shape and reports such graphs (`nesting-too-many-paths`; it may report a graph players still run, never the reverse), and counts depth across groups, macros and branches together, as players do: a mix of 40 groups and 40 macros was cut but passed validation before.
- A structured binding (pose, ray, touch contact, pen, custom value, option) cut for its nesting depth or its entries gives nothing, as a numeric one does, instead of the value and phase the part of its graph that ran made; its triggers do not run after cut modifiers, what the cut evaluation changed in its memories is dropped, and an activation it owned ends as canceled (`BindingChanged`, a contact with its Canceled sample), never as a release. The same holds for an action's own stages. Input held through such a cut counts as held all along when the graph is mended (no press edge). A numeric binding cut the same way gives no input edge either (its modifiers' value used to count as input down), its memories start over, a held action ends canceled with `BindingChanged` instead of completed with `Released` unless another binding still gives it input, an action's own stages cut switch a hold-to-toggle off, and input held through the cut counts as held all along. Priming triggers for input given back held all along has a work budget of its own: a structured binding hidden and shown again used to walk a graph reached many ways in full there (a 40-level diamond took 81 s).
- A loss is one input event: a device disconnected, a window's input cleared (`ClearRawInput`, focus loss) or the touchscreen taken away cuts all its channels in the same step. Cut one channel at a time, a chord or a pose above could let go part way through, and the channels not cut yet started an action below for an instant (Started, then at once Canceled), or a finger was first taken by a contact above (`Blocked`) instead of ending for the loss's reason.
- A window given to another user is one loss too: its keys, touches and game action events are cut in the same step, so a chord of a key and a game action above no longer lets go of one part first.
- A user that stops polling the InputMap (it went to another user) ends what was polled as cut off, in one step: a held polled action ended Released (polling stopped before the tick saw it held), and under consumption a chord of polled actions let go of one part first.
- A touch or other structured input that goes down in the step a blocking context is removed is a press again (#133): structured actions counted any input actuated when shown again as held all along, so the press edge was lost. Input held through the menu still comes back held all along.
- The step just before a loss (a focus loss, `ClearRawInput`) no longer takes the loss's reason: an action that ends there for another cause, such as a menu above that took its key, ends for that cause (`Blocked`), and a tap or hold there is not started over (a tap held past its window started again, a triggered hold fell back to `Ongoing`) before the loss cuts it.
- A pad that disconnects (or goes to another user) still gives what it did earlier in the same tick: it left the device list before the tick, so its presses and releases before the disconnect were lost, and what it held ended in the step before the disconnect (released, or for the disconnect a step early) instead of canceled at it.
- Recordings number the cut-offs of one loss (the optional `seq` of a `cancel` entry, `RecordedInput.Sequence`), so a replayed device or window loss is one input event as it was live; before, the replay cut channel by channel and could start an action below a chord for an instant. Recordings without it replay as before.
- Saved files have size budgets: profiles and touch layouts 4 MiB, recordings and profiler traces 32 MiB. A bigger file is refused before it is read into memory, a bigger save is refused and leaves the file as it was, and a recording stops growing at its budget with whole ticks, with a warning (#121). Reading a recording or profiler trace still takes about 20 to 34 times its size in memory while it is read, so #121 stays open for Beta 1.

## [1.0.0-alpha.5] — Pre-beta API cleanup, audit fixes and new modifiers and triggers

Breaking changes made before the API freeze, from the pre-beta API review (Phase 7): context operations that end every
holder's activation are named `Force*`, haptics target an `InputDeviceInfo` and hand out `HapticHandle`s, the extension
memory contract is the custom state, modifiers have one `Apply` signature, and every public type has an API tier
([docs](docs/api-tiers.md)). Also from a pre-beta audit: GDScript parity for every GDScript-facing class, a round of bug
fixes, about 1,300 more tests (2,980 in all), new modifier and trigger features, a rebind capture handle, the
**Single Player** route preset, and sample games in [`samples/`](samples/README.md). Godot 4.8 (.NET edition) is still
the minimum.

### Changed
- **Breaking:** the context operations that end an activation for every holder say so in their names: `InputUser.RemoveContext` is now `ForceRemoveContext`, `ClearContexts` is `ClearAllContexts`, and `SwitchContext(context, context)` is `ForceSwitchContext`. `SwitchContext(handle, context)`, which replaces only that handle's hold, keeps its name. GDScript: `force_remove_context`, `clear_all_contexts`, `force_switch_context(from, to)`; `switch_context(handle, to)` now takes only a handle. Generated context wrappers: `Deactivate(user)` is now `ForceDeactivate(user)`.
- **Breaking:** haptics target devices one way. Every `InputUserHaptics` command has a form without a device (every device of the user's) and one that takes an `InputDeviceInfo`; the joypad-index parameters (and −1 for "every device"), `PlayOn(deviceId, …)` and `StopRumbleOn(deviceId)` are gone. `Stop(effect)` is now `StopEffect(effect)`; `Play`'s parameters are `(effect, strength, loop)`. GDScript: `play(effect, strength, loop)`, `rumble(weak, strong, seconds)`, `stop_rumble()`, `set_light(color)`, `set_trigger_resistance(side, resistance)` and `set_force_feedback(force)` reach every device, and their `_on(device, …)` forms one device (`play_on`, `rumble_on`, `stop_rumble_on`, `set_light_on`, `set_trigger_resistance_on`, `set_force_feedback_on`); `stop(handle)` stops one instance and `stop_effect(effect)` every instance of an effect. `OutputTester.Play(user, effect[, device])` takes an `InputDeviceInfo`.
- **Breaking:** `HapticHandle` is a Godot object (`RefCounted`), the same in C# and GDScript: `play`, `play_on`, `rumble` and `rumble_on` return it in GDScript too (they returned a bool), and `get_playing()` lists handles (it listed dictionaries). `HapticHandle.Device` is the `InputDeviceInfo` it plays on (null: every device of the user's); the joypad index and backend device id are no longer public. `Strength` is clamped to 0…1 when set.
- **Breaking:** the extension memory contract is the custom state. `TriggerMemory` and `ModifierMemory` keep their `GetCustom<T>()`, `TryGetCustom<T>()` and `Reset()`, and `TriggerMemory.LastPhase` is read-only; the scratch fields the built-in stages used (`Timer`, `Timer2`, `Count`, `Flag`, `WasActuated`, `PreviousValue`, `PreviousValue4`, `PreviousSample`, `HasPreviousSample`, `Custom` on triggers; `Previous`, `HasPrevious`, `Previous4`, `Samples`, `Samples4`, `SampleCount`, `SampleIndex`, `Custom` on modifiers) are internal. `StructuredReadMemory`'s fields are internal too (`Incoherence` stays readable).
- **Breaking:** one modifier extension signature: override `InputModifier.Apply(Vector4, in ModifierContext)`. The three-component `Apply(Vector3, …)` overload is gone; call `Run(Vector3, …)` to apply a modifier to a three-component value.
- **Breaking:** `RawInputState`, `ActionState` and `IssueRules` are internal: no public member used them.
- The public API snapshot is split by compatibility tier: `GodotEnhancedInput.Tests/Api/PublicApi.Gameplay.txt`, `.Extension.txt`, `.Tooling.txt` and `.Unsupported.txt` replace `PublicApi.txt`.
- **Breaking:** one result convention ([docs](docs/api-tiers.md#results-and-failures)). `InputUserProfiles.Load`, `LoadNamed`, `ImportPreset` and `ApplyPreset` return a `ProfileLoadStatus` (they returned a bool, with the reason only in `LastLoadStatus`); `Delete` returns Godot's `Error` like `Save` and `Export` (`FileNotFound` when there is none). GDScript `load`, `load_named`, `import_preset` and `apply_preset` return the status as an integer and `delete` the error code. `InputUserLayouts.Set(idOrName)` throws `ArgumentException` for a layout the configuration does not have; the new `TrySet(idOrName)` returns false instead, as `Set` did.
- **Breaking:** the buffered-trigger reads say what they read: `InputUser.WasTriggeredWithin(action, seconds)` is now `HasBufferedTrigger`, and `ConsumeTriggered(action, seconds)` is `TryConsumeBufferedTrigger` (the same on `InputFrame`). GDScript: `has_buffered_trigger`, `try_consume_buffered_trigger`. `WasTriggered` (this tick's Triggered event) is unchanged.
- **Breaking:** GDScript reads have one name per type: `get_axis` is gone (use `get_float`) and `get_vector` is gone (use `get_vector2`, like `get_vector3` and `get_vector4`), on users and on frames.
- **Breaking:** a profile's overrides are handed out as copies: `InputProfile.TryGetOverride`, `RebindSlot.CurrentSource` (for an overridden slot) and `InputUserRebinding.GetEffectiveSource` (for an override) return a copy, so a source can no longer be changed in place behind the profile's back (without `Changed` or a rebuild). Store a change with `SetOverride` or a rebind.
- `InputUserLayouts.ResolveBinding` (GDScript `resolve_binding`) is documented as what it is: the binding as the layout authors it, before the user's profile. `InputUserRebinding.GetEffectiveSource` copies only a profile's override; a source the game authored (the binding's, a layout's) is handed out as it is, as everywhere else.
- `InputProfile.SetSetting` refuses a NaN or infinite value (`ArgumentOutOfRangeException`; GDScript `set_setting` returns false), which could not be saved. `Save` returns `Error.InvalidParameter` for an empty path or one without a file name.
- `InputCapture` records the mouse wheel with the runtime's signs (down is +Y), so a capture matches what bindings read.
- `SetOverride` and `Apply` store a deep copy, so a composite's parts are no longer shared with the caller.
- GDScript validation is uniform: no snake_case method lets a C# exception escape into GDScript (a test calls every one from GDScript with nulls, wrong types and dead objects and fails on any escaped exception). A wrong type, an unknown name, an undefined enum value or an unknown dictionary key reports an error naming the method and returns the neutral value. Option dictionaries (`rebinding.start_capture`, haptics trigger resistance and force feedback, `push_context_at` options) no longer coerce a wrong type to 0 or ignore unknown keys; `start_capture` takes every capture setting. A priority that is not a whole number is an error.
- `InputTester`'s GDScript methods return whether they worked (they returned nothing and could throw into GDScript).
- The feature objects' GDScript validation and error reports go through one shared helper.
- **Breaking:** context options left out differ from options given. The `options` parameter of `InputUser.PushContext`, `SwitchContext` and `ForceSwitchContext`, `InputScope.PushContext` and the generated context wrappers' `Push`, `Activate` and `Push<Context>` is a `ContextOptions?` defaulting to null. Null asks for nothing; options given, even `new ContextOptions()`, ask for exactly those, so a push that asks for `IgnoreHeldSourcesUntilReleased = false` of an activation that ignores held sources now reports `ContextConflict.Options` (it reported nothing). GDScript: `null` options ask for nothing and a Dictionary (`{}` included) asks for exactly its options.
- **Behavior change:** `AntiDeadzoneModifier` works on all four components, as `DeadzoneModifier` does: on a 4D value W is lifted too (axially on its own, radially as part of the 4D length). It left W unchanged. A quaternion's W still passes through.
- Haptic durations are finite: `Rumble(weak, strong, seconds)` with a NaN or infinite `seconds`, and playing or binding an effect whose `Duration`, `Attack`, `Release` or `Gap` is NaN or infinite, throw `ArgumentOutOfRangeException` (GDScript: an error, and null). A NaN length played until stopped, and −∞ seconds was taken as 0 (until stopped); playing until stopped is asked for with `Loop` (or a duration of 0).
- A disconnect ends haptics on the device for good: an effect playing on every device of the user's leaves a pad or backend device that disconnected out from then on, so it no longer resumes there when the device reconnects (under any index). Effects aimed at the device ended already, and still do.
- **Breaking:** `InputUserNode.Route` defaults to the new **Single Player** preset: the game window's keyboard, mouse and touch plus every pad that no other route claims or selects (`Devices`, Any Joypad by default). Its pads yield to every other route's filter, Unclaimed Joypads included, and conflict with none, so a player node next to it still gets its pads. Before, the default was **Main Window**, which has no pads, so the getting-started gamepad bindings did nothing. A node saved with the old default stored no route, so it now loads as **Single Player**: set **Main Window** on it to keep the old behavior. The other values keep their numbers in saved scenes.

### Added
- Sample games in [`samples/`](samples/README.md), written against the public API the way a project would use it, each with headless tests that play it through real engine frames: a platformer in C# and in GDScript, couch co-op with press-to-join and one menu per player, a GDScript controls screen with a rebinding session, a touch kart with virtual controls and haptics, and a brawler with a custom trigger and modifier and a recorded replay.
- `SensitivityModifier.SettingX` and `SettingY`: separate horizontal and vertical sensitivity settings, times the main `Setting`.
- `QuantizeModifier.StickyDegrees` (directions) and `AxisMargin` (dominant axis): the last direction or axis is kept until the stick is clearly past the border, so a stick held near a diagonal no longer flickers between two.
- `PulseTrigger.MinIntervalSeconds` and `SpeedUpSeconds`: repeats that speed up the longer the input is held.
- `GyroSpaceModifier`: gyro aiming in the pad's own (Local), the player's (Player) or the world's (World) space, reading the device's gravity from another action.
- `IdleTrigger`: triggered after no input for `IdleSeconds` (away from keyboard, attract mode, recentring).
- `ShakeTrigger`: triggered by `Swings` back-and-forth swings within `WindowSeconds` (a shaken pad, a waggled stick).
- `ReleaseVelocityTrigger.ReleaseGraceSeconds` and `GyroCalibrationModifier.RestSeconds` (see Fixed).
- `ContextHandle.Conflict` (GDScript `get_conflict()`), a `ContextConflict` flags value: what a push asked for and did not get because it joined an activation already in place (an explicit priority other than the activation's, or other options). Before, a second push at another priority was silently given the first one's.
- `HapticHandle` has a disposal contract like the other handles: `Dispose()` (and `using`) stops the playback and disposes the wrapper, after which every member throws `ObjectDisposedException`. Dropping the handle lets the effect play on; a scope that keeps it, the user's close and a disconnect of its device stop it ([docs](docs/sources-and-devices.md#haptics-and-lights)).
- `HapticHandle.Stop()` and its GDScript methods (`stop()`, `is_playing()`, `get_strength()`, `set_strength()`, `get_effect()`, `get_device()`, `is_looping()`, `get_time()`): two systems playing the same effect manage their own instances in either language.
- `InputScope.PlayHaptic(effect[, device], strength, loop)` (GDScript `play_haptic`): the scope stops the effect when it ends, so a looping effect cannot outlive the node that started it.
- API compatibility tiers ([docs](docs/api-tiers.md)): every public type is Gameplay, Extension, Tooling or Unsupported, and `ApiTiers.Of(type)` says which. Gameplay and Extension are the v1 compatibility contract; tooling (the editor, validation, diagnostics, code generation) may change in a minor version; the demo carries no promise.
- `InputFrame.Capture()` (GDScript `frame.capture()`): an immutable copy of a loop's latest publication, as the frame reads it, where `CaptureFrame()` copies the latest tick. `InputFrameCapture.IsPublication`, `Loop` and `Epoch` (GDScript `is_publication()`, `get_loop()`, `get_epoch()`) say which it is.
- `InputUserRebinding.BeginCapture(id, options, part)` (GDScript `begin_capture`) returns a `RebindCapture`, a handle owned by the code that began the capture: its `Status` (waiting, captured, canceled, timed out, replaced by another capture), the captured `Source` and the rebind's `Result`, `Elapsed` and `Remaining` for a countdown, `Cancel()` (which never cancels another capture), and its own `Completed` and `Canceled(reason)` signals. `StartCapture` and the user's capture signals are unchanged.
- `InputRoute.WithDevices(DeviceFilter)` (GDScript `with_filter(name)`): a route plus the devices a filter selects, such as a window route that also takes any pad.
- `InputUser.SetContextPriority(context, priority)` (GDScript `set_context_priority`): changes an active context's shared priority, for every holder.
- GDScript parity: every public C# member of the GDScript-facing classes (the host, users, frames, handles, routes, devices, the feature objects, the nodes and touch controls, `InputTester`) has its snake_case form or is listed as C# only with its reason, and a test keeps it so. New forms include the host's `publish_frames(loop)` (named in the docs but missing), `get_user(id)`, `get_joypad_device`, `get_custom_device`, `get_connected_joypads`, `describe_state`, `reset_all_input`, `verify_connected_devices`, `notify_joypad_connection`, `set_device_control` and `set_device_pose`; a device's identity, feature and capability getters; `feed_at_stage`, `get_read_status`, `switch_context_at`, `clear_input_with_reason` and `cancel_virtual_control_with_reason` on a user; `keep` on a scope; `get_events` and `get_value` on handles; `list_for`, `text_for`, `icon_for` and `bbcode_for` on prompts; `refresh` on the context node, UI adapter and debug overlay; the safe area and editing forms of touch controls. See [GDScript](docs/gdscript.md). One gap is known: `TouchLayoutRoot`'s `Apply`, `Capture`, `Controls` and `HandleEditEvent` have no script form yet, so a GDScript game cannot apply or capture an edited touch layout (#163, a Beta 1 API decision).
- `InputUserLayouts.ResolveEffectiveBinding` (GDScript `resolve_effective_binding`): the binding fully resolved as the user reads it, the layout and then the profile, with `ResolvedBinding.IsRebound` (GDScript key `rebound`); a rebound binding has the override as its source (a copy) and no prompt glyph.

### Fixed
- `StickAnalyzer` and `CalibrationSession` put a reading that lies exactly on a sector boundary (a stick straight left or straight down) in the same direction sector on every platform. The single-precision angle of a reading straight left rounds differently on macOS, which put it in sector 3 there and 4 elsewhere.
- `TickMode.Auto` times triggers by the game's frame time (the process delta, so `Engine.TimeScale`, `--fixed-fps` and Movie Maker apply) rather than the wall clock: holds, taps and pulses ran on real time in stepped and fixed-fps runs. A tick is capped at one second of game time.
- A captured rebind is recorded by the open `InputRebindSession` before `RebindCaptured` and `BindingsChanged` are raised, and `RebindCaptured` comes after the slot is rebound (still before `RebindCompleted`): handlers saw `UndoCount` one step short and the old binding.
- The periodic device check no longer unplugs a pad that only the game reported (`NotifyJoypadConnection`, from a test or a backend): it disconnects only pads Godot itself had reported. A direct `VerifyConnectedDevices()` call still drops every pad Godot does not list.
- Prompts, controller detection and sensor fusion no longer ask Godot about a pad that only the game reported (`NotifyJoypadConnection`): Godot raised an engine error for each read, such as a HUD's prompt text with that pad in use. Such a pad has no driver facts (vendor, product, serial, raw name).
- `GyroCalibrationModifier` no longer takes a reading made while the device moves as its bias: the first bias waits until the reading holds steady for `RestSeconds` (0.25 s; 0 keeps the old first-reading behavior), and the reading passes through uncorrected until then. A bias taken mid-motion (each time a context hid the binding, or the device was lost) never recovered and turned the view on its own.
- A sample that is not a number (NaN, an infinity) no longer stays in a modifier's memory for good: smoothing (Exponential, HighPass, RateLimit, Adaptive), `IntegrateModifier`, the adaptive `DeadzoneModifier`, `HysteresisModifier`, `LatchModifier` and `GyroCalibrationModifier` take it as zero; `DifferentiateModifier` skips it.
- `DistanceTrigger` (not one-shot) stays triggered through frames without motion shorter than `ResetSeconds`. At a frame rate above the mouse's report rate it flickered between Triggered and Idle every other frame during one drag.
- `SensitivityModifier` on a quaternion action scales the rotation's angle (a 0.5 sensitivity halves a turn), as `ScaleModifier` does; it scaled the quaternion's components, which gave a different angle.
- `SmoothingModifier` shows `Rate` in the Inspector in every mode a rotation follows it (Average, Median and Adaptive too).
- **Behavior change:** `AccelerationModifier` (Speed) treats a held value (a stick, a trigger) as a rate: its speed is the value's length, so the gain no longer changes with the frame rate (a stick at 0.5 gained 1.3× at 60 fps and 2.2× at 240 fps with `Acceleration` 0.01). Movement values (mouse motion, drags) are still measured per second.
- **Behavior change:** `ReleaseVelocityTrigger` measuring Motion counts a release only once the motion has stopped for longer than `ReleaseGraceSeconds` (0.05 s), and looks for the speed in the window before it stopped; a single frame without motion (common above the input's report rate) canceled or fired it mid-drag. The first frame's motion now counts too.
- `EnhancedInputContextNode` left at its defaults (the context's priority, held sources not ignored) asks for neither, so joining an activation already in place no longer reports a priority or options conflict.
- Releasing one side of Shift, Ctrl, Alt or Meta no longer releases the either-side key while the other side is held.
- A NaN or infinite tick delta no longer leaves the input time NaN for good.
- `ClearAllContexts` no longer throws when a `ContextRemoved` handler removes other contexts.
- A profile whose `format` is written as `1.0` (GDScript's JSON) loads.
- Rebind capture: chords skip excluded keys and the filter; `LastCaptureTimedOut` is set before `RebindCaptureCanceled` fires; `StartCapture` refuses a part below −1; a NaN timeout no longer ends the capture at once.
- `StartInjecting` called during a tick is seen by the next tick even when stopped before it, like injection handles.
- A lost XR or backend device no longer switches a user away from a joypad with the same index.
- Structured pass-through events report their mapping context.
- Touch: the fingers-down count is cut off with the rest of touch input; a system-canceled touch cancels its pressure and velocity instead of releasing them; a touch control put into edit mode while pressed releases what it held.
- Source paths: a half axis inside a chord (`pad:left_x+ + pad:a`) keeps its half; an oversized device index is a `FormatException`. Touch contact settings and `AllowMixedDevices` survive profile JSON.
- Validator: a binding is no longer reported as a duplicate of itself, and unset keys of key axes no longer count as one shared input.
- `TimeCondition` measuring Triggered no longer holds while the action is only Ongoing; `AllOfCondition` and `AnyOfCondition` with null `Conditions` no longer throw.
- `ScaleModifier.ByDeltaTime` scales by the tick's delta, not the time since the last evaluation; `ClampModifier` and `IntegrateModifier` with a Min above Max no longer throw; `ViewRelativeModifier` (yaw only) keeps the heading looking straight up.
- A Sequence trigger given another sequence starts a new run instead of reusing the old one's progress.
- Prompts: icon keys honour raw joypad indices; a `PromptIconSet.Fallback` cycle no longer overflows the stack.
- `TouchLayout.FromJson` skips malformed rects and clamps scale and opacity instead of throwing. The eye tracker describes `head/rotation`. MIDI drum pressure controls keep their "Pressure" name.
- `BindingEditing.MacroType` finds a macro inside a trigger group; `ActionsIn(null)` returns an empty list.
- Editor dock: project device profiles are found again; a null mapping no longer breaks the Mappings tree; Delete removes the mapping shown as selected; "+ Mapping" with no action selected no longer reuses another context's selection.
- Stale and misplaced documentation comments.
- GDScript getters that should answer null when unset answered 0 or a zero value: `get_context_priority`, the view overrides, `resolve_fov`, `get_joypad_style_override`.
- A user made by `InputUser.new()` threw from its feature properties and device lists; they now answer null and empty.
- `EnhancedInput.PublishFrames` published the process loop for an undefined `InputLoop`; it now throws `ArgumentOutOfRangeException`. `InputTester.SetAxis` rejects an undefined axis.
- `TouchControl.GetSafeArea()` out of the tree raised an engine error; it returns an empty area.
- `InputUserLayouts` on a closed user returned an empty binding instead of the base binding; `InputRebindSession` methods called during a profile restore threw into GDScript.
- `SmoothingModifier` in HighPass mode on a rotation (a quaternion action, a pose's rotation) gave the low-pass follow; it gives the turn from the slow drift to the input, identity at first and once the input is held still.
- `SkeletonLayout.Create` refuses a joint without a name, a joint name used twice (`ArgumentException`) and a parent that is not another joint's index or −1 (`ArgumentOutOfRangeException`).
- Validator: a new rule, `setting-out-of-range` (*Setting out of range*), reports a Deadzone whose Upper is not above Lower, an Average or Median Smoothing with fewer than one sample, a Tap trigger asking for fewer than one tap, a Quantize with fewer than two directions or a step that is not above zero, a Remap whose InputMin and InputMax are the same on an axis it maps, a Pulse trigger whose interval is not above zero, and a SetVariable effect (a macro marker or an action event) with a NaN or infinite value; at run time such an effect reports that it set nothing.
- `ActionValue.Equals` (and `ContentEquals`, `==`) is reflexive for a value with a NaN number, as its hash code already was.
- C# `Rebinding.Rebind`, `RebindPart`, `FindConflicts` and `StartCapture` throw `ArgumentOutOfRangeException` for an undefined `RebindConflictPolicy`, `ConflictScope` or `KeyMatch` (they acted on it as some other choice, or none).
- `EnhancedInput.Tick` (and the host's process and physics callbacks) no longer throws `ObjectDisposedException` when a backend's poll, or a device connection handler, frees the host.
- `InputUserProfiles.ImportPreset(null or "")` answered `Missing` while `ApplyPreset` and GDScript's `import_preset("")` answered `InvalidName`: a blank preset path is `InvalidName` everywhere.
- Haptics: a NaN strength (`Play`, `HapticHandle.Strength`, `set_strength`) or rumble strength is silence instead of NaN sent to the motors; a backend device's `Rumble` is clamped to 0…1 as a pad's is; `Haptics.Playing` is a copy, so stopping handles while walking it no longer throws; an `InputScope` no longer keeps every haptic handle it played until it ends (finished ones are dropped).
- `InputFrame.Capture()` lists the actions of its own publication, in its order, not the runtime's actions at the time of the call: an action added, a context removed or an action retired since the loop last published no longer changes the capture (before, the list and its order followed the live runtime while the values came from the publication). Each loop's frame records its publication's actions, only when the runtime's set of states changed, so publishing still allocates nothing in steady state. The frame reads an action its publication did not hold (one made, and even retired, since) as having no state, as the capture leaves it out.
- `InputFrameCapture.get_state` (GDScript) looks a string up with the user's rules over the captured actions: an exact id first (it took the first action whose id or name matched), then a former id (not recognized before), then a name, which is an error when two captured actions share it. `InputUser.FindAction` now also prefers an exact id over another action's former id, whichever of the active contexts or the configuration lists it first.
- A profile's override no longer escapes as the stored object: the conflicts of `FindConflicts` and of a `RebindResult`, and the `Source` of the prompts `Prompts.List` gives (and their GDScript dictionaries), carry a copy, so changing one (or a composite's part) no longer changes the profile behind its back. Reads that hand nothing out (prompt text, icons, BBCode, the tick) still copy nothing.
- A blank name or path is refused the same way everywhere: `ImportPreset` and `ApplyPreset` (and GDScript `import_preset`, `apply_preset`) answer `ProfileLoadStatus.InvalidName` for one of only white space too, as named profiles do; `InputUserProfiles.Load` and `InputProfile.Load` answer `InvalidName` for an empty or white-space path (they answered `Missing`; null still loads the default path, as GDScript's `""` does), as `Save` and `Export` answer `Error.InvalidParameter` for one, now also of only white space.

## [1.0.0-alpha.4] — V1.0 features: trigger progress, backends, rebinding sessions, testing and menus

Completes the V1.0 feature milestone except performance work (#59, planned for beta.1): trigger progress and the
missed-pulse policy (#44), the backend contract (#48), rebinding sessions for settings screens (#46), `InputTester`
and frame captures (#47), `InputUIAdapter` for menus driven by one user (#45), and `InputUserPrompts.Changed`, one
signal to refresh prompts from (#41). The tests now use FluentAssertions 7.2.2. Godot 4.8 (.NET edition) is still the
minimum.

### Added
- `InputTester`, deterministic input for tests of gameplay code: a host of its own ticked by hand in fixed steps and a user that gets only what the test gives it. Keys, mouse buttons and motion, pad buttons and axes (`Press`, `Release`, `Tap`, `SetAxis`, `MoveMouse`, `Feed`), virtual devices (`AddDevice`, `SetControl`, `RemoveDevice`), `Tick` and `TickFor`, on a clock of its own, so event timestamps and recordings are the same on every run; each tick publishes the `Process` and `Physics` views, and nothing reaches Godot's InputMap; usable from GDScript (`InputTester.new()`). [#47](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/47)
- Frame captures: `user.CaptureFrame()` (GDScript `capture_frame()`) returns an immutable `InputFrameCapture` of the whole frame as of the latest completed tick, taken between ticks (tick, input time, delta, an `ActionSnapshot` per action), for rollback checks, desync reports and tests; `InputTester.CaptureEveryTick` keeps one per tick. Opt-in: the ordinary reads still allocate nothing. [#47](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/47)
- Trigger progress: `InputUser.GetTriggerProgress(action)` (GDScript `get_trigger_progress(action)`) lists how far each of the action's triggers has come as of the latest tick, one read-only `TriggerProgress` per enabled trigger with a timer or a count, triggers inside groups included, each binding's and then the action's own: a hold's time held, a tap's press or the pause before the next tap and the taps made, a pulse's wait for the next pulse and the pulses fired, a dwell, a buffer window and a cooldown (`Elapsed`, `Duration`, `Remaining`, `Fraction`, `Count`, `Target`, `Phase`, `Binding`, `Context`). An overload fills a list of the caller's, for a UI that reads it every frame. A trigger of your own shows progress by overriding `InputTrigger.TryGetProgress`. Before, `CooldownTrigger.Remaining` was the only such query. [#44](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/44)
- `PulseTrigger.MissedPulses`: what happens to pulses missed in a long frame. **CatchUp** (the default, as before) fires them one per evaluation until on time again; **Skip** fires one and drops the rest, keeping the beat. [#44](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/44)
- The backend contract, [writing a backend](docs/backends.md): lifecycle, threads, time, units and ranges, device ids and namespaces, capabilities and discovery, output, recording and teardown. Three additions close gaps it found: `InputBackend.Post(action)` hands work from a backend's own thread to the main thread, where it runs just before the backend's next `Poll` (writing from another thread raced with the tick), only while the backend is attached, so nothing posted during one attachment runs during the next, with `PendingPosts` for the backlog; `SetControl(type, index, control, value, timestampUsec)` places a change within the tick at the moment the hardware reported it (a press and a release read in one poll kept no time between them); and `AddDevice(type, index, name, guid, features)` and `SetDeviceFeatures(type, index, features)` say what a backend device has, reported by `InputDeviceInfo.HardwareFeatures`, `CanVibrate`, `HasLight` and `HasMotionSensors` (a backend device always reported none). [#48](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/48)
- Rebinding sessions for settings screens: `user.Rebinding.BeginSession(closeWith)` (GDScript `begin_session(close_with)`) opens an `InputRebindSession` around the user's rebinds. Changes made through the usual rebinding API while it is open apply at once, so slots, conflicts and prompts preview them, and each is a step `Undo()` takes back: a conflict swap with its rebind, a capture as one step. `Commit()` keeps them; `Cancel()`, the node given leaving the tree, or disposing it puts back the rebinds the user had when it began. `HasChanges`, `UndoCount`, `GetChangedSlots()` and `Ended(committed)` drive the screen. One open session per user (`user.Rebinding.Session`) and per profile, for users who share one; it ends keeping its changes the moment the user closes or another profile replaces the user's. Ending it cancels a capture still waiting for a key. The immediate operations are unchanged. [#46](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/46)
- `InputUIAdapter`, an optional node that lets one user's actions drive one menu: `Navigate` moves focus within its root (Godot's focus neighbors and layout), `Submit` presses the focused control as a click does (button groups included), `Cancel` raises `Canceled`, `Scroll` scrolls the nearest `ScrollContainer` once a frame. Focus skips hidden controls and disabled buttons, is remembered while the menu is closed (`RememberFocus`), and its settings can change while it listens. Only its user's actions count, so split-screen menus never move each other's focus; with `GrabGuiFocus` off it keeps a focus of its own and moves a `Highlight`, for two users' menus in one viewport. Its `Context` is held while the menu is open: one that blocks lower priorities keeps gameplay quiet (`InputUIAdapter.CreateContext` makes one, with navigation repeat). Godot's InputMap and `ui_*` actions are untouched. [#45](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/45)
- `InputUserPrompts.Changed` (GDScript `user.prompts.Changed`): one signal to refresh prompts from. It is raised at the end of a tick in which anything a prompt is read from changed, at most once per tick: the active contexts (pushing or releasing one), their bindings (a rebind or reset, a profile, a layout, a mode, an edit to an active context, `RefreshBindings`), the device in use, `JoypadStyleOverride`, `IconSet`, loading a configuration, the pads and window the user's route gives it, and a device connecting or disconnecting. Edits to a chord are seen too, without rebuilding bindings: a `ConditionTrigger` or `TriggerGroup` turned on or off, its condition, mode or role, a group's trigger list replaced, or the action a condition requires. Handlers run like action callbacks (a `Close` from one finishes when the tick returns; a change one makes is signaled in the next tick). `InputUserPrompts.Version` (GDScript `get_version()`) counts how often it was raised, for a UI that polls, and `InputUserPrompts.Refresh()` (GDScript `refresh()`) raises it for what it cannot see: Godot's InputMap edited, the OS keyboard layout switched, icons or device profiles edited in place. Before, a UI had to connect `InputDeviceChanged`, `BindingsChanged`, `LayoutChanged`, `ModeChanged` and `ContextsChanged`, and still missed style, icon and hotplug changes; the prompts guide named only the first two. [#41](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/41)

## [1.0.0-alpha.3] — v1.0 API stabilization and Godot 4.8

Built against Godot 4.8 stable: `Godot.NET.Sdk` 4.8.0 (was 4.8.0-rc.2), and the tests run on the 2dog 4.8.0.233 engine
packages. Godot 4.8 (.NET edition) is still the minimum.

### Added
- Input buffering through a loop's frame: `InputFrame.WasTriggeredWithin` and `ConsumeTriggered` (GDScript `was_triggered_within`, `consume_triggered`) answer as of the frame's publication, measuring the window from its input time. Consumption is shared with the user and the other loop's frame, and a frame uses only an activation it has published, so `user.Physics.ConsumeTriggered(jump, 0.15)` never takes a press its step has not shown. [#34](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/34)
- `InputUser.GetOwnedDevices()` and `GetUsableDevices()` (GDScript `get_owned_devices`, `get_usable_devices`), the same lists as on `Modes`, where the user's devices are easier to find. [#40](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/40)
- Profiles: `user.Profiles.IsIdPersistent` says whether the profile id was given (and so lasts from run to run); saving under an id made from the user's slot warns once. `LastLoadStatus` (`ProfileLoadStatus`: `Loaded`, `Missing`, `Unreadable`, `NotAProfile`, `UnsupportedFormat`, `InvalidName`) and `LastLoadWarnings` say how the last load went and what it skipped. [#40](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/40)
- The dock's Graph tab and Mappings list name a `TriggerGroup` by its mode and its triggers ("All of Hold, Direction"), nested groups in brackets, disabled triggers marked "(off)", and each trigger in a group that is not explicit marked with its role ("All of Hold, Condition (required), Cooldown (blocks)"), since **All** and **Any** combine only the explicit ones. [#43](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/43)
- Injection and virtual-control handles: `BeginInjection(action, value)` returns an `InjectionHandle` and `HoldVirtualControl(name, value)` a `VirtualControlHandle`, each with `Update`/`SetValue`, `Release` and `Cancel(reason)` (GDScript `begin_injection` and `hold_virtual_control` on users and scopes). Each handle is its own contributor, so systems feeding one action or one control name no longer end each other's input: the strongest value wins (for a structured kind, the actuated sample updated most recently), and the action or control ends only when the contributors gave input and give none any more; canceling a handle that gave nothing changes nothing. After a handle's cancel, input injected before the next tick starts a new activation after the canceled one ends. A handle begun, changed or ended during a tick counts from the next tick. GDScript handles also have `cancel_with_reason`; C# scopes have `BeginInjection` and `HoldVirtualControl`. `StartInjecting`/`StopInjecting` and `SetVirtualControl` keep working and count as one more contributor; a cut-off ends the input canceled only when what is left gives none, and recordings keep cut-offs and what handles hold apart from their presses (new `RecordedInputKind.InjectCut` and `InjectHold`), so a replay sees the same events; `StopInjecting` stops only its own; `CancelVirtualControl`, `ClearInput` and closing the user end every handle. Scopes release the handles they keep. [#37](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/37)
- GDScript `inject` and `start_injecting` take a pose, 2D pose, ray, touch contact or pen sample as a Dictionary with the keys its getter returns, so a value read can be injected back; missing keys are neutral, `"present": false` is the absent value and `"timestamp"` sets the sample's time. Skeletons and custom payloads stay C#-only. `get_ray` also returns `"has_origin"` and `get_touch` `"velocity_valid"`, so those round-trip too. A field of the wrong type or an impossible value (a negative or non-finite timestamp, unknown tracking flags, a phase that is not a name or a defined number) is an error naming the field. [#38](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/38)
- `TryRead(action, out value, out ReadStatus status)` on users and frames: why a read has no usable value (`NoState`, `Absent`, `Invalid`, `Incompatible`, `NotSupported`), without allocating on any path (a type that does not fit builds no exception); generated classes have the same overload on their `TryRead…` readers. The user guide has a table of the cases. [#39](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/39)
- Generated classes: `Read…(frame)` and `TryRead…(user | frame, out value)` per action, `Push`/`Activate` with `ContextOptions`, and `For(user)`, a small value whose members are matched through the user's own configuration by stable id (never by name) each time they are read (so a modded or reloaded configuration is followed), with readers (frames of that user only, and `TryRead…(frame, out value)`) and context holds for that user; an action its configuration lacks reads idle with a warning once, and holding a context it lacks throws. [#33](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/33)
- `OnTriggered`, `OnStarted`, `OnCompleted` and `OnCanceled` overloads taking `Action<ActionEventArgs>`, and `OnOngoing`, on `InputUser` and `InputScope` (GDScript `on_ongoing`). [#35](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/35)
- GDScript: `get_float` and `get_vector2` on users and frames, the same reads as `get_axis` and `get_vector`, named like `get_vector3` and `get_vector4`. [#38](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/38)
- `InputTrigger.Enabled`: a disabled trigger is left out of its set, as if it were not there (a disabled implicit trigger no longer holds its action back; a binding or action whose triggers are all disabled works exactly as one with none; a macro Trigger step with only disabled triggers is never done, and the validator reports it; the validator does not check what a disabled trigger holds, except a disabled group that holds itself, still reported as `trigger-group-cycle`). Its memory is cleared while disabled. [#43](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/43)
- `TriggerGroup`: a set of triggers inside a set. Its triggers combine as a binding's do (blockers block, implicit triggers are required), except that with `Mode` **All** every explicit trigger must fire, so two can be required together (held long enough *and* pointing up) instead of firing on either; **Any** needs one. It counts in its own set as `GroupRole`. Groups nest, each trigger in them keeps its own memory (also one resource in two slots), a group with nothing enabled fires on a non-zero value (a blocker group then never blocks), a group met again inside itself is idle there (with a warning once), and an action with a group is evaluated at every step, so a group can be edited while in use. New validator rules `trigger-group-cycle` and `empty-trigger-group`. [#43](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/43)
- Haptics by device: `Play`, `Rumble`, `StopRumble`, `SetLight`, `SetTriggerResistance` and `SetForceFeedback` take the `InputDeviceInfo` the routing API gives, in the place the joypad index takes; `StopRumble`, `SetLight`, `SetTriggerResistance` and `SetForceFeedback` return whether the request was accepted for the device (not that the hardware applied it). A pad is addressed under its current index (it can come back under another one); a disconnected device, one the user may not use, or another host's, is skipped rather than sent to whatever now has its old index. GDScript's `device` arguments take an `InputDeviceInfo` or a joypad index. [#40](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/40)
- Writing modifiers: `ModifierMemory.GetCustom<T>()` keeps a modifier's own state as a typed object (created on first use, dropped when the memory resets) and `TryGetCustom<T>(out state)` reads it without creating it; `TriggerMemory` has the same two methods for a trigger's own state. `ModifierMemory.Copy` clones a custom state that implements `ICloneable` (as deeply as its `Clone` does; any other state is shared with the copy). `SwizzleModifier` has a **Custom** order that picks all four components, W included, from `Components` (in the three-component `Apply`, W reads as zero and is dropped). The documentation says which Apply to override (the four-component one), what `Run` is for, when a memory resets and which built-in modifiers change W. [#42](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/42)

### Changed
- Docs: `RemoveContext`, `ClearContexts` and `UnbindAll` (and their GDScript forms) say they are forceful (every holder, whoever made it) and point to releasing your own handle or scope; the user guide leads with a node-owned `InputScope` and has a Lifetimes section (scopes, `InputUserNode` as the node-owned user, `Close` versus disposing a wrapper, identity by `InputUserId`, dropped handles). No owned-user lease type is added: `InputUserNode` already closes its user when it leaves the tree. [#36](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/36)
- Built-in touch controls hold their virtual controls through handles: two controls sharing a `ControlName` each hold it (a jump button released while another is still pressed no longer releases the press), and a control hidden or cut off cancels only its own hold. A press keeps the control name it began with: renaming a control while it is pressed no longer leaves the old name held. A game's own `SetVirtualControl` on a name a touch control is holding is one more contributor rather than an override (setting it to zero does not reset a stick a finger is on; use `CancelVirtualControl` to cut it off). [#37](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/37)
- A project's own triggers, modifiers and conditions that do not override `ReadsOtherActions` themselves now count as reading other actions, also when they subclass a built-in type that overrides it. Their action is evaluated at every step of a tick and sees other actions' changes in order, as it was before 1.0.0-alpha.2. Override `ReadsOtherActions` to return false for one that reads only its own value. The plugin's own types are told apart by an internal marker on each, not by assembly or namespace, so a project's type in any namespace is the project's. [#31](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/31)
- Named profiles: `Profiles.LoadNamed` and `Profiles.Delete` refuse the names `SaveAs` refuses (blank, or with a folder separator or colon), so a profile name cannot reach outside the user's profile folder (another user's profile, say); a refused load reports `ProfileLoadStatus.InvalidName`. `SaveAs` now accepts names with dots ("my.backup"), which `List` already gave and `LoadNamed` and `Delete` read. The profile id itself is the game's to choose and is not checked. `SaveAs` renames the current profile only when the save succeeds. Loading and saving by path are unchanged. [#40](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/40)
- GDScript haptics: the `device` argument of `play`, `rumble`, `stop_rumble`, `set_light`, `set_trigger_resistance` and `set_force_feedback` is now a Variant (a joypad index as before, or an `InputDeviceInfo`). A float is no longer converted to an index, and `null` (a failed lookup) is an error instead of every device: pass -1 for every device of the user's. With a device, the result says whether the request was accepted for it. [#40](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/40)
- Modifier value kinds: a modifier now runs only on the kinds it supports, numeric ones included (before, only an Integer action skipped an unsupported modifier; on other numeric kinds it ran anyway), and the validator reports an unsupported modifier on a numeric action too (*Modifier cannot apply*), so the runtime, the validator and the editor agree. `SupportsValueKind` and `Supports` follow `SupportedFieldsFor` exactly: a numeric kind needs `Primary` in it, a structured kind a field the kind has (`Primary` in the set stands for the kind's first field). Modifiers inside a `BranchModifier` are checked too, against the kind the branch hands them (the action's, or on a structured action the field's). A disabled modifier, or any inside a disabled branch, is not reported. `FieldMaskModifier` takes the whole structured value, so its own `Field` is not checked. No built-in modifier changes behaviour: the only one unsupported on numeric kinds, `FieldMaskModifier`, did nothing there. A project's own modifier whose `SupportedFieldsFor` returns `Primary` for a pose, ray, contact, pen or skeleton now runs on that kind's first field (it used to be skipped and reported). Built-in modifiers no longer claim a velocity on pen samples, which have none. The modifiers guide has the compatibility rules. [#32](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/32)

### Fixed
- Saving in the editor no longer writes empty lists: an action's empty `Modifiers` and `Triggers` (written into every saved action since 1.0.0-alpha.2) and a source's empty `Parts` are left out of the file, as they were before; lists with something in them are saved as always, and files load as before. [#56](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/56)
- The editor no longer reports `InputSource.cs` still in use when it closes: a source makes its `Parts` list when it is first read (a composite's), not for every source, so no empty list holds the script until the garbage collector runs. [#56](https://github.com/CapsaicinBunny/GodotEnhancedInput/issues/56)

## [1.0.0-alpha.2] — Phase 4 runtime and documentation

- Optimized input routing, action evaluation, and frame publication while preserving the Phase 3 public API. [PR #29](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/29)
- Updated the architecture, API reference, and C# and GDScript examples for the shipped runtime. [PR #49](https://github.com/CapsaicinBunny/GodotEnhancedInput/pull/49)

## [1.0.0-alpha.1] — Phase 3 and the user-based input API

### Added
- `InputUser` (phase 3, first step): `EnhancedInput.CreateUser(InputRoute.Manual(), options)`, `Users`, `GetUser(id)`,
  `UserCreated`/`UserClosed`; a user has an `InputUserId` (world, slot, generation), a name, a route, `Feed` and
  `Close()`. Closing goes Open → Closing → Closed: input not yet evaluated is dropped, held input ends canceled
  (`Cleared`), then `Closed` is raised (a user closed from its own callback evaluates nothing after that step); a
  closed handle stays readable and rejects changes. A user does not mirror to Godot's InputMap. GDScript: `create_user`, `get_users`, `manual_route` and the
  user's snake_case members. A public API snapshot and GDScript parity tests guard the cutover.
- Routes (phase 3, second step): `InputRoute.ForWindow(window)`, `ForDevices(devices)`, `ForDevices(DeviceFilter)`
  (`AnyJoypad`, `UnclaimedJoypads`, `AnyXR`, `AnyBackendDevice`), `WithDevices`, `WithoutDevices`, `Replace` and
  `Shared()`; `InputUser.SetRoute`/`TrySetRoute` and `RouteChanged`; `EnhancedInput.TransferDevice` and
  `GetDeviceUsers`. Claims are exclusive unless every route claiming the same window or device is shared; a
  conflict throws `InputRouteConflictException` and changes nothing; explicit claims take precedence over filters;
  a user that loses a window or a device has its held input there cut off (`DeviceReassigned`, `DeviceDisconnected`),
  never released. GDScript: `window_route`, `device_route`, `get_device_users`, `transfer_device`, `get_devices`,
  `get_device`, the route's and the device's snake_case members, `set_route` and `try_set_route`.
- Routes, second part: `DeviceLost`, `DeviceRegained`, `HasDevices` and `DevicesAvailableChanged` on users;
  `EnhancedInput.UnclaimedDeviceUsed` (the joining event reaches no user; a handler may feed it once);
  `InputRoute.WithPointerRegion` (split screen: a press stays with the user it started with) and `WithInputMap`
  (main host only, one route at a time); a returning pad without a serial goes back to the user who lost one of
  its model first. A route change from a callback commits when the step ends and drops the old owner's queued,
  unevaluated input on what it lost; a disconnect is always cut. A disposed `InputUser` handle throws on every
  member. `InputRoute.Devices` is a read-only collection. Two `UnclaimedJoypads` routes conflict unless both are
  shared. GDScript: `has_devices`, `with_pointer_region`, `with_input_map`, `get_pointer_region`,
  `polls_input_map`, and `get_filter` on a conflict.
- Reads, contexts, subscriptions, input and frames on users (phase 3, third step): the query vocabulary
  (`IsTriggered`, `IsInputDown`, `WasPressed` … `WasCanceled`, `WasTriggeredWithin`, `ConsumeTriggered`, `GetPhase`),
  `Read`, `Read<T>` and `TryRead<T>` with strict conversions, `GetState`/`GetAllStates` as immutable `ActionSnapshot`s
  with counts and the ordered event log; `PushContext` (counted holds), `SwitchContext` (by handle or by context, one
  change), `RemoveContext`, `ClearContexts`, `Contexts`, `ContextsChanged`, `LoadConfiguration` (startup contexts held by
  the configuration), `FindAction`/`FindContext` (an id first, an ambiguous name is an error), `CreateScope`; `On`,
  `OnTriggered` … `OnCanceled`, `UnbindAll`, `ActionEvent`, the action signals and `SequenceEvent` on the user;
  `Inject`, `StartInjecting`, `StopInjecting`, virtual controls, `ClearInput`, `SetActionEnabled`; `Process` and
  `Physics` frames. GDScript: the user's snake_case forms of all of these, `process` and `physics`, and the frame's,
  hold's, scope's and subscription's.
- Feature objects on users (phase 3, fourth step, first part): `user.Layouts`, `Prompts`, `Modes`, `View` and
  `Sensors`, each a handle under the user's lifecycle (a closed user's feature reads idle and rejects changes, a
  disposed one throws, its signals end when the user closes), with a GDScript form for every member
  (`user.layouts.set_layout("alt")`, `user.prompts.text("jump")`…).
- Feature objects, second part: `user.Rebinding` (slots, conflicts, rebinding, capture), `user.Profiles` (save, load,
  named profiles, presets) and `user.Ownership` (`SelectBinding` by a `BindingAddress`, `SelectInjection`, `Clear`,
  `Get` returning an `ExplicitOwner`, also on `ActionSnapshot`), with their GDScript forms. A user's explicit owner
  is matched by its address: the same binding resource in two contexts owns only in the one selected.
  `user.Modes.SetSetting`, `SetFlag` and `RemoveSetting` write the user's settings (GDScript: `set_setting`…).
- `user.Haptics` (effects, rumble, lights, trigger resistance, force feedback), sent only to the devices the user's
  route gives it: a pad that goes to another user stops at once, and closing the user stops its outputs. A user's
  `Modes` and `Sensors` now see its pads too.
- `user.Recording` (record, replay, `InputRecording.ReplayInto(user)`; GDScript through files) and `user.Diagnostics`
  (state text, profiler, hardware monitor, modifier memory, counters, `ReadRaw`), completing the feature objects.
- Adapters (phase 3, fourth step, 4d): `EnhancedInput.IsMainHost` (only a main host becomes `Instance`, takes the
  project settings and polls the InputMap); `InputUserNode`, a node that creates a user on entering the tree and closes
  it on leaving (route kind, `Shared`, configuration, contexts, profile id; forwards the action signals), with
  `OwnHost` for tools and editor plugins (it ticks and feeds a host of its own); `InputJoinAdapter`, joining as a game
  policy: a press on an unclaimed joypad creates a user for it, up to `MaxUsers`, consumed or fed once
  (`ConsumeJoinPress`), raising `UserJoined`.
- `EnhancedInputContextNode`, the touch controls and `InputDebugOverlay` act on a user: `UserNode` (a path to an
  `InputUserNode`) or `User` in code, never a default. Their `PlayerIndex`, `Player`, `TargetPlayer` and the overlay's
  `System` are removed (the overlay's host is `Host`). A touch press stays with the user it started on; retargeted
  mid-press, the old user's control is cut off.
- From the review of 2026-12-07: adapters keep a user by host and id, so a disposed handle neither leaves an
  `InputUserNode`'s user open nor frees an `InputJoinAdapter` place; a shared pad or backend device has one output owner
  (the first of its users), so another user's stop or trigger resistance never overrides it; closing a user completes
  and raises `Closed` even when an output throws; a host demoted from main host stops polling the InputMap; a window
  leaving the tree forgets its held pointers. Rule 8's "step" is defined as one input transaction.
- Integrated with #26 and #27: a host leaving the tree or deleted stops its users' outputs too; a user's snapshots,
  reads, frames and explicit owner see an action's retired state, so its history survives retirement. Touch controls
  cut off (never release) a contact the system cancels (`SystemCanceled`) and a control hidden or removed (`Cleared`).
- The tools on users: `CalibrationSession.UpdateFromUser`/`ReadUser`, `CalibrationResult.ApplyTo(modifier, user, binding)`
  (seeds a user's adaptive deadzone or gyroscope calibration), `CalibrationWizard.User`, `InputProfilerView.User`,
  `RecordingPlayback(user, …)`, `OutputTester.Play(user, …)`; profiled frames name their user; `DiagnosticsReport` lists
  users (`UserReportEntry`) and the users each device reaches, with serial numbers kept out of ids and routes; the
  debugger streams users' profiles. The player forms of these members are removed.
- Routes and handles, from the review of the third step: a pressed pointer is captured per window, device and id (the
  same touch index in two windows is two pointers), and a pointer held in a region that went away is cut off
  (`FocusLost`) instead of waiting for a release; a frame's snapshot takes its provenance at the publication, with
  `InputProvenance.DeviceId` (a pad reconnecting under the same index never changes it); a disposed `ContextHandle`,
  `ActionSubscription` or `InputScope` throws on every member; releasing a scope releases every item even when one
  throws, then reports the errors.
- A validation harness for the runtime work (docs/architecture.md §7): trace files and a recorder of every
  evaluation step, a comparer that reports the first divergent step with a replay command, golden traces, seeded
  property traces with shrinking, and latency tests through Godot's input path and real frames (RTV-4 … RTV-7).
- Macros can do everything a combo did: `InputSequence.StrictOrder` (a step's action firing out of turn starts the run
  over, from that press if it is the first step's; actions the step waited for reads, as a Trigger or Chord step on
  them, are not strays), `InputSequence.ToleranceSeconds` (a step done shortly before its turn still counts),
  `InputSequence.RestartWithLatePress` (a first step's press at the moment a run times out starts a new one), and a
  Press step's **Any Of** moment (`ActionStepMoment.AnyOf` with `AnyOfEvents`: any of several events, Ongoing included,
  counted at every step they happen in). All default off; saved macros load and behave as before.
- `ActionEventCondition`: true at the step another action raises one of the chosen events. As a macro's Cancel
  When, it cancels at the step the other action triggers.
- Validator rules `sequence-no-events` (a Press step on Any Of with no event picked) and `condition-no-events` (an
  Action Event condition with no event picked), both warnings: such a step is never done, such a condition never holds.

- The host on users only (phase 3, slice 4e): `EnhancedInput.FindAction`, `FeedEvent(event, stage)` (routes the event
  to users), `DeviceConnectionChanged(device, connected)` for every pad and backend device, joypad reconnection for
  users (`GetReconnectCandidates`, `IsJoypadReconnectPending`, `ResolveJoypadReconnect(device, user)`,
  `JoypadReconnectAmbiguous(device, candidates, chosen)`), and `InputUserOptions.MirrorsToInputMap` (main host only;
  a host demoted from main stops mirroring and releases), `RouteGameActionEvents` and `AnalogSampling`.
  `ReleaseStuckInput` applies to users whose routes take Godot's input. When the device a user used last
  disconnects, its prompts fall back to another device it can use. Generated classes read through users
  (`ReadMove(user)`, `Push(user)`; a null user throws). GDScript on the host: `find_action`, `feed_event`, `tick`,
  `get_reconnect_candidates`, `is_joypad_reconnect_pending`, `resolve_joypad_reconnect`.

### Changed
- `InputPlayer` is internal (phase 3, slice 4e). Extensions read users: `TriggerContext`, `ModifierContext`,
  `ConditionContext` and `SequenceContext` give `User` and step-local reads (`Read`, `Read<T>`, `TryRead<T>`, `GetPhase`,
  `GetEvents`, `IsInputDown`, `GetSetting`), each other action as of the step being evaluated. Their public
  constructors take no player. `InputCondition.Evaluate`, `BranchModifier.Holds`/`CaseIndex`/`BlendWeight` and
  `CooldownTrigger.Remaining` take an `InputUser`; `InputSequence.Stepped` gives the user; a `PredicateCondition`'s
  callable gets the user; `TriggerSet.Evaluate` has no player argument. Removed from the public API: the `Player` of
  handles, frames and event arguments, the event arguments' public constructors, `InputDeviceInfo.Owner` and
  `InputRecording.ReplayInto(InputPlayer)`.
- Reconnect questions follow the users: the candidates are the open users whose routes claim such a missing pad now,
  and answering closes the question. `IsJoypadReconnectCorrectable` tells a pad that went back on its own (and can be
  given to another candidate once) from one that waits; with `ReconnectPolicy.Ask` and no handler the host warns.
- `ContextHandle`, `InputScope` and `ActionSubscription` are `RefCounted` objects with `Release()` (disposing still
  releases); `InputPlayer.ActionSubscription` is now the top-level `ActionSubscription`. Each has a `User` (null for
  a player's) and keeps `Player` until the player API is retired. `InputScope.Keep` takes any class and releases holds
  and subscriptions it keeps.
- `InputFrameView` is now `InputFrame`: `Frame` is `Epoch`, `Publish` is internal (the host publishes, or
  `EnhancedInput.PublishFrames`), `GetEvents` and `GetInputEdges` are `GetState(action).Events` and `.InputEdges`, and
  `GetState` counts presses, releases and events since the previous publication. Reads give the value at the
  publication.
- `ActionEventArgs` and `SequenceEventArgs` carry the `User` (and `Player` only for a player's events);
  `ActionEventArgs.BindingAddress` names the binding by context and id. `InputProvenance` is public.
- `InputDeviceInfo` is a `RefCounted` (it travels in routes, signals and GDScript), with `IsJoypad`. Its
  `IsConnected` is now `IsDeviceConnected`: every Godot object already has an `IsConnected(signal, callable)`.
- Layout overrides belong to their context: on a binding several contexts hold, an override for one context no
  longer applies to the others, and `Set…`, `GetOverride` and `Reset` work on the context they are given only
  (they used to reach another context's override for the same binding id). A player lookup with no context uses
  the first of its known contexts that holds the binding. Share a rebind across contexts with a rebind ID (RTV-13).
  **Migration:** a saved layout that relied on one context's override reaching the others now leaves those contexts
  with the base binding. Give each of them its own override (edit the binding in each context), or share the
  rebind through a rebind ID. Read the context an action's input came from
  with the new `ActionState.SourceContext`.
- A macro with no step to wait for (`sequence-no-steps`) is an error.
- The dock's card for a Condition trigger says what it does with which condition ("Require: Shift triggered"), and a
  condition made in place shows what it asks wherever a card lists it.
- The Graph tab's test view says why a run broke (too late, cancelled, out of turn) also when a new run began at once.

### Fixed
- A frame's started, triggered, completed and canceled counts are exact past its 256-event log (they counted the kept
  events); `ActionSnapshot.DroppedEventCount` and `EventLogTruncated` say what the log left out.
- A user's frame views no longer grow without bound when nobody publishes them (a host out of the tree, ticked by
  hand): a publication keeps an action's latest 256 events. Routing a backend device's samples to users, and
  publishing frames with backend-device actions, no longer allocate per sample or per publication.
- A layout can give one binding a rebind slot of its own in each context that has it: slots, conflicts, prompts and
  the compiled bindings now resolve the slot, and the profile override it reads, in that context. Rebinding the slot
  in one context no longer changes the other. `GetEffectiveSource`, `GetEffectiveRebindId`, `GetEffectiveGroups`,
  `GetEffectiveControllers`, `GetEffectiveTriggers`, `GetEffectivePromptGlyph` and `IsBindingActive` take an optional
  context (RTV-1).
- An action's own modifiers see the nature of the bindings that gave its value: mouse acceleration on the action no
  longer changes when an idle alternate binding (a key) has an event in the same tick (RTV-2). **Behaviour change**
  for every action-level modifier that reads the nature: a `ScaleModifier` by delta time or a per-second
  `IntegrateModifier` on an action bound to mouse motion and a stick used to scale the motion too (the idle stick
  made the value held state); it now leaves motion alone and scales the value only while the stick also gives one.
  Put such a modifier on each binding when the two inputs must be treated apart.
- Modifiers wired into a macro step sample once per tick and measure delta inputs over the tick, as a binding's
  modifiers do, so a smoothed or accelerated step no longer depends on how many input events the tick had (RTV-3).
- A binding hidden by a higher context while it gave its action input now cuts the action off (`Blocked`, or
  `Paused`) even when another binding of the action is still read but gives nothing: before, the action completed as
  if released and reported a Released input edge (RTV-8). While another binding still gives input, the action goes on
  uncut.
- When an action's input ends, its events name the binding the input came from, not the first binding listed
  (RTV-9).
- A held binding that a layout switch changes ends as `LayoutChanged`, as documented, instead of
  `BindingChanged` (RTV-10).
- Prompt glyphs and icons are drawn for the controllers the player's layout limits a binding to in the prompt's
  context, not the binding's own: `ActionPrompt.Controllers` (new) carries them (RTV-11).
- Structured actions (poses, rays, contacts, pens, options, skeletons, custom values): hiding the owning binding cuts
  the action off (`Blocked`, or `Paused`) instead of ending it as released or losing track of where it came from.
  A contact taken away gives its final sample as `Canceled`; another contact or pen takes over with an activation of
  its own instead of continuing the stroke; an option keeps or resets its selection by its policy without a Released
  edge; ends name the binding the input came from (RTV-12).
- The Graph tab no longer recurses forever (crashing the editor) when editing a macro that lives in a mapping
  context rather than a layout: the edit goes to the context.
- A config's `PromptIcons` and `ProfilePresets` now do something: the player draws prompts with the config's icons
  (`PromptIcons`, `GetPromptIcon`, `GetPromptBBCode`) and offers its presets (`GetPresets`, `ApplyPreset`).
- `InputMode.OptionalDevices` now keeps a mode active when one of those device kinds is used.
- The dock and the prompts agree on every input's device kind (an InputMap action is *Other* in both).

### Removed
- **The player API on the host** (phase 3, slice 4e): `DefaultPlayer`, `Players`, `GetPlayer`, `AddPlayer`,
  `RemovePlayer`, `MaxPlayers`, `JoinMode` and joining on the host (use `InputJoinAdapter`), `PlayerAdded`/`PlayerRemoved`/
  `PlayerJoined`, `AssignJoypad`/`UnassignJoypad`/`GetJoypadOwner`/`JoypadAssigned`/`JoypadUnassigned`,
  `AssignDevice`/`GetDeviceOwner`, `PlayerDeviceLost`/`PlayerDeviceRegained` (a user's `DeviceLost`/`DeviceRegained`),
  the C# `DeviceConnected`/`DeviceDisconnected` events (the `DeviceConnectionChanged` signal), `AttachWindow`/
  `DetachWindow`/`AttachedWindows` (a route claims the window), `ToolInputPlayer` (`InputUserNode` with `OwnHost`),
  the action shortcuts (`jump.WasPressed()`, `move.ReadVector2(player)`, `action.OnTriggered(…)`: read through a
  user), the host's GDScript readers and their `_for` forms (`EnhancedInput.was_pressed("jump")`: a user's
  `was_pressed`), and the `players/join_mode` and `players/max_players` project settings. Pre-1.0: no wrappers.
- `RebindConflict`'s three-argument constructor, which took the binding's own rebind id whatever the layout and the
  context; pass the effective rebind id to the four-argument one (`InputPlayer.GetEffectiveRebindId(binding, context)`).
- Dead editor and runtime leftovers (unused colours, icon and badge helpers in the dock, an unused flag and a
  cached name in the runtime).
- **The fourteen superseded modifier and trigger types**, kept until now so older saves loaded. Nothing was ever
  released, so they go without a migration: a saved `.tres` that still uses one of them loses it — at run time the
  file no longer loads at all (Godot reports the missing script), and the editor asks to fix the dependency. Remove
  that modifier or trigger from the file, or set the replacement up as below:

  | Removed | Use instead |
  |---|---|
  | `AdaptiveDeadzoneModifier` | `DeadzoneModifier` with `Adaptive` on (every learning setting has the same name) |
  | `DeltaTimeScaleModifier` | `ScaleModifier` with `ByDeltaTime` on (`ScaleDeltaValues` as before) |
  | `DpiScaleModifier` | `ScaleModifier` with `ByScreenDpi` on (`ReferenceDpi` as before) |
  | `FovScaleModifier` | `ScaleModifier` with `ByFieldOfView` on (`ReferenceFov` as before) |
  | `ExponentCurveModifier` | `CurveModifier` with `Shape` Exponent (`Exponent`, `Radial` as before) |
  | `RotationSmoothingModifier` | `SmoothingModifier`, `Mode` Exponential, `Rate` 20 (its default) |
  | `ChordTrigger` (`ChordAction`) | `ConditionTrigger`, `Mode` Require, `Condition` an `ActionTriggeredCondition` of that action |
  | `ChordBlockerTrigger` (`BlockingAction`) | `ConditionTrigger`, `Mode` Block, `Condition` an `ActionTriggeredCondition` of that action |
  | `PredicateTrigger` (`Evaluator`, `TriggerRole`) | `ConditionTrigger` with a `PredicateCondition` (Require, Block or Fire for the role; `CheckAt` Always); code that returns `Ongoing` or reads the binding's value is a trigger of your own (an `InputTrigger` subclass, see [Triggers](docs/triggers.md#writing-your-own)) |
  | `HoldReleaseTrigger` | `HoldTrigger` with `FireOnRelease` on |
  | `HysteresisTrigger` (`PressThreshold`, `ReleaseThreshold`) | `DownTrigger` with `ActuationThreshold` = the press level and `ReleaseThreshold` = the release level (the same edges exactly) when the release level is above 0 and `Direction` is WhileAbove; otherwise `ThresholdTrigger` with the same `Direction`, `Threshold` halfway between the two and `Band` their difference (its off level can be one float bit below the release level) |
  | `MultiTapTrigger` | `TapTrigger` with `Taps` 2 (or its count; `TapSeconds`, `GapSeconds`, `MaxDistance`, `Exclusive` as before) |
  | `RepeatTrigger` (`TriggerOnPress`, `MaxRepeats`) | `PulseTrigger` with `InitialDelaySeconds` 0.4 and `IntervalSeconds` 0.08 (its defaults), `TriggerOnStart` = `TriggerOnPress`, and `MaxPulses` = `MaxRepeats` + 1 when it fired on the press (`MaxRepeats` when not; 0 stays 0) |
  | `ComboTrigger` with `ComboStep`s | a macro: a `SequenceTrigger` whose steps are Press steps on the step actions (Started, Completed or Canceled as that moment; Triggered or several events as **Any Of**), each step's `TimeLimit` as its `MaxSeconds` (none on the first); `StrictOrder` on unless out-of-order presses were ignored (`IgnoreOutOfOrder`), `ToleranceSeconds` as before, `RestartWithLatePress` on, and the cancel actions as `CancelWhen` (an Any Of of `ActionEventCondition`s) |

  With them go `SupersededAttribute` and everything that existed only for them: the add lists' filter, the dock's
  *Convert combos to macros…* (Problems tab) and *Convert to macro* (combo card), `SequenceBuilder.FromCombo`,
  `ConditionTrigger.ActiveCondition` (read `Condition`), the protected hooks `PulseTrigger.PulseLimit`,
  `ThresholdTrigger.TurnsOn`/`TurnsOff` and `InputTrigger.OnReleaseThresholdChanged`, and the validator rules
  `empty-combo` and `missing-trigger-action` (a Condition trigger with no condition is `missing-condition`).
- The `int priority` overloads of `InputPlayer.AddContext`, `PushContext`, `SwitchContext` and a scope's
  `PushContext`, kept for code compiled against them: the `int?` overloads take the same calls.
- `TriggerNode.Trigger`, the single trigger of older macro saves: a trigger step's triggers are `Triggers`. A step saved in the old one-trigger form loads with no trigger (the validator reports it).
- Recording formats 1 and 2: `InputRecording.FromJson` reads only the current format (3) and refuses an older or a
  newer one with a warning. Record again.
- The Godot 4.7 name of the XR head tracker type: `XRInputBackend.TrackerTypes` uses `XRServer.TrackerType.Camera`
  (Godot 4.8).

### Changed (internal)
- Helpers written several times now exist once; behaviour, output text, public API and saved files are unchanged:
  number formatting (`Fmt`, with named formats), name styles (`NameStyle`), the per-component "stronger value" rule,
  the deciding binding of a profiled action, cycle searches (`ResourceGraph`, behind `ConditionGraph`,
  `BranchModifier`, `InputSource` and `InputSequence`), the dock's icon and colour helpers (now only on `DockUi`),
  search-list choices (`TreeChoices`), save dialogs, the macro undo snapshot, and the diagnostics screens' styling
  walk and layout reset.
- Actions and contexts share their name fallback and id matching through `EnhancedInputResource`; press, motion and
  trigger steps share what they read through a new abstract `InputStepNode`. Exported properties stay declared on
  each type, so the Inspector and saved files keep their order.

## [Unreleased] — code audit

### Changed (API)
- **`WasPressed` and `WasReleased` follow the input, not the triggers** (`InputPlayer`, `EnhancedInputAction`,
  `InputFrameView`, GDScript `was_pressed` / `was_released`): pressed when the action's input goes down, released when
  it is let go — all of it (releasing one of two held keys is not a release), never when taken away. Before, they read
  Started and Completed, so a Pressed trigger reported "released" while the key was still held. The lifecycle keeps its
  names: `WasStarted`, `WasCompleted` (now on actions, frame views and GDScript too). New: `InputEdges`,
  `ActionState.IsInputDown` / `InputEdges`, `InputPlayer.GetInputEdges` / `IsInputDown`.
- **A context added without a priority gets its `DefaultPriority`**: `AddContext(context)`, `PushContext(context)`,
  `SwitchContext(from, to)` and a scope's `PushContext(context)` now match activating by name and the generated
  class (they used 0). An explicit `0` stays 0.
- Fluent binding edits (`Hold`, `Pressed`, `With`, `InGroups`, `Rebindable`…) tell the context the binding was added
  to, so an active context plays the change from the next tick without `RefreshBindings()`.
- An extra that is not a modifier or trigger (`ctx.Add(fire, "key:space", ActionHeldCondition.Of(aim))`) throws
  `ArgumentException` naming it instead of being dropped; conditions go on with `.When(condition)` / `.Unless(condition)`.
- `Bind(action, paths…)` reads every path before adding any: a bad path adds nothing.
- Looking up a binding's source no longer moves the profile's override from a former rebind id: the move happens when
  the profile and the context meet (the profile given to the player, the context activated or registered), raising
  `Changed` once. Reading through a former id still works before that.
- `InputSource.Axes`: how many axes an input gives, or null when only its samples tell. The validator checks more
  inputs for too few axes (touch, gesture, pen and InputMap sources), and a macro step on a virtual or device control
  hands its modifiers the shape of each sample instead of four axes.
- Generated classes have a typed reader per action (`ReadMove()` is a `Vector2`, `ReadJump()` a `bool`).
- GDScript: `was_released_in_physics_for`, `get_vector3_for`, `get_rotation_for`, `get_prompt_for`, `was_started(_for)`,
  `was_completed(_for)`.

### Fixed
- `RemovePlayer` refuses player 0 or a player the autoload does not have before changing anything: it no longer
  releases that player's actions in Godot's InputMap or its pointer captures.
- GDScript readers asked for a kind the action does not hold (`get_ray` on a button) return an absent value
  (`present` and `valid` false), after logging the error, instead of a "valid" empty one.
- `binding.Scale(f)` scales W of 4D values too.
- The editor no longer converts combos into macros on its own when it loads the project (it saved files nobody asked
  to change, and a conversion loses a combo's tolerance): the Problems tab's *Convert combos to macros…* does it when
  asked, after saying what a macro cannot keep. An incomplete combo's macro keeps its empty step, so it stays inert.
- An action whose canceled event fires it again (a hold the injection never finishes) is a loop like the others:
  reported, and skipped at runtime.
- Giving a binding that shared an id (a rebind slot) an id of its own keeps what every layout did to it: a layout's
  edit copies the shared id's overrides in the layout and its parents (in the editor, in every config's layouts, and
  undoably), and *Separate shared binding ids* keeps other configs' layouts too. Changing the input of a disabled
  binding no longer enables it.
- A composite input nested deeper than players read is reported (`source-too-deep`), and saving it, rebinding to it
  or loading one is refused with the reason instead of cutting its deepest parts.
- `DifferentiateModifier`'s three-component `Apply` differentiates again (called directly, it returned its input).
- A tap's `MaxDistance` on the action itself measures at the finger of the binding its input came from.
- An `Exclusive` tap followed by a press too long to be a tap fires (that press is no second tap).
- A fluent edit of a binding shared by several contexts reaches every one of them.
- The demo's Spin is a macro, as combos now are (it was a superseded `ComboTrigger`).
- A macro's steps no longer see an input a higher context consumes, or one held when their context opened; they read
  through their mapping's context like its own input.
- A mapping limited to some controllers (PlayStation only…) consumes a pad's button only on those controllers, so
  another make's press still reaches lower contexts.
- An action whose events fire it again (directly or through others) no longer loops for ever: layouts are validated
  with their own events, and players skip the event that closes the loop.
- A combo with an empty step no longer aborts the tick; a changed step list starts progress over; one press no
  longer completes two steps of the same action.
- The spring-damper follows its exact motion: no NaN at high frequency and damping, and the same result at any frame
  rate.
- An injection from an event callback made at the frame's end is no longer lost (injections made during a tick are
  for the next tick); injected input that ends is a release for Released, Tap and charge triggers.
- Combine, Latch and Branch modifiers read the other action as of this step, whichever binding comes first.
- A threshold without a band reports one crossing at its edge, not one per sample, and never crosses up from zero.
- Changed hears a new record (a skeleton, a device record) with the same numbers.
- A macro Trigger step combines its triggers exactly as a mapping does (any non-zero value counts without an explicit
  trigger).
- Adaptive smoothing smooths a change that arrives as an input event instead of passing it through.
- Accelerometer and magnetometer calibrations keep their unit on the binding (m/s² stays m/s²), as the wizard's
  preview shows, readings beyond the sweep included.
- A rotation offset no longer turns "no rotation reported yet" into a rotation.
- Replacing an action's own modifier or trigger in place starts its memory afresh after `RefreshBindings()`; one that
  only moved keeps it.
- A composite input, a Branch modifier or a macro that contains itself no longer recurses without end: it is reported
  with its path and reads nothing, passes its value through, or never fires. A long chain of layouts is reported as
  too deep, not as a cycle.
- A binding fired by a combo needs no input of its own (as one fired by a macro already did).
- Bindings of one context that share a rebind slot get ids of their own when a layout first changes one, so a layout
  changes one without the other.
- `DifferentiateModifier` with `PerSecond` stays in units per second when a change arrives as an input event (0.5 in
  20 ms reads 25, not 0.5): changes where no time passes wait for the time that passes next. It differentiates W of 4D
  values too.
- A radial `CurveModifier` on a 4D value shapes its whole length, W included, so its direction stays.
- `TapTrigger.MaxDistance` measures each press at the pointer that made it: a touch binding's finger, not the mouse.
- `ReleaseVelocityTrigger` finds a fast move anywhere in its time window at any input rate (a fixed number of samples
  lost it at 240 a second).
- `DwellTrigger` dwells at the origin when the value says it is there (a finger down, a tracked pose); lifting it or
  losing tracking starts over.

### Added
- `InputTrigger.ReleaseThreshold`: a band below the actuation threshold where a pressed value stays pressed, so an
  analog trigger hovering around its threshold presses once (Pressed, Hold, Tap, Toggle…). 0 keeps one threshold.
- `TapTrigger.Exclusive`: fires only for exactly `Taps` taps, waiting the gap for another, so a single tap and a double
  tap on one input never both fire.
- `SmoothingModifier.ReturnRate`: RateLimit's rate back towards the centre, apart from the rise (keyboard steering).
- `FlickTrigger.Direction` and `SectorDegrees` (flick right to dodge); a macro's Flick step gets `FlickRestRadius`,
  `FlickRadius` and `FlickTowardsDirection`, and recognizes flicks exactly as the trigger does.
- Combos are macros now: *Convert combos to macros…* in the Problems tab turns every combo trigger in the project's
  contexts, actions and layouts into the equivalent macro (one undoable step, files saved), a combo's card has
  *Convert to macro*, and *Add trigger* no longer offers Combo (`ComboTrigger` is `[Superseded]`; it still loads and
  works). A combo's tolerance and its restart on a step out of turn have no macro form.
- *Lay out* in the Graph tab's action view too: it puts the blocks back by their drawn sizes and fits the view (the
  macro view's *Lay out* fits the view as well).
- *Separate shared binding ids* in the layout menu (`InputBindingLayout.SeparateSharedIds`): bindings saved with a
  shared id get ids of their own; the overrides that applied to both are copied, so nothing plays differently.
- Validator rules `source-cycle`, `modifier-cycle`, `sequence-nested-cycle` and `action-read-cycle`; layouts are also
  validated as they resolve each binding, with the problem shown on that binding.
- `InputPlayer.GetStateThisTick`, `InputSequence.CollectInputs`, `InputSequence.FindNestedCycle`,
  `InputSource.FindPartCycle`, `BranchModifier.FindCycle`, `CalibrationResult.SensorCorrection`,
  `ActionValue.ContentEqualsWithin`, `ActionBinding.EnsureId(context)`, `LayoutIssue.Binding`.

### Changed
- Actions & Layouts: the matrix and the selected cell's bindings are in a split you can drag, and the bindings
  scroll on their own, so a long layout card (opened from a problem) no longer squeezes the matrix to its header.
- A trigger card's *Convert to macro* button sits under its summary (the summary was squeezed to a word a line), and
  graph blocks end a long summary with an ellipsis instead of cutting its start.
- An input event evaluates only the actions that read its channels (a macro's steps' inputs included) and those that
  read them in turn; actions whose reads cannot be known still run at every event. A frame of 32 key events beside
  100 unrelated macros went from about 4.9 ms to 0.3 ms (debug build). After changing in place what a trigger reads
  (a combo's steps, a macro's steps) while its context is active, call `RefreshBindings()`; the editor does.
- Trigger roles are combined by one reducer for bindings, actions and macro steps; one modifier loop serves
  evaluation and profiling (the profiler now shows modifiers an Integer action skips); macro modifier steps know when
  their input is an amount per tick; numeric and structured actions share their end-of-evaluation bookkeeping (a
  cleared numeric value now updates its change time too).
- The validator compares bindings only where they read a common channel (about 10 MB less garbage at 256 bindings).
- A `FlickTrigger` or macro Flick step no longer fires for a stick already pushed when it starts watching (a context
  opened mid-push): it must come back to rest first. A macro flick's time now starts at the first sample out of rest,
  as the trigger's does.

## [Unreleased] — macros: sequences, the Graph tab, the condition builder

### Added
- **Input sequences** (`InputSequence`, [docs](docs/sequences.md)): a graph of steps a player performs.
  - Steps:
    - **Press:** an input (press, release or hold), or an action at an explicit moment: its input pressed, released
      or held (before its triggers), or its started, triggered, completed or canceled event. A release counts only
      when the input is let go, not when it is taken away (context removed, device lost, mode changed).
    - **Chord:** inputs or actions pressed together within a window, in any order (actions by their held input).
    - **Motion:** a stick direction, quarter or half circle, rotation by degrees in either direction, flick, or charge.
      A turn is the net angle: wiggling never adds up, going back past a tolerance starts it over, and a jump between
      steps (a flip, a skipped diagonal) doesn't count.
    - **Trigger step:** any trigger, firing on an input or an action. This covers hold, double-tap, pulse,
      threshold, flick, and the project's own triggers.
    - **Wait**, **Condition**, and **Event** markers. A marker raises a named event, fires an action, or plays a
      haptic effect.
  - **Modifier nodes** wire into a Press, Motion or Trigger step's value and change what it reads: a deadzone, an
    inverted axis, a scale, or any other modifier.
  - Several links out of a step are alternatives: they race, and the first done wins. A marker on one alternative
    runs only if a step after it wins; one every way passes through runs at once; one after the start runs with the
    first step.
  - Each step has a timing window and an Only condition. The sequence has a Cancel When condition, which also keeps a
    run from starting.
  - Trigger and Motion steps refuse structured values (poses, rays, contacts…): Press steps wait for those actions'
    input and events.
  - Validator rules for malformed graphs: duplicate ids, dangling links, marker and modifier loops, structured steps,
    action events that fire their action again, dead-end branches, modifiers that can't apply, duplicate chord inputs,
    ambiguous alternatives, and sequences without steps.
  - `SequenceTrigger` fires the macro's action when the end is reached.
  - Runs are per player and allocation-free.
- `InputPlayer.SequenceEvent` signal and `SequenceEventRaised` C# event.
- `SequenceBuilder`: converts combos, and builds sequences from recorded presses.
- **Graph tab** in the dock: the action node on top, with a port per binding, its own triggers and modifiers, and
  **+ Binding**.
  - Below it, one vertical node per binding: its input, a Triggers group, a Modifiers group, then its macro steps.
  - An input step is a box with its own triggers and value modifiers. Conditions, timers and events are coloured
    blocks. Each event wires out to a node that says what it does.
  - Steps show their timing, and alternatives are marked "or". **+ Step** adds steps in place.
  - Shaping modifiers (curve, exponent, dead zones, remap, clamp, quantize) draw their response under their block:
    input 0 to 1, one line per axis when the axes differ.
- **Curve fields** in the graph's side panel: a curve is drawn and edited in place. Drag a point, click to add one,
  right-click to remove one; presets (linear, ease in, ease out, smooth) replace it, and a missing curve can be added.
- Trigger steps hold several triggers, combined as on a binding.
- Event markers can **set a variable**: a player setting that conditions and rules read.
- **Action events** (`EnhancedInputAction.Events`, `ActionEvent`): events on the action, shared by its bindings.
  - They run when a macro step raises them by name, at the action's moments (started, triggered, completed, canceled),
    or at its macros' moments (a step done, done, failed).
  - `SequenceEventRaised` carries `Moment`, `Reason` (why a macro failed) and `Step`.
  - The Graph tab lists them on the action node, and a macro's Event steps wire to them. Wires join the bottom of
    the action node and the top of each binding, with arrows pointing from the binding into the action: a binding is a
    source of the action's input (ownership, not order).
- Mappings tab:
  - Graph and remove sit in the inspector's header. An action's summary has one **Open in graph** button in place of
    the header's Graph and "Open action".
  - A context's settings (name, id, priority, blocks lower, description) are edited in the inspector itself, in place
    of "Open context". Changing the id keeps the old one in Former Ids.
  - Compound (an icon) and Listen form one two-part button, and Clear is an icon.
  - The input is named as the graph names it, with its device icon.
  - "Open mapping in the Inspector" and the Sequence card's "Edit sequence…" are gone: the graph is where they lead.
  - **+ Action** is the primary button in the toolbars; + Mapping is a plain one.
  - A macro's row is named after its type ("Sequence macro"), and it carries an orange **Macro** tag in place of a
    green Sequence one.
  - Containers are framed by mapping context.
  - Blocks are edited in the side panel, not the Inspector.
  - The graph is redrawn after every change, so edits in the Mappings tab show at once. Clicking a card there opens the
    graph with that node selected.
- **Macro steps** in the Graph tab (from a macro's container):
  - macros listed by action and context; a new one is made with **New macro…** or the mapping editor's **Macro** button;
  - the graph editor: add steps from the searchable list (toolbar, right-click, or dragging a connection into empty
    space); connect, disconnect, move and delete steps; lay out;
  - a form for the selected step, with Listen for inputs;
  - **Record** turns a performed combination into steps;
  - **Test** runs the macro on live input, lights the steps it waits for, and says when it fires or why it broke;
  - all edits undoable.
- Mapping editor: **Edit sequence…** on a Sequence trigger's card, and **Convert to sequence** on a combo's card.
- **Condition builder:** conditions are edited as rows instead of nested inspectors.
  - Each row has the condition's kind, a summary, Not, remove, and its settings.
  - All of / Any of are indented groups.
  - **+ And** and **+ Or** add a condition beside what is there.

  It is used in the Inspector for a Condition trigger's condition, a Branch's When, and a step's Only, and in the
  Graph tab.
- Validator rules:
  - `missing-sequence`;
  - `sequence-no-end`;
  - `sequence-unreachable-node`;
  - `sequence-missing-input`;
  - `sequence-empty-event`;
  - `sequence-window-swapped`.

## [Unreleased] — trigger audit and conditions

Groundwork for macro inputs (layers, simultaneous presses, sequences and motion inputs, macro playback), which come in
a later release.

### Added
- **Conditions** (`InputCondition`), resources of their own shared by triggers and modifiers ([docs](docs/conditions.md)):
  - about other actions: **ActionHeld**, **ActionTriggered**, **ActionValue** (above, below, between or outside levels),
    **Option**, **Time** (held, triggered, or since it started firing, at least and at most);
  - about the player: **Device** (a device kind, a controller family), **ControlScheme** (the input mode),
    **Context**, **Setting**;
  - rules and code: **Rule** (a logic check typed as an expression: `held("aim") and value("brake") > 0.5`) and
    **Predicate** (a C# function or a GDScript callable);
  - combinations: **AllOf**, **AnyOf** and **Not**;
  - about structured readings: **ActionStatus** (present, tracked, position or rotation tracked, a pen hovering or
    erasing, a skeleton's joint tracked); numbers in a field are **ActionValue** with its `Field`.

  A condition inside itself (an All of holding a Not that holds the All of) is found by reference: the repeat answers
  false, nothing recurses, the validator reports `condition-cycle` with the path, and the Inspector refuses to make
  one. A shared Rule asked again inside itself keeps each ask's player (an expression and scope per nesting level).
  Rules name actions by literal strings only (`rule-dynamic-action` warns otherwise), and have `has`, `field`,
  `field_axis` and `joint_tracked` for structured values.

  They keep no state and allocate nothing per tick. Ones that read other actions have their action evaluated at every
  step, as chords do.
- **ConditionTrigger**: **Require** a condition (implicit: chords), **Block** on it (a blocker: "not while aiming"), or
  **Fire** by it (explicit). `CheckAt` **AtPress** asks once, when the binding's input goes down, which gives
  modifier-first chords (LB then A fires; A then LB does not).
- Branch modifier: `Condition` **Condition** with `When`, which runs `Then` while any `InputCondition` holds.
- Threshold: `Direction` **WhileAbove** keeps it triggered while the value is above the threshold, with separate on and
  off levels.
- Hold: `FireOnRelease` fires on release (a charge), and `MaxSeconds` sets a release window after which the charge
  fizzles.
- Tap: `Taps` (double tap or more), `GapSeconds` and `MaxDistance`. A `TapSeconds` of 0 accepts presses of any length,
  so several taps count mashing.
- Pulse: `InitialDelaySeconds`, a longer wait before the second pulse, for key-style repeat.
- Binding shortcuts: `.When(condition, atPress)`, `.Unless(condition)` and `.Tap(seconds, taps)`.
- Inspector: a condition slot's **New Condition…** opens the searchable, categorized list that *Add modifier* and *Add
  trigger* use. The slot names what it holds and opens it in place. *All of* and *Any of* list their conditions by name,
  with move and remove buttons. Every slot holding one of the plugin's own resources offers only the types that fit,
  instead of every resource type in the engine, and still offers them after it is cleared.
- Inspector: a help line at the top of the plugin's modifiers, triggers and conditions says what each one is and, as a
  property is hovered, what it does (`[Help]` on the property). Godot's tooltips can't show C# comments. Every
  condition's properties have one, as do the Condition, Hold, Tap, Pulse and Threshold triggers.
- An action, context or config property on the plugin's own resources has one editor: a dropdown of the project's
  files, under the property's name.
- Validator rules:
  - `invalid-rule`;
  - `missing-condition`;
  - `incomplete-condition`;
  - `unbound-condition-action`;
  - `self-condition` (info);
  - `release-window-too-short`;
  - `tap-of-any-length` (info).

  Option conditions are checked against their Enum action.

### Changed
- HysteresisTrigger, HoldReleaseTrigger, MultiTapTrigger and RepeatTrigger are now the trigger that covers them with
  that mode on.
- ChordTrigger, ChordBlockerTrigger and PredicateTrigger are now ConditionTriggers.
- All seven are marked `[Superseded]`: they keep their saved property names, load and behave as before, and *Add
  trigger* and the Inspector no longer offer them.
- Prompts show a chord ("Shift + Space") for any ConditionTrigger that requires another action to be triggered or held.
- The trigger category "Several actions" is now "Other actions and conditions". The "Code" category is gone because
  PredicateTrigger is superseded.
- The demo's Dash and Jump bindings use ConditionTrigger.

## [Unreleased] — modifier audit

### Added
- **Combine** modifier: the value with another action's — multiplied by its strength, plus it, blended towards it,
  the stronger per component, only while it is triggered (Gate) or zero while it is (Block).
- **Branch** modifier: one of two modifier chains (`Then`, `Else`) by a condition — another action triggered, an Enum
  action's option, a player setting, the input mode; one chain per option of an Enum action (**OptionCases**,
  `BranchCase`); or a blend of `Then` and `Else` by another action's strength, a fixed weight or a player setting.
- **Latch** modifier: keeps the last non-zero value (a facing direction), the recent peak (held, then decaying), or a
  sample while another action is triggered.
- **FieldMask** modifier: drops fields of structured values (a pose's rotation, a contact's pressure) with their
  tracking flags.
- Smoothing: **Median**, **RateLimit**, **HighPass** and **Adaptive** (1€) modes; it follows rotations along the shortest
  arc, and works on poses, rays, contacts and pens.
- Smoothing: `Predict` looks ahead by the output's velocity, making up for the lag of smoothing.
- Quantize: **DominantAxis** mode, `AngleOffset` for turned directions, and `SnapAngle` to snap only near a direction.
  ViewRelative: relative to the first node of a group. Scale: `ByScreenDpi`, `ByFieldOfView`, `ByDeltaTime`. Curve: an
  Exponent shape, and `Radial` to shape a vector's length and keep its direction. Deadzone: `Adaptive`.
- Normalize: `Mode` **CircleToSquare** and **SquareToCircle** change a stick's gate shape.
- Acceleration: `Mode` **EdgeRamp** — turn acceleration that ramps up while a look stick is held at its edge.
- Modifiers that read other actions (`InputModifier.ReadsOtherActions`) have their action evaluated at every step, as
  chord triggers do; the validator reports a missing or unbound action (`missing-modifier-action`,
  `unbound-modifier-action`), and a Branch case or option its Enum action does not have (`unknown-option`).
- Validator: **Delta time on mixed inputs** (`delta-time-on-mixed-inputs`) — Scale by delta time or Integrate per
  second on an action that mixes per-tick inputs (mouse motion, drags) with held ones (a stick, keys). The action
  treats the sum as held, so the mouse's movement is multiplied by delta time too; the step belongs on the held
  inputs' bindings.
  `InputModifier.TreatsAsRotation(field)` for modifiers that take some fields as rotations.

### Changed
- AdaptiveDeadzone, RotationSmoothing, DpiScale, FovScale, DeltaTimeScale and ExponentCurve are now the modifier that
  covers them with that mode on (`[Superseded]`): saved mappings load and behave as before; Add modifier and the
  Inspector's Add menus no longer offer them.
- Smoothing on a Quaternion action follows the rotation along the shortest arc instead of each component.

### Fixed
- Add trigger → Hysteresis created the Hysteresis *modifier* (both have that name): items are created from the list
  they were chosen in (`BindingEditing.CreateModifier`, `CreateTrigger`).

## [Unreleased] — controllers by make, VR controllers and MIDI

### Added
- `ActionBinding.Controllers` (`ControllerTypes`: one flag per recognised model, Steam Input's pad and other pads;
  `ControllerTypeSets.Xbox`, `PlayStation`, `Nintendo`, `Steam`) limits a mapping's pad input to those controllers,
  so an Xbox and a PlayStation mapping can put different actions on one button. Its prompts are listed only for
  those pads (or the style asked for; with no pad known, in their own style), a capture for its slot takes only
  their input, and recordings keep each pad's kind (`InputRecording.Pads`) so replays filter the same way.
- The input list has one section per make — **Xbox** (Series X|S, with the Elite's paddles), **PlayStation** (DualSense,
  with the Edge's back buttons), **Nintendo Switch** (Switch 2 Pro Controller: C, GL, GR) and **Steam Deck** — each with
  its newest controller's buttons under their own names, which the make's older controllers share. Choosing one sets
  the input and limits the mapping to that make in the same undo step. `InputControlEntry.Controllers`.
- XR controllers are kinds of controller too (`ControllerTypes.MetaTouch`, `ValveIndex`, `ViveController`,
  `MixedReality`; `ControllerTypeSets.XR`): the XR backend tells them by their OpenXR interaction profile
  (`ControllerDetection.FromXRProfile`), so an `@xr:` mapping can be limited to one. A Valve Index mapping draws the
  Index glyphs, and a Vive's or Mixed Reality controller's trackpad the Index trackpad (`InputGlyphs.GetGlyphNames` and
  `FamilyOf` with a mapping's controllers). Recordings keep each XR controller's kind (`InputRecording.XRControllers`).
- The input list groups them: **Gamepad → Generic** (the inputs of any pad) beside **Xbox**, **PlayStation**,
  **Nintendo Switch** and **Steam Deck**; **XR → Generic** (any XR controller, poses, hands) beside **Meta Quest**,
  **Valve Index**, **Vive** and **Windows Mixed Reality**, each with its controls under their own names.
- **MIDI**: `MidiInputBackend` opens the MIDI inputs and makes each a `midi` device — `@midi:note/60` (velocity
  0…1 while held), `note/<n>/pressure`, `cc/64` (0…1), `pitch_bend` (−1…1), `pressure`, `program`, for any channel or
  one (`@midi:ch10/note/38`). Prompts name them as musicians do ("C4", "Sustain Pedal"), and the input list has a
  **MIDI** section (notes by octave, controllers, channel 10's drums, pitch bend, pressure, program). Backends can take
  input events before the players (`InputBackend.HandleEvent`).
- A limited mapping says so under its input ("PlayStation controllers only", with **Any controller** to lift it), is
  tagged in orange in the tree, and is named and drawn in its make's words and glyphs. Glyph selection is split into
  what only this editor shows and what is saved on the mapping.
- Validator: makes that share a button are not a conflict; a new Info rule, *Controller limit on non-pad input*.

## [Unreleased] — parts by control type, Clear, searchable Add lists

### Added
- **Clear** beside Listen and Compound removes a mapping's input after a warning (what goes, that the mapping
  stays, that Ctrl+Z undoes it), optionally with its triggers and modifiers. A part can be cleared from its list.
- **Add modifier** and **Add trigger** open a list grouped by category, with a line on what each does, a search
  by name or purpose (*drift*, *double tap*) and a category filter. `StackEntryInfo` gives the categories and lines.
- The mapping inspector's **Parts** follow the action's control type as soon as it is chosen, before any input
  is: −X and +X for Axis1D up to −W and +W for Axis4D (two to eight parts), pitch, yaw and roll each way for
  Euler and Quaternion, a pose's position, orientation and velocities, a ray's origin and direction. Each part is
  tagged in its axis's colour (X red, Y green, Z blue, W purple; a pose's fields in their own), says which way
  it pushes, and shows its input or *Not set*. Choosing one offers only the inputs that fit it; setting a part of
  a whole input (a stick) builds the input from parts. A quaternion's parts add a Rotation Convert modifier
  (Euler → quaternion) in the same undo step.
- **Compound** offers presets that fit the control type (WASD with Q / E for three axes, the arrows with Q / E
  for a rotation, XR poses and rays) and listens for, or lists, every part of it in turn.
- `axis3d(…)` and `axis4d(…)` composites (`CompositeMode.Axis3D`, `Axis4D`): six or eight inputs pushing one way
  along X, Y, Z (and W). A part of an axis composite can be `none` (not set yet).
- `CompoundLayout` and `CompoundSlot`: the parts of each control type with their names, axes and directions;
  `Place` puts an input's parts in them and `Build` makes the input back. `InputControlEntry.IsSingle`.

### Changed
- The validator counts the axes of axis composites: `axis1d(…)` for a 2D action is reported like `keys:a/d`
  (fewer axes than the action). Axis4D actions need four.
- A prompt name or glyph strip of an axis composite leaves out its parts not set.

## [Unreleased] — input list: joysticks, wheels and more

### Added
- The input list has **Joysticks and wheels**: a flight stick (stick, twist, throttle, hat, trigger), a racing
  wheel and pedals (steering, pedals on axes 1–5), and every axis (with its halves) and button by number, with a
  note that the numbers vary by device. Also an **Eye tracker** section (`@eye:` gaze, presence, head), a pointer
  ray through the mouse, and this project's own **Input Map actions** and **virtual controls** under Other.
- `InputControlCatalog.GroupNotes` (a one-line note and its detail per group) and `ParentOf(entry)`.

### Changed
- One input can sit in several sections under the names it has there (axis 0 is a flight stick's roll and a
  wheel's steering): a path is unique within its section. `Find(path)` returns the first.
- Searching matches the start of words: *stick* no longer finds joysticks, nor *lt* the Alt keys. Words with
  punctuation (paths, *d-pad*) still match anywhere, and a long word without its spaces (*leftstick*) the path.

## [Unreleased] — editor dock remake (part 3: Profiler, Recordings)

### Added
- **Profiler** and **Recordings** share one layout: mapping contexts and the actions recorded on the left; stat
  cards (ticks, events per tick, evaluation time, input-to-action delay; or tick, duration, ticks with input,
  speed), the action timeline and its evaluation events in the middle; the selected evaluation's numbered
  pipeline stages on the right. Follow, Clear and Copy trace in the Profiler's toolbar; restart, step, play,
  speed, seek and Copy trace in the Recordings'.

### Changed
- The Recordings code moved out of the dock's tools file into its own part.

## [Unreleased] — editor dock remake (part 2: Devices, Live Input, Calibration)

### Added
- `DeviceCatalog` and `DeviceModel`: 35 models (gamepads, handhelds, desktop / touch, specialty, XR) with their
  family, prompt style, glyph family, features, drawing and layout; `DeviceCatalog.For(family)`.
- `DeviceVisualizer.Model` previews a model without the hardware; `LightColor` draws a pad's light bar; new
  drawings (`DeviceView.JoyCon`, `Remote`, `Handheld`, `Playdate`, `XR`, `Arcade`), also picked for connected single
  Joy-Cons and the Steam Deck.
- **Devices** workspace rebuilt: a grouped, searchable device list (connected pads first, then the catalogue), a
  header with the device's status, visualization and capabilities side by side (one above the other when narrow),
  stat cards, the control table, output testing with light swatches, and a prompt preview.

### Changed
- `InputScopeView`'s toolbar wraps instead of clipping and sits in a panel (`BarPanel`); its summary cards show the
  caption over a large value. The dock gives it, and the calibration wizard, the dock's look.

## [Unreleased] — editor dock remake (part 1: shell, Mappings, Actions, Problems)

### Added
- The dock is rebuilt in one design: a top bar (the config shown, project counts, error and warning counters
  that open Problems, rescan, help), a workspace strip, and per workspace a toolbar and resizable panes (kept per
  project) built from shared widgets coloured by the editor theme.
- **Mappings**: a context filter, Expand all / Collapse, input paths with their glyphs, modifiers (pink) and
  triggers (green) as tags, apart from value kinds (blue); a mapping inspector with the action's type, the binding
  name, modifier and trigger cards (settings in a line, move, remove, add from a menu), a summary for a selected
  context or action, and Delete to remove a mapping. **Glyph selection** has a prompt pack, layout family, preview
  size, style and tint, and overrides a glyph for one controller family or for every family.
- **Compound** next to Listen sets a mapping to several inputs as one: WASD, the arrow keys, IJKL or a two-key
  axis in one click, or four (up, down, left, right) or two (negative, positive) one after another, by listening
  (keys, mouse buttons and the wheel, pad buttons, a stick pushed one way) or from the input list. Keys alone give
  a key axis; anything else an `axis2d(…)` or `axis1d(…)` composite. Listen and Compound show what to press under
  the input.
- **Action type** and **Control type** in the mapping and action inspectors: Button (on or off), Value or
  Pass-through, and the shape of the value (Axis1D, Axis2D, Quaternion…). They change what the
  action already stores (Button is the `Digital` kind, Pass-through the `PassThrough` evaluation), in one undo step.
- An input list: **▾** beside the mapping's input opens every input grouped by device (each key, mouse buttons and
  the wheel, any gamepad's sticks with their directions and axes inside, the d-pad with its buttons, triggers and
  buttons, touch, pen, the device's sensors, XR),
  with a search that knows the names of every controller family, Listen at the top, and any valid path typed
  into the search. `InputControlCatalog` / `InputControlEntry` hold the list for your own rebinding screens.
- A compound input's **Parts** show under the input with their glyphs; each opens the list (inputs that can be a
  part) or listens, to change that part alone.
- Triggers, Modifiers and Glyph selection in the mapping inspector, in that order, start folded and open with a
  click on their header; the choice is kept per project.
- **Actions**: the action library with each action's type and evaluation, and an action inspector (display name,
  stable id, action and control type,
  evaluation, consume input, trigger when paused, ownership and the kind's settings, where it is mapped).
- **Problems**: severity filters, counts, a rule column and issue details; **Mark intentional** keeps an issue out
  of the way and saves the mark with its mapping context (or action).
- `BindingIssue.Rule`, `RuleTitle`, `Subject`, `Key` and `IsIntentional`; `IssueRules`;
  `EnhancedInputMappingContext.IntentionalIssues` and `EnhancedInputAction.IntentionalIssues`.
- `ActionBinding.PromptGlyphsByFamily` and `PromptGlyphFor(family)`; `InputGlyphs.FamilyOf(source, style)`.

### Fixed
- A stick pressed in (L3 / R3) is written `pad:left_stick_press` / `pad:right_stick_press` (`l3` and `r3` are read
  too). It was written `pad:left_stick`, which reads back as the whole stick, so typing over the path or
  reloading it from text turned the button into the stick; the gamepad layout listed both under one path.

## [Unreleased] — structured value types

### Added
- Nine value kinds, appended to `ActionValueKind`: `Integer`, `Enum`, `Pose2D`, `Pose3D`, `Ray3D`, `TouchContact`,
  `PenSample`, `Skeleton` and `Custom` ([structured values](docs/structured-values.md)). `ActionValue` keeps `Flags` (presence, validity,
  actuation, tracking, coherence), a contact `Phase` and `Sample` information (timestamp in microseconds, sequence,
  source) apart from its numbers; fields by name (`GetField`, `WithField`, `ValueField`); records `InputPose`,
  `InputPose2D`, `InputRay`, `TouchContact`, `PenSample`; readers (`ReadInt`, `ReadOption`, `ReadOptionId`,
  `ReadPose`, `ReadPose2D`, `ReadRay`, `ReadTouch`, `ReadPen`) on actions and players; shortcuts (`Integer`,
  `Enum`, `Pose`, `Pose2D`, `Ray`, `Contact`, `Pen`).
- Structured actions take one whole sample from one binding, its owner, chosen by the action's `Ownership`
  (`BindingOwnership`: `WhilePresent`, the default for poses, contacts, pens, skeletons and custom values;
  `WhileActuated`, the default for rays; `WhileTriggered`; `Strongest` by `ActionValue.Strength`; `Latest`;
  `Explicit` with `InputPlayer.SetBindingOwner` or `SetInjectedInputOwner`). `Latest` follows the order of the
  frame's input events. Injected input takes part in the policy as one more candidate after the bound ones. Only
  the owner's cut-offs and tracking end its activation.
  `pose(…)`, `pose2d(…)` and `ray(…)` composites read every part from one device; `InputBackend.SetPose` /
  `ClearPose` commit a whole pose with one sequence (the XR and eye-tracker backends use them); `touch:contact`
  follows a finger (`ContactSelection`) through Began, Moved, Stationary, Ended or Canceled, delivering its final
  sample; `touch:count`; `pen:sample`; `ray(mouse:position)` projected once per tick
  (`InputPlayer.PointerRayProjector`). New raw touch channels: pressure, velocity, count.
- Enum options (`InputEnumOption`, by id), `EnumSelection` (`WhileHeld`, `Latch`, `Direct`), `InvalidOption`,
  `ActionBinding.OptionId` / `Selects`; integer `IntegerRounding`, `ClampInteger`, `IntegerMinimum` / `Maximum`.
- Modifier capabilities (`SupportedFieldsFor`, `Field`, `WorksOnRotations`) and field-targeted triggers
  (`SupportsFieldTargeting`, `Field`); `ChangedTrigger` compares whole structured values; triggers take actuation
  from flags on structured actions.
- Recording format 3 (structured injections, committed poses, enum selections at the start, skeletons and custom
  values; formats 1 and 2 still load, malformed entries are skipped with a warning, and a recording that cannot be
  read says why); replays start from the recorded enum selections. `XRInputBackend.Skeletons` (off by default)
  commits XR hand and body skeletons;
  `InjectInput` / `StartInjecting` with an `ActionValue`.
- Validator rules, profiler output and JSON for structured values, a grouped value-kind picker in the Inspector and
  dock, modifiers filtered by the action's kind, GDScript getters (`get_int`, `get_option`, `get_pose`,
  `get_pose2d`, `get_ray`, `get_touch`, `get_pen`, `is_present`…).
- Opt-in benchmarks (`PerformanceTests`): numeric ticks cost what they did (numeric actions store only their
  numbers), structured ticks allocate nothing.
- `Skeleton` and `Custom` kinds. `ActionValue.Payload` refers to an immutable record: an `InputSkeleton` (every joint
  of a `SkeletonLayout` with position, rotation, radius, velocities and tracking; `SkeletonLayout.XRHand`,
  `XRBody`, `Create`; `InputSkeleton.Builder`) or an `ICustomInputPayload` (`CustomPayloads.Register` for
  recordings). `InputBackend.SetSkeleton` / `ClearSkeleton` and `SetCustom` / `ClearCustom` commit them whole;
  `XRInputBackend` commits `@xr:hand` (26 joints) and `@xr:body` when they change and its `Skeletons` is on
  (bodies also need `XRServer.TrackerType.Body` in `TrackerTypes`). Readers `ReadSkeleton`, `ReadCustom<T>`; shortcuts `Skeleton`, `Custom`; GDScript `get_skeleton`,
  `get_joint`, `get_custom`; `skeleton(@xr:hand)` path; `ValueField.Lane1…3`; recording format 3.

- A touch contact's Ended sample keeps the finger's last velocity if it moved within the source's
  `ReleaseVelocityWindow` (0.1 s) of lifting; a Canceled one reports no movement (`TouchContact.VelocityValid`).
- Poses on sources tied to no device follow a rotation-only (or position-only) tracker when no device has a
  position: a valid, partial pose, never combined across devices.
- `TryAsEuler`, `TryAsQuaternion`, `TryAsPose`, `TryAsPose2D`, `TryAsRay`, `TryAsTouch`, `TryAsPen`.
- Rays track their origin and direction separately (`InputRay.HasOrigin`, `HasDirection`): only a ray with both is
  valid; a direction alone is a partial ray rather than a ray from zero.

### Changed
- Typed accessors read a value only as what it holds: `AsEuler`, `AsQuaternion` and `AsBasis` accept `Quaternion`,
  `Euler` and `Pose3D` values and throw `InvalidOperationException` for the others — including `Axis3D`, which
  `AsEuler` used to return as angles because it has three components (store angles in an `Euler` action).
  `AsPose`, `AsPose2D`, `AsRay`, `AsTouch` and `AsPen` throw for kinds that do not hold them; a skeleton is read
  through its joints. `ReadRotation` and the other readers on players and actions follow (no action still reads
  as nothing); the GDScript getters report the error and return the empty value.

### Fixed
- A record attached to a channel (a skeleton, a custom value) is seen in the same evaluation step as the channel's
  value, not ahead of it, so a reading never pairs a later record with an earlier value.
- Reading "any finger" touch channels (and other "any device" reads) no longer allocates every tick.
- A deleted `EnhancedInput` node detaches its backends, so the XR backend no longer calls into it when trackers
  come and go afterwards.

## [Unreleased] — calibration and diagnostics tooling

### Added
- Input profiler (opt-in): `InputPlayer.StartProfiling` / `StopProfiling` / `Profiler` record the whole
  pipeline per tick — each binding's raw value, its value after every modifier, each trigger's phase,
  consumed / blocked / ignored bindings and who took them, context priorities, injected input, final
  values, phases and events, and input events with their arrival times — in an `InputProfiler` ring
  buffer (`Frames`, `Latest`, `GetTimeline`, `ToText`, `ToJson` / `FromJson`). Without a profiler nothing
  is traced and nothing extra is allocated.
- `InputProfilerView`: an interactive timeline (raw input, modified, triggered) and the pipeline at the
  cursor, for debug screens and the editor; the Debugger panel's **Enhanced Input** tab profiles the
  running game live (`EnhancedInputDebuggerPlugin`, `EnhancedInput.DebuggerCapture`) and asks it for a
  device report.
- Measured event arrival rates per device (`InputProfiler.Arrivals`, `EventArrivalStats`), labelled
  everywhere as arrival rates — not hardware polling rates or end-to-end latency, which Godot's events
  cannot measure.
- Calibration: `CalibrationSession` (sticks, triggers, wheels, pedals, gyroscopes, axes: rest, drift,
  noise, range, bias) and `CalibrationResult` (`ApplyTo` a `DeviceProfile`, `CalibrationModifier`,
  `DeadzoneModifier`, `AdaptiveDeadzoneModifier` or `GyroCalibrationModifier`; `CreateModifiers`;
  `SuggestedDeadzone`); `CalibrationWizard` control; `InputPlayer.GetModifierMemory`.
- Hardware diagnostics: `InputChannelMonitor` / `ControlStatistics` (range, drift, noise, jitter, measured
  sample rate, findings), `InputPlayer.StartHardwareMonitor` / `StopHardwareMonitor` / `HardwareMonitor`,
  `RawInputState.Observer` (`IRawInputObserver`).
- Output testing: `OutputTester` (each motor, patterns, ramps, trigger motors, adaptive triggers, lights,
  colour cycle, handheld vibration, through a player or straight to an output).
- Recording tools: `RecordingInspector` (summary, readable listing, slice, trim) and `RecordingPlayback`
  (restart, step, play, pause, seek, speed).
- Stick and value visualization: `StickAnalyzer` (circularity error, outline per direction, resolution
  estimate, drift, noise, measured rate, trail), `StickVisualizer` and `AxisHistoryPlot`, shown in the
  dock's Live input tab and the calibration wizard.
- Live input capture: `InputCapture` (every channel of pads, wheels, pedals, sticks, pad and handheld
  motion sensors, mouse, keys, touch and pens, with statistics and a sample log saved as CSV or JSON) and
  `InputScopeView` (channel list, graphed lanes, stick plots, log), the dock's **Live input** tab. Graphs
  (`AxisHistoryPlot`) gained a value scale, time axis, hover readout, per-channel statistics, a fitted
  scale and pausing; the calibration wizard picks the stick, trigger or axis to calibrate, and the device
  by name — a controller, or this device's own gyroscope on phones and tablets (the keyboard and mouse,
  touchscreen and pen are listed, greyed out, with why they have nothing to calibrate).
- `DiagnosticsReport`: a shareable text or JSON report of engine, OS, plugin, devices and their controls,
  players and contexts, measurements and calibrations; serial numbers left out unless asked for.
- Editor dock: tabs with one purpose each — **Devices** (identification, hardware vs usable capabilities,
  a live drawing of the device from its layout, measured drift, circularity and resolution, output testing,
  every control with measurements, the report), **Live input** (three panels — channels, graphs,
  statistics — and a collapsible event log; shared graph cursor, zoom, pan and freeze; presets; triggered
  capture; pinning; gap percentiles and RMS; log usage), **Calibration** (a guided workflow: select, rest,
  range, validate, save, with the raw reading next to the corrected preview, measured vs proposed values,
  deadzone preview, apply / revert / reset; incomplete stick and moved gyroscope results are flagged, and
  saving warns when a mapping would calibrate the same axes twice), **Profiler** (live editor input through
  chosen mapping contexts, shown as numbered pipeline stages with each tick's processing time, events and
  input-to-action delay) and **Recordings**.
- Godot 4.8 is now the minimum (the plugin, the tests and their headless engine). Pad touchpads
  (`SourceKind.JoyTouchpad`, `TouchpadChannel`, `pad:touchpad/position`, `/second_position`, `/pressure`,
  `/fingers`): polled each tick, recorded (`RecordedInputKind.Channel`) and replayed, in pad layouts, Live
  input, the Devices drawing and a `Touchpad` calibration (edges reached → 0…1). A pad gyroscope that Godot
  already calibrates (`EngineCalibrates`) gets no `GyroCalibrationModifier` on top.
- Calibration types: `Accelerometer`, `Magnetometer`, `PenPressure`; `ActivationPoint`, `ReleaseHysteresis`,
  `Asymmetry`, `SensorOffset`, `SensorScale`, `RestMagnitude`, `DownAxis`, `LightestPress`. `DeviceProfile.Serials`
  for single units (they win over model profiles). Live input: raw / calibrated / both values
  (`ScopeValues`, `DeviceProfiles`), `SaveState` / `RestoreState`, XR trackers (`InputCapture.PollXR`) and an
  XR preset.
- `DeviceVisualizer`, `InputPipelineView`, `PlotGroup`; `CaptureChannel.Gaps()`, `Rms`, `InputCapture.LogTotal`,
  `Overwritten`, `ReleaseHeld`; `CalibrationResult.RangeMeasured`, `Rejected`, `Warning`;
  `ProfiledFrame.ProcessUsec`, `InputToActionUsec()`.
- `RawInputState.StepArrivalUsec`.
- Input glyphs: Kenney's *Input Prompts* (CC0) ship as SVGs in `Icons/Glyphs` (every family, with its
  licence); `InputGlyphs` names the glyphs of a source per joypad style (`GetGlyphNames`, `GetGlyphPaths`,
  `KeyGlyph`, `MouseGlyph`, `LoadGlyph`), outlined variants included, browses the pack (`GetFamilies`,
  `GetGlyphsIn`, `FamilyOf`, `PathOf`, `NameOf`, `GlyphExists`) and draws several as one strip in a tone
  (`RenderStrip`, `GlyphTone`: light, dark with colours kept, tinted; cached, `ClearCache`), in the editor and in
  exported games, with a flair drawn over the last glyph (`GetFlairs`, `FlairPathOf`). Structured sources
  have glyphs too: touch contacts, finger counts and pressure, poses and rays (their device once), XR hand
  tracking and XR controller controls (the Meta Quest set, `DeviceControlGlyph`).
  `ActionBinding.PromptGlyph`, `PromptTint` and `PromptFlair` give a binding its own glyph, tint and flair
  (presentation only); `PromptIconSet.GetIcon(ActionPrompt)` prefers the glyph while the binding is not
  rebound, and `InputGlyphs.RenderStrip(ActionPrompt, …)` draws a prompt's strip for what is bound now (the
  rebound source in the prompt's family, keeping the mapping's tint and flair). The dock's Mappings tab shows
  each input's glyphs; the side panel's **Glyph** section previews them, sets layout (Auto follows the first
  connected pad; Off hides them), size, filled or outline, tone and tint colour, and picks a mapping's own glyph
  (from the pack or a custom image), tint and flair, and says when a glyph cannot be drawn.

### Fixed (during review)

- A mouse dragged with its left button no longer reads as pen pressure 1 (`RawInputState.PenSeen`).
- Touchpad calibration completes on pads that stop short of their edges (`TouchpadEdgeRadius`); without a
  touch it reports no range instead of ±3.4e38.
- The calibration wizard's Revert restores the profile as it was before the last Apply; a calibration is
  canceled when its pad disconnects, and other pads connecting no longer reset its view.
- Stopping the editor's live profiling keeps a game's own profiler (and its action filter).
- Live capture: unchanged polled values are recorded again after a reset; CSV fields are quoted and escaped.
  Mistyped touchpad paths (`pad:touchpadx/…`) are rejected. The profiler shows a binding's current source.

## [0.2.0] — unreleased

### Added
- Input buffering: `InputPlayer.ConsumeTriggered(action, withinSeconds)` (and `action.ConsumeTriggered()`)
  uses each activation of an action once, within a window of input time; `WasTriggeredWithin`;
  `BufferTrigger` keeps a press triggered for a window; `InputPlayer.InputTime`;
  `ActionState.TriggerCount` and `LastTriggeredTime`.
- Triggers: `CooldownTrigger` (blocker, shared per action), `DirectionTrigger` (sectors, 4/8-way),
  `ReleaseVelocityTrigger` (throws, flings); `MultiTapTrigger.MaxDistance` (double-click on one spot);
  `ComboTrigger.ToleranceSeconds` and `IgnoreOutOfOrder` (fighting-game motions).
- Modifiers: `AdaptiveDeadzoneModifier` (learns a drifting stick's rest point and jitter),
  `SpringDamperModifier` (second-order follower with momentum).
- Opposing inputs (SOCD): `InputSource.Opposing` / `OpposingVertical` — neutral, last wins, first wins,
  negative or positive wins — on key axes and axis composites; `ISourceReader.PressOrder`.
- Sensor fusion: `MotionSensor.Orientation` (`pad:orientation`, `device:orientation`), a complementary
  filter of gyroscope and gravity; `InputPlayer.OrientationGravityRate`, `ResetOrientation`,
  `GetOrientation`, `FuseStep`.
- Typed C# generation: `InputCodeGenerator` writes a class per config (`input.Gameplay.Jump`), from the
  config's Inspector or the dock; the demo ships `DemoInput.cs` from `demo_input.tres`.
- `TriggerContext.Action` (the action being evaluated) and a `TriggerSet.Evaluate` overload that passes it.
- Godot integration: physics and process frame views (`player.PhysicsFrame`, `ProcessFrame`,
  `jump.WasPressed(InputLoop.Physics)`) so edges are neither lost nor doubled across loops;
  `EnhancedInputContextNode` (mapping contexts with a scene lifetime); InputMap importer
  (`InputMapImporter`, *Import InputMap* in the dock) and output bridge (`MirrorToInputMap`,
  `InputMapBridge`); project settings under `enhanced_input/`; action, mapping context and config dropdowns
  in the Inspector for any script (`EnhancedInputHints` for id strings); split-screen pointer routing
  (`PointerRegion`); window routing (`AttachWindow`, `DetachWindow`); `ToolInputPlayer` for editor plugins
  and tool scripts; a GDScript API of snake_case methods on the autoload.
- Review fixes: buffered presses are forgotten on cut-offs (`KeepBufferedWhenCanceled` keeps them);
  `ReleaseVelocityTrigger` uses timestamped samples; `AdaptiveDeadzoneModifier` learns only at rest
  (`RestSeconds`, `MaxCenterOffset`, `FreezeLearning`); fused orientations follow device identity and
  end as lost tracking; split-screen pointer capture; the InputMap bridge replaces a player's
  contributions every tick (per action) and blocks indirect feedback cycles; frame views made late see
  the latest tick (`EnableFrameViews`); the importer keeps mouse modifiers and reports approximations;
  detaching a window releases its input; context nodes follow a changed player.

## [0.1.0] — 2026-11-24

First version of Godot Enhanced Input.

### Added
- Three assets in *Create New Resource*, and only these: `EnhancedInputAction`,
  `EnhancedInputMappingContext` and `EnhancedInputConfig`. Mappings, input sources, modifiers, triggers,
  control schemes, haptic effects and touch layouts are created inside them from Inspector *Add …*
  menus (undoable), and a mapping's input can be typed as a source path. The three share the abstract
  base `EnhancedInputResource`, which groups them in the dialog.
- `PushContext` handles are counted: a context pushed by several scopes stays active until the last
  handle is disposed (and while `AddContext` holds it); `RemoveContext`, `DeactivateContext` and
  `SwitchContext` still remove it at once, and that activation's handles go inactive.
- Left and right Shift, Ctrl, Alt and Meta: `InputSource.KeySide` (`key:left_shift`, `key:right_ctrl`;
  `key:shift` is either). Listening and capture record the side pressed; prompts say "Left Shift".
- Editor dock: mappings grouped by action (one row per action, its inputs under it; drag inputs between
  groups or whole groups between mapping contexts); lists every action file (not only mapped ones) and offers them in the action picker;
  drag mappings to reorder them or move them between mapping contexts; drop action files on a
  mapping or a mapping context; *+ Action* button; config filter; double-clicking an action, mapping
  context or config file shows it in the dock; Inspector edits show up at once.
- `EnhancedInputAction` resources with typed values (digital, 1D, 2D, 3D), value accumulation (strongest or
  sum), *consume input*, *trigger when paused*, and action-level modifiers and triggers.
- `InputSource`: keys (physical by default, or logical / label), two- and four-key composites, mouse
  buttons and wheel, mouse motion and position, joypad buttons, axes and sticks (any device or one),
  Godot InputMap actions, named virtual controls.
- `EnhancedInputMappingContext` resources, added per player with an integer priority; per-source consumption by
  higher contexts, *block lower priority*, *ignore held sources until released*, identity comparison.
- Modifiers: deadzone (axial / radial, with rescaling), scale, delta-time scale, negate, swizzle,
  smoothing (average / exponential), exponent curve, `Curve` remap, normalize, clamp, world axes,
  view-relative rotation, field-of-view scaling.
- Triggers: down, pressed, released, hold (optionally one-shot), hold-and-release, tap, pulse, chord,
  chord blocker, combo; explicit / implicit / blocker roles; per-trigger actuation threshold.
- `InputPlayer`: tick-driven evaluation; phase state machine raising started, ongoing, triggered,
  completed and canceled with elapsed and triggered time; C# callbacks with disposable handles,
  polling, a stream of all events, and Godot signals; injected input (one tick or continuous).
- `EnhancedInput` autoload: routes events to players by device, ticks in process, physics or manual
  mode, keeps running while paused, leaves presses to a focused GUI, and never marks events handled
  except a press captured for rebinding.
- `InputEventAction` drives game actions with the same name; InputMap sources follow both
  `InputEventAction` and `Input.ActionPress`.
- Rebinding: `ActionBinding` rebind id, display name, category and former ids; per-player
  `InputProfile` overrides; rebind slots from active and registered contexts; clear and reset;
  conflict detection (same context or all) with allow / reject / swap / clear policies;
  `StartCapture` binds the next key, mouse, joypad button or axis press (the captured press is
  swallowed and marked handled); `InputSource.FromEvent` and `Overlaps`; half-axis joypad sources;
  JSON profiles (format 1) with enums by name, unknown ids kept, former ids migrated, malformed
  entries skipped and newer formats refused.
- Local players: exclusive joypad assignment (`AssignJoypad`, `UnassignJoypad`, `GetJoypadOwner`);
  unowned joypads reach players without a list; join mode on button press with `MaxPlayers` and a
  consumed joining press; `JoypadAssigned`, `PlayerJoined` and `JoypadConnectionChanged` signals;
  assignments survive disconnects; new players listen to no keyboard, mouse, touch or
  `InputEventAction` by default.
- Touch: `Touch` sources (pressed / position / drag, one finger or any) with GUI-aware intake;
  `AddToVirtualControl` for one-tick deltas; on-screen `VirtualJoystick`, `VirtualButton` and
  `TouchZone` controls (multi-touch, optional mouse, touchscreen-only visibility).
- Demo scene with saved actions and contexts, a rebinding panel in its pause menu, joining with more
  joypads, and on-screen touch controls.
- Prompts: `InputPrompts` names for every source kind (physical keys as the layout labels them,
  joypads in generic / Xbox-like / PlayStation-like / Nintendo-like styles detected from the pad's
  name) and stable icon keys; `InputPlayer` tracks the last used device (`InputDeviceChanged`) and
  lists an action's prompts (`GetPrompts`, `GetPromptText`) with rebinds and chords;
  `PromptIconSet` resource with styled keys, fallbacks and BBCode output.
- Debugging: `InputPlayer.DescribeState` / `EnhancedInput.DescribeState` text dumps and the
  `InputDebugOverlay` (F3) with recent events.
- Documentation: design, concepts, modifiers, triggers, rebinding, players and touch, prompts and
  debugging, Godot integration.
- Robustness (from review): no press is lost between ticks (ordered per-channel change queue);
  suppressed bindings (blocked, paused, consumed, ignored) are reset instead of fed zeros; only
  firing bindings add value (`ActionState.RawValue` keeps the unfiltered value) and action-level
  release / tap / hold-release triggers work; consumption and rebind conflicts keep device and
  finger identity, and logical/label keys consume as their physical key; sticks read one pad;
  only player 0 polls the InputMap or takes unowned pads by default; pad identity checked on
  reconnect (`JoypadUnassigned`); stable `ProfileId`; focus loss cuts off input and on-screen
  controls; a stick reversal releases before the GUI and presses only if the GUI lets it through.
- `ChangedTrigger` and `PointerSpaceModifier`.
- Sources: mouse wheel axis (with trackpad pans), pen pressure / tilt / eraser, pad and handheld
  motion sensors, joypad buttons and axes by raw index, backend device controls, gestures (pinch,
  twist, two-finger drag, swipe, trackpad pinch), composites (axes of any sources, held modifiers
  then a value, any-of); value natures; `InputSourcePath` text form for every kind.
- Devices: registry with connect / disconnect events and guessed roles, `AssignDevice` for any
  device, `DeviceProfile` calibration, inversion and names, `InputBackend` for other hardware,
  `XRInputBackend`; rumble, joypad lights and handheld vibration scaled by `vibration_strength`.
- Triggers: multi-tap, toggle, repeat, threshold, hysteresis, flick, distance, predicate; timing
  scale settings. Modifiers: remap, calibration, sensitivity, acceleration, anti-deadzone,
  quantize, hysteresis, integrate, differentiate, DPI scale, gyro calibration; player-tunable
  deadzone.
- Input modes with binding groups, device-driven switching and locking; player settings in the
  profile with mode defaults; hold-to-toggle; accessibility presets.
- Rebinding: composite parts (`RebindPart`, part capture), capture exclusions, filters, chords,
  timeouts and wait-for-release; named profiles, preset import / export, safe (atomic) writes.
- Touch: safe-area placement, `TouchLayout` / `TouchLayoutRoot` with edit mode, scale and opacity.
- Recording and deterministic replay (`StartRecording`, `StartReplay`, `InputRecording` JSON).
- Performance: compiled bindings (`RefreshBindings`, `EnhancedInputMappingContext.NotifyBindingsChanged`),
  allocation-free steady-state ticks, `EmitActionSignals`; nested `Tick` calls are ignored.
- Editor dock and `BindingValidator`; the dock edits bindings in place (action or a new one, input
  path checked as typed or by listening, groups, rebind id, modifier and trigger stacks, with undo),
  lists actions and problems, and inspects connected pads live with an input log.
- CI on Windows, Linux and macOS; platform table, hardware checklist and a supported-features matrix
  (`docs/features.md`).
- Values: `Axis4D`, `Quaternion` and `Euler` actions (rotation-aware accumulation, deadzone, scale,
  negate, normalize); `ActionState.InputValue`; `RotationConvertModifier`, `RotationOffsetModifier`,
  `RotationSmoothingModifier`.
- Haptics: `HapticEffect` resources (envelope, repeats, loop, frequency, trigger motors, priority,
  blend) mixed per device, effect handles, `BindHaptic`; adaptive trigger resistance
  (`SetTriggerResistance`, `IAdaptiveTriggerOutput`) kept apart from trigger rumble; wheel force
  feedback (`SetForceFeedback`).
- Devices: controller families and features (`ControllerDetection`); persistent identity across
  reconnects (serial number, else model — cable and Bluetooth count as the same pad); ownership kept
  by identity (`InputDeviceInfo.Owner`, `GetOwnedDevices`, `OwnedDeviceIds`); doubtful returns of
  identical serial-less pads (`ReconnectPolicy`, `JoypadReconnectAmbiguous`,
  `ResolveJoypadReconnect`); `CurrentDevice`, `DeviceSwitched`, fallback and
  `PlayerDeviceLost` / `PlayerDeviceRegained`; modes requiring roles and features; backend devices
  with persistent ids, namespaces and replacement.
- XR hands (joints, pinch, grab), face (eye gaze, blinks, jaw) and pose orientation as quaternions;
  desktop eye trackers (`EyeTrackerBackend`, `IEyeTracker`, `MouseGazeSimulator`); `DwellTrigger`.
- Tracked values: tracked controls are input while present, even at identity or origin;
  `ActionState.IsTracked`, `InputSample` / `GetSample`; `InputEndReason.TrackingLost`.
- `TickMode.Auto` (default): one tick per frame, before physics and process; `ReleaseStuckInput`.
- Public API: shortcuts on actions (`WasPressed`, `IsTriggered`, `ReadVector2`, `OnTriggered`…) and
  short factories (`EnhancedInputAction.Button`, `Axis2D`…); contexts bound from text paths
  (`Bind(jump, "key:space", "pad:a")`, `wasd`, `arrows`) with binding helpers (`Pressed`, `Hold`, `Tap`,
  `Deadzone`, `Scale`, `Negate`); stable `Id` and `FormerIds` on actions, contexts, bindings, modes and
  configurations; `EnhancedInputConfig` with `LoadConfiguration`, `ActivateContext` and
  `EnhancedInput.Configuration`; event provenance (`Binding`, `Source`, `Device`, `Timestamp`,
  `EndReason`); `ActionEvaluation` policies; `PushContext` handles, `SwitchContext`, `InputScope`,
  `SetActionEnabled`; `InputDeviceLayout` and `InputControlDescriptor` (backends describe theirs).
- `AnalogSampling` and `AnalogBand`: analog turning points within a frame.
- 466 headless tests, including a worst-case benchmark (many events per frame).

### Changed (during review)
- Evaluation: a tick evaluates every input event since the last one in arrival order, letting time
  pass up to each event for the actions it touches; changes are placed by arrival time when ticking
  in real time (`UseEventTimes`, `Clock`). Held actions raise steady events once per frame; one-shots
  stay triggered to the frame's end. (Previously each tick observed one change per channel.)
- Input that is cut off — focus loss, suspension, a lost or reassigned device, a removed context, a
  mode or binding change, pausing, lost tracking, a system-canceled touch, cleared injections — ends
  actions as `Canceled` with `ActionState.EndReason`, never as a release.
- A key held while its binding was hidden counts as held when it comes back: no fresh press.
- Recordings store cut-offs, sensor samples in the frame they belong to, tracked device controls
  and each input's moment within its tick; replays ignore live cut-offs and release what they held
  when they end.
- Haptics follow device ownership; a transfer stops the old owner's motors first, and releases
  trigger resistance and force feedback; so do player removal, focus loss and suspension.
- Tracking gained and lost are queued changes (also at the origin); a backend device assigned to a
  player is cut off for everyone else; input from removed backend devices is ignored.
