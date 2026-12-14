// The script API: which types scripts use, and how members that the naming rules do not cover reach scripts (see
// ScriptBindingAttributes.cs and tools/BindingGenerator/README.md). Read by tools/BindingGenerator, never compiled into the
// plugin. Any other public member of these types is bound by the rules: a method M as m, a property P as get_p (is_p,
// has_p, can_p), plus set_p with a public setter.

using GodotEnhancedInput;

// The types scripts use.
[assembly: ScriptApi(
    typeof(EnhancedInput), typeof(InputUser), typeof(InputFrame), typeof(InputFrameSnapshot), typeof(InputTester),
    typeof(ContextHandle), typeof(HapticHandle), typeof(InputScope), typeof(ActionSubscription), typeof(InjectionHandle), typeof(VirtualControlHandle),
    typeof(InputRoute), typeof(InputDeviceInfo), typeof(InputRouteConflict),
    typeof(InputUserLayouts), typeof(InputUserPrompts), typeof(InputUserControlSchemes), typeof(InputUserView), typeof(InputUserSensors),
    typeof(InputUserRebinding), typeof(InputRebindSession), typeof(InputUserProfiles), typeof(InputUserOwnership),
    typeof(InputUserHaptics), typeof(InputUserRecording), typeof(InputUserDiagnostics),
    typeof(InputUserNode), typeof(InputJoinAdapter), typeof(InputUIAdapter), typeof(EnhancedInputContextNode),
    typeof(TouchControl), typeof(VirtualButton), typeof(VirtualJoystick), typeof(TouchZone), typeof(InputDebugOverlay),
    typeof(InputUserSettings), typeof(RebindCapture), typeof(RuleScope))]

// Members whose script methods are written by hand, under other names than the rules give or doing more than forwarding.
[assembly: ScriptManual(typeof(InputTester), nameof(InputTester.Press), "press_key", "press_mouse", "press_button")]
[assembly: ScriptManual(typeof(InputTester), nameof(InputTester.Release), "release_key", "release_mouse", "release_button")]
[assembly: ScriptManual(typeof(InputTester), nameof(InputTester.Tap), "tap_key")]
[assembly: ScriptManual(typeof(HapticHandle), nameof(HapticHandle.IsLooping), "is_looping")]
[assembly: ScriptManual(typeof(InputRoute), nameof(InputRoute.PollsInputMap), "polls_input_map")]
[assembly: ScriptManual(typeof(TouchControl), nameof(TouchControl.Editing), "is_editing", "set_editing")]
[assembly: ScriptManual(typeof(InputRoute), nameof(InputRoute.Filter), "get_filter", "with_filter")]   // the filter by name
[assembly: ScriptManual(typeof(InputRouteConflict), nameof(InputRouteConflict.Filter), "get_filter")]
[assembly: ScriptManual(typeof(InputTester), nameof(InputTester.Captures), "get_captures")]
[assembly: ScriptManual(typeof(RebindCapture), nameof(RebindCapture.Result), "is_applied")]   // RebindResult is a C# struct: scripts read whether it applied

// The user's features: scripts read them as properties (user.layouts), D14.
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Layouts), "layouts", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Prompts), "prompts", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.ControlSchemes), "control_schemes", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Settings), "settings", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.View), "view", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Sensors), "sensors", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Rebinding), "rebinding", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Profiles), "profiles", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Ownership), "ownership", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Haptics), "haptics", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Recording), "recording", Property = true)]
[assembly: ScriptBind(typeof(InputUser), nameof(InputUser.Diagnostics), "diagnostics", Property = true)]

// Pending the owner (discrepancy): C# Process and Physics throw a NullReferenceException for a user with no runtime
// (InputUser.new()); the script properties answer null.
[assembly: ScriptManual(typeof(InputUser), nameof(InputUser.Process), "process")]
[assembly: ScriptManual(typeof(InputUser), nameof(InputUser.Physics), "physics")]

