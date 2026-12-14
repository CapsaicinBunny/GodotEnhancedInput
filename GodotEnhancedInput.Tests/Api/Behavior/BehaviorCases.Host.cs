using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// The host (users, routes, devices, joypads, backend devices), routes and their conflicts, device records, and the
// adapter and helper nodes: InputUIAdapter, EnhancedInputContextNode, InputJoinAdapter, InputUserNode, the touch
// controls, InputDebugOverlay and InputTester.
public static partial class BehaviorCases
{
    // Every row of the area, its name marked with the area so it stays unique in the whole table.
    [CaseSet]
    private static IEnumerable<BehaviorCase> HostArea()
        => new[] { HostUsers(), UserOptions().Select(r => r with { Name = "options " + r.Name }), HostDevices(), HostIntake(), HostJoypads(), HostBackendDevices(), Routes().Select(r => r with { Name = "route " + r.Name }), RouteConflicts().Select(r => r with { Name = "conflict " + r.Name }), DeviceRecords().Select(r => r with { Name = "device " + r.Name }), Tester(), UIAdapter(), ContextNode(), JoinAndUserNodes(), Touch(), Overlay() }
            .SelectMany(rows => rows).Select(row => row with { Name = "host: " + row.Name });

    private static Window TreeRoot => ((SceneTree)Engine.GetMainLoop()).Root;

    private static T HostObj<T>(ParityWorld w, string name) where T : GodotObject => (T)w.Objects[name].AsGodotObject();

    // A GDScript change answers true where the C# call returns without throwing (docs/gdscript.md: "the changes
    // return false, with an error, for a value they cannot use").
    private static object Done(Action action)
    {
        action();
        return true;
    }

    // C# has no form taking this argument (it does not compile): the script must refuse it.
    private static object NoCSharpForm() => throw new ArgumentException("C# takes no such argument: it does not compile.");

    private const string XboxGuid = "030000005e040000e002000000007200";
    private const string DualSenseGuid = "030000004c050000e60c000000016800";

    /// <summary>A backend of the world's host with one device, "parity" 0, that can vibrate, light up and sense motion.</summary>
    private sealed class ParityBackend : InputBackend
    {
        public override string Name => "parity";

        public InputDeviceInfo Add(string type, int index, string name, string guid, ControllerFeatures features)
            => AddDevice(type, index, name, guid, features);

        public void Remove(string type, int index) => RemoveDevice(type, index);
    }

    private static ParityBackend WithWheel(ParityWorld w)
    {
        var backend = new ParityBackend();
        w.Host.AddBackend(backend);
        var wheel = backend.Add("parity", 0, "Parity Wheel", "parity-wheel",
            ControllerFeatures.Rumble | ControllerFeatures.Light | ControllerFeatures.MotionSensors);
        w.Add("wheel", wheel);
        return backend;
    }

