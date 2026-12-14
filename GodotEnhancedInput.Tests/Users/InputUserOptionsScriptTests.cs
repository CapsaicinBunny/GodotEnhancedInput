using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A script sets a new user's options through InputUserOptions' generated script properties (the owner's Step 4 decision
/// 1) and passes them to <c>create_user(route, options)</c>: the user it gets has each of them, seen in what the user does
/// (its name, profile, configuration, startup contexts, analog sampling, action events, InputMap mirroring), not only in
/// what the properties answer. The defaults are C#'s; the configuration is the same resource; an AnalogSampling
/// crosses as its 64-bit number, and one the enum cannot hold is refused, leaving the option as it was.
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
            o.analog_sampling = 0
            o.mirrors_to_input_map = mirrors
            o.route_game_action_events = false
            return o

        func create(host, o):
            return host.create_user(host.manual_route(), o)

        func set_sampling(o, value: int) -> int:
            o.analog_sampling = value
            return o.analog_sampling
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
            // analog_sampling = 0 (Latest): a turning point inside a frame is coalesced away (the default sees it).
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
    public void AnAnalogSamplingNumberTheEnumCannotHold_IsRefused_AndTheOptionKeepsItsValue()
    {
        using var script = Script();
        var options = new InputUserOptions { AnalogSampling = AnalogSampling.All };
        Variant read = default;
        var errors = Errors(() => read = script.Call("set_sampling", options, (1L << 32) + 1));
        Assert.Contains(errors, e => e.Contains("analog_sampling", System.StringComparison.Ordinal) && e.Contains("4294967297", System.StringComparison.Ordinal));
        Assert.Equal(AnalogSampling.All, options.AnalogSampling);
        Assert.Equal((long)AnalogSampling.All, read.AsInt64());
        Assert.Empty(Errors(() => read = script.Call("set_sampling", options, (long)AnalogSampling.Latest)));
        Assert.Equal(AnalogSampling.Latest, options.AnalogSampling);
    }

    private static void SetInstance(EnhancedInput host)
        => typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!.Invoke(null, new object[] { host });
}