// Typed reads (D6): one list for every reader of actions (InputUser, InputFrame). A reader's generic Read<T> carries
// [ScriptReads]; each entry is a script getter: the action read as the type (InputSample through its converter), or a
// structured kind as the dictionary its converter builds. Read(action), TryRead's has_value and get_read_status are
// bound on the overloads themselves.
[assembly: ScriptRead("get_bool", typeof(bool))]
[assembly: ScriptRead("get_float", typeof(float))]
[assembly: ScriptRead("get_int", typeof(int))]
[assembly: ScriptRead("get_option_id", typeof(string))]
[assembly: ScriptRead("get_vector2", typeof(Godot.Vector2))]
[assembly: ScriptRead("get_vector3", typeof(Godot.Vector3))]
[assembly: ScriptRead("get_vector4", typeof(Godot.Vector4))]
[assembly: ScriptRead("get_rotation", typeof(Godot.Quaternion))]
[assembly: ScriptRead("get_pose", nameof(ActionValueKind.Pose3D), "ScriptValues.PoseData")]
[assembly: ScriptRead("get_pose2d", nameof(ActionValueKind.Pose2D), "ScriptValues.Pose2DData")]
[assembly: ScriptRead("get_ray", nameof(ActionValueKind.Ray3D), "ScriptValues.RayData")]
[assembly: ScriptRead("get_touch", nameof(ActionValueKind.TouchContact), "ScriptValues.TouchData")]
[assembly: ScriptRead("get_pen", nameof(ActionValueKind.PenSample), "ScriptValues.PenData")]
[assembly: ScriptRead("get_skeleton", nameof(ActionValueKind.Skeleton), "ScriptValues.SkeletonData")]
[assembly: ScriptRead("get_custom", nameof(ActionValueKind.Custom), "ScriptValues.CustomData")]
[assembly: ScriptRead("get_sample", typeof(InputSample))]

// Optional C# arguments: scripts have no default values, so the full form is a second method.
[assembly: ScriptManual(typeof(InputUser), nameof(InputUser.Feed), "feed", "feed_at_stage")]
[assembly: ScriptManual(typeof(InjectionHandle), nameof(InjectionHandle.Cancel), "cancel", "cancel_with_reason")]
[assembly: ScriptManual(typeof(VirtualControlHandle), nameof(VirtualControlHandle.Cancel), "cancel", "cancel_with_reason")]

// One device rather than all the user's: the _on form, with the script failure contract for a device the user cannot use.

// C# members whose script form takes another kind of argument.

// Script methods with no C# member of their own.
[assembly: ScriptOnly(typeof(InputRouteConflict), "get_message", "the conflict as text (ToString in C#)")]
[assembly: ScriptOnly(typeof(RuleScope), "*", "the functions a RuleCondition's rule calls (held(\"aim\"), value(\"brake\")); no C# API of its own")]
[assembly: ScriptOnly(typeof(InputTester), "load_configuration", "loads a configuration on the tester's user (C# calls the user's LoadConfiguration)")]

