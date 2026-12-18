using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A script sets a new user's options through InputUserOptions' generated script properties (the owner's Step 4 decision
/// 1) and passes them to <c>create_user(route, options)</c>: the user it gets has each of them, seen in what the user does
/// (its name, profile, configuration, startup contexts, analog sampling, action events, InputMap mirroring), not only in
/// what the properties answer. The defaults are C#'s; the configuration is the same resource; an AnalogSampling
/// crosses as its 64-bit number, named in GDScript by GEI.AnalogSampling (Step 4 final decision 2), and one the enum
/// cannot hold is refused, leaving the option as it was.
/// </summary>
[Collection("Godot")]
public sealed class InputUserOptionsScriptTests
{
    private const string Source = """
        extends RefCounted

        func defaults() -> Dictionary:
            var o = InputUserOptions.new()
            return {
                "name": o.name, "profile_id": o.profile_id, "configuration": o.configuration,
                "activate_startup_contexts": o.activate_startup_contexts, "analog_sampling": o.analog_sampling,
                "mirrors_to_input_map": o.mirrors_to_input_map, "route_game_action_events": o.route_game_action_events,
            }

        func options(config, mirrors: bool):
            var o = InputUserOptions.new()
            o.name = "gd_player"
            o.profile_id = "gd_profile"
            o.configuration = config
            o.activate_startup_contexts = false
            o.analog_sampling = GEI.AnalogSampling.LATEST
            o.mirrors_to_input_map = mirrors
            o.route_game_action_events = false
            return o

        func create(host, o):
            return host.create_user(host.manual_route(), o)

        func set_sampling(o, value: int) -> int:
            o.analog_sampling = value
            return o.analog_sampling

        func set_untyped(o, value) -> int:
            o.analog_sampling = value
            return o.analog_sampling

        func names() -> Array:
            return [GEI.AnalogSampling.LATEST, GEI.AnalogSampling.EXTREMES, GEI.AnalogSampling.ALL]

        func set_named(o, which: String) -> int:
            match which:
                "LATEST": o.analog_sampling = GEI.AnalogSampling.LATEST
                "EXTREMES": o.analog_sampling = GEI.AnalogSampling.EXTREMES
                "ALL": o.analog_sampling = GEI.AnalogSampling.ALL
            return o.analog_sampling

        func trigger(value: float) -> InputEventJoypadMotion:
            var e = InputEventJoypadMotion.new()
            e.device = 0
            e.axis = JOY_AXIS_TRIGGER_RIGHT
            e.axis_value = value
            return e

        # A user created with the sampling, fed 0.2, then 0.9 and 0.2 within one frame (does the 0.5 threshold fire?),
        # then 0.3, 0.4 and 0.45 within one frame (how many steps does the tick take?).
        func sampled(host, config, axis, sampling: int) -> Array:
            var o = InputUserOptions.new()
            o.configuration = config
            o.analog_sampling = sampling
            var u = host.create_user(host.manual_route(), o)
            u.feed(trigger(0.2))
            host.tick(1.0 / 60)
            u.feed(trigger(0.9))
            u.feed(trigger(0.2))
            host.tick(1.0 / 60)
            var fired = u.was_triggered(axis)
            for v in [0.3, 0.4, 0.45]:
                u.feed(trigger(v))
            host.tick(1.0 / 60)
            return [o.analog_sampling, fired, u.diagnostics.get_last_tick_steps()]
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var o = new RefCounted();
        o.SetScript(script);
        return o;
    }

    private static string[] Errors(System.Action call)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { call(); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToArray();
    }

    // A configuration with a startup context binding a key action, an axis action behind a 0.5 threshold, and an
    // action an InputEventAction of its name drives.
    private static (EnhancedInputConfig Config, EnhancedInputAction Key, EnhancedInputAction Axis, EnhancedInputMappingContext Startup) Configuration()
    {
        var key = Make.Action("opt_key");
        var axis = Make.Action("opt_axis", ActionValueKind.Axis1D);
        var startup = Make.Context("opt_game",
            Make.Bind(key, Key.K),
            Make.Bind(axis, InputSource.ForJoyAxis(JoyAxis.TriggerRight), new ThresholdTrigger { Threshold = 0.5f }));
        var config = new EnhancedInputConfig();
        config.Actions.Add(key);
        config.Actions.Add(axis);
        config.StartupContexts.Add(startup);
        return (config, key, axis, startup);
    }

    private static InputEventJoypadMotion Trigger(float value)
        => new() { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = value };

    // Whether 0.2 → 0.9 → 0.2 inside one frame fires the 0.5 threshold: only when the turning point is sampled.
    private static bool SeesTheTurningPoint(EnhancedInput host, InputUser user, EnhancedInputAction axis)
    {
        user.Feed(Trigger(0.2f));
        host.Tick(Rig.Dt);
        user.Feed(Trigger(0.9f));
        user.Feed(Trigger(0.2f));
        host.Tick(Rig.Dt);
        return user.WasTriggered(axis);
    }

    // Whether an InputEventAction named after the action drives it.
    private static bool FollowsActionEvents(EnhancedInput host, InputUser user, EnhancedInputAction key)
    {
        user.Feed(new InputEventAction { Action = key.Name, Pressed = true, Strength = 1f });
        host.Tick(Rig.Dt);
        bool down = user.IsInputDown(key);
        user.Feed(new InputEventAction { Action = key.Name, Pressed = false });
        host.Tick(Rig.Dt);
        return down;
    }

    [Fact]
    public void TheScriptProperties_StartAtCSharpsDefaults()
    {
        using var script = Script();
        using var read = script.Call("defaults").AsGodotDictionary();
        var csharp = new InputUserOptions();
        Assert.Equal(csharp.Name, read["name"].AsString());
        Assert.Equal(csharp.ProfileId, read["profile_id"].AsString());
        Assert.Null(read["configuration"].AsGodotObject());
        Assert.Equal(csharp.ActivateStartupContexts, read["activate_startup_contexts"].AsBool());
        Assert.Equal((long)csharp.AnalogSampling, read["analog_sampling"].AsInt64());
        Assert.Equal(AnalogSampling.Extremes, csharp.AnalogSampling);   // the default is unchanged: GEI.AnalogSampling.EXTREMES
        Assert.Equal(AnalogSampling.Extremes, (AnalogSampling)read["analog_sampling"].AsInt64());
        Assert.Equal(csharp.MirrorsToInputMap, read["mirrors_to_input_map"].AsBool());
        Assert.Equal(csharp.RouteGameActionEvents, read["route_game_action_events"].AsBool());
    }

    [Fact]
    public void OptionsAScriptSets_AreTheOptionsTheUserItCreatesHas()
    {
        var (config, key, axis, startup) = Configuration();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            using var script = Script();
            var options = (InputUserOptions)script.Call("options", config, false).AsGodotObject();
            Assert.Same(config, options.Configuration);   // the resource itself, not a copy
            var user = (InputUser)script.Call("create", host, options).AsGodotObject();
            Assert.NotNull(user);
            // For comparison: a user of the same configuration with C#'s default options.
            var plain = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });

            Assert.Equal("gd_player", user.Name);
            Assert.Equal("gd_profile", user.Profiles.Id);
            Assert.True(user.Profiles.IsIdPersistent);
            Assert.False(plain.Profiles.IsIdPersistent);

            // configuration: the user reads its actions; the host has no configuration of its own.
            Assert.Null(host.Configuration);
            Assert.Same(key, user.FindAction("opt_key"));

            // activate_startup_contexts = false: the startup context is not pushed (the plain user's is).
            Assert.Null(user.GetContextPriority(startup));
            Assert.NotNull(plain.GetContextPriority(startup));

            user.PushContext(startup);
            // analog_sampling = GEI.AnalogSampling.LATEST: a turning point inside a frame is coalesced away (the default sees it).
            Assert.False(SeesTheTurningPoint(host, user, axis));
            Assert.True(SeesTheTurningPoint(host, plain, axis));

            // route_game_action_events = false: an InputEventAction does not drive the action (the default's does).
            Assert.False(FollowsActionEvents(host, user, key));
            Assert.True(FollowsActionEvents(host, plain, key));

            // mirrors_to_input_map = true reaches create_user: on a host that is not the main one it is refused.
            var mirroring = (InputUserOptions)script.Call("options", config, true).AsGodotObject();
            Variant refused = default;
            var errors = Errors(() => refused = script.Call("create", host, mirroring));
            Assert.Null(refused.AsGodotObject());
            Assert.Contains(errors, e => e.Contains("create_user", System.StringComparison.Ordinal));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void MirrorsToInputMap_SetByAScript_MirrorsTheMainHostsUser()
    {
        const string target = "gei_options_mirror";
        var initial = EnhancedInput.Instance;
        var (config, key, _, _) = Configuration();
        key.MirrorToInputMap = target;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        if (!InputMap.HasAction(target)) InputMap.AddAction(target);
        try
        {
            SetInstance(host);
            using var script = Script();
            var options = (InputUserOptions)script.Call("options", config, true).AsGodotObject();
            var user = (InputUser)script.Call("create", host, options).AsGodotObject();
            Assert.NotNull(user);
            user.PushContext(config.StartupContexts[0]);
            user.Feed(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(key));
            Assert.True(Input.IsActionPressed(target));
        }
        finally
        {
            host.Free();
            InputMapBridge.ReleaseAll();
            if (InputMap.HasAction(target)) InputMap.EraseAction(target);
            SetInstance(initial);
        }
    }

    [Fact]
    public void TheGeiNames_AreTheCSharpEnumsValues_InItsOrder()
    {
        using var script = Script();
        var names = script.Call("names").AsGodotArray().Select(v => v.AsInt64()).ToArray();
        Assert.Equal(System.Enum.GetValues<AnalogSampling>().Select(v => (long)v).ToArray(), names);
        Assert.Equal(new long[] { 0, 1, 2 }, names);   // LATEST, EXTREMES, ALL, as declared in C#
    }

    [Theory]
    [InlineData("LATEST", AnalogSampling.Latest)]
    [InlineData("EXTREMES", AnalogSampling.Extremes)]
    [InlineData("ALL", AnalogSampling.All)]
    public void EachName_ReachesTheCSharpOption(string name, AnalogSampling expected)
    {
        using var script = Script();
        // From another value, so the assignment shows.
        var options = new InputUserOptions { AnalogSampling = expected == AnalogSampling.Latest ? AnalogSampling.All : AnalogSampling.Latest };
        Variant read = default;
        Assert.Empty(Errors(() => read = script.Call("set_named", options, name)));
        Assert.Equal(expected, options.AnalogSampling);
        Assert.Equal((long)expected, read.AsInt64());
    }

    // The user a script creates with each name samples as a user C# creates with the same option, and as the option
    // says: Latest coalesces the turning point away and the three samples into the frame's one step; Extremes keeps the
    // turning point; All keeps it and gives each sample its own step.
    [Fact]
    public void AUserCreatedWithEachName_SamplesAsTheOptionSays()
    {
        var (config, _, axis, _) = Configuration();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            using var script = Script();
            var names = script.Call("names").AsGodotArray().Select(v => v.AsInt64()).ToArray();
            var results = new Dictionary<AnalogSampling, (bool Fired, int Steps)>();
            foreach (long value in names)
            {
                var gd = script.Call("sampled", host, config, axis, value).AsGodotArray();
                Assert.Equal(value, gd[0].AsInt64());
                // The same through C#: a user created with the canonical option.
                var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config, AnalogSampling = (AnalogSampling)value });
                user.Feed(Trigger(0.2f));
                host.Tick(Rig.Dt);
                user.Feed(Trigger(0.9f));
                user.Feed(Trigger(0.2f));
                host.Tick(Rig.Dt);
                bool fired = user.WasTriggered(axis);
                foreach (var v in new[] { 0.3f, 0.4f, 0.45f }) user.Feed(Trigger(v));
                host.Tick(Rig.Dt);
                Assert.Equal(fired, gd[1].AsBool());
                Assert.Equal(user.Diagnostics.LastTickSteps, gd[2].AsInt32());
                results[(AnalogSampling)value] = (fired, user.Diagnostics.LastTickSteps);
            }
            Assert.False(results[AnalogSampling.Latest].Fired);
            Assert.True(results[AnalogSampling.Extremes].Fired);
            Assert.True(results[AnalogSampling.All].Fired);
            Assert.Equal(1, results[AnalogSampling.Latest].Steps);   // only the frame
            Assert.Equal(4, results[AnalogSampling.All].Steps);      // three samples, each on its own, then the frame
            Assert.True(results[AnalogSampling.Extremes].Steps < results[AnalogSampling.All].Steps);
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(4294967297L)]            // (1 << 32) + 1: would truncate to 1 (Extremes)
    [InlineData(2147483648L)]            // int.MaxValue + 1
    [InlineData(-2147483649L)]           // int.MinValue - 1
    [InlineData(long.MaxValue)]
    public void AnAnalogSamplingNumberTheEnumCannotHold_IsRefused_AndTheOptionKeepsItsValue(long value)
    {
        using var script = Script();
        var options = new InputUserOptions { AnalogSampling = AnalogSampling.All };
        Variant read = default;
        var errors = Errors(() => read = script.Call("set_sampling", options, value));
        Assert.Contains(errors, e => e.Contains("analog_sampling", System.StringComparison.Ordinal)
            && e.Contains(value.ToString(System.Globalization.CultureInfo.InvariantCulture), System.StringComparison.Ordinal));
        Assert.Equal(AnalogSampling.All, options.AnalogSampling);
        Assert.Equal((long)AnalogSampling.All, read.AsInt64());
        Assert.Empty(Errors(() => read = script.Call("set_sampling", options, (long)AnalogSampling.Latest)));
        Assert.Equal(AnalogSampling.Latest, options.AnalogSampling);
    }

    // FINDING (recorded, not fixed; reproduced at 412ac615 for generated methods too, e.g. publish_frames("x")): a value
    // that is no number reaches the property through Godot's .NET glue, which converts it as Variant conversion does,
    // without an error: "fast" and an Array become 0 (LATEST), "2" becomes 2 (ALL), 1.7 becomes 1 (EXTREMES). The
    // binding sees only the converted long, so it cannot refuse it. docs/gdscript.md says a wrong type reports an error;
    // that holds for the methods that take a Variant, not for typed parameters and properties. Reported to the owner;
    // when it is resolved, this test changes with it.
    [Theory]
    [InlineData("fast", AnalogSampling.Latest)]
    [InlineData("2", AnalogSampling.All)]
    [InlineData(1.7, AnalogSampling.Extremes)]
    public void AValueThatIsNoNumber_IsConvertedByGodot_NotRefused(object value, AnalogSampling becomes)
    {
        using var script = Script();
        var options = new InputUserOptions { AnalogSampling = AnalogSampling.All == becomes ? AnalogSampling.Latest : AnalogSampling.All };
        Variant v = value is string text ? text : (double)value;
        Assert.Empty(Errors(() => script.Call("set_untyped", options, v)));
        Assert.Equal(becomes, options.AnalogSampling);
    }

    // A number the enum can hold but does not name (3, -1) is accepted, as C# accepts it (the property does not check),
    // and samples as C# samples it: like Extremes (RawInputState's default branch). Recorded for the owner (D8: a
    // representable value C# accepts is not refused at the script boundary without approval).
    [Theory]
    [InlineData(3L)]
    [InlineData(-1L)]
    public void AnUnnamedNumberTheEnumCanHold_IsAcceptedAsCSharpAcceptsIt(long value)
    {
        using var script = Script();
        var options = new InputUserOptions { AnalogSampling = AnalogSampling.All };
        Variant read = default;
        Assert.Empty(Errors(() => read = script.Call("set_sampling", options, value)));
        Assert.Equal((AnalogSampling)value, options.AnalogSampling);
        Assert.Equal(value, read.AsInt64());
        var csharp = new InputUserOptions { AnalogSampling = (AnalogSampling)value };   // C# takes it too
        Assert.Equal(csharp.AnalogSampling, options.AnalogSampling);

        var (config, _, axis, _) = Configuration();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var gd = script.Call("sampled", host, config, axis, value).AsGodotArray();
            var extremes = script.Call("sampled", host, config, axis, (long)AnalogSampling.Extremes).AsGodotArray();
            Assert.Equal(extremes[1].AsBool(), gd[1].AsBool());
            Assert.Equal(extremes[2].AsInt32(), gd[2].AsInt32());
        }
        finally { host.Free(); }
    }

    private static void SetInstance(EnhancedInput host)
        => typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!.Invoke(null, new object[] { host });
}
