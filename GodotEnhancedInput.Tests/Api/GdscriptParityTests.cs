using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity on real engine execution (api-proposal.md §5, §8): a GDScript compiled at run time reads the same
/// frames as C# does through the C# API, and the two must agree value for value. The documented GDScript surface
/// (docs/gdscript.md) must match the methods Godot actually exposes. Today's surface is the snake_case facade of the
/// host; phase 3 moves these fixtures onto the user's snake_case API, and every reader added there joins them.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptParityTests
{
    private const string ReaderSource = """
        extends RefCounted

        func read(host, digital: Array, numeric: Array, poses: Array) -> Dictionary:
            var out := {}
            for a in digital + numeric + poses:
                out[a + ":is_triggered"] = host.is_triggered(a)
                out[a + ":was_pressed"] = host.was_pressed(a)
                out[a + ":was_released"] = host.was_released(a)
                out[a + ":was_started"] = host.was_started(a)
                out[a + ":was_completed"] = host.was_completed(a)
                out[a + ":was_triggered"] = host.was_triggered(a)
                out[a + ":was_pressed_in_physics"] = host.was_pressed_in_physics(a)
                out[a + ":was_released_in_physics"] = host.was_released_in_physics(a)
                out[a + ":is_present"] = host.is_present(a)
                out[a + ":is_value_valid"] = host.is_value_valid(a)
                out[a + ":get_prompt"] = host.get_prompt(a)
                out[a + ":is_triggered_for"] = host.is_triggered_for(a, 0)
            for a in numeric:
                out[a + ":get_axis"] = host.get_axis(a)
                out[a + ":get_vector"] = host.get_vector(a)
                out[a + ":get_vector3"] = host.get_vector3(a)
            for a in poses:
                out[a + ":get_pose"] = host.get_pose(a)
                out[a + ":get_rotation"] = host.get_rotation(a)
                var data: Dictionary = host.get_pose_data(a)
                out[a + ":get_pose_data.present"] = data["present"]
                out[a + ":get_pose_data.valid"] = data["valid"]
                out[a + ":get_pose_data.position"] = data["position"]
            for a in digital:
                out[a + ":is_triggered_for.1"] = host.is_triggered_for(a, 1)
                out[a + ":was_pressed_for.1"] = host.was_pressed_for(a, 1)
            out["layout"] = host.get_layout()
            out["layout_for.1"] = host.get_layout_for(1)
            return out

        func exposes(host, names: Array) -> Array:
            var missing := []
            for n in names:
                if not host.has_method(n):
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
            .Select(m => m.Name).Where(n => n.Length > 0 && char.IsLower(n[0]) && n.All(c => char.IsLower(c) || char.IsDigit(c) || c == '_'))
            .Distinct().Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void EveryFacadeMethod_IsCallableFromGDScript_AndDocumented()
    {
        var names = FacadeMethods();
        Assert.Contains("get_vector", names);
        var host = new EnhancedInput();
        try
        {
            var missing = Reader().Call("exposes", host, new Godot.Collections.Array(names.Select(n => Variant.From(n)))).AsGodotArray();
            Assert.Empty(missing.Select(v => v.AsString()));
        }
        finally { host.Free(); }

        var docs = File.ReadAllText(Path.Combine(Path.GetDirectoryName(PublicApiTests.SnapshotPath)!, "..", "..", "docs", "gdscript.md"));
        // Named in code spans: `name(…)` or `name`. A `_for` variant is documented by the rule that every reader has one,
        // so its base name must be.
        bool Documented(string n) => docs.Contains($"`{n}(") || docs.Contains($"`{n}`");
        var undocumented = names.Where(n => !Documented(n) && !(n.EndsWith("_for") && Documented(n[..^4]))).ToList();
        Assert.Empty(undocumented);
        // And the other way: every method the page names as a call exists.
        var named = System.Text.RegularExpressions.Regex.Matches(docs, @"`([a-z][a-z0-9_]*)\(").Select(m => m.Groups[1].Value).Distinct();
        // The user API's objects: users, routes, devices and route conflicts.
        var objectNames = new[] { typeof(InputUser), typeof(InputRoute), typeof(InputDeviceInfo), typeof(InputRouteConflict) }
            .SelectMany(SnakeCase).ToHashSet();
        Assert.DoesNotContain(named, n => !names.Contains(n) && !objectNames.Contains(n));
        Assert.DoesNotContain(objectNames, n => !Documented(n));   // and every method of theirs is on the page
        // Every reader of player 0 has a `_for` variant taking the player index.
        // (The user API of phase 3 takes no player index: users, devices and the route constructors have none.)
        var withoutFor = names.Where(n => !n.EndsWith("_for") && n is not ("find_action" or "get_player" or "create_user" or "get_users"
                                              or "manual_route" or "window_route" or "device_route" or "get_device_users" or "transfer_device"
                                              or "get_devices" or "get_device")
                                          && !names.Contains(n + "_for")).ToList();
        Assert.Empty(withoutFor);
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
            var player = host.GetPlayer(0);
            var second = host.AddPlayer();
            second.AddContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            player.AddContext(Make.Context("game",
                Make.Bind(jump, Key.Space), Make.Bind(throttle, Key.T), Make.Bind(move, InputSourcePath.Parse("wasd")),
                Make.Bind(head, InputSource.ForVirtual("head"))));
            var reader = Reader();
            var digital = new Godot.Collections.Array { "jump" };
            var numeric = new Godot.Collections.Array { "throttle", "move" };
            var poses = new Godot.Collections.Array { "head" };
            var actions = new[] { jump, throttle, move, head };

            var frames = new System.Action[]
            {
                () =>
                {
                    player.FeedEvent(Rig.KeyEvent(Key.Space, true));
                    player.FeedEvent(Rig.KeyEvent(Key.D, true));
                    player.InjectInput(head, ActionValue.FromPose(new InputPose
                        { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
                },
                () => { },
                () =>
                {
                    player.FeedEvent(Rig.KeyEvent(Key.Space, false));
                    player.FeedEvent(Rig.KeyEvent(Key.T, true));
                    player.FeedEvent(Rig.KeyEvent(Key.W, true));
                },
                () =>
                {
                    player.FeedEvent(Rig.KeyEvent(Key.D, false));
                    second.FeedEvent(Rig.KeyEvent(Key.Space, true));
                    player.SetLayout(new InputBindingLayout { Id = "alt" });
                },
            };
            bool physicsEdges = false;   // no physics step runs here, so physics edges add up across frames
            for (int f = 0; f < frames.Length; f++)
            {
                frames[f]();
                host.Tick(Rig.Dt);
                var read = reader.Call("read", host, digital, numeric, poses).AsGodotDictionary();
                var expected = Expected(player, actions, numeric: new[] { throttle, move }, poses: new[] { head });
                expected["jump:is_triggered_for.1"] = second.IsTriggered(jump);
                expected["jump:was_pressed_for.1"] = second.WasPressed(jump);
                expected["layout_for.1"] = second.LayoutId ?? string.Empty;
                Assert.Equal(expected.Count, read.Count);
                foreach (var (key, value) in expected)
                {
                    Assert.True(read.ContainsKey(key), $"frame {f}: GDScript did not read {key}");
                    Assert.True(Same(value, read[key]), $"frame {f}: {key} is {Show(read[key])} in GDScript, {Show(value)} in C#");
                }
                // The frames do move: a press, a hold, a release with new presses, a release.
                bool[] pressed = { true, false, false, false }, released = { false, false, true, false };
                Assert.Equal(pressed[f], read["jump:was_pressed"].AsBool());
                Assert.Equal(released[f], read["jump:was_released"].AsBool());
                physicsEdges |= read["jump:was_pressed_in_physics"].AsBool();
                Vector2[] moves = { new(1, 0), new(1, 0), new(1, -1), new(0, -1) };
                Assert.Equal(moves[f], read["move:get_vector"].AsVector2());
                Assert.Equal(f == 3, read["jump:was_pressed_for.1"].AsBool());
                Assert.Equal(f == 3 ? "alt" : "", read["layout"].AsString());
                Assert.True(f > 0 || read["head:is_present"].AsBool(), "the injected pose is read in its frame");
            }
            Assert.True(physicsEdges, "the physics-edge readers were compared on a press");
        }
        finally { host.Free(); }
    }

    // What the C# API answers, under GDScript's keys.
    private static Dictionary<string, Variant> Expected(InputPlayer p, EnhancedInputAction[] all, EnhancedInputAction[] numeric, EnhancedInputAction[] poses)
    {
        var e = new Dictionary<string, Variant>();
        foreach (var a in all)
        {
            string n = a.Name;
            e[n + ":is_triggered"] = p.IsTriggered(a);
            e[n + ":was_pressed"] = p.WasPressed(a);
            e[n + ":was_released"] = p.WasReleased(a);
            e[n + ":was_started"] = p.WasStarted(a);
            e[n + ":was_completed"] = p.WasCompleted(a);
            e[n + ":was_triggered"] = p.WasTriggered(a);
            e[n + ":was_pressed_in_physics"] = p.PhysicsFrame.WasPressed(a);
            e[n + ":was_released_in_physics"] = p.PhysicsFrame.WasReleased(a);
            e[n + ":is_present"] = p.GetValue(a).IsPresent;
            e[n + ":is_value_valid"] = p.GetValue(a).IsValid;
            e[n + ":get_prompt"] = p.GetPromptText(a);
            e[n + ":is_triggered_for"] = p.IsTriggered(a);
        }
        foreach (var a in numeric)
        {
            e[a.Name + ":get_axis"] = p.ReadFloat(a);
            e[a.Name + ":get_vector"] = p.ReadVector2(a);
            e[a.Name + ":get_vector3"] = p.ReadVector3(a);
        }
        foreach (var a in poses)
        {
            var pose = p.ReadPose(a);
            e[a.Name + ":get_pose"] = pose.Transform;
            e[a.Name + ":get_rotation"] = pose.Rotation;
            e[a.Name + ":get_pose_data.present"] = p.GetValue(a).IsPresent;
            e[a.Name + ":get_pose_data.valid"] = p.GetValue(a).IsValid;
            e[a.Name + ":get_pose_data.position"] = pose.Position;
        }
        e["layout"] = p.LayoutId ?? string.Empty;
        return e;
    }

    private static bool Same(Variant a, Variant b)
    {
        if (a.VariantType == Variant.Type.Float || b.VariantType == Variant.Type.Float) return a.AsDouble() == b.AsDouble();
        return a.VariantType == b.VariantType && Equals(a.Obj, b.Obj);
    }

    private static string Show(Variant v) => $"{v.VariantType} {v}";
}