// C# only, each with why: scripts reach the same through another method, or the type cannot cross into a script.
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.ActionEvent), "a C# event; scripts have the Action* signals and on(…)")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.SequenceEventRaised), "a C# event; scripts have the SequenceEvent signal")]
// Host forwarders (D4): scripts call no C# statics, so the host holds their forms.
[assembly: ScriptBind(typeof(InputRoute), nameof(InputRoute.Manual), "manual_route", On = typeof(EnhancedInput))]
[assembly: ScriptBind(typeof(InputRoute), nameof(InputRoute.ForWindow), "window_route", On = typeof(EnhancedInput))]
[assembly: ScriptBind(typeof(InputMapBridge), nameof(InputMapBridge.Enabled), "is_input_map_mirroring", Setter = "set_input_map_mirroring", On = typeof(EnhancedInput))]
[assembly: ScriptBind(typeof(InputMapBridge), nameof(InputMapBridge.GetMirroredStrength), "get_mirrored_strength", On = typeof(EnhancedInput))]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.ResetAllInput), "reset_all_input takes null for Cleared")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.NotifyJoypadConnection), "notify_joypad_connection takes \"\" for an unknown GUID, serial or name")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.SetDeviceControl), "a typed overload: scripts pass any value to set_device_control")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.Instance), "static; scripts use the autoload by name")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.AddBackend), "InputBackend is a plain C# class")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.RemoveBackend), "InputBackend is a plain C# class")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.Backends), "InputBackend is a plain C# class")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.SetDeviceSkeleton), "skeletons come from C#, as for inject")]
[assembly: ScriptIgnore(typeof(EnhancedInput), nameof(EnhancedInput.SetDeviceCustom), "custom payloads come from C#, as for inject")]
[assembly: ScriptIgnore(typeof(InputDeviceInfo), nameof(InputDeviceInfo.Backend), "InputBackend is a plain C# class")]
[assembly: ScriptIgnore(typeof(InputDeviceInfo), nameof(InputDeviceInfo.Layout), "InputDeviceLayout is a plain C# class")]
[assembly: ScriptIgnore(typeof(InputUserView), nameof(InputUserView.PointerRayProjector), "a C# delegate; scripts set the camera (set_camera) or the overrides")]
[assembly: ScriptIgnore(typeof(InputUserProfiles), nameof(InputUserProfiles.Current), "InputProfile is a plain C# object; scripts save, load and apply profiles by path or name")]
[assembly: ScriptIgnore(typeof(InputUserHaptics), nameof(InputUserHaptics.Output), "IHapticsOutput is a C# interface (tests and tools capture output in C#)")]
[assembly: ScriptIgnore(typeof(InputUserDiagnostics), nameof(InputUserDiagnostics.GetModifierMemory), "ModifierMemory is a plain C# object")]
[assembly: ScriptIgnore(typeof(InputUserDiagnostics), nameof(InputUserDiagnostics.HardwareMonitor), "InputChannelMonitor is a plain C# object; scripts start and stop it")]
[assembly: ScriptIgnore(typeof(InputUserDiagnostics), nameof(InputUserDiagnostics.Profiler), "InputProfiler is a plain C# object; scripts save its profile (stop_profiling(path))")]
[assembly: ScriptIgnore(typeof(InputUserDiagnostics), nameof(InputUserDiagnostics.ReadRaw), "SourceKey is a C# struct")]
[assembly: ScriptIgnore(typeof(InputUserPrompts), nameof(InputUserPrompts.DeviceSwitched), "a C# event; scripts have the InputDeviceChanged signal")]
[assembly: ScriptIgnore(typeof(InputUserRebinding), nameof(InputUserRebinding.RebindCompleted), "a C# event; scripts get each result from its call")]
[assembly: ScriptIgnore(typeof(RuleScope), nameof(RuleScope.Allowed), "the actions a rule may read, set by its condition before the rule runs")]
[assembly: ScriptIgnore(typeof(TouchControl), nameof(TouchControl.MousePointer), "a constant (-100); scripts compare pointer ids with it by value")]

// The enums scripts pass as ints, by their names in gei.gd (class GEI): GEI.ConflictPolicy.SWAP rather than 2. Short names
// where the C# one is long only because C# has no namespaces of its own for them.
[assembly: ScriptEnum(typeof(ActionEvents), "ActionEvents")]
[assembly: ScriptEnum(typeof(ActionOverrideFields), "ActionOverrideFields")]
[assembly: ScriptEnum(typeof(ActionValueFlags), "ActionValueFlags")]
[assembly: ScriptEnum(typeof(ActionValueKind), "ActionValueKind")]
[assembly: ScriptEnum(typeof(BindingOverrideFields), "BindingOverrideFields")]
[assembly: ScriptEnum(typeof(CalibrationTarget), "CalibrationTarget")]
[assembly: ScriptEnum(typeof(RebindConflictPolicy), "ConflictPolicy")]
[assembly: ScriptEnum(typeof(ConflictScope), "ConflictScope")]
[assembly: ScriptEnum(typeof(ContactPhase), "ContactPhase")]
[assembly: ScriptEnum(typeof(ContextConflict), "ContextConflict")]
[assembly: ScriptEnum(typeof(ControllerFamily), "ControllerFamily")]
[assembly: ScriptEnum(typeof(ControllerFeatures), "ControllerFeatures")]
[assembly: ScriptEnum(typeof(ControllerFamilies), "ControllerFamilies")]
[assembly: ScriptEnum(typeof(InputDeviceKind), "DeviceKind")]
[assembly: ScriptEnum(typeof(DeviceRole), "DeviceRole")]
[assembly: ScriptEnum(typeof(InputEndReason), "EndReason")]
[assembly: ScriptEnum(typeof(InputEdges), "InputEdges")]
[assembly: ScriptEnum(typeof(InputLoop), "InputLoop")]
[assembly: ScriptEnum(typeof(IntakeStage), "IntakeStage")]
[assembly: ScriptEnum(typeof(JoypadStyle), "JoypadStyle")]
[assembly: ScriptEnum(typeof(KeyMatch), "KeyMatch")]
[assembly: ScriptEnum(typeof(ProfileLoadStatus), "ProfileLoadStatus")]
[assembly: ScriptEnum(typeof(ReadStatus), "ReadStatus")]
[assembly: ScriptEnum(typeof(RebindCaptureStatus), "RebindCaptureStatus")]
[assembly: ScriptEnum(typeof(InputRouteConflictReason), "RouteConflictReason")]
[assembly: ScriptEnum(typeof(TickMode), "TickMode")]
[assembly: ScriptEnum(typeof(TrackingFlags), "TrackingFlags")]
[assembly: ScriptEnum(typeof(TrackingState), "TrackingState")]
[assembly: ScriptEnum(typeof(TriggerPhase), "TriggerPhase")]
[assembly: ScriptEnum(typeof(TriggerResistanceMode), "TriggerResistanceMode")]
[assembly: ScriptEnum(typeof(TriggerSide), "TriggerSide")]
[assembly: ScriptEnum(typeof(InputUserNodeRoute), "UserNodeRoute")]
[assembly: ScriptEnum(typeof(ValueAccumulation), "ValueAccumulation")]

