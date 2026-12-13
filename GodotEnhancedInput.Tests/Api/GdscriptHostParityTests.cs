using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity of the host and the objects and nodes around it (docs/gdscript.md): a GDScript compiled at run time
/// calls the snake_case forms of <see cref="EnhancedInput"/>, <see cref="InputDeviceInfo"/>, <see cref="InputRoute"/>,
/// <see cref="InputRouteConflict"/>, the adapter nodes and the touch controls, and must get what the C# members answer.
/// Wrong arguments report an error and return the neutral value: nothing throws into GDScript.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptHostParityTests
{
    private const string Source = """
        extends RefCounted

        func host_reads(host, user_id: String, pad_index: int) -> Dictionary:
            return {
                "user": host.get_user(user_id),
                "unknown_user": host.get_user("user 99.99@99"),
                "empty_user": host.get_user(""),
                "pad": host.get_joypad_device(pad_index),
                "no_pad": host.get_joypad_device(57),
                "custom": host.get_custom_device("pedals", 0),
                "no_custom": host.get_custom_device("", 0),
                "stuck": host.get_stuck_input_released(),
                "state": host.describe_state(false),
                "active_state": host.describe_state(true),
            }

        func device_facts(device) -> Dictionary:
            return {
                "id": device.get_id(),
                "kind": device.get_kind(),
                "index": device.get_index(),
                "previous_index": device.get_previous_index(),
                "connection_count": device.get_connection_count(),
                "connected_at_ms": device.get_connected_at_ms(),
                "model_key": device.get_model_key(),
                "profile": device.get_profile(),
                "family": device.get_family(),
                "style": device.get_style(),
                "features": device.get_features(),
                "hardware_features": device.get_hardware_features(),
                "vendor_id": device.get_vendor_id(),
                "product_id": device.get_product_id(),
                "can_vibrate": device.can_vibrate(),
                "has_light": device.has_light(),
                "has_motion_sensors": device.has_motion_sensors(),
                "connected": device.is_device_connected(),
            }

        func find_actions(host, user) -> Dictionary:
            return {
                "host_shared": host.find_action("jump"),
                "user_shared": user.find_action("jump"),
                "host_id_over_name": host.find_action("fire"),
                "user_id_over_name": user.find_action("fire"),
                "host_former": host.find_action("old_fire"),
                "user_former": user.find_action("old_fire"),
            }

        func invoke(target, method: String, args: Array):
            return target.callv(method, args)

        func filter_round_trip(host) -> Dictionary:
            var out := {}
            for name in ["any_joypad", "unclaimed_joypads", "any_xr", "any_backend_device"]:
                out[name] = host.device_route(name).get_filter()
            return out

        func conflict(user, route) -> Dictionary:
            var conflicts: Array = user.try_set_route(route)
            return {} if conflicts.is_empty() else {"what": conflicts[0].get_what(), "filter": conflicts[0].get_filter()}
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var reader = new RefCounted();
        reader.SetScript(script);
        return reader;
    }

    private static Variant Invoke(GodotObject script, GodotObject target, string method, params Variant[] args)
        => script.Call("invoke", target, method, new Godot.Collections.Array(args));

    // A rejected call answers false, as a bool: an exception escaping into the engine would answer nil instead.
    private static void Rejected(GodotObject script, GodotObject target, string method, params Variant[] args)
    {
        var answer = Invoke(script, target, method, args);
        Assert.Equal(Variant.Type.Bool, answer.VariantType);
        Assert.False(answer.AsBool(), $"{method} accepted what it should reject");
    }

    private static EnhancedInput NewHost() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    // ------------------------------------------------------------------
    //  The host
    // ------------------------------------------------------------------

    [Fact]
    public void HostLookups_MatchTheCSharpMembers()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(3, true, "030000005e0400008e02000014010000", "parity-serial", "Parity Pad");
            var user = host.CreateUser(InputRoute.Manual());
            var closed = host.CreateUser(InputRoute.Manual());
            string closedId = closed.get_id();
            closed.Close();
            using var script = Script();

            using var read = script.Call("host_reads", host, user.get_id(), 3).AsGodotDictionary();
            Assert.Same(host.GetUser(user.Id), read["user"].AsGodotObject());
            Assert.Null(read["unknown_user"].AsGodotObject());
            Assert.Null(read["empty_user"].AsGodotObject());
            Assert.Same(host.GetJoypadDevice(3), read["pad"].AsGodotObject());
            Assert.NotNull(read["pad"].AsGodotObject());
            Assert.Null(read["no_pad"].AsGodotObject());
            Assert.Same(host.GetCustomDevice("pedals", 0), read["custom"].AsGodotObject());
            Assert.Null(read["no_custom"].AsGodotObject());
            Assert.Equal(host.StuckInputReleased, read["stuck"].AsInt32());
            Assert.Equal(host.DescribeState(false), read["state"].AsString());
            Assert.Equal(host.DescribeState(true), read["active_state"].AsString());

            // A closed user's id finds nothing, as C#'s GetUser.
            Assert.Null(Invoke(script, host, "get_user", closedId).AsGodotObject());
            Assert.Null(host.GetUser(closed.Id));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FindAction_OnTheHost_FollowsTheUsersLookupRules()
    {
        var first = Make.Action("jump");
        first.Id = "first_jump";
        var second = Make.Action("jump");
        second.Id = "second_jump";
        var named = Make.Action("fire");
        named.Id = "named_fire";
        var byId = Make.Action("shoot");
        byId.Id = "fire";
        byId.FormerIds = new[] { "old_fire" };
        var config = new EnhancedInputConfig();
        foreach (var action in new[] { first, second, named, byId }) config.Actions.Add(action);
        var host = NewHost();
        host.Configuration = config;
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            Assert.Same(config, user.Configuration);
            Assert.Throws<ArgumentException>(() => user.FindAction("jump"));
            Assert.Null(host.FindAction("jump"));   // documented: null for a name several share
            Assert.Same(byId, user.FindAction("fire"));
            Assert.Same(byId, host.FindAction("fire"));   // an id before a name, as the user looks
            Assert.Same(first, host.FindAction("first_jump"));

            using var script = Script();
            using var found = script.Call("find_actions", host, user).AsGodotDictionary();
            Assert.Null(found["host_shared"].AsGodotObject());
            Assert.Null(found["user_shared"].AsGodotObject());
            Assert.Same(byId, found["host_id_over_name"].AsGodotObject());
            Assert.Same(byId, found["user_id_over_name"].AsGodotObject());
            Assert.Same(byId, found["host_former"].AsGodotObject());
            Assert.Same(byId, found["user_former"].AsGodotObject());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void NotifyJoypadConnection_FromGDScript_RegistersThePadAsCSharpDoes()
    {
        var scripted = NewHost();
        var direct = NewHost();
        try
        {
            using var script = Script();
            Assert.True(Invoke(script, scripted, "notify_joypad_connection", 4, true, "030000005e0400008e02000014010000", "serial-4", "Parity Pad").AsBool());
            direct.NotifyJoypadConnection(4, true, "030000005e0400008e02000014010000", "serial-4", "Parity Pad");
            var a = scripted.GetJoypadDevice(4);
            var b = direct.GetJoypadDevice(4);
            Assert.NotNull(a);
            Assert.Equal((b.Id, b.Name, b.Guid, b.Serial, b.ModelKey, b.VendorId, b.ProductId, b.Family),
                         (a.Id, a.Name, a.Guid, a.Serial, a.ModelKey, a.VendorId, a.ProductId, a.Family));
            Assert.True(a.IsDeviceConnected);

            // "" is "not known", as C#'s null: a pad Godot does not report gets the fallback name.
            Assert.True(Invoke(script, scripted, "notify_joypad_connection", 5, true, "", "", "").AsBool());
            direct.NotifyJoypadConnection(5, true, null, null, null);
            Assert.Equal(direct.GetJoypadDevice(5).Name, scripted.GetJoypadDevice(5).Name);

            Assert.True(Invoke(script, scripted, "notify_joypad_connection", 4, false, "", "", "").AsBool());
            Assert.False(a.IsDeviceConnected);

            int before = scripted.Devices.Count;
            Rejected(script, scripted, "notify_joypad_connection", -1, true, "x", "", "");
            Assert.Equal(before, scripted.Devices.Count);
        }
        finally { scripted.Free(); direct.Free(); }
    }

    [Fact]
    public void PublishFrames_FromGDScript_PublishesTheLoop_AndRejectsAnUnknownLoop()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        using var script = Script();
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(rig.User.WasPressed(jump));
        Assert.False(rig.User.Physics.WasPressed(jump), "nothing published yet");

        Rejected(script, rig.Host, "publish_frames", 7);
        Assert.False(rig.User.Physics.WasPressed(jump), "an unknown loop publishes nothing");
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Host.PublishFrames((InputLoop)7));

        Assert.True(Invoke(script, rig.Host, "publish_frames", (int)InputLoop.Physics).AsBool());
        Assert.True(rig.User.Physics.WasPressed(jump));
        Assert.False(rig.User.Process.WasPressed(jump), "only the loop named");
        Assert.True(Invoke(script, rig.Host, "publish_frames", (int)InputLoop.Process).AsBool());
        Assert.True(rig.User.Process.WasPressed(jump));
    }

    [Fact]
    public void ResetAllInput_FromGDScript_CutsOffWithTheReason_AndRejectsAnUnknownOne()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        using var script = Script();

        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(rig.User.IsInputDown(jump));
        foreach (var wrong in new Variant[] { "no_such_reason", 3.5, 999, new Godot.Collections.Array() })
            Rejected(script, rig.Host, "reset_all_input", wrong);
        rig.Tick();
        Assert.True(rig.User.IsInputDown(jump), "a rejected reason cuts nothing off");

        Assert.True(Invoke(script, rig.Host, "reset_all_input", "focuslost").AsBool());   // by name, any case
        rig.Tick();
        Assert.False(rig.User.IsInputDown(jump));
        Assert.Equal(InputEndReason.FocusLost, rig.User.GetState(jump).EndReason);

        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(Invoke(script, rig.Host, "reset_all_input", default(Variant)).AsBool());   // null: Cleared, as C#'s ResetAllInput()
        rig.Tick();
        Assert.Equal(InputEndReason.Cleared, rig.User.GetState(jump).EndReason);

        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(Invoke(script, rig.Host, "reset_all_input", (int)InputEndReason.ApplicationSuspended).AsBool());
        rig.Tick();
        Assert.Equal(InputEndReason.ApplicationSuspended, rig.User.GetState(jump).EndReason);
    }

    [Fact]
    public void VerifyConnectedDevices_FromGDScript_DropsPadsGodotDoesNotReport()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(6, true, "ghost-pad", "ghost", "Ghost Pad");   // a pad Godot never saw
            var ghost = host.GetJoypadDevice(6);
            Assert.True(ghost.IsDeviceConnected);
            using var script = Script();
            Invoke(script, host, "verify_connected_devices");
            Assert.False(ghost.IsDeviceConnected, "the headless engine reports no pad at index 6");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SetDeviceControl_FromGDScript_MatchesCSharp_AndValidates()
    {
        var gas = Make.Action("gas", ActionValueKind.Axis1D);
        var aim = Make.Action("aim", ActionValueKind.Axis3D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("pedals",
            Make.Bind(gas, InputSource.ForDeviceControl("pedals", "gas")), Make.Bind(aim, InputSource.ForDeviceControl("pedals", "aim"))));
        var pedals = tester.AddDevice("pedals", "Parity Pedals", "parity-pedals");
        using var script = Script();
        var host = tester.Host;

        Assert.True(Invoke(script, host, "set_device_control", "pedals", pedals.Index, "gas", 0.25).AsBool());
        tester.Tick();
        float scripted = tester.User.Read(gas).AsFloat();
        host.SetDeviceControl("pedals", pedals.Index, "gas", new Vector3(0.75f, 0f, 0f));
        tester.Tick();
        Assert.Equal(0.25f, scripted, 6);
        Assert.Equal(0.75f, tester.User.Read(gas).AsFloat(), 6);

        Assert.True(Invoke(script, host, "set_device_control", "pedals", pedals.Index, "aim", new Vector3(1, 2, 3)).AsBool());
        tester.Tick();
        Assert.Equal(new Vector3(1, 2, 3), tester.User.Read<Vector3>(aim));
        Assert.True(Invoke(script, host, "set_device_control", "pedals", pedals.Index, "gas", true).AsBool());
        tester.Tick();
        Assert.Equal(1f, tester.User.Read(gas).AsFloat(), 6);

        // Each wrong argument reports an error, returns false and writes nothing.
        foreach (var args in new[]
        {
            new Variant[] { "", pedals.Index, "gas", 0.5 },
            new Variant[] { "pedals", -1, "gas", 0.5 },
            new Variant[] { "pedals", pedals.Index, "", 0.5 },
            new Variant[] { "pedals", pedals.Index, "gas", "half" },
            new Variant[] { "pedals", pedals.Index, "gas", default(Variant) },
        })
            Rejected(script, host, "set_device_control", args);
        tester.Tick();
        Assert.Equal(1f, tester.User.Read(gas).AsFloat(), 6);
    }

    [Fact]
    public void SetDevicePose_FromGDScript_CommitsThePose_AndValidates()
    {
        var head = Make.Action("head", ActionValueKind.Pose3D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tracker", Make.Bind(head, InputSource.Pose("tracker", "head"))));
        var tracker = tester.AddDevice("tracker", "Parity Tracker", "parity-tracker");
        using var script = Script();
        var host = tester.Host;

        var pose = new Godot.Collections.Dictionary { ["position"] = new Vector3(0, 1.7f, 0), ["rotation"] = Quaternion.Identity };
        Assert.True(Invoke(script, host, "set_device_pose", "tracker", tracker.Index, "head", pose).AsBool());
        tester.Tick();
        Assert.True(tester.User.Read(head).TryAsPose(out var read));
        Assert.Equal(new Vector3(0, 1.7f, 0), read.Position);
        Assert.True(tester.User.IsTriggered(head));

        // What GDScript reads back is what it can commit again.
        var back = tester.User.get_pose(head);
        Assert.True(Invoke(script, host, "set_device_pose", "tracker", tracker.Index, "head", back).AsBool());
        tester.Tick();
        Assert.True(tester.User.Read(head).TryAsPose(out var again));
        Assert.Equal(read.Position, again.Position);

        foreach (var args in new[]
        {
            new Variant[] { "", tracker.Index, "head", pose },
            new Variant[] { "tracker", -2, "head", pose },
            new Variant[] { "tracker", tracker.Index, "", pose },
            new Variant[] { "tracker", tracker.Index, "head", new Godot.Collections.Dictionary { ["position"] = "up" } },
            new Variant[] { "tracker", tracker.Index, "head", new Godot.Collections.Dictionary { ["tracking"] = -5 } },
        })
            Rejected(script, host, "set_device_pose", args);
        tester.Tick();
        Assert.True(tester.User.IsTriggered(head), "a rejected pose changes nothing");

        // "present": false clears it, as a pose with no tracking does in C#.
        Assert.True(Invoke(script, host, "set_device_pose", "tracker", tracker.Index, "head", new Godot.Collections.Dictionary { ["present"] = false }).AsBool());
        tester.Tick();
        Assert.False(tester.User.IsTriggered(head));
    }

    // ------------------------------------------------------------------
    //  Devices, routes and conflicts
    // ------------------------------------------------------------------

    [Fact]
    public void DeviceGetters_MatchTheCSharpProperties_ForEveryDevice()
    {
        var host = NewHost();
        using var tester = new InputTester();
        try
        {
            host.NotifyJoypadConnection(2, true, "030000005e0400008e02000014010000", "dev-serial", "Parity Pad");
            host.NotifyJoypadConnection(2, false);
            host.NotifyJoypadConnection(3, true, "030000005e0400008e02000014010000", "dev-serial", "Parity Pad");   // back under another index
            tester.AddDevice("wheel", "Parity Wheel", "parity-wheel");
            using var script = Script();
            var devices = host.Devices.Concat(tester.Host.Devices).ToList();
            Assert.Contains(devices, d => d.PreviousIndex == 2);
            Assert.Contains(devices, d => d.Kind == DeviceKind.Custom);
            foreach (var d in devices)
            {
                using var facts = script.Call("device_facts", d).AsGodotDictionary();
                Assert.Equal(d.Id, facts["id"].AsString());
                Assert.Equal((int)d.Kind, facts["kind"].AsInt32());
                Assert.Equal(d.Index, facts["index"].AsInt32());
                Assert.Equal(d.PreviousIndex, facts["previous_index"].AsInt32());
                Assert.Equal(d.ConnectionCount, facts["connection_count"].AsInt32());
                Assert.Equal(d.ConnectedAtMs, facts["connected_at_ms"].AsUInt64());
                Assert.Equal(d.ModelKey, facts["model_key"].AsString());
                Assert.Same(d.Profile, facts["profile"].AsGodotObject());
                Assert.Equal((int)d.Family, facts["family"].AsInt32());
                Assert.Equal((int)d.Style, facts["style"].AsInt32());
                Assert.Equal((long)d.Features, facts["features"].AsInt64());
                Assert.Equal((long)d.HardwareFeatures, facts["hardware_features"].AsInt64());
                Assert.Equal(d.VendorId, facts["vendor_id"].AsInt32());
                Assert.Equal(d.ProductId, facts["product_id"].AsInt32());
                Assert.Equal(d.CanVibrate, facts["can_vibrate"].AsBool());
                Assert.Equal(d.HasLight, facts["has_light"].AsBool());
                Assert.Equal(d.HasMotionSensors, facts["has_motion_sensors"].AsBool());
                Assert.Equal(d.IsDeviceConnected, facts["connected"].AsBool());
            }
            var pad = host.GetJoypadDevice(3);
            Assert.Equal(0x045e, pad.VendorId);   // the GUID's vendor reached GDScript, not only zeros
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RouteFilterNames_RoundTrip_AndConflictsSayWhat()
    {
        var host = NewHost();
        try
        {
            using var script = Script();
            using var names = script.Call("filter_round_trip", host).AsGodotDictionary();
            foreach (var (name, filter) in names) Assert.Equal(name.AsString(), filter.AsString());

            host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            var other = host.CreateUser(InputRoute.Manual());
            var route = InputRoute.ForDevices(DeviceFilter.AnyJoypad);
            Assert.False(other.TrySetRoute(route, out var conflicts));
            using var observed = script.Call("conflict", other, route).AsGodotDictionary();
            Assert.Equal(Assert.Single(conflicts).What, observed["what"].AsString());
            Assert.Equal("any_joypad", observed["filter"].AsString());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RouteDeviceArrays_WithWrongElements_ReturnNull_WithoutThrowing()
    {
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(2, true, "route-pad", "route-serial", "Route Pad");
            var pad = host.GetJoypadDevice(2);
            using var script = Script();
            foreach (var wrong in new[] { new Godot.Collections.Array { 1 }, new Godot.Collections.Array { default(Variant) }, new Godot.Collections.Array { "pad" }, new Godot.Collections.Array { host } })
            {
                Assert.Null(Invoke(script, host, "device_route", wrong).AsGodotObject());
                Assert.Null(Invoke(script, InputRoute.ForDevices(pad), "with_devices", wrong).AsGodotObject());
                // without_devices ignores a null, as C#'s WithoutDevices does: only other elements are refused.
                if (wrong[0].VariantType != Variant.Type.Nil)
                    Assert.Null(Invoke(script, InputRoute.ForDevices(pad), "without_devices", wrong).AsGodotObject());
            }
            var keyboard = host.GetDevice("keyboard_mouse");
            Assert.Null(Invoke(script, host, "device_route", new Godot.Collections.Array { keyboard }).AsGodotObject());
            Assert.Null(Invoke(script, host, "device_route", "no_such_filter").AsGodotObject());
            Assert.Null(Invoke(script, host, "device_route", 3).AsGodotObject());
            var made = Invoke(script, host, "device_route", new Godot.Collections.Array { pad }).AsGodotObject() as InputRoute;
            Assert.Same(pad, Assert.Single(made!.Devices));
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Nodes
    // ------------------------------------------------------------------

    private static Window Root => ((SceneTree)Engine.GetMainLoop()).Root;

    [Fact]
    public void ContextNodeRefresh_FromGDScript_HoldsTheContextAgain()
    {
        var host = NewHost();
        var node = new EnhancedInputContextNode();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("parity_menu");
            node.Context = context;
            Root.AddChild(node);
            using var script = Script();
            Invoke(script, node, "set_user", user);
            Assert.True(node.IsHolding);
            Assert.Equal(node.IsHolding, Invoke(script, node, "is_holding").AsBool());

            user.ClearAllContexts();   // the hold ends behind the node's back
            Assert.False(Invoke(script, node, "is_holding").AsBool());
            Invoke(script, node, "refresh");
            Assert.True(node.IsHolding);
            Assert.Contains(context, user.Contexts);
        }
        finally { node.GetParent()?.RemoveChild(node); node.Free(); host.Free(); }
    }

    [Fact]
    public void UIAdapterRefresh_FromGDScript_MatchesIsListening()
    {
        var host = NewHost();
        var root = new Control();
        var adapter = new InputUIAdapter();
        try
        {
            root.AddChild(new Button { FocusMode = Control.FocusModeEnum.All });
            root.AddChild(adapter);
            Root.AddChild(root);
            var user = host.CreateUser(InputRoute.Manual());
            using var script = Script();
            Invoke(script, adapter, "set_user", user);
            Invoke(script, adapter, "refresh");
            Assert.True(adapter.IsListening);
            Assert.Equal(adapter.IsListening, Invoke(script, adapter, "is_listening").AsBool());
            user.Close();
            Invoke(script, adapter, "refresh");
            Assert.False(Invoke(script, adapter, "is_listening").AsBool());
            Assert.Null(Invoke(script, adapter, "get_user").AsGodotObject());
        }
        finally { root.GetParent()?.RemoveChild(root); root.Free(); host.Free(); }
    }

    [Fact]
    public void TouchControlForms_FromGDScript_MatchCSharp_AndValidate()
    {
        var host = NewHost();
        var button = new VirtualButton { Position = Vector2.Zero, Size = new Vector2(100, 100), KeepInSafeArea = false };
        var stick = new VirtualJoystick { Position = new Vector2(200, 0), Size = new Vector2(100, 100), KeepInSafeArea = false };
        try
        {
            Root.AddChild(button);
            Root.AddChild(stick);
            var user = host.CreateUser(InputRoute.Manual());
            using var script = Script();
            Invoke(script, button, "set_user", user);
            Assert.Same(user, Invoke(script, button, "get_user").AsGodotObject());

            var down = new InputEventScreenTouch { Index = 0, Position = new Vector2(50, 50), Pressed = true };
            Assert.True(Invoke(script, button, "handle_pointer_event", down).AsBool());
            Assert.True(button.IsPressed);
            Assert.Equal(button.IsPressed, Invoke(script, button, "is_pressed").AsBool());
            Invoke(script, button, "release_all");
            Assert.False(Invoke(script, button, "is_pressed").AsBool());
            Rejected(script, button, "handle_pointer_event", default(Variant));   // no event: nothing used

            Invoke(script, button, "set_editing", true);
            Assert.True(button.Editing);
            Assert.True(Invoke(script, button, "is_editing").AsBool());
            Assert.False(Invoke(script, button, "handle_pointer_event", down).AsBool(), "an edited control does not act");
            Invoke(script, button, "set_editing", false);

            Assert.Equal(button.GetSafeArea(), Invoke(script, button, "get_safe_area").AsRect2());
            Assert.Equal(Variant.Type.Nil, Invoke(script, button, "get_safe_area_override").VariantType);
            var area = new Rect2(10, 20, 300, 200);
            Assert.True(Invoke(script, button, "set_safe_area_override", area).AsBool());
            Assert.Equal(area, button.SafeAreaOverride);
            Assert.Equal(area, Invoke(script, button, "get_safe_area_override").AsRect2());
            Assert.Equal(area, Invoke(script, button, "get_safe_area").AsRect2());
            Invoke(script, button, "fit_to_safe_area");
            Assert.True(area.Encloses(button.GetGlobalRect()), "fitted into the override");
            Assert.True(Invoke(script, button, "set_safe_area_override", new Rect2I(0, 0, 50, 60)).AsBool());
            Assert.Equal(new Rect2(0, 0, 50, 60), button.SafeAreaOverride);
            Rejected(script, button, "set_safe_area_override", "everywhere");
            Assert.Equal(new Rect2(0, 0, 50, 60), button.SafeAreaOverride);
            Assert.True(Invoke(script, button, "set_safe_area_override", default(Variant)).AsBool());
            Assert.Null(button.SafeAreaOverride);

            Invoke(script, stick, "set_user", user);
            Assert.True(Invoke(script, stick, "handle_pointer_event", new InputEventScreenTouch { Index = 1, Position = new Vector2(250, 50), Pressed = true }).AsBool());
            Invoke(script, stick, "handle_pointer_event", new InputEventScreenDrag { Index = 1, Position = new Vector2(290, 50), Relative = new Vector2(40, 0) });
            Assert.Equal(stick.Value, Invoke(script, stick, "get_value").AsVector2());
            Assert.NotEqual(Vector2.Zero, stick.Value);
            Invoke(script, stick, "release_all");
            Assert.Equal(stick.Value, Invoke(script, stick, "get_value").AsVector2());
        }
        finally
        {
            foreach (var n in new Node[] { button, stick }) { n.GetParent()?.RemoveChild(n); n.Free(); }
            host.Free();
        }
    }

    [Fact]
    public void DebugOverlayForms_FromGDScript_MatchTextAndHistory()
    {
        var jump = Make.Action("jump");
        var host = NewHost();
        var overlay = new InputDebugOverlay { HistoryLength = 4 };
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "parity" });
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            using var script = Script();
            Invoke(script, overlay, "set_host", host);
            Invoke(script, overlay, "refresh");   // watches the host's users from here on
            Assert.Equal(overlay.Text, Invoke(script, overlay, "get_text").AsString());
            Assert.Contains("parity", overlay.Text);
            Assert.Empty(Invoke(script, overlay, "get_history").AsStringArray());

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Invoke(script, overlay, "refresh");
            var history = Invoke(script, overlay, "get_history").AsStringArray();
            Assert.Equal(overlay.History, history);
            Assert.NotEmpty(history);
            Assert.Equal(overlay.Text, Invoke(script, overlay, "get_text").AsString());
        }
        finally { overlay.Free(); host.Free(); }
    }
}
