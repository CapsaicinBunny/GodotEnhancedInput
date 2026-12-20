using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 3: the user's GDScript API on real engine execution (api-proposal.md §5). Actions and contexts by
/// resource, id or name; changes on a closed user report an error and return a neutral result; script callables on
/// subscriptions, scopes and every user signal are let go when the user closes (a lambda left to the .NET finalizer
/// crashes the process at exit).
/// </summary>
[Collection("Godot")]
public sealed class InputUserScriptTests
{
    private static GodotObject Runner(string source)
    {
        var script = new GDScript { SourceCode = source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    private const string ApiSource = """
        extends RefCounted
        var events := []
        func setup(user, game) -> Dictionary:
            var out := {}
            var hold = user.push_context(game)
            out["contexts"] = user.get_contexts().size()
            out["found"] = user.find_context("game") == game
            out["held"] = hold.is_active()
            user.on("jump", ["started", "completed"], func(e): events.append(e["event"] + ":" + e["action"].Name))
            user.inject("move", Vector2(0, 1))
            out["throttle_hold"] = user.begin_injection("throttle", 0.5)
            return out
        func read(user) -> Dictionary:
            var state: Dictionary = user.get_state("jump")
            return {"pressed": user.was_pressed("jump"), "down": user.is_input_down("jump"), "phase": user.get_phase("jump"),
                "move": user.get_vector2("move"), "throttle": user.get_float("throttle"), "presses": state["press_count"],
                "has_move": user.has_value("move"), "wrong": user.get_vector2("jump"), "unknown": user.was_pressed("nothing"),
                "events": events.duplicate(), "physics": user.physics.was_pressed("jump"), "epoch": user.physics.get_epoch()}
        func after_close(user, game) -> Dictionary:
            return {"push": user.push_context(game), "inject": user.inject("jump", true), "clear": user.clear_input(),
                "read": user.was_pressed("jump"), "contexts": user.get_contexts().size()}
        """;

    [Fact]
    public void GDScript_UsesTheUsersApi_ByResourceIdOrName()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var move = Make.Action("move", ActionValueKind.Axis2D);
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var config = new EnhancedInputConfig();
            config.Actions.Add(move);
            config.Actions.Add(throttle);
            config.Contexts.Add(game);
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
            var runner = Runner(ApiSource);
            var setup = runner.Call("setup", user, game).AsGodotDictionary();
            Assert.Equal(1, setup["contexts"].AsInt32());
            Assert.True(setup["found"].AsBool());
            Assert.True(setup["held"].AsBool());

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            var r = runner.Call("read", user).AsGodotDictionary();
            Assert.True(r["pressed"].AsBool());
            Assert.True(r["down"].AsBool());
            Assert.Equal((int)TriggerPhase.Triggered, r["phase"].AsInt32());
            Assert.Equal(new Vector2(0, 1), r["move"].AsVector2());
            Assert.Equal(0.5f, r["throttle"].AsSingle());
            Assert.Equal(1, r["presses"].AsInt32());
            Assert.True(r["has_move"].AsBool());
            Assert.Equal(Vector2.Zero, r["wrong"].AsVector2());   // an error, and the neutral value
            Assert.False(r["unknown"].AsBool());
            Assert.Equal(new[] { "Started:jump" }, r["events"].AsGodotArray().Select(v => v.AsString()));
            Assert.True(r["physics"].AsBool());
            Assert.Equal(1, r["epoch"].AsInt32());

            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { "Started:jump", "Completed:jump" }, runner.Call("read", user).AsGodotDictionary()["events"].AsGodotArray().Select(v => v.AsString()));

            user.Close();
            var closed = runner.Call("after_close", user, game).AsGodotDictionary();
            Assert.Equal(Variant.Type.Nil, closed["push"].VariantType);
            Assert.False(closed["inject"].AsBool());
            Assert.False(closed["clear"].AsBool());
            Assert.False(closed["read"].AsBool());
            Assert.Equal(0, closed["contexts"].AsInt32());
        }
        finally { host.Free(); }
    }

    private const string LambdaSource = """
        extends RefCounted
        var count := 0
        func run(user, jump, game) -> void:
            for s in ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"]:
                user.connect(s, func(_a) -> void: count += 1)
            user.SequenceEvent.connect(func(_a, _n) -> void: count += 1)
            user.ContextsChanged.connect(func() -> void: count += 1)
            user.RouteChanged.connect(func(_r) -> void: count += 1)
            user.DeviceLost.connect(func(_d) -> void: count += 1)
            user.DeviceRegained.connect(func(_d) -> void: count += 1)
            user.DevicesAvailableChanged.connect(func(_b) -> void: count += 1)
            user.Closed.connect(func() -> void: count += 1)
            user.on(jump, "triggered", func(_e) -> void: count += 1)
            user.on_triggered(jump, func() -> void: count += 1)
            var scope = user.create_scope(null)
            scope.on_started(jump, func() -> void: count += 1)
            scope.push_context(game)
        """;

    // Every user signal and every kind of script subscription holds a lambda that uses `self`; the runner is disposed,
    // so the user's connections are their only holders. Closing must let every one of them go at once. A regression
    // shows as a crashed run (exit 127 after the run), not as a failed assertion.
    [Fact]
    public void GDScript_LambdasOnEverySignalAndSubscription_AreLetGoWhenTheUserCloses()
    {
        for (int i = 0; i < 20; i++)
        {
            var host = new EnhancedInput { TickMode = TickMode.Manual };
            try
            {
                var jump = Make.Action("jump");
                var game = Make.Context("game", Make.Bind(jump, Key.Space));
                var user = host.CreateUser(InputRoute.Manual());
                var runner = Runner(LambdaSource);
                runner.Call("run", user, jump, game);
                user.Feed(Rig.KeyEvent(Key.Space, true));
                host.Tick(Rig.Dt);
                Assert.True(runner.Get("count").AsInt32() >= 6, "the lambdas were called");
                runner.Dispose();
                if (i % 2 == 0) user.Close();   // the rest close with the host
            }
            finally { host.Free(); }
        }
    }

    private const string ErrorPathSource = """
        extends RefCounted
        var count := 0
        func run(user, closed, player_scope) -> Array:
            var out := []
            out.append(user.on("jmup", "triggered", func(_e) -> void: count += 1))          # an unknown action
            out.append(user.on("jump", "nonsense", func(_e) -> void: count += 1))           # events that do not parse
            out.append(user.on("jump", [], func(_e) -> void: count += 1))                   # no events at all
            out.append(user.on_triggered("jmup", func() -> void: count += 1))
            out.append(user.on_started("jump", 42))                                          # not a callable
            out.append(closed.on("jump", "triggered", func(_e) -> void: count += 1))        # a closed user
            out.append(closed.on_completed("jump", func() -> void: count += 1))
            out.append(player_scope.on("jump", "triggered", func(_e) -> void: count += 1))  # a player's scope
            out.append(player_scope.on_canceled("jump", func() -> void: count += 1))
            var scope = user.create_scope(null)
            out.append(scope.on("jmup", "started", func(_e) -> void: count += 1))
            out.append(scope.on("jump", "started", func(_e) -> void: count += 1))           # a name, as on the user
            return out
        """;

    // Every path of on/on_* that makes no subscription still lets the script's lambda go at once: left to the .NET
    // finalizer, it would be released after GDScript shut down and crash the process (exit 127 after the run).
    [Fact]
    public void GDScript_LambdasGivenToSubscriptionsThatFail_AreLetGoAtOnce()
    {
        for (int i = 0; i < 20; i++)
        {
            var host = new EnhancedInput { TickMode = TickMode.Manual };
            using var rig = new Rig();
            try
            {
                var jump = Make.Action("jump");
                var config = new EnhancedInputConfig();
                config.Actions.Add(jump);
                var options = new InputUserOptions { Configuration = config };
                var user = host.CreateUser(InputRoute.Manual(), options);
                user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
                var closed = host.CreateUser(InputRoute.Manual(), options);
                closed.Close();
                var runner = Runner(ErrorPathSource);
                var made = runner.Call("run", user, closed, rig.Player.CreateScope()).AsGodotArray();
                Assert.Equal(11, made.Count);
                Assert.All(made.Take(10), v => Assert.Equal(Variant.Type.Nil, v.VariantType));
                Assert.IsType<ActionSubscription>(made[10].AsGodotObject());   // the scope's on takes event names too
                user.Feed(Rig.KeyEvent(Key.Space, true));
                host.Tick(Rig.Dt);
                Assert.Equal(1, runner.Get("count").AsInt32());
                runner.Dispose();
            }
            finally { host.Free(); }
        }
    }

    private const string FeatureSource = """
        extends RefCounted
        var changes := []
        func run(user) -> Dictionary:
            user.layouts.LayoutChanged.connect(func(id) -> void: changes.append(id))
            var out := {"before": user.layouts.get_id(), "set": user.layouts.set_layout("alt"), "after": user.layouts.get_id(),
                "missing": user.layouts.set_layout("nothing"), "prompt": user.prompts.text("jump"),
                "available": user.layouts.get_available().size(), "modes": user.control_schemes.get_available().size()}
            out["object_set"] = user.layouts.get_id()
            out["csharp_name"] = user.layouts.get("Id")  # the C# name is not a second script surface (D12)
            var typed: InputUserLayouts = user.layouts
            out["typed_set"] = typed.set_layout("")      # a statically typed call
            typed.set("metadata/tag", 7)                 # Godot's own Object.set stays reachable from typed code
            out["meta"] = typed.get_meta("tag")
            out["typed_after"] = typed.get_id()
            typed.set_layout("alt")
            user.layouts.use_base()
            out["reset"] = user.layouts.get_id()
            out["changes"] = changes.duplicate()
            return out
        """;

    [Fact]
    public void GDScript_UsesTheFeatureObjects()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var config = new EnhancedInputConfig();
            config.Actions.Add(jump);
            config.StartupContexts.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
            config.Layouts.Add(new InputBindingLayout { Id = "alt" });
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
            var r = Runner(FeatureSource).Call("run", user).AsGodotDictionary();
            Assert.Equal("", r["before"].AsString());
            Assert.True(r["set"].AsBool());
            Assert.Equal("alt", r["after"].AsString());
            Assert.False(r["missing"].AsBool());
            Assert.Equal(user.Prompts.Text(jump), r["prompt"].AsString());
            Assert.False(string.IsNullOrEmpty(r["prompt"].AsString()));
            Assert.Equal(1, r["available"].AsInt32());
            Assert.Equal("alt", r["object_set"].AsString());
            Assert.Equal(Variant.Type.Nil, r["csharp_name"].VariantType);
            Assert.True(r["typed_set"].AsBool());
            Assert.Equal("", r["typed_after"].AsString());
            Assert.Equal(7, r["meta"].AsInt32());
            Assert.Equal("", r["reset"].AsString());
            Assert.Equal(new[] { "alt", "", "alt", "" }, r["changes"].AsGodotArray().Select(v => v.AsString()));
        }
        finally { host.Free(); }
    }

    private const string LateSource = """
        extends RefCounted
        var count := 0
        func connect_late(layouts) -> int:
            var cb := func(_id) -> void: count += 1
            layouts.LayoutChanged.connect(cb)
            return layouts.LayoutChanged.get_connections().size()
        """;

    // Connecting to a closed user's feature is not supported, but a feature handed out again on a closed user ends such
    // connections at once, so they are not left to the .NET finalizer.
    [Fact]
    public void AClosedUsersFeature_HandedOutAgain_EndsConnectionsMadeAfterClose()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var layouts = user.Layouts;
            user.Close();
            var runner = Runner(LateSource);
            int before = runner.Call("connect_late", layouts).AsInt32();
            Assert.True(before >= 1);
            Assert.Same(layouts, user.Layouts);
            // Only the handle's own bridge to its C# event handlers may stay: the script's lambda is gone.
            var left = layouts.GetSignalConnectionList(InputUserLayouts.SignalName.LayoutChanged);
            Assert.Equal(before - 1, left.Count);
            Assert.All(left, c => Assert.Same(layouts, c["callable"].AsCallable().Target));
            runner.Dispose();
        }
        finally { host.Free(); }
    }

    private const string ProfileSource = """
        extends RefCounted
        func run(user, path: String) -> Dictionary:
            var out := {}
            user.settings.set_value("sensitivity", 2.5)
            out["setting"] = user.settings.get_value("sensitivity", 1.0)
            out["export"] = user.profiles.save(path)
            out["removed"] = user.settings.remove("sensitivity")
            out["after_remove"] = user.settings.get_value("sensitivity", 1.0)
            out["load"] = user.profiles.load(path)
            out["loaded"] = user.settings.get_value("sensitivity", 1.0)
            var typed: InputUserProfiles = user.profiles
            out["typed_save"] = typed.save(path)
            out["typed_load"] = typed.load(path)
            out["delete_missing"] = typed.delete("never_saved")
            out["untyped_delete"] = user.profiles.delete("never_saved")
            return out
        """;

    [Fact]
    public void GDScript_WritesSettings_AndSavesLoadsAndExportsProfiles()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        string id = "test_gd_profiles_" + Guid.NewGuid().ToString("N");
        string path = $"user://input/{id}_export.json";
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = id });
            var r = Runner(ProfileSource).Call("run", user, path).AsGodotDictionary();
            Assert.Equal(2.5, r["setting"].AsDouble());
            Assert.Equal((int)Error.Ok, r["export"].AsInt32());
            Assert.True(r["removed"].AsBool());
            Assert.Equal(1.0, r["after_remove"].AsDouble());
            Assert.Equal((int)ProfileLoadStatus.Loaded, r["load"].AsInt32());
            Assert.Equal(2.5, r["loaded"].AsDouble());
            Assert.Equal((int)Error.Ok, r["typed_save"].AsInt32());
            Assert.Equal((int)ProfileLoadStatus.Loaded, r["typed_load"].AsInt32());
            Assert.Equal((int)Error.FileNotFound, r["delete_missing"].AsInt32());
            Assert.Equal((int)Error.FileNotFound, r["untyped_delete"].AsInt32());
        }
        finally
        {
            host.Free();
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
        }
    }
}