// InputUser's typed overloads: scripts pass one Variant (by the action's kind, or a control's numbers), through the
// overload that takes any value (ActionValue, Vector4) and its internal adapter (Via).
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.Inject), "a typed overload: scripts pass any value to inject")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.BeginInjection), "a typed overload: scripts pass any value to begin_injection")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.SetVirtualControl), "a typed overload: scripts pass any value to set_virtual_control")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.AddToVirtualControl), "a typed overload: scripts pass any value to add_to_virtual_control")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.HoldVirtualControl), "a typed overload: scripts pass any value to hold_virtual_control")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.OnTriggered), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.OnStarted), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.OnOngoing), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.OnCompleted), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputUser), nameof(InputUser.OnCanceled), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.BeginInjection), "a typed overload: scripts pass any value to begin_injection")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.HoldVirtualControl), "a typed overload: scripts pass any value to hold_virtual_control")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.OnTriggered), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.OnStarted), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.OnOngoing), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.OnCompleted), "a callback without arguments: scripts' callables take none")]
[assembly: ScriptIgnore(typeof(InputScope), nameof(InputScope.OnCanceled), "a callback without arguments: scripts' callables take none")]

// Adapters: an action parameter is a Variant in scripts (the resource, its id or its name), resolved by the reader's
// ScriptAction, which reports an unknown one; a snapshot reaches scripts as its dictionary.
[assembly: ScriptParameter(typeof(EnhancedInputAction), "ScriptAction")]
[assembly: ScriptReturn(typeof(ActionSnapshot), "ScriptValues.SnapshotData")]
[assembly: ScriptReturn(typeof(ActionValue), "ScriptValues.ValueData")]
[assembly: ScriptReturn(typeof(InputSample), "ScriptValues.SampleData")]
[assembly: ScriptReturn(typeof(TriggerProgress), "ScriptValues.ProgressData")]
[assembly: ScriptReturn(typeof(InputUserId), "ScriptValues.IdText")]
[assembly: ScriptReturn(typeof(int?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(float?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(Godot.Vector2?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(Godot.Basis?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(Godot.Transform2D?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(JoypadStyle?), "ScriptValues.OrNull")]
[assembly: ScriptReturn(typeof(RebindSlot), "InputUserRebinding.SlotData")]
[assembly: ScriptReturn(typeof(RebindResult), "InputUserRebinding.ResultData")]

// Converters (D5, shared): a context is the resource, its id or its name; a priority is a whole number or null (its
// default); options are null or a Dictionary of known keys; an end reason is its int or its name. Each throws an
// ArgumentException for a value it refuses, which the binding reports (D7).
[assembly: ScriptParameter(typeof(EnhancedInputMappingContext), "ScriptContext")]
[assembly: ScriptParameter(typeof(int?), "ScriptReads.Priority")]
[assembly: ScriptParameter(typeof(ContextOptions?), "ScriptReads.Options")]
[assembly: ScriptParameter(typeof(InputEndReason), "ScriptReads.EndReasonOf")]
[assembly: ScriptParameter(typeof(float?), "ScriptReads.OptionalFloat")]
[assembly: ScriptParameter(typeof(Godot.Vector2?), "ScriptReads.OptionalVector2")]
[assembly: ScriptParameter(typeof(Godot.Basis?), "ScriptReads.OptionalBasis")]
[assembly: ScriptParameter(typeof(Godot.Transform2D?), "ScriptReads.OptionalTransform2D")]
[assembly: ScriptParameter(typeof(InputDeviceKind?), "ScriptReads.DeviceKindOrLast")]
[assembly: ScriptParameter(typeof(JoypadStyle?), "ScriptReads.OptionalJoypadStyle")]
