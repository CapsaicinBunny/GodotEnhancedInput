using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity on real engine execution (api-proposal.md §5, §8): a GDScript compiled at run time reads the same
/// frames as C# does through the C# API, and the two must agree value for value. The documented GDScript surface
/// (docs/gdscript.md) must match the snake_case methods that Godot exposes on the host, users, and their feature objects.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptParityTests
{
    private const string ReaderSource = """
        extends RefCounted

        func read(user, other, digital: Array, axes: Array, planar: Array, poses: Array) -> Dictionary:
            var out := {}
            for a in digital + axes + planar + poses:
                out[a + ":is_triggered"] = user.is_triggered(a)
                out[a + ":is_input_down"] = user.is_input_down(a)
                out[a + ":was_pressed"] = user.was_pressed(a)
                out[a + ":was_released"] = user.was_released(a)
                out[a + ":was_started"] = user.was_started(a)
                out[a + ":was_completed"] = user.was_completed(a)
                out[a + ":was_triggered"] = user.was_triggered(a)
                out[a + ":was_canceled"] = user.was_canceled(a)
                out[a + ":get_phase"] = user.get_phase(a)
                out[a + ":has_value"] = user.has_value(a)
                out[a + ":press_count"] = user.get_state(a)["press_count"]
                out[a + ":physics.was_pressed"] = user.physics.was_pressed(a)
                out[a + ":physics.was_released"] = user.physics.was_released(a)
                out[a + ":physics.is_triggered"] = user.physics.is_triggered(a)
                out[a + ":physics.press_count"] = user.physics.get_state(a)["press_count"]
            for a in digital:
                out[a + ":get_bool"] = user.get_bool(a)
                out[a + ":get_axis"] = user.get_axis(a)
                out[a + ":other.is_triggered"] = other.is_triggered(a)
                out[a + ":other.was_pressed"] = other.was_pressed(a)
            for a in axes:
                out[a + ":get_axis"] = user.get_axis(a)
                out[a + ":physics.get_axis"] = user.physics.get_axis(a)
                out[a + ":get_float"] = user.get_float(a)
                out[a + ":physics.get_float"] = user.physics.get_float(a)
            for a in axes + planar:
                out[a + ":get_vector"] = user.get_vector(a)
                out[a + ":get_vector2"] = user.get_vector2(a)
                out[a + ":physics.get_vector2"] = user.physics.get_vector2(a)
                out[a + ":get_vector3"] = user.get_vector3(a)
                out[a + ":get_vector4"] = user.get_vector4(a)
            for a in poses:
                var pose: Dictionary = user.get_pose(a)
                out[a + ":get_pose.present"] = pose["present"]
                out[a + ":get_pose.valid"] = pose["valid"]
                out[a + ":get_pose.position"] = pose["position"]
                out[a + ":get_pose.rotation"] = pose["rotation"]
                out[a + ":get_sample.tracked"] = user.get_sample(a)["tracked"]
            return out

        func try_move(user, route) -> Dictionary:
            var conflicts: Array = user.try_set_route(route)
            if conflicts.is_empty():
                return {}
            var conflict = conflicts[0]
            return {
                "reason": conflict.get_reason(),
                "holder": conflict.get_holder(),
                "device": conflict.get_device(),
                "window": conflict.get_window(),
                "filter": conflict.get_filter(),
                "message": conflict.get_message(),
            }

        func exposes(target, names: Array) -> Array:
            var missing := []
            for n in names:
                if not target.has_method(n):
                    missing.append(n)
            return missing
        """;

    private static GodotObject Reader()
    {
        var script = new GDScript { SourceCode = ReaderSource };
        Assert.Equal(Error.Ok, script.Reload());
        var reader = new RefCounted();
        reader.SetScript(script);
        return reader;
    }

    // The snake_case members of the host: GDScript's facade.
    private static List<string> FacadeMethods() => SnakeCase(typeof(EnhancedInput));

    private static List<string> SnakeCase(Type type)
        => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)   // property accessors: GDScript reads those as properties
            .Select(m => m.Name).Where(n => n.Length > 0 && char.IsLower(n[0]) && n.All(c => char.IsLower(c) || char.IsDigit(c) || c == '_'))
            .Distinct().Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void EveryFacadeMethod_IsCallableFromGDScript_AndDocumented()
    {
        var names = FacadeMethods();
        Assert.Contains("create_user", names);
        Assert.DoesNotContain("get_vector", names);   // reading actions is a user's
        var host = new EnhancedInput();
        try
        {
            var missing = Reader().Call("exposes", host, new Godot.Collections.Array(names.Select(n => Variant.From(n)))).AsGodotArray();
            Assert.Empty(missing.Select(v => v.AsString()));
        }
        finally { host.Free(); }

        var docs = File.ReadAllText(Path.Combine(Path.GetDirectoryName(PublicApiTests.SnapshotPath)!, "..", "..", "docs", "gdscript.md"));
        // Named in code spans: `name(…)` or `name`.
        bool Documented(string n) => docs.Contains($"`{n}(") || docs.Contains($"`{n}`");
        var undocumented = names.Where(n => !Documented(n)).ToList();
        Assert.Empty(undocumented);
        // And the other way: every method the page names as a call exists.
        var named = System.Text.RegularExpressions.Regex.Matches(docs, @"`([a-z][a-z0-9_]*)\(").Select(m => m.Groups[1].Value).Distinct();
        // The user API's objects: users, routes, devices, route conflicts, frames, holds, scopes and subscriptions.
        var objectNames = UserApiTypes.Append(typeof(VirtualButton)).Append(typeof(VirtualJoystick)).SelectMany(SnakeCase).ToHashSet();
        Assert.True(Documented("process") && Documented("physics"), "the user's frame properties are on the page");
        foreach (var feature in new[] { "layouts", "prompts", "modes", "view", "sensors", "rebinding", "profiles", "ownership", "haptics", "recording", "diagnostics" })
            Assert.True(Documented(feature), $"user.{feature} is on the page");
        var unknownCalls = named.Where(n => !names.Contains(n) && !objectNames.Contains(n)).ToList();
        Assert.Empty(unknownCalls);
        var undocumentedObjects = objectNames.Where(n => !Documented(n)).ToList();
        Assert.Empty(undocumentedObjects);   // and every method of theirs is on the page
        // The host reads no actions and takes no player index: no `_for` forms are left.
        Assert.DoesNotContain(names, n => n.EndsWith("_for"));
    }

    private static readonly Type[] UserApiTypes =
    {
        typeof(InputUser), typeof(InputRoute), typeof(InputDeviceInfo), typeof(InputRouteConflict), typeof(InputFrame),
        typeof(InputFrameCapture), typeof(InputTester), typeof(ContextHandle), typeof(InputScope), typeof(ActionSubscription), typeof(InjectionHandle), typeof(VirtualControlHandle),
        typeof(InputUserLayouts), typeof(InputUserPrompts), typeof(InputUserModes), typeof(InputUserView), typeof(InputUserSensors),
        typeof(InputUserRebinding), typeof(InputRebindSession), typeof(InputUserProfiles), typeof(InputUserOwnership), typeof(InputUserHaptics),
        typeof(InputUserRecording), typeof(InputUserDiagnostics), typeof(InputUserNode), typeof(InputJoinAdapter), typeof(InputUIAdapter), typeof(EnhancedInputContextNode), typeof(TouchControl), typeof(InputDebugOverlay),
    };

    // Each object's snake_case methods are callable on a real instance: its class is a script Godot knows (a C# class
    // outside a file of its own name is not, and GDScript would see none of its methods).
    [Fact]
    public void EveryUserApiObject_ExposesItsSnakeCaseMethods_ToGDScript()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var node = new InputUserNode();
        var joining = new InputJoinAdapter();
        var contextNode = new EnhancedInputContextNode();
        var button = new VirtualButton();
        var overlay = new InputDebugOverlay();
        var uiAdapter = new InputUIAdapter();
        var tester = new InputTester();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var exclusive = InputRoute.ForDevices(DeviceFilter.AnyJoypad);
            host.CreateUser(exclusive);
            Assert.False(user.TrySetRoute(exclusive, out var conflicts));
            var instances = new GodotObject[]
            {
                user, user.Route, host.GetDevice("keyboard_mouse"), Assert.Single(conflicts), user.Process, user.CaptureFrame(), tester,
                user.PushContext(Make.Context("game")), user.CreateScope(), user.On(jump, ActionEvents.Triggered, _ => { }),
                user.BeginInjection(jump, true), user.HoldVirtualControl("touch", 1f),
                user.Layouts, user.Prompts, user.Modes, user.View, user.Sensors, user.Rebinding, user.Rebinding.BeginSession(), user.Profiles, user.Ownership, user.Haptics, user.Recording, user.Diagnostics,
                node, joining, uiAdapter, contextNode, button, overlay,
            };
            var reader = Reader();
            for (int i = 0; i < UserApiTypes.Length; i++)
            {
                Assert.IsAssignableFrom(UserApiTypes[i], instances[i]);   // a touch control is tried as a VirtualButton
                var names = new Godot.Collections.Array(SnakeCase(UserApiTypes[i]).Select(n => Variant.From(n)));
                var missing = reader.Call("exposes", instances[i], names).AsGodotArray().Select(v => v.AsString());
                Assert.Empty(missing);
            }
            Assert.IsType<InputFrame>(user.Get("physics").AsGodotObject());
            Assert.Same(user.Process, user.Get("process").AsGodotObject());
            foreach (var feature in new[] { "layouts", "prompts", "modes", "view", "sensors", "rebinding", "profiles", "ownership", "haptics", "recording", "diagnostics" })
                Assert.IsAssignableFrom<IUserFeature>(user.Get(feature).AsGodotObject());
        }
        finally { host.Free(); node.Free(); joining.Free(); contextNode.Free(); button.Free(); overlay.Free(); uiAdapter.Free(); tester.Close(); }
    }

    [Fact]
    public void GDScriptRouteConflictsMatchCSharpAndRejectTheChange()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(2, true, "parity-pad", "parity-serial", "Test Pad");
            var pad = host.GetJoypadDevice(2);
            var route = InputRoute.ForDevices(pad);
            var owner = host.CreateUser(route);
            var candidate = host.CreateUser(InputRoute.Manual());
            Assert.False(candidate.TrySetRoute(route, out var conflicts));
            var expected = Assert.Single(conflicts);
            using var reader = Reader();
            using var observed = reader.Call("try_move", candidate, route).AsGodotDictionary();
            Assert.Equal((int)expected.Reason, observed["reason"].AsInt32());
            Assert.Same(expected.Holder, observed["holder"].AsGodotObject());
            Assert.Same(expected.Device, observed["device"].AsGodotObject());
            Assert.Null(observed["window"].AsGodotObject());
            Assert.Equal("", observed["filter"].AsString());
            Assert.Equal(expected.ToString(), observed["message"].AsString());
            Assert.True(candidate.Route.IsManual);

            owner.Close();
            using var accepted = reader.Call("try_move", candidate, route).AsGodotDictionary();
            Assert.Empty(accepted);
            Assert.Same(pad, Assert.Single(candidate.Route.Devices));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GDScriptReads_MatchTheCSharpApi_FrameByFrame()
    {
        var jump = Make.Action("jump");
        var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var head = Make.Action("head", ActionValueKind.Pose3D);
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            other.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            user.PushContext(Make.Context("game",
                Make.Bind(jump, Key.Space), Make.Bind(throttle, Key.T), Make.Bind(move, InputSourcePath.Parse("wasd")),
                Make.Bind(head, InputSource.ForVirtual("head"))));
            var reader = Reader();
            var digital = new Godot.Collections.Array { "jump" };
            var axes = new Godot.Collections.Array { "throttle" };
            var planar = new Godot.Collections.Array { "move" };
            var poses = new Godot.Collections.Array { "head" };
            var actions = new[] { jump, throttle, move, head };

            var frames = new System.Action[]
            {
                () =>
                {
                    user.Feed(Rig.KeyEvent(Key.Space, true));
                    user.Feed(Rig.KeyEvent(Key.D, true));
                    user.Inject(head, ActionValue.FromPose(new InputPose
                        { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
                },
                () => { },
                () =>
                {
                    user.Feed(Rig.KeyEvent(Key.Space, false));
                    user.Feed(Rig.KeyEvent(Key.T, true));
                    user.Feed(Rig.KeyEvent(Key.W, true));
                },
                () =>
                {
                    user.Feed(Rig.KeyEvent(Key.D, false));
                    user.Feed(Rig.KeyEvent(Key.Space, true));
                    user.Feed(Rig.KeyEvent(Key.Space, false));
                    other.Feed(Rig.KeyEvent(Key.Space, true));
                },
            };
            for (int f = 0; f < frames.Length; f++)
            {
                frames[f]();
                host.Tick(Rig.Dt);
                if (f != 1) host.PublishFrames(InputLoop.Physics);   // frame 1 has no physics step: its edges reach frame 2's
                var read = reader.Call("read", user, other, digital, axes, planar, poses).AsGodotDictionary();
                var expected = Expected(user, actions, axes: new[] { throttle }, planar: new[] { move }, poses: new[] { head });
                expected["jump:other.is_triggered"] = other.IsTriggered(jump);
                expected["jump:other.was_pressed"] = other.WasPressed(jump);
                Assert.Equal(expected.Count, read.Count);
                foreach (var (key, value) in expected)
                {
                    Assert.True(read.ContainsKey(key), $"frame {f}: GDScript did not read {key}");
                    Assert.True(Same(value, read[key]), $"frame {f}: {key} is {Show(read[key])} in GDScript, {Show(value)} in C#");
                }
                // The frames do move: a press, a hold, a release with new presses, a release and a tap.
                bool[] pressed = { true, false, false, true }, released = { false, false, true, true };
                Assert.Equal(pressed[f], read["jump:was_pressed"].AsBool());
                Assert.Equal(released[f], read["jump:was_released"].AsBool());
                Vector2[] moves = { new(1, 0), new(1, 0), new(1, -1), new(0, -1) };
                Assert.Equal(moves[f], read["move:get_vector"].AsVector2());
                Assert.Equal(f == 3, read["jump:other.was_pressed"].AsBool());
                Assert.True(f > 0 || read["head:has_value"].AsBool(), "the injected pose is read in its frame");
            }
        }
        finally { host.Free(); }
    }

    // What the C# API answers, under GDScript's keys.
    private static Dictionary<string, Variant> Expected(InputUser u, EnhancedInputAction[] all, EnhancedInputAction[] axes,
                                                        EnhancedInputAction[] planar, EnhancedInputAction[] poses)
    {
        var e = new Dictionary<string, Variant>();
        foreach (var a in all)
        {
            string n = a.Name;
            e[n + ":is_triggered"] = u.IsTriggered(a);
            e[n + ":is_input_down"] = u.IsInputDown(a);
            e[n + ":was_pressed"] = u.WasPressed(a);
            e[n + ":was_released"] = u.WasReleased(a);
            e[n + ":was_started"] = u.WasStarted(a);
            e[n + ":was_completed"] = u.WasCompleted(a);
            e[n + ":was_triggered"] = u.WasTriggered(a);
            e[n + ":was_canceled"] = u.WasCanceled(a);
            e[n + ":get_phase"] = (int)u.GetPhase(a);
            e[n + ":has_value"] = HasValue(u, a);
            e[n + ":press_count"] = u.GetState(a).PressCount;
            e[n + ":physics.was_pressed"] = u.Physics.WasPressed(a);
            e[n + ":physics.was_released"] = u.Physics.WasReleased(a);
            e[n + ":physics.is_triggered"] = u.Physics.IsTriggered(a);
            e[n + ":physics.press_count"] = u.Physics.GetState(a).PressCount;
        }
        e["jump:get_bool"] = u.Read<bool>(all[0]);
        e["jump:get_axis"] = u.Read<float>(all[0]);
        foreach (var a in axes)
        {
            e[a.Name + ":get_axis"] = u.Read<float>(a);
            e[a.Name + ":physics.get_axis"] = u.Physics.Read<float>(a);
            e[a.Name + ":get_float"] = u.Read<float>(a);
            e[a.Name + ":physics.get_float"] = u.Physics.Read<float>(a);
        }
        foreach (var a in axes.Concat(planar))
        {
            e[a.Name + ":get_vector"] = u.Read<Vector2>(a);
            e[a.Name + ":get_vector2"] = u.Read<Vector2>(a);
            e[a.Name + ":physics.get_vector2"] = u.Physics.Read<Vector2>(a);
            e[a.Name + ":get_vector3"] = u.Read<Vector3>(a);
            e[a.Name + ":get_vector4"] = u.Read<Vector4>(a);
        }
        foreach (var a in poses)
        {
            var pose = u.Read<InputPose>(a);
            e[a.Name + ":get_pose.present"] = u.Read(a).IsPresent;
            e[a.Name + ":get_pose.valid"] = u.Read(a).IsValid;
            e[a.Name + ":get_pose.position"] = pose.Position;
            e[a.Name + ":get_pose.rotation"] = pose.Rotation;
            e[a.Name + ":get_sample.tracked"] = u.Read<InputSample>(a).IsTracked;
        }
        return e;
    }

    // TryRead's answer for the action's own kind.
    private static bool HasValue(InputUser u, EnhancedInputAction a) => a.ValueKind switch
    {
        ActionValueKind.Pose3D => u.TryRead<InputPose>(a, out _),
        ActionValueKind.Axis2D => u.TryRead<Vector2>(a, out _),
        ActionValueKind.Axis1D => u.TryRead<float>(a, out _),
        _ => u.TryRead<bool>(a, out _),
    };

    private static bool Same(Variant a, Variant b)
    {
        if (a.VariantType == Variant.Type.Float || b.VariantType == Variant.Type.Float) return a.AsDouble() == b.AsDouble();
        return a.VariantType == b.VariantType && Equals(a.Obj, b.Obj);
    }

    private static string Show(Variant v) => $"{v.VariantType} {v}";
}