    // The user reads the wheel: its throttle drives the world's throttle action.
    private static void UserOnWheel(ParityWorld w)
    {
        WithWheel(w);
        w.User.SetRoute(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
        w.User.PushContext(Make.Context("wheel", Make.Bind(w.Throttle, InputSource.ForDeviceControl("parity", "throttle"))));
    }

    // ------------------------------------------------------------------
    //  Users
    // ------------------------------------------------------------------

    // InputUserOptions' generated script properties (owner's Step 4 decision 1): each option set from C# and from a
    // script reads back the same and gives the user the same option (InputUserOptionsScriptTests checks what each does).
    private static IEnumerable<BehaviorCase> UserOptions()
    {
        static void Configured(ParityWorld w)
        {
            var action = Make.Action("opt_jump");
            var startup = Make.Context("opt_game", Make.Bind(action, Key.J));
            var config = new EnhancedInputConfig();
            config.Actions.Add(action);
            config.StartupContexts.Add(startup);
            w.Add("config", config);
            w.Add("startup", startup);
        }
        static InputUser Create(ParityWorld w, InputUserOptions o) => w.Host.CreateUser(InputRoute.Manual(), o);
        const string create = "var u = w.host.create_user(w.host.manual_route(), o)\n";

        yield return Case.Same("InputUserOptions.name", "name names the user",
            w => { var o = new InputUserOptions { Name = "p8" }; return new object[] { o.Name, Create(w, o).Name }; },
            "var o = InputUserOptions.new()\no.name = \"p8\"\n" + create + "return [o.name, u.get_name()]");
        yield return Case.Same("InputUserOptions.profile_id", "profile_id is the user's profile",
            w => { var o = new InputUserOptions { ProfileId = "gei_behavior_options" }; var u = Create(w, o); return new object[] { o.ProfileId, u.Profiles.Id, u.Profiles.IsIdPersistent }; },
            "var o = InputUserOptions.new()\no.profile_id = \"gei_behavior_options\"\n" + create + "return [o.profile_id, u.profiles.get_id(), u.profiles.is_id_persistent()]");
        yield return Case.Same("InputUserOptions.configuration", "configuration is the user's",
            w => { var o = new InputUserOptions { Configuration = HostObj<EnhancedInputConfig>(w, "config") }; var u = Create(w, o); return new object[] { o.Configuration, u.FindAction("opt_jump") }; },
            "var o = InputUserOptions.new()\no.configuration = w.config\n" + create + "return [o.configuration, u.find_action(\"opt_jump\")]",
            Configured);
        yield return Case.Same("InputUserOptions.activate_startup_contexts", "activate_startup_contexts off leaves the startup context off",
            w => { var o = new InputUserOptions { Configuration = HostObj<EnhancedInputConfig>(w, "config"), ActivateStartupContexts = false }; var u = Create(w, o); return new object[] { o.ActivateStartupContexts, u.GetContextPriority(HostObj<EnhancedInputMappingContext>(w, "startup")) }; },
            "var o = InputUserOptions.new()\no.configuration = w.config\no.activate_startup_contexts = false\n" + create + "return [o.activate_startup_contexts, u.get_context_priority(w.startup)]",
            Configured);
        yield return Case.Same("InputUserOptions.analog_sampling", "analog_sampling Latest",
            w => { var o = new InputUserOptions { AnalogSampling = AnalogSampling.Latest }; return new object[] { o.AnalogSampling, Create(w, o) != null }; },
            "var o = InputUserOptions.new()\no.analog_sampling = GEI.AnalogSampling.LATEST\n" + create + "return [o.analog_sampling, u != null]");
        yield return Case.Same("InputUserOptions.mirrors_to_input_map", "mirrors_to_input_map on",
            w => { var o = new InputUserOptions { MirrorsToInputMap = true }; return o.MirrorsToInputMap; },
            "var o = InputUserOptions.new()\no.mirrors_to_input_map = true\nreturn o.mirrors_to_input_map");
        yield return Case.Same("InputUserOptions.route_game_action_events", "route_game_action_events off",
            w => { var o = new InputUserOptions { RouteGameActionEvents = false }; return new object[] { o.RouteGameActionEvents, Create(w, o) != null }; },
            "var o = InputUserOptions.new()\no.route_game_action_events = false\n" + create + "return [o.route_game_action_events, u != null]");
    }

    private static IEnumerable<BehaviorCase> HostUsers()
    {
        static void UserHoldsPad(ParityWorld w) => w.User.SetRoute(InputRoute.ForDevices(w.Pad));

        yield return Case.Same("EnhancedInput.create_user", "create_user with a manual route",
            w => w.Host.CreateUser(InputRoute.Manual(), null), "return w.host.create_user(w.host.manual_route(), null)");
        yield return Case.Same("EnhancedInput.create_user", "create_user with a free pad",
            w => w.Host.CreateUser(InputRoute.ForDevices(w.Pad2), null), "return w.host.create_user(w.host.device_route([w.pad2]), null)",
            UserHoldsPad);
        yield return Case.Same("EnhancedInput.create_user", "create_user with options",
            w => w.Host.CreateUser(InputRoute.Manual(), HostObj<InputUserOptions>(w, "options")),
            "return w.host.create_user(w.host.manual_route(), w.options)",
            w => w.Add("options", new InputUserOptions { Name = "p3", ProfileId = ParityWorld.ProfileId }));
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses a pad another user claims",
            w => w.Host.CreateUser(InputRoute.ForDevices(w.Pad), null), "return w.host.create_user(w.host.device_route([w.pad]), null)",
            UserHoldsPad);
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses an overlapping filter",
            w => w.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad), null),
            "return w.host.create_user(w.host.device_route(\"any_joypad\"), null)",
            w => w.User.SetRoute(InputRoute.ForDevices(DeviceFilter.AnyJoypad)));
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses no route",
            w => w.Host.CreateUser(null, null), "return w.host.create_user(null, null)");
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses an empty route",
            w => w.Host.CreateUser(HostObj<InputRoute>(w, "empty"), null), "return w.host.create_user(w.empty, null)",
            w => w.Add("empty", new InputRoute()));
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses another host's pad",
            w => w.Host.CreateUser(InputRoute.ForDevices(HostObj<InputDeviceInfo>(w, "alien")), null),
            "return w.host.create_user(w.host.device_route([w.alien]), null)", AlienPad);
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses polling the InputMap off the main host",
            w => w.Host.CreateUser(InputRoute.ForDevices(w.Pad2).WithInputMap(), null),
            "return w.host.create_user(w.host.device_route([w.pad2]).with_input_map(), null)");
        yield return Case.Same("EnhancedInput.create_user", "create_user refuses mirroring off the main host",
            w => w.Host.CreateUser(InputRoute.Manual(), HostObj<InputUserOptions>(w, "options")),
            "return w.host.create_user(w.host.manual_route(), w.options)",
            w => w.Add("options", new InputUserOptions { MirrorsToInputMap = true }));

        yield return Case.Same("EnhancedInput.get_users", "get_users leaves closed users out",
            w => w.Host.Users, "return w.host.get_users()",
            w => w.Host.CreateUser(InputRoute.Manual()).Close());
        yield return Case.Same("EnhancedInput.get_user", "get_user by id",
            w => w.Host.GetUser(w.Other.Id), "return w.host.get_user(w.other.get_id())");
        yield return Case.Same("EnhancedInput.get_user", "get_user of a closed user",
            w => w.Host.GetUser(w.Other.Id), "return w.host.get_user(w.other.get_id())", w => w.Other.Close());
        yield return Case.Same("EnhancedInput.get_user", "get_user of an unknown id",
            w => w.Host.GetUser(default), "return w.host.get_user(\"user 99.1@1\")");
        yield return Case.Same("EnhancedInput.get_user", "get_user of no id",
            w => w.Host.GetUser(default), "return w.host.get_user(\"\")");
        yield return Case.Same("EnhancedInput.get_user", "get_user of another host's user",
            w => w.Host.GetUser(HostObj<InputUser>(w, "alien_user").Id), "return w.host.get_user(w.alien_user.get_id())",
            w =>
            {
                AlienPad(w);
                w.Add("alien_user", HostObj<EnhancedInput>(w, "alien_host").CreateUser(InputRoute.Manual()));
            });
    }

    // A pad of a second host, which the world's host does not know.
    private static void AlienPad(ParityWorld w)
    {
        var alien = w.Own(new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual });
        alien.NotifyJoypadConnection(5, true, "alien-pad", "alien-serial", "Alien");
        w.Add("alien", alien.GetJoypadDevice(5)).Add("alien_host", alien);
    }

    // ------------------------------------------------------------------
    //  Devices of the host
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> HostDevices()
    {
        static void UserHoldsPad(ParityWorld w) => w.User.SetRoute(InputRoute.ForDevices(w.Pad));

        yield return Case.Same("EnhancedInput.get_devices", "get_devices lists every device",
            w => w.Host.Devices, "return w.host.get_devices()");
        yield return Case.Same("EnhancedInput.get_devices", "get_devices keeps a disconnected pad",
            w => w.Host.Devices.Select(d => d.Id + (d.IsDeviceConnected ? "" : " (gone)")).ToList(),
            "var out := []\nfor d in w.host.get_devices():\n\tout.append(d.get_id() + (\"\" if d.is_device_connected() else \" (gone)\"))\nreturn out",
            w => w.Host.NotifyJoypadConnection(1, false));
        yield return Case.Same("EnhancedInput.get_device", "get_device by id",
            w => w.Host.GetDevice("joypad:parity-pad:parity-serial-1"), "return w.host.get_device(\"joypad:parity-pad:parity-serial-1\")");
        yield return Case.Same("EnhancedInput.get_device", "get_device keyboard",
            w => w.Host.GetDevice("keyboard_mouse"), "return w.host.get_device(\"keyboard_mouse\")");
        yield return Case.Same("EnhancedInput.get_device", "get_device of an unknown id",
            w => w.Host.GetDevice("joypad:nothing"), "return w.host.get_device(\"joypad:nothing\")");
        yield return Case.Same("EnhancedInput.get_device", "get_device of no id",
            w => w.Host.GetDevice(""), "return w.host.get_device(\"\")");
        yield return Case.Same("EnhancedInput.get_joypad_device", "get_joypad_device by index",
            w => w.Host.GetJoypadDevice(1), "return w.host.get_joypad_device(1)");
        yield return Case.Same("EnhancedInput.get_joypad_device", "get_joypad_device of a disconnected pad",
            w => w.Host.GetJoypadDevice(1)?.Id + " " + w.Host.GetJoypadDevice(1)?.IsDeviceConnected,
            "var d = w.host.get_joypad_device(1)\nreturn d.get_id() + \" \" + str(d.is_device_connected()).capitalize()",
            w => w.Host.NotifyJoypadConnection(1, false));
        yield return Case.Same("EnhancedInput.get_joypad_device", "get_joypad_device of an unused index",
            w => w.Host.GetJoypadDevice(7), "return w.host.get_joypad_device(7)");
        yield return Case.Same("EnhancedInput.get_joypad_device", "get_joypad_device of a negative index",
            w => w.Host.GetJoypadDevice(-1), "return w.host.get_joypad_device(-1)");
        yield return Case.Same("EnhancedInput.get_custom_device", "get_custom_device by type and index",
            w => w.Host.GetCustomDevice("parity", 0), "return w.host.get_custom_device(\"parity\", 0)", w => WithWheel(w));
        yield return Case.Same("EnhancedInput.get_custom_device", "get_custom_device of a removed device",
            w => w.Host.GetCustomDevice("parity", 0)?.IsDeviceConnected, "return w.host.get_custom_device(\"parity\", 0).is_device_connected()",
            w => WithWheel(w).Remove("parity", 0));
        yield return Case.Same("EnhancedInput.get_custom_device", "get_custom_device of an unknown type",
            w => w.Host.GetCustomDevice("pedals", 0), "return w.host.get_custom_device(\"pedals\", 0)", w => WithWheel(w));
        yield return Case.Same("EnhancedInput.get_custom_device", "get_custom_device of an unused index",
            w => w.Host.GetCustomDevice("parity", 3), "return w.host.get_custom_device(\"parity\", 3)", w => WithWheel(w));
        yield return Case.Same("EnhancedInput.get_custom_device", "get_custom_device of no type",
            w => w.Host.GetCustomDevice("", 0), "return w.host.get_custom_device(\"\", 0)", w => WithWheel(w));

        yield return Case.Same("EnhancedInput.get_device_users", "get_device_users of a claimed pad",
            w => w.Host.GetDeviceUsers(w.Pad), "return w.host.get_device_users(w.pad)", UserHoldsPad);
        yield return Case.Same("EnhancedInput.get_device_users", "get_device_users by filter",
            w => w.Host.GetDeviceUsers(w.Pad2), "return w.host.get_device_users(w.pad2)",
            w =>
            {
                UserHoldsPad(w);
                w.Other.SetRoute(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            });
        yield return Case.Same("EnhancedInput.get_device_users", "get_device_users of no device",
            w => w.Host.GetDeviceUsers(null), "return w.host.get_device_users(null)", UserHoldsPad);
        yield return Case.Same("EnhancedInput.get_device_users", "get_device_users of the keyboard with manual routes",
            w => w.Host.GetDeviceUsers(w.Keyboard), "return w.host.get_device_users(w.keyboard)");

        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device moves a pad",
            w => Done(() => w.Host.TransferDevice(w.Pad, w.Other)), "return w.host.transfer_device(w.pad, w.other)",
            w =>
            {
                UserHoldsPad(w);
                w.Other.SetRoute(InputRoute.ForDevices(w.Pad2));
                w.Press(w.User, Key.Space, true);
            });
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses a manual user",
            w => Done(() => w.Host.TransferDevice(w.Pad, w.Other)), "return w.host.transfer_device(w.pad, w.other)", UserHoldsPad);
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses the keyboard",
            w => Done(() => w.Host.TransferDevice(w.Keyboard, w.Other)), "return w.host.transfer_device(w.keyboard, w.other)",
            w => w.Other.SetRoute(InputRoute.ForDevices(w.Pad2)));
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses no device",
            w => Done(() => w.Host.TransferDevice(null, w.Other)), "return w.host.transfer_device(null, w.other)",
            w => w.Other.SetRoute(InputRoute.ForDevices(w.Pad2)));
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses no user",
            w => Done(() => w.Host.TransferDevice(w.Pad, null)), "return w.host.transfer_device(w.pad, null)");
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses a closed user",
            w => Done(() => w.Host.TransferDevice(w.Pad, w.Other)), "return w.host.transfer_device(w.pad, w.other)",
            w =>
            {
                w.Other.SetRoute(InputRoute.ForDevices(w.Pad2));
                w.Other.Close();
            });
        yield return Case.Same("EnhancedInput.transfer_device", "transfer_device refuses another host's pad",
            w => Done(() => w.Host.TransferDevice(HostObj<InputDeviceInfo>(w, "alien"), w.Other)), "return w.host.transfer_device(w.alien, w.other)",
            w =>
            {
                AlienPad(w);
                w.Other.SetRoute(InputRoute.ForDevices(w.Pad2));
            });

        yield return Case.Same("EnhancedInput.verify_connected_devices", "verify_connected_devices drops pads Godot does not report",
            w => Case.Do(w.Host.VerifyConnectedDevices), "return w.host.verify_connected_devices()",
            UserHoldsPad, observe: w => new[] { w.Pad.IsDeviceConnected, w.Pad2.IsDeviceConnected });
    }

    // ------------------------------------------------------------------
    //  Events, ticks, frames
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> HostIntake()
    {
        static void PadEvent(ParityWorld w) => w.Add("pad_a", new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
        static void UserHoldsPad(ParityWorld w)
        {
            PadEvent(w);
            w.User.SetRoute(InputRoute.ForDevices(w.Pad));
        }
        static object FeedAndTick(ParityWorld w, InputEvent e)
        {
            bool taken = w.Host.FeedEvent(e);
            w.Tick();
            return taken;
        }

        yield return Case.Same("EnhancedInput.feed_event", "feed_event reaches the pad's user",
            w => FeedAndTick(w, HostObj<InputEvent>(w, "pad_a")), "var taken = w.host.feed_event(w.pad_a)\nw.host.tick(1.0 / 60)\nreturn taken",
            UserHoldsPad);
        yield return Case.Same("EnhancedInput.feed_event", "feed_event of an unclaimed pad",
            w => FeedAndTick(w, HostObj<InputEvent>(w, "pad_a")), "var taken = w.host.feed_event(w.pad_a)\nw.host.tick(1.0 / 60)\nreturn taken",
            PadEvent);
        yield return Case.Same("EnhancedInput.feed_event", "feed_event of a capture",
            w => FeedAndTick(w, HostObj<InputEvent>(w, "pad_a")), "var taken = w.host.feed_event(w.pad_a)\nw.host.tick(1.0 / 60)\nreturn taken",
            w =>
            {
                UserHoldsPad(w);
                var rebindable = Make.Bind(w.Jump, InputSource.ForJoyButton(JoyButton.B));
                rebindable.RebindId = "jump_pad";
                w.User.PushContext(Make.Context("rebind", rebindable));
                w.User.Rebinding.BeginCapture("jump_pad");
            });
        yield return Case.Same("EnhancedInput.feed_event", "feed_event of no event",
            w => w.Host.FeedEvent(null), "return w.host.feed_event(null)", UserHoldsPad);

        yield return Case.Same("EnhancedInput.tick", "tick evaluates fed input",
            w => Case.Do(() => w.Host.Tick(0.25)), "return w.host.tick(0.25)",
            w => w.User.Feed(Rig.KeyEvent(Key.Space, true)));

        yield return Case.Same("EnhancedInput.describe_state", "describe_state of every action",
            w => w.Host.DescribeState(false), "return w.host.describe_state(false)", w => w.Press(w.User, Key.Space, true));
        yield return Case.Same("EnhancedInput.describe_state", "describe_state of active actions",
            w => w.Host.DescribeState(true), "return w.host.describe_state(true)", w => w.Press(w.User, Key.Space, true));

        static object Frame(ParityWorld w) => w.User.Process.WasPressed(w.Jump);
        yield return Case.Same("EnhancedInput.publish_frames", "publish_frames process",
            w => Done(() => w.Host.PublishFrames(InputLoop.Process)), "return w.host.publish_frames(1)",
            w =>
            {
                _ = w.User.Process.WasPressed(w.Jump);   // the user reads its process view
                w.Press(w.User, Key.Space, true);
            }, observe: Frame);
        yield return Case.Same("EnhancedInput.publish_frames", "publish_frames physics",
            w => Done(() => w.Host.PublishFrames(InputLoop.Physics)), "return w.host.publish_frames(0)",
            w =>
            {
                _ = w.User.Physics.WasPressed(w.Jump);
                w.Press(w.User, Key.Space, true);
            }, observe: w => w.User.Physics.WasPressed(w.Jump));
        yield return Case.Same("EnhancedInput.publish_frames", "publish_frames refuses an unknown loop",
            w => Done(() => w.Host.PublishFrames((InputLoop)7)), "return w.host.publish_frames(7)");

        static void Held(ParityWorld w) => w.Press(w.User, Key.Space, true);
        static object ResetAndTick(ParityWorld w, InputEndReason reason)
        {
            w.Host.ResetAllInput(reason);
            w.Tick();
            return true;
        }
        yield return Case.Same("EnhancedInput.reset_all_input", "reset_all_input with null",
            w => ResetAndTick(w, InputEndReason.Cleared), "var ok = w.host.reset_all_input(null)\nw.host.tick(1.0 / 60)\nreturn ok", Held);
        yield return Case.Same("EnhancedInput.reset_all_input", "reset_all_input by number",
            w => ResetAndTick(w, InputEndReason.FocusLost), "var ok = w.host.reset_all_input(2)\nw.host.tick(1.0 / 60)\nreturn ok", Held);
        yield return Case.Same("EnhancedInput.reset_all_input", "reset_all_input by name",
            w => ResetAndTick(w, InputEndReason.DeviceReassigned),
            "var ok = w.host.reset_all_input(\"DeviceReassigned\")\nw.host.tick(1.0 / 60)\nreturn ok", Held);
        yield return Case.Same("EnhancedInput.reset_all_input", "reset_all_input refuses an unknown number",
            w => ResetAndTick(w, (InputEndReason)99), "return w.host.reset_all_input(99)", Held);
        yield return Case.Same("EnhancedInput.reset_all_input", "reset_all_input refuses an unknown name",
            w => NoCSharpForm(), "return w.host.reset_all_input(\"nope\")", Held);

        yield return Case.Same("EnhancedInput.get_stuck_input_released", "get_stuck_input_released after a lost release",
            w => w.Host.StuckInputReleased, "return w.host.get_stuck_input_released()",
            w =>
            {
                TreeRoot.AddChild(w.Host);
                w.User.SetRoute(InputRoute.ForWindow(TreeRoot));
                w.Host.FeedEvent(Rig.KeyEvent(Key.Space, true));   // Godot itself never saw it held
                w.Tick();
                w.Tick();
            });

        yield return Case.Same("EnhancedInput.find_action", "find_action by name",
            w => w.Host.FindAction("fire")?.Name, "var a = w.host.find_action(\"fire\")\nreturn a.Name if a else null", WithConfiguration);
        yield return Case.Same("EnhancedInput.find_action", "find_action by id",
            w => w.Host.FindAction(w.Fire.Id)?.Name, "var a = w.host.find_action(w.fire.Id)\nreturn a.Name if a else null", WithConfiguration);
        yield return Case.Same("EnhancedInput.find_action", "find_action of an unknown name",
            w => w.Host.FindAction("nothing"), "return w.host.find_action(\"nothing\")", WithConfiguration);
        yield return Case.Same("EnhancedInput.find_action", "find_action of no name",
            w => w.Host.FindAction(""), "return w.host.find_action(\"\")", WithConfiguration);
        yield return Case.Same("EnhancedInput.find_action", "find_action of a name two actions share",
            w => w.Host.FindAction("fire") is not { } a ? "none" : a == w.Fire ? "the first" : "another",
            "var a = w.host.find_action(\"fire\")\nreturn \"none\" if a == null else \"the first\" if a == w.fire else \"another\"",
            w =>
            {
                WithConfiguration(w);
                w.Host.Configuration.Actions.Add(Make.Action("fire"));
            });
        yield return Case.Same("EnhancedInput.find_action", "find_action without a configuration",
            w => w.Host.FindAction("fire")?.Name, "var a = w.host.find_action(\"fire\")\nreturn a.Name if a else null");
    }

    private static void WithConfiguration(ParityWorld w)
        => w.Host.Configuration = new EnhancedInputConfig { Actions = new() { w.Jump, w.Fire } };

    // ------------------------------------------------------------------
    //  Joypads coming and going
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> HostJoypads()
    {
        // Two serial-less pads of one model, each a user's, both lost: one coming back could be either.
        static void TwoLost(ParityWorld w, ReconnectPolicy policy)
        {
            w.Host.ReconnectWithoutSerial = policy;
            w.Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            w.Host.NotifyJoypadConnection(3, true, XboxGuid, null, "Xbox Wireless Controller");
            w.Add("lost_a", w.Host.GetJoypadDevice(2)).Add("lost_b", w.Host.GetJoypadDevice(3));
            w.User.SetRoute(InputRoute.ForDevices(w.Host.GetJoypadDevice(2)));
            w.Other.SetRoute(InputRoute.ForDevices(w.Host.GetJoypadDevice(3)));
            w.Host.NotifyJoypadConnection(2, false);
            w.Host.NotifyJoypadConnection(3, false);
        }
        static void BackOnItsOwn(ParityWorld w)
        {
            TwoLost(w, ReconnectPolicy.Automatic);
            w.Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            w.Add("back", w.Host.GetJoypadDevice(2));
        }
        static void Waiting(ParityWorld w)
        {
            TwoLost(w, ReconnectPolicy.Ask);
            w.Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            w.Add("back", w.Host.GetJoypadDevice(2));
        }
        static object Routes(ParityWorld w) => new[] { w.User.Route.ToString(), w.Other.Route.ToString() };
        static InputDeviceInfo Back(ParityWorld w) => HostObj<InputDeviceInfo>(w, "back");

        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection of a new pad",
            w => Done(() => w.Host.NotifyJoypadConnection(2, true, "new-pad", "new-serial", "Pad 2")),
            "return w.host.notify_joypad_connection(2, true, \"new-pad\", \"new-serial\", \"Pad 2\")",
            observe: w => w.Host.GetJoypadDevice(2));
        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection with nothing known",
            w => Done(() => w.Host.NotifyJoypadConnection(2, true, null, null, null)),
            "return w.host.notify_joypad_connection(2, true, \"\", \"\", \"\")",
            observe: w => w.Host.GetJoypadDevice(2)?.Name);
        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection of a lost pad",
            w => Done(() => w.Host.NotifyJoypadConnection(0, false, null, null, null)),
            "return w.host.notify_joypad_connection(0, false, \"\", \"\", \"\")",
            w => w.User.SetRoute(InputRoute.ForDevices(w.Pad)), observe: w => w.Pad.IsDeviceConnected);
        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection of a pad back at another index",
            w => Done(() => w.Host.NotifyJoypadConnection(4, true, "parity-pad", "parity-serial-0", "Pad 0")),
            "return w.host.notify_joypad_connection(4, true, \"parity-pad\", \"parity-serial-0\", \"Pad 0\")",
            w =>
            {
                w.User.SetRoute(InputRoute.ForDevices(w.Pad));
                w.Host.NotifyJoypadConnection(0, false);
            }, observe: w => $"{w.Pad.Index} {w.Pad.PreviousIndex} {w.Pad.ConnectionCount}");
        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection of an ambiguous pad",
            w => Done(() => w.Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller")),
            "return w.host.notify_joypad_connection(2, true, \"" + XboxGuid + "\", \"\", \"Xbox Wireless Controller\")",
            w => TwoLost(w, ReconnectPolicy.Automatic), observe: Routes);
        yield return Case.Same("EnhancedInput.notify_joypad_connection", "notify_joypad_connection refuses a negative index",
            w => Done(() => w.Host.NotifyJoypadConnection(-1, true, "x", null, null)),
            "return w.host.notify_joypad_connection(-1, true, \"x\", \"\", \"\")");

        yield return Case.Same("EnhancedInput.get_reconnect_candidates", "get_reconnect_candidates of a pad back on its own",
            w => w.Host.GetReconnectCandidates(Back(w)), "return w.host.get_reconnect_candidates(w.back)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.get_reconnect_candidates", "get_reconnect_candidates of a waiting pad",
            w => w.Host.GetReconnectCandidates(Back(w)), "return w.host.get_reconnect_candidates(w.back)", Waiting);
        yield return Case.Same("EnhancedInput.get_reconnect_candidates", "get_reconnect_candidates of a certain pad",
            w => w.Host.GetReconnectCandidates(w.Pad), "return w.host.get_reconnect_candidates(w.pad)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.get_reconnect_candidates", "get_reconnect_candidates of no device",
            w => w.Host.GetReconnectCandidates(null), "return w.host.get_reconnect_candidates(null)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_pending", "is_joypad_reconnect_pending of a waiting pad",
            w => w.Host.IsJoypadReconnectPending(Back(w)), "return w.host.is_joypad_reconnect_pending(w.back)", Waiting);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_pending", "is_joypad_reconnect_pending of a pad back on its own",
            w => w.Host.IsJoypadReconnectPending(Back(w)), "return w.host.is_joypad_reconnect_pending(w.back)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_pending", "is_joypad_reconnect_pending of no device",
            w => w.Host.IsJoypadReconnectPending(null), "return w.host.is_joypad_reconnect_pending(null)", Waiting);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_correctable", "is_joypad_reconnect_correctable of a pad back on its own",
            w => w.Host.IsJoypadReconnectCorrectable(Back(w)), "return w.host.is_joypad_reconnect_correctable(w.back)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_correctable", "is_joypad_reconnect_correctable of a waiting pad",
            w => w.Host.IsJoypadReconnectCorrectable(Back(w)), "return w.host.is_joypad_reconnect_correctable(w.back)", Waiting);
        yield return Case.Same("EnhancedInput.is_joypad_reconnect_correctable", "is_joypad_reconnect_correctable of no device",
            w => w.Host.IsJoypadReconnectCorrectable(null), "return w.host.is_joypad_reconnect_correctable(null)", BackOnItsOwn);
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect corrects a pad back on its own",
            w => w.Host.ResolveJoypadReconnect(Back(w), w.Other), "return w.host.resolve_joypad_reconnect(w.back, w.other)",
            BackOnItsOwn, observe: Routes);
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect answers a waiting pad",
            w => w.Host.ResolveJoypadReconnect(Back(w), w.Other), "return w.host.resolve_joypad_reconnect(w.back, w.other)",
            Waiting, observe: Routes);
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect refuses a closed candidate",
            w => w.Host.ResolveJoypadReconnect(Back(w), w.Other), "return w.host.resolve_joypad_reconnect(w.back, w.other)",
            w =>
            {
                Waiting(w);
                w.Other.Close();
            });
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect refuses a user that is no candidate",
            w => w.Host.ResolveJoypadReconnect(Back(w), HostObj<InputUser>(w, "third")), "return w.host.resolve_joypad_reconnect(w.back, w.third)",
            w =>
            {
                Waiting(w);
                w.Add("third", w.Host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "p3" }));
            });
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect of a pad with no question",
            w => w.Host.ResolveJoypadReconnect(w.Pad, w.User), "return w.host.resolve_joypad_reconnect(w.pad, w.user)");
        yield return Case.Same("EnhancedInput.resolve_joypad_reconnect", "resolve_joypad_reconnect of no device",
            w => w.Host.ResolveJoypadReconnect(null, w.User), "return w.host.resolve_joypad_reconnect(null, w.user)", Waiting);
    }

    // ------------------------------------------------------------------
    //  Backend devices
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> HostBackendDevices()
    {
        static object SetAndTick(ParityWorld w, Vector4 value)
        {
            w.Host.SetDeviceControl("parity", 0, "throttle", value);
            w.Tick();
            return true;
        }
        static object Throttle(ParityWorld w) => w.User.Read(w.Throttle).ToString();

        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control with a number",
            w => SetAndTick(w, new Vector4(0.75f, 0, 0, 0)),
            "var ok = w.host.set_device_control(\"parity\", 0, \"throttle\", 0.75)\nw.host.tick(1.0 / 60)\nreturn ok",
            UserOnWheel, observe: Throttle);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control with a bool",
            w => SetAndTick(w, new Vector4(1, 0, 0, 0)),
            "var ok = w.host.set_device_control(\"parity\", 0, \"throttle\", true)\nw.host.tick(1.0 / 60)\nreturn ok",
            UserOnWheel, observe: Throttle);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control with a Vector3",
            w => SetAndTick(w, new Vector4(0.5f, 0.25f, 0.125f, 0)),
            "var ok = w.host.set_device_control(\"parity\", 0, \"throttle\", Vector3(0.5, 0.25, 0.125))\nw.host.tick(1.0 / 60)\nreturn ok",
            UserOnWheel, observe: Throttle);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control with a Quaternion",
            w => SetAndTick(w, new Vector4(0.6f, 0, 0, 0.8f)),
            "var ok = w.host.set_device_control(\"parity\", 0, \"throttle\", Quaternion(0.6, 0, 0, 0.8))\nw.host.tick(1.0 / 60)\nreturn ok",
            UserOnWheel, observe: Throttle);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control of an unclaimed device",
            w => Done(() => w.Host.SetDeviceControl("parity", 0, "throttle", new Vector4(1, 0, 0, 0))),
            "return w.host.set_device_control(\"parity\", 0, \"throttle\", 1.0)", w => WithWheel(w));
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control refuses no device type",
            w => Done(() => w.Host.SetDeviceControl("", 0, "throttle", new Vector4(1, 0, 0, 0))),
            "return w.host.set_device_control(\"\", 0, \"throttle\", 1.0)", UserOnWheel);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control refuses a negative index",
            w => Done(() => w.Host.SetDeviceControl("parity", -1, "throttle", new Vector4(1, 0, 0, 0))),
            "return w.host.set_device_control(\"parity\", -1, \"throttle\", 1.0)", UserOnWheel);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control refuses no control name",
            w => Done(() => w.Host.SetDeviceControl("parity", 0, "", new Vector4(1, 0, 0, 0))),
            "return w.host.set_device_control(\"parity\", 0, \"\", 1.0)", UserOnWheel);
        yield return Case.Same("EnhancedInput.set_device_control", "set_device_control refuses a string value",
            w => NoCSharpForm(), "return w.host.set_device_control(\"parity\", 0, \"throttle\", \"full\")", UserOnWheel);

        static void UserOnGrip(ParityWorld w)
        {
            WithWheel(w);
            var grip = Make.Action("grip", ActionValueKind.Axis3D);
            w.Add("grip", grip);
            w.User.SetRoute(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            w.User.PushContext(Make.Context("grip", Make.Bind(grip, InputSource.ForDeviceControl("parity", "grip/position"))));
        }
        static object Grip(ParityWorld w) => w.User.Read(HostObj<EnhancedInputAction>(w, "grip")).ToString();
        yield return Case.Same("EnhancedInput.set_device_pose", "set_device_pose commits a pose",
            w =>
            {
                w.Host.SetDevicePose("parity", 0, "grip", new InputPose { Position = new Vector3(1, 2, 3), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation });
                w.Tick();
                return true;
            },
            "var ok = w.host.set_device_pose(\"parity\", 0, \"grip\", {\"position\": Vector3(1, 2, 3), \"rotation\": Quaternion.IDENTITY, \"tracking\": 3})\nw.host.tick(1.0 / 60)\nreturn ok",
            UserOnGrip, observe: Grip);
        yield return Case.Same("EnhancedInput.set_device_pose", "set_device_pose refuses no pose name",
            w => Done(() => w.Host.SetDevicePose("parity", 0, "", default)),
            "return w.host.set_device_pose(\"parity\", 0, \"\", {})", UserOnGrip);
        yield return Case.Same("EnhancedInput.set_device_pose", "set_device_pose refuses a negative index",
            w => Done(() => w.Host.SetDevicePose("parity", -2, "grip", default)),
            "return w.host.set_device_pose(\"parity\", -2, \"grip\", {})", UserOnGrip);
        yield return Case.Same("EnhancedInput.set_device_pose", "set_device_pose refuses a key of the wrong type",
            w => NoCSharpForm(), "return w.host.set_device_pose(\"parity\", 0, \"grip\", {\"position\": \"here\"})", UserOnGrip);
    }

    // ------------------------------------------------------------------
    //  Routes
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> Routes()
    {
        static void WithWindow(ParityWorld w)
        {
            var window = w.Own(new Window { Name = "parity_window" });
            var region = w.Own(new Control { Name = "parity_region" });
            w.Add("window", window).Add("region", region);
        }
        static Window Win(ParityWorld w) => HostObj<Window>(w, "window");

        yield return Case.Same("EnhancedInput.manual_route", "manual_route",
            w => InputRoute.Manual(), "return w.host.manual_route()");

        // The Godot InputMap mirroring, on the host (D4): InputMapBridge's statics. The setting is global: each row
        // puts it back.
        yield return Case.Same("EnhancedInput.is_input_map_mirroring", "is_input_map_mirroring",
            w => InputMapBridge.Enabled, "return w.host.is_input_map_mirroring()");
        yield return Case.Many(new[] { "EnhancedInput.set_input_map_mirroring", "EnhancedInput.is_input_map_mirroring" }, "set_input_map_mirroring off and on",
            w =>
            {
                bool was = InputMapBridge.Enabled;
                InputMapBridge.Enabled = false;
                bool off = InputMapBridge.Enabled;
                InputMapBridge.Enabled = was;
                return new object[] { off, InputMapBridge.Enabled };
            },
            "var was: bool = w.host.is_input_map_mirroring()\nw.host.set_input_map_mirroring(false)\nvar off: bool = w.host.is_input_map_mirroring()\n"
            + "w.host.set_input_map_mirroring(was)\nreturn [off, w.host.is_input_map_mirroring()]");
        yield return Case.Same("EnhancedInput.get_mirrored_strength", "get_mirrored_strength of a Godot action nothing presses",
            w => InputMapBridge.GetMirroredStrength("ui_accept"), "return w.host.get_mirrored_strength(\"ui_accept\")");
        yield return Case.Same("EnhancedInput.get_mirrored_strength", "get_mirrored_strength of no name",
            w => InputMapBridge.GetMirroredStrength(""), "return w.host.get_mirrored_strength(\"\")");
        yield return Case.Same("EnhancedInput.window_route", "window_route",
            w => InputRoute.ForWindow(Win(w)), "return w.host.window_route(w.window)", WithWindow);
        yield return Case.Same("EnhancedInput.window_route", "window_route refuses no window",
            w => InputRoute.ForWindow(null), "return w.host.window_route(null)");
        yield return Case.Same("EnhancedInput.device_route", "device_route of pads",
            w => InputRoute.ForDevices(w.Pad, w.Pad2), "return w.host.device_route([w.pad, w.pad2])");
        yield return Case.Same("EnhancedInput.device_route", "device_route of no pads",
            w => InputRoute.ForDevices(), "return w.host.device_route([])");
        foreach (var (name, filter) in new[] { ("any_joypad", DeviceFilter.AnyJoypad), ("unclaimed_joypads", DeviceFilter.UnclaimedJoypads),
                                               ("any_xr", DeviceFilter.AnyXR), ("any_backend_device", DeviceFilter.AnyBackendDevice) })
            yield return Case.Same("EnhancedInput.device_route", $"device_route of the filter {name}",
                w => InputRoute.ForDevices(filter), $"return w.host.device_route(\"{name}\")");
        yield return Case.Same("EnhancedInput.device_route", "device_route refuses an unknown filter",
            w => InputRoute.ForDevices((DeviceFilter)99), "return w.host.device_route(\"every_pad\")");
        yield return Case.Same("EnhancedInput.device_route", "device_route refuses the keyboard",
            w => InputRoute.ForDevices(w.Keyboard), "return w.host.device_route([w.keyboard])");
        yield return Case.Same("EnhancedInput.device_route", "device_route refuses a null device",
            w => InputRoute.ForDevices(w.Pad, null), "return w.host.device_route([w.pad, null])");
        yield return Case.Same("EnhancedInput.device_route", "device_route refuses a number",
            w => NoCSharpForm(), "return w.host.device_route(3)");

        yield return Case.Same("InputRoute.with_devices", "with_devices adds pads",
            w => InputRoute.ForDevices(w.Pad).WithDevices(w.Pad2), "return w.host.device_route([w.pad]).with_devices([w.pad2])");
        yield return Case.Same("InputRoute.with_devices", "with_devices refuses a manual route",
            w => InputRoute.Manual().WithDevices(w.Pad), "return w.host.manual_route().with_devices([w.pad])");
        yield return Case.Same("InputRoute.with_devices", "with_devices refuses the keyboard",
            w => InputRoute.ForDevices(w.Pad).WithDevices(w.Keyboard), "return w.host.device_route([w.pad]).with_devices([w.keyboard])");
        yield return Case.Same("InputRoute.with_filter", "with_filter on a window route",
            w => InputRoute.ForWindow(Win(w)).WithDevices(DeviceFilter.UnclaimedJoypads),
            "return w.host.window_route(w.window).with_filter(\"unclaimed_joypads\")", WithWindow);
        yield return Case.Same("InputRoute.with_filter", "with_filter refuses an unknown filter",
            w => InputRoute.ForWindow(Win(w)).WithDevices((DeviceFilter)99), "return w.host.window_route(w.window).with_filter(\"pads\")", WithWindow);
        yield return Case.Same("InputRoute.with_filter", "with_filter refuses a manual route",
            w => InputRoute.Manual().WithDevices(DeviceFilter.AnyJoypad), "return w.host.manual_route().with_filter(\"any_joypad\")");
        yield return Case.Same("InputRoute.without_devices", "without_devices drops a pad",
            w => InputRoute.ForDevices(w.Pad, w.Pad2).WithoutDevices(w.Pad), "return w.host.device_route([w.pad, w.pad2]).without_devices([w.pad])");
        yield return Case.Same("InputRoute.without_devices", "without_devices ignores a pad it does not claim",
            w => InputRoute.ForDevices(w.Pad).WithoutDevices(w.Pad2), "return w.host.device_route([w.pad]).without_devices([w.pad2])");
        yield return Case.Same("InputRoute.without_devices", "without_devices ignores null",
            w => InputRoute.ForDevices(w.Pad).WithoutDevices(new InputDeviceInfo[] { null }), "return w.host.device_route([w.pad]).without_devices([null])");
        yield return Case.Same("InputRoute.replace", "replace swaps a pad in place",
            w => InputRoute.ForDevices(w.Pad, HostObj<InputDeviceInfo>(w, "wheel")).Replace(w.Pad, w.Pad2),
            "return w.host.device_route([w.pad, w.wheel]).replace(w.pad, w.pad2)", w => WithWheel(w));
        yield return Case.Same("InputRoute.replace", "replace refuses a pad it does not claim",
            w => InputRoute.ForDevices(w.Pad).Replace(w.Pad2, w.Pad), "return w.host.device_route([w.pad]).replace(w.pad2, w.pad)");
        yield return Case.Same("InputRoute.replace", "replace refuses the keyboard",
            w => InputRoute.ForDevices(w.Pad).Replace(w.Pad, w.Keyboard), "return w.host.device_route([w.pad]).replace(w.pad, w.keyboard)");
        yield return Case.Same("InputRoute.replace", "replace refuses no device",
            w => InputRoute.ForDevices(w.Pad).Replace(w.Pad, null), "return w.host.device_route([w.pad]).replace(w.pad, null)");
        yield return Case.Same("InputRoute.shared", "shared",
            w => InputRoute.ForDevices(w.Pad).Shared(), "return w.host.device_route([w.pad]).shared()");
        yield return Case.Same("InputRoute.with_pointer_region", "with_pointer_region",
            w => InputRoute.ForWindow(Win(w)).WithPointerRegion(HostObj<Control>(w, "region")),
            "return w.host.window_route(w.window).with_pointer_region(w.region)", WithWindow);
        yield return Case.Same("InputRoute.with_pointer_region", "with_pointer_region refuses a route with no window",
            w => InputRoute.ForDevices(w.Pad).WithPointerRegion(HostObj<Control>(w, "region")),
            "return w.host.device_route([w.pad]).with_pointer_region(w.region)", WithWindow);
        yield return Case.Same("InputRoute.with_pointer_region", "with_pointer_region refuses no region",
            w => InputRoute.ForWindow(Win(w)).WithPointerRegion(null), "return w.host.window_route(w.window).with_pointer_region(null)", WithWindow);
        yield return Case.Same("InputRoute.with_input_map", "with_input_map",
            w => InputRoute.ForDevices(w.Pad).WithInputMap(), "return w.host.device_route([w.pad]).with_input_map()");
        yield return Case.Same("InputRoute.with_input_map", "with_input_map refuses a manual route",
            w => InputRoute.Manual().WithInputMap(), "return w.host.manual_route().with_input_map()");

        yield return Case.Same("InputRoute.is_manual", "is_manual of a manual route",
            w => InputRoute.Manual().IsManual, "return w.host.manual_route().is_manual()");
        yield return Case.Same("InputRoute.is_manual", "is_manual of a device route",
            w => InputRoute.ForDevices(w.Pad).IsManual, "return w.host.device_route([w.pad]).is_manual()");
        yield return Case.Same("InputRoute.is_shared", "is_shared of a shared route",
            w => InputRoute.ForDevices(w.Pad).Shared().IsShared, "return w.host.device_route([w.pad]).shared().is_shared()");
        yield return Case.Same("InputRoute.get_window", "get_window",
            w => InputRoute.ForWindow(Win(w)).WithDevices(w.Pad).Window, "return w.host.window_route(w.window).with_devices([w.pad]).get_window()", WithWindow);
        yield return Case.Same("InputRoute.get_window", "get_window of a device route",
            w => InputRoute.ForDevices(w.Pad).Window, "return w.host.device_route([w.pad]).get_window()");
        yield return Case.Same("InputRoute.get_devices", "get_devices in order",
            w => InputRoute.ForDevices(w.Pad2).WithDevices(w.Pad).Devices, "return w.host.device_route([w.pad2]).with_devices([w.pad]).get_devices()");
        yield return Case.Same("InputRoute.get_devices", "get_devices of a user's route",
            w => w.User.Route.Devices, "return w.user.get_route().get_devices()", w => w.User.SetRoute(InputRoute.ForDevices(w.Pad, w.Pad2)));
        foreach (var (name, filter) in new[] { ("any_joypad", DeviceFilter.AnyJoypad), ("unclaimed_joypads", DeviceFilter.UnclaimedJoypads),
                                               ("any_xr", DeviceFilter.AnyXR), ("any_backend_device", DeviceFilter.AnyBackendDevice) })
            yield return Case.Same("InputRoute.get_filter", $"get_filter of {name}",
                w => InputRoute.FilterName(InputRoute.ForDevices(filter).Filter), $"return w.host.device_route(\"{name}\").get_filter()");
        yield return Case.Same("InputRoute.get_filter", "get_filter of a route with none",
            w => InputRoute.FilterName(InputRoute.ForDevices(w.Pad).Filter), "return w.host.device_route([w.pad]).get_filter()");
        yield return Case.Same("InputRoute.get_pointer_region", "get_pointer_region",
            w => InputRoute.ForWindow(Win(w)).WithPointerRegion(HostObj<Control>(w, "region")).PointerRegion,
            "return w.host.window_route(w.window).with_pointer_region(w.region).get_pointer_region()", WithWindow);
        yield return Case.Same("InputRoute.get_pointer_region", "get_pointer_region of a whole window",
            w => InputRoute.ForWindow(Win(w)).PointerRegion, "return w.host.window_route(w.window).get_pointer_region()", WithWindow);
        yield return Case.Same("InputRoute.polls_input_map", "polls_input_map",
            w => InputRoute.ForDevices(w.Pad).WithInputMap().PollsInputMap, "return w.host.device_route([w.pad]).with_input_map().polls_input_map()");
        yield return Case.Same("InputRoute.polls_input_map", "polls_input_map of a plain route",
            w => InputRoute.ForDevices(w.Pad).PollsInputMap, "return w.host.device_route([w.pad]).polls_input_map()");
    }

    // ------------------------------------------------------------------
    //  Route conflicts (from InputUser.try_set_route, the GDScript form of TrySetRoute)
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> RouteConflicts()
    {
        static void OtherHoldsPad(ParityWorld w) => w.Other.SetRoute(InputRoute.ForDevices(w.Pad));
        static void OtherSharesPad(ParityWorld w) => w.Other.SetRoute(InputRoute.ForDevices(w.Pad).Shared());
        static void OtherHasFilter(ParityWorld w) => w.Other.SetRoute(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
        static void OtherHoldsWindow(ParityWorld w)
        {
            var window = w.Own(new Window { Name = "parity_window" });
            w.Add("window", window);
            w.Other.SetRoute(InputRoute.ForWindow(window));
        }
        static InputRouteConflict First(ParityWorld w, InputRoute route)
        {
            w.User.TrySetRoute(route, out var conflicts);
            return conflicts[0];
        }
        const string Pad = "w.user.try_set_route(w.host.device_route([w.pad]))[0]";
        const string Filter = "w.user.try_set_route(w.host.device_route(\"any_joypad\"))[0]";
        const string Window = "w.user.try_set_route(w.host.window_route(w.window))[0]";

        yield return Case.Same("InputRouteConflict.get_reason", "get_reason of an exclusive claim",
            w => First(w, InputRoute.ForDevices(w.Pad)).Reason, $"return {Pad}.get_reason()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_reason", "get_reason of a shared claim",
            w => First(w, InputRoute.ForDevices(w.Pad)).Reason, $"return {Pad}.get_reason()", OtherSharesPad);
        yield return Case.Same("InputRouteConflict.get_reason", "get_reason of overlapping filters",
            w => First(w, InputRoute.ForDevices(DeviceFilter.AnyJoypad)).Reason, $"return {Filter}.get_reason()", OtherHasFilter);
        yield return Case.Same("InputRouteConflict.get_holder", "get_holder",
            w => First(w, InputRoute.ForDevices(w.Pad)).Holder, $"return {Pad}.get_holder()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_device", "get_device",
            w => First(w, InputRoute.ForDevices(w.Pad)).Device, $"return {Pad}.get_device()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_device", "get_device of a filter conflict",
            w => First(w, InputRoute.ForDevices(DeviceFilter.AnyJoypad)).Device, $"return {Filter}.get_device()", OtherHasFilter);
        yield return Case.Same("InputRouteConflict.get_window", "get_window",
            w => First(w, InputRoute.ForWindow(HostObj<Window>(w, "window"))).Window, $"return {Window}.get_window()", OtherHoldsWindow);
        yield return Case.Same("InputRouteConflict.get_window", "get_window of a device conflict",
            w => First(w, InputRoute.ForDevices(w.Pad)).Window, $"return {Pad}.get_window()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_filter", "get_filter",
            w => InputRoute.FilterName(First(w, InputRoute.ForDevices(DeviceFilter.AnyJoypad)).Filter), $"return {Filter}.get_filter()", OtherHasFilter);
        yield return Case.Same("InputRouteConflict.get_filter", "get_filter of a device conflict",
            w => InputRoute.FilterName(First(w, InputRoute.ForDevices(w.Pad)).Filter), $"return {Pad}.get_filter()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_what", "get_what of a device",
            w => First(w, InputRoute.ForDevices(w.Pad)).What, $"return {Pad}.get_what()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_what", "get_what of a window",
            w => First(w, InputRoute.ForWindow(HostObj<Window>(w, "window"))).What, $"return {Window}.get_what()", OtherHoldsWindow);
        yield return Case.Same("InputRouteConflict.get_what", "get_what of a filter",
            w => First(w, InputRoute.ForDevices(DeviceFilter.AnyJoypad)).What, $"return {Filter}.get_what()", OtherHasFilter);
        yield return Case.Same("InputRouteConflict.get_message", "get_message of a device",
            w => First(w, InputRoute.ForDevices(w.Pad)).ToString(), $"return {Pad}.get_message()", OtherHoldsPad);
        yield return Case.Same("InputRouteConflict.get_message", "get_message of a shared claim",
            w => First(w, InputRoute.ForDevices(w.Pad)).ToString(), $"return {Pad}.get_message()", OtherSharesPad);
    }

    // ------------------------------------------------------------------
    //  Device records
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> DeviceRecords()
    {
        static void Xbox(ParityWorld w)
        {
            w.Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            w.Add("xbox", w.Host.GetJoypadDevice(2));
        }
        static void DualSense(ParityWorld w)
        {
            w.Host.NotifyJoypadConnection(2, true, DualSenseGuid, null, "DualSense Wireless Controller");
            w.Add("dualsense", w.Host.GetJoypadDevice(2));
        }
        static void Profiled(ParityWorld w)
        {
            w.Host.DeviceProfiles.Add(new DeviceProfile
            {
                ResourceName = "parity_wheel", NameContains = new[] { "Wheel" }, Role = DeviceRole.Wheel, DisplayName = "Parity Racing Wheel",
            });
            w.Host.NotifyJoypadConnection(3, true, "wheel-guid", "wheel-serial", "Parity Wheel");
            w.Add("profiled", w.Host.GetJoypadDevice(3));
        }
        static void Moved(ParityWorld w)
        {
            w.Host.NotifyJoypadConnection(1, false);
            w.Host.NotifyJoypadConnection(4, true, "parity-pad", "parity-serial-1", "Pad 1");
        }
        static InputDeviceInfo D(ParityWorld w, string name) => HostObj<InputDeviceInfo>(w, name);

        yield return Case.Same("InputDeviceInfo.get_id", "get_id of a pad", w => w.Pad2.Id, "return w.pad2.get_id()");
        yield return Case.Same("InputDeviceInfo.get_id", "get_id of the keyboard", w => w.Keyboard.Id, "return w.keyboard.get_id()");
        yield return Case.Same("InputDeviceInfo.get_kind", "get_kind of a pad", w => w.Pad.Kind, "return w.pad.get_kind()");
        yield return Case.Same("InputDeviceInfo.get_kind", "get_kind of a backend device", w => D(w, "wheel").Kind, "return w.wheel.get_kind()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.is_joypad", "is_joypad of a pad", w => w.Pad.IsJoypad, "return w.pad.is_joypad()");
        yield return Case.Same("InputDeviceInfo.is_joypad", "is_joypad of the keyboard", w => w.Keyboard.IsJoypad, "return w.keyboard.is_joypad()");
        yield return Case.Same("InputDeviceInfo.get_index", "get_index of a pad", w => w.Pad2.Index, "return w.pad2.get_index()");
        yield return Case.Same("InputDeviceInfo.get_index", "get_index of the keyboard", w => w.Keyboard.Index, "return w.keyboard.get_index()");
        yield return Case.Same("InputDeviceInfo.get_name", "get_name", w => w.Pad2.Name, "return w.pad2.get_name()");
        yield return Case.Same("InputDeviceInfo.get_display_name", "get_display_name from a profile",
            w => D(w, "profiled").DisplayName, "return w.profiled.get_display_name()", Profiled);
        yield return Case.Same("InputDeviceInfo.get_display_name", "get_display_name without a profile",
            w => w.Pad.DisplayName, "return w.pad.get_display_name()");
        yield return Case.Same("InputDeviceInfo.get_guid", "get_guid", w => w.Pad.Guid, "return w.pad.get_guid()");
        yield return Case.Same("InputDeviceInfo.get_serial", "get_serial", w => w.Pad2.Serial, "return w.pad2.get_serial()");
        yield return Case.Same("InputDeviceInfo.get_device_type", "get_device_type of a backend device",
            w => D(w, "wheel").DeviceType, "return w.wheel.get_device_type()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.get_role", "get_role from a profile", w => D(w, "profiled").Role, "return w.profiled.get_role()", Profiled);
        yield return Case.Same("InputDeviceInfo.get_role", "get_role of the keyboard", w => w.Keyboard.Role, "return w.keyboard.get_role()");
        yield return Case.Same("InputDeviceInfo.is_device_connected", "is_device_connected of a connected pad",
            w => w.Pad.IsDeviceConnected, "return w.pad.is_device_connected()");
        yield return Case.Same("InputDeviceInfo.is_device_connected", "is_device_connected of a lost pad",
            w => w.Pad.IsDeviceConnected, "return w.pad.is_device_connected()", w => w.Host.NotifyJoypadConnection(0, false));
        yield return Case.Same("InputDeviceInfo.get_previous_index", "get_previous_index of a moved pad",
            w => w.Pad2.PreviousIndex, "return w.pad2.get_previous_index()", Moved);
        yield return Case.Same("InputDeviceInfo.get_connection_count", "get_connection_count of a pad back",
            w => w.Pad2.ConnectionCount, "return w.pad2.get_connection_count()", Moved);
        yield return Case.Same("InputDeviceInfo.get_connected_at_ms", "get_connected_at_ms is the C# value",
            w => w.Pad.ConnectedAtMs > 0 && w.Pad.ConnectedAtMs == w.Objects["pad_ms"].AsUInt64(),
            "return w.pad.get_connected_at_ms() > 0 and w.pad.get_connected_at_ms() == w.pad_ms",
            w => w.Add("pad_ms", w.Pad.ConnectedAtMs));
        yield return Case.Same("InputDeviceInfo.get_model_key", "get_model_key", w => D(w, "xbox").ModelKey, "return w.xbox.get_model_key()", Xbox);
        yield return Case.Same("InputDeviceInfo.get_profile", "get_profile", w => D(w, "profiled").Profile, "return w.profiled.get_profile()", Profiled);
        yield return Case.Same("InputDeviceInfo.get_profile", "get_profile of a pad without one", w => w.Pad.Profile, "return w.pad.get_profile()");
        yield return Case.Same("InputDeviceInfo.get_family", "get_family", w => D(w, "xbox").Family, "return w.xbox.get_family()", Xbox);
        yield return Case.Same("InputDeviceInfo.get_style", "get_style", w => D(w, "xbox").Style, "return w.xbox.get_style()", Xbox);
        yield return Case.Same("InputDeviceInfo.get_features", "get_features of a backend device",
            w => D(w, "wheel").Features, "return w.wheel.get_features()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.get_features", "get_features of a pad", w => D(w, "dualsense").Features, "return w.dualsense.get_features()", DualSense);
        yield return Case.Same("InputDeviceInfo.get_family", "get_family of another pad", w => D(w, "dualsense").Family, "return w.dualsense.get_family()", DualSense);
        yield return Case.Same("InputDeviceInfo.get_style", "get_style of another pad", w => D(w, "dualsense").Style, "return w.dualsense.get_style()", DualSense);
        yield return Case.Same("InputDeviceInfo.get_hardware_features", "get_hardware_features of a pad",
            w => D(w, "xbox").HardwareFeatures, "return w.xbox.get_hardware_features()", Xbox);
        yield return Case.Same("InputDeviceInfo.get_hardware_features", "get_hardware_features of a backend device",
            w => D(w, "wheel").HardwareFeatures, "return w.wheel.get_hardware_features()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.get_vendor_id", "get_vendor_id", w => D(w, "xbox").VendorId, "return w.xbox.get_vendor_id()", Xbox);
        yield return Case.Same("InputDeviceInfo.get_product_id", "get_product_id", w => D(w, "xbox").ProductId, "return w.xbox.get_product_id()", Xbox);
        yield return Case.Same("InputDeviceInfo.can_vibrate", "can_vibrate", w => D(w, "wheel").CanVibrate, "return w.wheel.can_vibrate()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.has_light", "has_light", w => D(w, "wheel").HasLight, "return w.wheel.has_light()", w => WithWheel(w));
        yield return Case.Same("InputDeviceInfo.has_motion_sensors", "has_motion_sensors",
            w => D(w, "wheel").HasMotionSensors, "return w.wheel.has_motion_sensors()", w => WithWheel(w));
    }

    // ------------------------------------------------------------------
    //  InputTester
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> Tester()
    {
        static InputTester T(ParityWorld w) => HostObj<InputTester>(w, "tester");
        static object State(ParityWorld w)
        {
            var t = T(w);
            if (t.get_host() is not { } host) return "closed";
            return host.DescribeState();
        }
        static BehaviorCase Row(string covers, string name, Func<ParityWorld, object> cs, string gd, Action<ParityWorld> arrange = null)
            => Case.Same(covers, name, cs, gd, w =>
            {
                NewTester(w);
                arrange?.Invoke(w);
            }, State);
        static BehaviorCase Rows(string[] covers, string name, Func<ParityWorld, object> cs, string gd, Action<ParityWorld> arrange = null)
            => Case.Many(covers, name, cs, gd, w =>
            {
                NewTester(w);
                arrange?.Invoke(w);
            }, State);
        static void Closed(ParityWorld w) => T(w).Close();

        yield return Row("InputTester.get_user", "tester get_user", w => T(w).User, "return w.tester.get_user()");
        yield return Row("InputTester.get_user", "tester get_user once closed", w => T(w).User, "return w.tester.get_user()", Closed);
        yield return Row("InputTester.get_host", "tester get_host", w => T(w).Host, "return w.tester.get_host()");
        yield return Row("InputTester.get_host", "tester get_host once closed", w => T(w).Host, "return w.tester.get_host()", Closed);
        yield return Row("InputTester.close", "tester close", w => Case.Do(T(w).Close), "return w.tester.close()");
        yield return Row("InputTester.close", "tester close twice", w => Case.Do(T(w).Close), "return w.tester.close()", Closed);

        yield return Rows(new[] { "InputTester.press_key", "InputTester.tick" }, "tester press_key then tick",
            w => Done(() => T(w).Press(Key.Space).Tick(1)), "var ok = w.tester.press_key(KEY_SPACE)\nreturn ok and w.tester.tick(1)");
        yield return Row("InputTester.press_key", "tester press_key once closed", w => T(w).Press(Key.Space), "return w.tester.press_key(KEY_SPACE)", Closed);
        yield return Rows(new[] { "InputTester.release_key", "InputTester.tick" }, "tester release_key then tick",
            w => Done(() => T(w).Release(Key.Space).Tick(1)), "var ok = w.tester.release_key(KEY_SPACE)\nreturn ok and w.tester.tick(1)",
            w => T(w).Press(Key.Space).Tick());
        yield return Row("InputTester.tap_key", "tester tap_key", w => Done(() => T(w).Tap(Key.Space)), "return w.tester.tap_key(KEY_SPACE)");
        yield return Row("InputTester.tap_key", "tester tap_key once closed", w => T(w).Tap(Key.Space), "return w.tester.tap_key(KEY_SPACE)", Closed);
        yield return Rows(new[] { "InputTester.press_mouse", "InputTester.tick" }, "tester press_mouse",
            w => Done(() => T(w).Press(MouseButton.Left).Tick(1)), "var ok = w.tester.press_mouse(MOUSE_BUTTON_LEFT)\nreturn ok and w.tester.tick(1)");
        yield return Rows(new[] { "InputTester.release_mouse", "InputTester.tick" }, "tester release_mouse",
            w => Done(() => T(w).Release(MouseButton.Left).Tick(1)), "var ok = w.tester.release_mouse(MOUSE_BUTTON_LEFT)\nreturn ok and w.tester.tick(1)",
            w => T(w).Press(MouseButton.Left).Tick());
        yield return Row("InputTester.release_mouse", "tester release_mouse once closed",
            w => T(w).Release(MouseButton.Left), "return w.tester.release_mouse(MOUSE_BUTTON_LEFT)", Closed);
        yield return Rows(new[] { "InputTester.move_mouse", "InputTester.tick" }, "tester move_mouse",
            w => Done(() => T(w).MoveMouse(new Vector2(3, -4)).Tick(1)), "var ok = w.tester.move_mouse(Vector2(3, -4))\nreturn ok and w.tester.tick(1)");
        yield return Row("InputTester.move_mouse", "tester move_mouse once closed",
            w => T(w).MoveMouse(Vector2.One), "return w.tester.move_mouse(Vector2.ONE)", Closed);
        yield return Rows(new[] { "InputTester.press_button", "InputTester.tick" }, "tester press_button",
            w => Done(() => T(w).Press(JoyButton.A, 1).Tick(1)), "var ok = w.tester.press_button(JOY_BUTTON_A, 1)\nreturn ok and w.tester.tick(1)");
        yield return Rows(new[] { "InputTester.release_button", "InputTester.tick" }, "tester release_button",
            w => Done(() => T(w).Release(JoyButton.A, 1).Tick(1)), "var ok = w.tester.release_button(JOY_BUTTON_A, 1)\nreturn ok and w.tester.tick(1)",
            w => T(w).Press(JoyButton.A, 1).Tick());
        yield return Row("InputTester.press_button", "tester press_button once closed",
            w => T(w).Press(JoyButton.A, 0), "return w.tester.press_button(JOY_BUTTON_A, 0)", Closed);
        yield return Row("InputTester.release_button", "tester release_button once closed",
            w => T(w).Release(JoyButton.A, 0), "return w.tester.release_button(JOY_BUTTON_A, 0)", Closed);
        yield return Row("InputTester.release_key", "tester release_key once closed",
            w => T(w).Release(Key.Space), "return w.tester.release_key(KEY_SPACE)", Closed);
        yield return Row("InputTester.press_mouse", "tester press_mouse once closed",
            w => T(w).Press(MouseButton.Left), "return w.tester.press_mouse(MOUSE_BUTTON_LEFT)", Closed);
        yield return Rows(new[] { "InputTester.set_axis", "InputTester.tick" }, "tester set_axis",
            w => Done(() => T(w).SetAxis(JoyAxis.TriggerRight, 0.75f, 0).Tick(1)),
            "var ok = w.tester.set_axis(JOY_AXIS_TRIGGER_RIGHT, 0.75, 0)\nreturn ok and w.tester.tick(1)");
        yield return Row("InputTester.set_axis", "tester set_axis refuses an unknown axis",
            w => T(w).SetAxis((JoyAxis)40, 1f, 0), "return w.tester.set_axis(40, 1.0, 0)");
        yield return Row("InputTester.set_axis", "tester set_axis once closed",
            w => T(w).SetAxis(JoyAxis.LeftX, 1f, 0), "return w.tester.set_axis(JOY_AXIS_LEFT_X, 1.0, 0)", Closed);
        yield return Rows(new[] { "InputTester.feed", "InputTester.tick" }, "tester feed",
            w => Done(() => T(w).Feed(HostObj<InputEvent>(w, "space")).Tick(1)), "var ok = w.tester.feed(w.space)\nreturn ok and w.tester.tick(1)",
            w => w.Add("space", Rig.KeyEvent(Key.Space, true)));
        yield return Row("InputTester.feed", "tester feed refuses no event", w => T(w).Feed(null), "return w.tester.feed(null)");
        yield return Row("InputTester.feed", "tester feed once closed",
            w => T(w).Feed(HostObj<InputEvent>(w, "space")), "return w.tester.feed(w.space)",
            w =>
            {
                w.Add("space", Rig.KeyEvent(Key.Space, true));
                Closed(w);
            });

        yield return Row("InputTester.tick", "tester tick several", w => Done(() => T(w).Tick(3)), "return w.tester.tick(3)", w => T(w).Press(Key.Space));
        yield return Row("InputTester.tick", "tester tick zero", w => Done(() => T(w).Tick(0)), "return w.tester.tick(0)", w => T(w).Press(Key.Space));
        yield return Row("InputTester.tick", "tester tick refuses a negative count", w => T(w).Tick(-1), "return w.tester.tick(-1)");
        yield return Row("InputTester.tick", "tester tick once closed", w => T(w).Tick(1), "return w.tester.tick(1)", Closed);
        yield return Row("InputTester.tick_for", "tester tick_for", w => Done(() => T(w).TickFor(0.5)), "return w.tester.tick_for(0.5)", w => T(w).Press(Key.Space));
        yield return Row("InputTester.tick_for", "tester tick_for refuses a negative time", w => T(w).TickFor(-1), "return w.tester.tick_for(-1.0)");
        yield return Row("InputTester.tick_for", "tester tick_for refuses an infinite time", w => T(w).TickFor(double.PositiveInfinity), "return w.tester.tick_for(INF)");
        yield return Row("InputTester.tick_for", "tester tick_for refuses NaN", w => T(w).TickFor(double.NaN), "return w.tester.tick_for(NAN)");
        yield return Row("InputTester.tick_for", "tester tick_for once closed", w => T(w).TickFor(1), "return w.tester.tick_for(1.0)", Closed);

        yield return Row("InputTester.get_step_seconds", "tester get_step_seconds", w => T(w).StepSeconds, "return w.tester.get_step_seconds()",
            w => T(w).StepSeconds = 0.125);
        yield return Row("InputTester.get_step_seconds", "tester get_step_seconds once closed", w => T(w).StepSeconds, "return w.tester.get_step_seconds()", Closed);
        yield return Rows(new[] { "InputTester.set_step_seconds", "InputTester.tick" }, "tester set_step_seconds",
            w => Done(() =>
            {
                T(w).StepSeconds = 0.5;
                T(w).Tick(1);
            }), "var ok = w.tester.set_step_seconds(0.5)\nreturn ok and w.tester.tick(1)", w => T(w).Press(Key.Space));
        yield return Row("InputTester.set_step_seconds", "tester set_step_seconds refuses a negative step",
            w => Done(() => T(w).StepSeconds = -1), "return w.tester.set_step_seconds(-1.0)");
        yield return Row("InputTester.set_step_seconds", "tester set_step_seconds refuses NaN",
            w => Done(() => T(w).StepSeconds = double.NaN), "return w.tester.set_step_seconds(NAN)");
        yield return Row("InputTester.set_step_seconds", "tester set_step_seconds refuses an infinite step",
            w => Done(() => T(w).StepSeconds = double.PositiveInfinity), "return w.tester.set_step_seconds(INF)");

        yield return Row("InputTester.get_capture_every_tick", "tester get_capture_every_tick", w => T(w).CaptureEveryTick,
            "return w.tester.get_capture_every_tick()", w => T(w).CaptureEveryTick = true);
        yield return Rows(new[] { "InputTester.set_capture_every_tick", "InputTester.get_captures" }, "tester set_capture_every_tick keeps captures",
            w =>
            {
                T(w).CaptureEveryTick = true;
                T(w).Tick(2);
                return T(w).Captures.Select(c => c.Tick).ToList();
            },
            "w.tester.set_capture_every_tick(true)\nw.tester.tick(2)\nreturn w.tester.get_captures().map(func(c): return c.get_tick())",
            w => T(w).Press(Key.Space));
        yield return Row("InputTester.get_captures", "tester get_captures without capturing",
            w =>
            {
                T(w).Tick(2);
                return T(w).Captures.Count;
            }, "w.tester.tick(2)\nreturn w.tester.get_captures().size()");
        yield return Row("InputTester.clear_captures", "tester clear_captures",
            w =>
            {
                T(w).ClearCaptures();
                return T(w).Captures.Count;
            }, "w.tester.clear_captures()\nreturn w.tester.get_captures().size()",
            w =>
            {
                T(w).CaptureEveryTick = true;
                T(w).Tick(2);
            });

        yield return Row("InputTester.add_device", "tester add_device", w => T(w).AddDevice("wheel", "Wheel", "wheel-guid"),
            "return w.tester.add_device(\"wheel\", \"Wheel\", \"wheel-guid\")");
        yield return Row("InputTester.add_device", "tester add_device with no name",
            w => T(w).AddDevice("wheel").Name, "return w.tester.add_device(\"wheel\", \"\", \"\").get_name()");
        yield return Row("InputTester.add_device", "tester add_device refuses no type", w => T(w).AddDevice(""), "return w.tester.add_device(\"\", \"x\", \"\")");
        yield return Row("InputTester.add_device", "tester add_device once closed", w => T(w).AddDevice("wheel"), "return w.tester.add_device(\"wheel\", \"\", \"\")", Closed);
        static void Wheel(ParityWorld w) => w.Add("twheel", T(w).AddDevice("wheel", "Wheel"));
        static InputDeviceInfo TWheel(ParityWorld w) => HostObj<InputDeviceInfo>(w, "twheel");
        yield return Rows(new[] { "InputTester.set_control", "InputTester.tick" }, "tester set_control with a number",
            w => Done(() => T(w).SetControl(TWheel(w), "throttle", 0.5f).Tick(1)),
            "var ok = w.tester.set_control(w.twheel, \"throttle\", 0.5)\nreturn ok and w.tester.tick(1)", Wheel);
        yield return Rows(new[] { "InputTester.set_control", "InputTester.tick" }, "tester set_control with a Vector2",
            w => Done(() => T(w).SetControl(TWheel(w), "throttle", new Vector2(0.25f, 0.5f)).Tick(1)),
            "var ok = w.tester.set_control(w.twheel, \"throttle\", Vector2(0.25, 0.5))\nreturn ok and w.tester.tick(1)", Wheel);
        yield return Row("InputTester.set_control", "tester set_control refuses a device of another host",
            w => T(w).SetControl(w.Pad, "throttle", 1f), "return w.tester.set_control(w.pad, \"throttle\", 1.0)", Wheel);
        yield return Row("InputTester.set_control", "tester set_control refuses no control name",
            w => T(w).SetControl(TWheel(w), "", 1f), "return w.tester.set_control(w.twheel, \"\", 1.0)", Wheel);
        yield return Row("InputTester.set_control", "tester set_control refuses a string", w => NoCSharpForm(),
            "return w.tester.set_control(w.twheel, \"throttle\", \"half\")", Wheel);
        yield return Row("InputTester.set_control", "tester set_control refuses a Quaternion", w => NoCSharpForm(),
            "return w.tester.set_control(w.twheel, \"throttle\", Quaternion.IDENTITY)", Wheel);
        yield return Row("InputTester.set_control", "tester set_control once closed",
            w => T(w).SetControl(TWheel(w), "throttle", 1f), "return w.tester.set_control(w.twheel, \"throttle\", 1.0)",
            w =>
            {
                Wheel(w);
                Closed(w);
            });
        yield return Row("InputTester.remove_device", "tester remove_device",
            w => Done(() => T(w).RemoveDevice(TWheel(w))), "return w.tester.remove_device(w.twheel)", Wheel);
        yield return Row("InputTester.remove_device", "tester remove_device of a device not its own",
            w => Done(() => T(w).RemoveDevice(w.Pad)), "return w.tester.remove_device(w.pad)", Wheel);
        yield return Row("InputTester.remove_device", "tester remove_device once closed",
            w => T(w).RemoveDevice(TWheel(w)), "return w.tester.remove_device(w.twheel)",
            w =>
            {
                Wheel(w);
                Closed(w);
            });

        static void Config(ParityWorld w)
        {
            var menu = Make.Context("tester_menu", Make.Bind(w.Jump, Key.Enter));
            w.Add("config", new EnhancedInputConfig { Contexts = new() { menu }, StartupContexts = new() { menu } });
        }
        yield return Row("InputTester.load_configuration", "tester load_configuration",
            w => Done(() => T(w).User.LoadConfiguration(HostObj<EnhancedInputConfig>(w, "config"))), "return w.tester.load_configuration(w.config)", Config);
        yield return Row("InputTester.load_configuration", "tester load_configuration of null",
            w => Done(() => T(w).User.LoadConfiguration(null)), "return w.tester.load_configuration(null)");
        yield return Row("InputTester.load_configuration", "tester load_configuration once closed",
            w => Done(() => T(w).User.LoadConfiguration(HostObj<EnhancedInputConfig>(w, "config"))), "return w.tester.load_configuration(w.config)",
            w =>
            {
                Config(w);
                Closed(w);
            });
    }

    // A tester whose user reads the world's actions from keys, the mouse, a pad and a virtual wheel.
    private static void NewTester(ParityWorld w)
    {
        var tester = w.Dispose(new InputTester());
        tester.User.Name = "tester";
        tester.User.PushContext(Make.Context("tester",
            Make.Bind(w.Jump, Key.Space), Make.Bind(w.Jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(w.Fire, InputSource.ForMouseButton(MouseButton.Left)),
            Make.Bind(w.Throttle, InputSource.ForJoyAxis(JoyAxis.TriggerRight)),
            Make.Bind(w.Throttle, InputSource.ForDeviceControl("wheel", "throttle")),
            Make.Bind(w.Move, InputSource.ForMouseMotion())));
        w.Add("tester", tester);
    }

    // ------------------------------------------------------------------
    //  InputUIAdapter
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> UIAdapter()
    {
        static InputUIAdapter A(ParityWorld w) => HostObj<InputUIAdapter>(w, "adapter");
        static void Menu(ParityWorld w)
        {
            var menu = w.Own(new VBoxContainer { Name = "menu" });
            var a = new Button { Name = "a", Text = "A", FocusMode = Control.FocusModeEnum.All };
            var b = new Button { Name = "b", Text = "B", FocusMode = Control.FocusModeEnum.All };
            var outside = w.Own(new Button { Name = "outside", FocusMode = Control.FocusModeEnum.All });
            menu.AddChild(a);
            menu.AddChild(b);
            var adapter = new InputUIAdapter
            {
                Name = "adapter", Navigate = w.Move, Submit = w.Jump, Cancel = w.Fire, GrabGuiFocus = false,
                Context = Make.Context("ui", Make.Bind(w.Jump, Key.Enter)),
            };
            menu.AddChild(adapter);
            TreeRoot.AddChild(menu);
            w.Add("adapter", adapter).Add("menu", menu).Add("a", a).Add("b", b).Add("outside", outside);
        }
        static void Bound(ParityWorld w)
        {
            Menu(w);
            A(w).User = w.User;
        }
        static object Holds(ParityWorld w) => $"{A(w).IsListening} {A(w).Focused?.Name}";

        yield return Case.Same("InputUIAdapter.set_user", "adapter set_user",
            w => Case.Do(() => A(w).User = w.User), "return w.adapter.set_user(w.user)", Menu, Holds);
        yield return Case.Same("InputUIAdapter.set_user", "adapter set_user to another user",
            w => Case.Do(() => A(w).User = w.Other), "return w.adapter.set_user(w.other)", Bound, Holds);
        yield return Case.Same("InputUIAdapter.set_user", "adapter set_user to null",
            w => Case.Do(() => A(w).User = null), "return w.adapter.set_user(null)", Bound, Holds);
        yield return Case.Same("InputUIAdapter.set_user", "adapter set_user to a closed user",
            w => Case.Do(() => A(w).User = w.Other), "return w.adapter.set_user(w.other)",
            w =>
            {
                Menu(w);
                w.Other.Close();
            }, Holds);
        yield return Case.Same("InputUIAdapter.get_user", "adapter get_user", w => A(w).User, "return w.adapter.get_user()", Bound);
        yield return Case.Same("InputUIAdapter.get_target_user", "adapter get_target_user", w => A(w).TargetUser, "return w.adapter.get_target_user()", Bound);
        yield return Case.Same("InputUIAdapter.get_user", "adapter get_user once its user closed", w => A(w).User, "return w.adapter.get_user()",
            w =>
            {
                Bound(w);
                w.User.Close();
            });
        yield return Case.Same("InputUIAdapter.get_target_user", "adapter get_target_user once its user closed", w => A(w).TargetUser, "return w.adapter.get_target_user()",
            w =>
            {
                Bound(w);
                w.User.Close();
            });
        yield return Case.Same("InputUIAdapter.is_listening", "adapter is_listening", w => A(w).IsListening, "return w.adapter.is_listening()", Bound);
        yield return Case.Same("InputUIAdapter.is_listening", "adapter is_listening while hidden", w => A(w).IsListening, "return w.adapter.is_listening()",
            w =>
            {
                Bound(w);
                HostObj<Control>(w, "menu").Visible = false;
            });
        yield return Case.Same("InputUIAdapter.get_focus_root", "adapter get_focus_root", w => A(w).FocusRoot, "return w.adapter.get_focus_root()", Menu);
        yield return Case.Same("InputUIAdapter.move_focus", "adapter move_focus with nothing focused",
            w => A(w).MoveFocus(Side.Bottom), "return w.adapter.move_focus(SIDE_BOTTOM)", Bound, Holds);
        yield return Case.Same("InputUIAdapter.move_focus", "adapter move_focus down",
            w => A(w).MoveFocus(Side.Bottom), "return w.adapter.move_focus(SIDE_BOTTOM)",
            w =>
            {
                Bound(w);
                A(w).FocusControl(HostObj<Control>(w, "a"));
            }, Holds);
        yield return Case.Same("InputUIAdapter.move_focus", "adapter move_focus refuses an unknown side",
            w => A(w).MoveFocus((Side)9), "return w.adapter.move_focus(9)",
            w =>
            {
                Bound(w);
                A(w).FocusControl(HostObj<Control>(w, "a"));
            }, Holds);
        yield return Case.Same("InputUIAdapter.focus_control", "adapter focus_control",
            w => A(w).FocusControl(HostObj<Control>(w, "b")), "return w.adapter.focus_control(w.b)", Bound, Holds);
        yield return Case.Same("InputUIAdapter.focus_control", "adapter focus_control of a control outside",
            w => A(w).FocusControl(HostObj<Control>(w, "outside")), "return w.adapter.focus_control(w.outside)", Bound, Holds);
        yield return Case.Same("InputUIAdapter.focus_control", "adapter focus_control of null",
            w => A(w).FocusControl(null), "return w.adapter.focus_control(null)",
            w =>
            {
                Bound(w);
                A(w).FocusControl(HostObj<Control>(w, "a"));
            }, Holds);
        yield return Case.Same("InputUIAdapter.get_focused", "adapter get_focused", w => A(w).Focused, "return w.adapter.get_focused()",
            w =>
            {
                Bound(w);
                A(w).FocusControl(HostObj<Control>(w, "b"));
            });
        yield return Case.Same("InputUIAdapter.get_focused", "adapter get_focused of a hidden control", w => A(w).Focused, "return w.adapter.get_focused()",
            w =>
            {
                Bound(w);
                A(w).FocusControl(HostObj<Control>(w, "b"));
                HostObj<Control>(w, "b").Visible = false;
            });
        yield return Case.Same("InputUIAdapter.create_context", "adapter create_context",
            w =>
            {
                var context = InputUIAdapter.CreateContext(w.Move, w.Jump, w.Fire, w.Throttle);
                return $"{context.ResourceName} {context.BlockLowerPriority} {context.DefaultPriority} " + string.Join(",", context.Bindings.Select(b => b.Action.Name));
            },
            "var c = w.adapter.create_context(w.move, w.jump, w.fire, w.throttle)\nreturn \"%s %s %s \" % [c.resource_name, str(c.BlockLowerPriority).capitalize(), c.DefaultPriority] + \",\".join(c.Bindings.map(func(b): return b.Action.Name))",
            Menu);
        yield return Case.Same("InputUIAdapter.create_context", "adapter create_context with no actions",
            w => InputUIAdapter.CreateContext(null, null, null, null).Bindings.Count, "return w.adapter.create_context(null, null, null, null).Bindings.size()", Menu);
        yield return Case.Same("InputUIAdapter.refresh", "adapter refresh holds its context again",
            w => Case.Do(A(w).Refresh), "return w.adapter.refresh()",
            w =>
            {
                Bound(w);
                w.User.ClearAllContexts();
            }, Holds);
    }

    // ------------------------------------------------------------------
    //  EnhancedInputContextNode
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> ContextNode()
    {
        static EnhancedInputContextNode N(ParityWorld w) => HostObj<EnhancedInputContextNode>(w, "holder");
        static void Node(ParityWorld w)
        {
            var node = w.Own(new EnhancedInputContextNode { Name = "holder", Context = w.Menu });
            TreeRoot.AddChild(node);
            w.Add("holder", node);
        }
        static void Holding(ParityWorld w)
        {
            Node(w);
            N(w).User = w.User;
        }
        static object Holds(ParityWorld w) => N(w).IsHolding;

        yield return Case.Same("EnhancedInputContextNode.set_user", "context node set_user",
            w => Case.Do(() => N(w).User = w.User), "return w.holder.set_user(w.user)", Node, Holds);
        yield return Case.Same("EnhancedInputContextNode.set_user", "context node set_user to another user",
            w => Case.Do(() => N(w).User = w.Other), "return w.holder.set_user(w.other)", Holding, Holds);
        yield return Case.Same("EnhancedInputContextNode.set_user", "context node set_user to null",
            w => Case.Do(() => N(w).User = null), "return w.holder.set_user(null)", Holding, Holds);
        yield return Case.Same("EnhancedInputContextNode.set_user", "context node set_user to a closed user",
            w => Case.Do(() => N(w).User = w.Other), "return w.holder.set_user(w.other)",
            w =>
            {
                Node(w);
                w.Other.Close();
            }, Holds);
        yield return Case.Same("EnhancedInputContextNode.get_user", "context node get_user", w => N(w).User, "return w.holder.get_user()", Holding);
        yield return Case.Same("EnhancedInputContextNode.get_target_user", "context node get_target_user", w => N(w).TargetUser, "return w.holder.get_target_user()", Holding);
        yield return Case.Same("EnhancedInputContextNode.get_user", "context node get_user once its user closed",
            w => N(w).User, "return w.holder.get_user()",
            w =>
            {
                Holding(w);
                w.User.Close();
            });
        yield return Case.Same("EnhancedInputContextNode.get_target_user", "context node get_target_user once its user closed",
            w => N(w).TargetUser, "return w.holder.get_target_user()",
            w =>
            {
                Holding(w);
                w.User.Close();
            });
        yield return Case.Same("EnhancedInputContextNode.is_holding", "context node is_holding", w => N(w).IsHolding, "return w.holder.is_holding()", Holding);
        yield return Case.Same("EnhancedInputContextNode.is_holding", "context node is_holding after its hold ended",
            w => N(w).IsHolding, "return w.holder.is_holding()",
            w =>
            {
                Holding(w);
                w.User.ClearAllContexts();
            });
        yield return Case.Same("EnhancedInputContextNode.refresh", "context node refresh holds again",
            w => Case.Do(N(w).Refresh), "return w.holder.refresh()",
            w =>
            {
                Holding(w);
                w.User.ClearAllContexts();
            }, Holds);
        yield return Case.Same("EnhancedInputContextNode.refresh", "context node refresh while inactive",
            w => Case.Do(N(w).Refresh), "return w.holder.refresh()",
            w =>
            {
                Holding(w);
                N(w).Active = false;
            }, Holds);
    }

    // ------------------------------------------------------------------
    //  InputJoinAdapter, InputUserNode
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> JoinAndUserNodes()
    {
        static InputJoinAdapter J(ParityWorld w) => HostObj<InputJoinAdapter>(w, "join");
        static void Join(ParityWorld w)
        {
            var join = w.Own(new InputJoinAdapter { Name = "join" });
            w.Add("join", join);
            w.Add("pad_a", new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
        }
        static void Listening(ParityWorld w)
        {
            Join(w);
            J(w).Host = w.Host;
            TreeRoot.AddChild(J(w));
        }

        yield return Case.Same("InputJoinAdapter.set_host", "join set_host",
            w => Case.Do(() => J(w).Host = w.Host), "return w.join.set_host(w.host)", Join, w => J(w).Host);
        yield return Case.Same("InputJoinAdapter.set_host", "join set_host to null",
            w => Case.Do(() => J(w).Host = null), "return w.join.set_host(null)",
            w =>
            {
                Join(w);
                J(w).Host = w.Host;
            }, w => J(w).Host);
        yield return Case.Same("InputJoinAdapter.get_host", "join get_host", w => J(w).Host, "return w.join.get_host()",
            w =>
            {
                Join(w);
                J(w).Host = w.Host;
            });
        yield return Case.Same("InputJoinAdapter.get_host", "join get_host while listening", w => J(w).Host, "return w.join.get_host()", Listening);
        yield return Case.Same("InputJoinAdapter.get_host", "join get_host unset", w => J(w).Host, "return w.join.get_host()", Join);
        yield return Case.Same("InputJoinAdapter.get_users", "join get_users after a press joins",
            w =>
            {
                w.Host.FeedEvent(HostObj<InputEvent>(w, "pad_a"));
                return J(w).Users;
            }, "w.host.feed_event(w.pad_a)\nreturn w.join.get_users()", Listening);
        yield return Case.Same("InputJoinAdapter.get_users", "join get_users leaves closed users out",
            w => J(w).Users, "return w.join.get_users()",
            w =>
            {
                Listening(w);
                w.Host.FeedEvent(HostObj<InputEvent>(w, "pad_a"));
                J(w).Users[0].Close();
            });

        static InputUserNode U(ParityWorld w) => HostObj<InputUserNode>(w, "user_node");
        static void UserNode(ParityWorld w)
        {
            var node = w.Own(new InputUserNode { Name = "parity_node", OwnHost = true, Route = InputUserNodeRoute.Manual, TickInProcess = false, ListenToInput = false });
            w.Add("user_node", node);
        }
        static void InTree(ParityWorld w)
        {
            UserNode(w);
            TreeRoot.AddChild(U(w));
        }
        yield return Case.Same("InputUserNode.get_user", "user node get_user", w => U(w).User, "return w.user_node.get_user()", InTree);
        yield return Case.Same("InputUserNode.get_user", "user node get_user out of the tree", w => U(w).User, "return w.user_node.get_user()", UserNode);
        yield return Case.Same("InputUserNode.get_user", "user node get_user after leaving the tree", w => U(w).User, "return w.user_node.get_user()",
            w =>
            {
                InTree(w);
                TreeRoot.RemoveChild(U(w));
            });
        yield return Case.Same("InputUserNode.get_host", "user node get_host", w => U(w).Host?.GetUser(U(w).User.Id),
            "return w.user_node.get_host().get_user(w.user_node.get_user().get_id())", InTree);
        yield return Case.Same("InputUserNode.get_host", "user node get_host out of the tree", w => U(w).Host, "return w.user_node.get_host()", UserNode);
    }

    // ------------------------------------------------------------------
    //  Touch controls
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> Touch()
    {
        static VirtualButton B(ParityWorld w) => HostObj<VirtualButton>(w, "button");
        static VirtualJoystick S(ParityWorld w) => HostObj<VirtualJoystick>(w, "stick");
        static void Controls(ParityWorld w)
        {
            var button = w.Own(new VirtualButton { Name = "button", Position = Vector2.Zero, Size = new Vector2(100, 100), KeepInSafeArea = false });
            var stick = w.Own(new VirtualJoystick { Name = "stick", Position = new Vector2(200, 0), Size = new Vector2(100, 100), KeepInSafeArea = false });
            TreeRoot.AddChild(button);
            TreeRoot.AddChild(stick);
            w.User.PushContext(Make.Context("touch", Make.Bind(w.Jump, InputSource.ForVirtual("touch_button")),
                Make.Bind(w.Move, InputSource.ForVirtual("touch_move"))));
            w.Add("button", button).Add("stick", stick)
                .Add("down", new InputEventScreenTouch { Index = 0, Position = new Vector2(50, 50), Pressed = true })
                .Add("miss", new InputEventScreenTouch { Index = 0, Position = new Vector2(150, 50), Pressed = true })
                .Add("stick_down", new InputEventScreenTouch { Index = 1, Position = new Vector2(250, 50), Pressed = true })
                .Add("stick_drag", new InputEventScreenDrag { Index = 1, Position = new Vector2(290, 50), Relative = new Vector2(40, 0) });
        }
        static void Wired(ParityWorld w)
        {
            Controls(w);
            B(w).User = w.User;
            S(w).User = w.User;
        }
        static void Pressed(ParityWorld w)
        {
            Wired(w);
            B(w).HandlePointerEvent(HostObj<InputEvent>(w, "down"));
            w.Tick();
        }
        static object ThenTick(ParityWorld w, object result)
        {
            w.Tick();
            return result;
        }
        static object Pressing(ParityWorld w) => B(w).IsPressed;

        yield return Case.Same("TouchControl.set_user", "touch set_user", w => Case.Do(() => B(w).User = w.User), "return w.button.set_user(w.user)",
            Controls, w => B(w).TargetUser);
        yield return Case.Same("TouchControl.set_user", "touch set_user while pressed cuts off",
            w => ThenTick(w, Case.Do(() => B(w).User = w.Other)), "w.button.set_user(w.other)\nw.host.tick(1.0 / 60)\nreturn null",
            Pressed, w => B(w).TargetUser);
        yield return Case.Same("TouchControl.set_user", "touch set_user to null", w => Case.Do(() => B(w).User = null), "return w.button.set_user(null)",
            Wired, w => B(w).TargetUser);
        yield return Case.Same("TouchControl.get_user", "touch get_user", w => B(w).User, "return w.button.get_user()", Wired);
        yield return Case.Same("TouchControl.get_target_user", "touch get_target_user", w => B(w).TargetUser, "return w.button.get_target_user()", Wired);
        yield return Case.Same("TouchControl.get_user", "touch get_user once its user closed", w => B(w).User, "return w.button.get_user()",
            w =>
            {
                Wired(w);
                w.User.Close();
            });
        yield return Case.Same("TouchControl.get_target_user", "touch get_target_user once its user closed", w => B(w).TargetUser, "return w.button.get_target_user()",
            w =>
            {
                Wired(w);
                w.User.Close();
            });
        yield return Case.Same("TouchControl.handle_pointer_event", "touch handle_pointer_event presses",
            w => ThenTick(w, B(w).HandlePointerEvent(HostObj<InputEvent>(w, "down"))),
            "var used = w.button.handle_pointer_event(w.down)\nw.host.tick(1.0 / 60)\nreturn used", Wired, Pressing);
        yield return Case.Same("TouchControl.handle_pointer_event", "touch handle_pointer_event outside",
            w => B(w).HandlePointerEvent(HostObj<InputEvent>(w, "miss")), "return w.button.handle_pointer_event(w.miss)", Wired, Pressing);
        yield return Case.Same("TouchControl.handle_pointer_event", "touch handle_pointer_event of no event",
            w => B(w).HandlePointerEvent(null), "return w.button.handle_pointer_event(null)", Wired, Pressing);
        yield return Case.Same("TouchControl.handle_pointer_event", "touch handle_pointer_event while editing",
            w => B(w).HandlePointerEvent(HostObj<InputEvent>(w, "down")), "return w.button.handle_pointer_event(w.down)",
            w =>
            {
                Wired(w);
                B(w).Editing = true;
            }, Pressing);
        yield return Case.Same("TouchControl.release_all", "touch release_all", w => ThenTick(w, Case.Do(B(w).ReleaseAll)),
            "w.button.release_all()\nw.host.tick(1.0 / 60)\nreturn null", Pressed, Pressing);
        yield return Case.Same("TouchControl.set_editing", "touch set_editing while pressed cuts off",
            w => ThenTick(w, Case.Do(() => B(w).Editing = true)), "w.button.set_editing(true)\nw.host.tick(1.0 / 60)\nreturn null", Pressed,
            w => $"{B(w).IsPressed} {B(w).Editing}");
        yield return Case.Same("TouchControl.is_editing", "touch is_editing", w => B(w).Editing, "return w.button.is_editing()",
            w =>
            {
                Controls(w);
                B(w).Editing = true;
            });
        yield return Case.Same("TouchControl.get_safe_area", "touch get_safe_area", w => B(w).GetSafeArea(), "return w.button.get_safe_area()", Controls);
        yield return Case.Same("TouchControl.get_safe_area", "touch get_safe_area out of the tree",
            w => HostObj<TouchControl>(w, "loose").GetSafeArea(), "return w.loose.get_safe_area()",
            w => w.Add("loose", w.Own(new VirtualButton())));
        yield return Case.Same("TouchControl.get_safe_area", "touch get_safe_area overridden", w => B(w).GetSafeArea(), "return w.button.get_safe_area()",
            w =>
            {
                Controls(w);
                B(w).SafeAreaOverride = new Rect2(10, 20, 300, 200);
            });
        yield return Case.Same("TouchControl.fit_to_safe_area", "touch fit_to_safe_area", w => Case.Do(B(w).FitToSafeArea), "return w.button.fit_to_safe_area()",
            w =>
            {
                Controls(w);
                B(w).SafeAreaOverride = new Rect2(10, 20, 60, 70);
            }, w => B(w).GetGlobalRect());
        yield return Case.Same("TouchControl.get_safe_area_override", "touch get_safe_area_override",
            w => B(w).SafeAreaOverride, "return w.button.get_safe_area_override()",
            w =>
            {
                Controls(w);
                B(w).SafeAreaOverride = new Rect2(10, 20, 300, 200);
            });
        yield return Case.Same("TouchControl.get_safe_area_override", "touch get_safe_area_override unset",
            w => B(w).SafeAreaOverride, "return w.button.get_safe_area_override()", Controls);
        yield return Case.Same("TouchControl.set_safe_area_override", "touch set_safe_area_override with a Rect2",
            w => Done(() => B(w).SafeAreaOverride = new Rect2(1, 2, 3, 4)), "return w.button.set_safe_area_override(Rect2(1, 2, 3, 4))",
            Controls, w => B(w).SafeAreaOverride);
        yield return Case.Same("TouchControl.set_safe_area_override", "touch set_safe_area_override with a Rect2i",
            w => Done(() => B(w).SafeAreaOverride = new Rect2(1, 2, 3, 4)), "return w.button.set_safe_area_override(Rect2i(1, 2, 3, 4))",
            Controls, w => B(w).SafeAreaOverride);
        yield return Case.Same("TouchControl.set_safe_area_override", "touch set_safe_area_override with null",
            w => Done(() => B(w).SafeAreaOverride = null), "return w.button.set_safe_area_override(null)",
            w =>
            {
                Controls(w);
                B(w).SafeAreaOverride = new Rect2(1, 2, 3, 4);
            }, w => B(w).SafeAreaOverride);
        yield return Case.Same("TouchControl.set_safe_area_override", "touch set_safe_area_override refuses a string",
            w => NoCSharpForm(), "return w.button.set_safe_area_override(\"everywhere\")",
            w =>
            {
                Controls(w);
                B(w).SafeAreaOverride = new Rect2(1, 2, 3, 4);
            }, w => B(w).SafeAreaOverride);

        yield return Case.Same("VirtualButton.is_pressed", "button is_pressed", w => B(w).IsPressed, "return w.button.is_pressed()", Pressed);
        yield return Case.Same("VirtualButton.is_pressed", "button is_pressed after release", w => B(w).IsPressed, "return w.button.is_pressed()",
            w =>
            {
                Pressed(w);
                B(w).ReleaseAll();
            });
        yield return Case.Same("VirtualJoystick.get_value", "stick get_value", w => S(w).Value, "return w.stick.get_value()",
            w =>
            {
                Wired(w);
                S(w).HandlePointerEvent(HostObj<InputEvent>(w, "stick_down"));
                S(w).HandlePointerEvent(HostObj<InputEvent>(w, "stick_drag"));
                w.Tick();
            });
    }

    // ------------------------------------------------------------------
    //  InputDebugOverlay
    // ------------------------------------------------------------------

    private static IEnumerable<BehaviorCase> Overlay()
    {
        static InputDebugOverlay O(ParityWorld w) => HostObj<InputDebugOverlay>(w, "overlay");
        static void New(ParityWorld w) => w.Add("overlay", w.Own(new InputDebugOverlay { Name = "overlay", HistoryLength = 4 }));
        static void OnHost(ParityWorld w)
        {
            New(w);
            O(w).Host = w.Host;
            O(w).Refresh();
        }
        static void Pressed(ParityWorld w)
        {
            OnHost(w);
            w.Press(w.User, Key.Space, true);
            w.Press(w.User, Key.Space, false);
        }

        yield return Case.Same("InputDebugOverlay.set_host", "overlay set_host", w => Case.Do(() => O(w).Host = w.Host), "return w.overlay.set_host(w.host)",
            New, w => O(w).Host);
        yield return Case.Same("InputDebugOverlay.get_host", "overlay get_host", w => O(w).Host, "return w.overlay.get_host()", OnHost);
        yield return Case.Same("InputDebugOverlay.get_host", "overlay get_host unset", w => O(w).Host, "return w.overlay.get_host()", New);
        yield return Case.Same("InputDebugOverlay.set_user", "overlay set_user", w => Case.Do(() => O(w).User = w.Other), "return w.overlay.set_user(w.other)",
            OnHost, w => O(w).User);
        yield return Case.Same("InputDebugOverlay.get_user", "overlay get_user", w => O(w).User, "return w.overlay.get_user()",
            w =>
            {
                OnHost(w);
                O(w).User = w.Other;
            });
        yield return Case.Same("InputDebugOverlay.get_user", "overlay get_user once its user closed", w => O(w).User, "return w.overlay.get_user()",
            w =>
            {
                OnHost(w);
                O(w).User = w.Other;
                w.Other.Close();
            });
        yield return Case.Same("InputDebugOverlay.refresh", "overlay refresh", w => Case.Do(O(w).Refresh), "return w.overlay.refresh()", Pressed, w => O(w).Text);
        yield return Case.Same("InputDebugOverlay.get_text", "overlay get_text of every user", w => O(w).Text, "return w.overlay.get_text()",
            w =>
            {
                Pressed(w);
                O(w).Refresh();
            });
        yield return Case.Same("InputDebugOverlay.get_text", "overlay get_text of one user", w => O(w).Text, "return w.overlay.get_text()",
            w =>
            {
                OnHost(w);
                O(w).User = w.Other;
                O(w).Refresh();
            });
        yield return Case.Same("InputDebugOverlay.get_text", "overlay get_text of a closed user", w => O(w).Text, "return w.overlay.get_text()",
            w =>
            {
                OnHost(w);
                O(w).User = w.Other;
                w.Other.Close();
                O(w).Refresh();
            });
        yield return Case.Same("InputDebugOverlay.get_history", "overlay get_history", w => O(w).History, "return w.overlay.get_history()", Pressed);
        yield return Case.Same("InputDebugOverlay.get_history", "overlay get_history before watching", w => O(w).History, "return w.overlay.get_history()", New);
    }
}
