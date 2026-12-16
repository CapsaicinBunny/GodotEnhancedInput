using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// What a game's C# event handler that throws does to the plugin (docs/modifiers.md, "When a stage of your own fails";
/// the remarks on <see cref="InputUser.ActionEvent"/>). A C# event is one multicast delegate: when a handler throws, the
/// handlers after it on the same event do not run, and the plugin does not call them one by one. An event raised inside
/// a tick is caught where the plugin raises it and logged, so input carries on; an event raised by the game's own call
/// throws back to that call. Every public C# event of the plugin needs a scenario here, or a reason it needs none: a new
/// event fails <see cref="EveryPublicEvent_HasAThrowingHandlerScenario"/> until it gets one.
/// </summary>
[Collection("Godot")]
public sealed class CallbackIsolationTests
{
    private static readonly Dictionary<string, System.Action> Scenarios = new()
    {
        ["InputUser.ActionEvent"] = ActionEvent,
        ["InputUser.SequenceEventRaised"] = SequenceEvent,
        ["InputUserPrompts.DeviceSwitched"] = DeviceSwitched,
        ["InputUserRebinding.RebindCompleted"] = RebindCompleted,
        ["InputProfile.Changed"] = ProfileChanged,
        ["InputProfiler.FrameRecorded"] = FrameRecorded,
    };

    // Events that never run inside a tick or an input event (the game's own call raises them, and gets the exception),
    // and why.
    private static readonly Dictionary<string, string> RaisedByTheGamesOwnCall = new()
    {
        ["CalibrationSession.StageChanged"] = "raised by the calibration session's own methods, which the game or its UI calls",
        ["CalibrationWizard.Completed"] = "raised when the wizard's UI finishes, from Godot's UI callbacks",
        ["PlotGroup.Changed"] = "raised by the plot's own setters",
        ["RecordingPlayback.TickReplayed"] = "raised by the playback's own step, which the game or a tool calls, after the tick it replays",
        ["InputCapture.Sampled"] = "raised by InputCapture.Sample, which the game calls",
    };

    [Fact]
    public void EveryPublicEvent_HasAThrowingHandlerScenario()
    {
        var events = typeof(InputUser).Assembly.GetExportedTypes()
            .Where(t => ApiTiers.Of(t) is ApiTier.Gameplay or ApiTier.Extension or ApiTier.Tooling)
            .Where(t => !t.FullName.Contains(".Editor", System.StringComparison.Ordinal))
            .SelectMany(t => t.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(e => !IsGodotSignal(t, e))
                .Select(e => $"{t.Name}.{e.Name}"))
            .ToHashSet();
        var covered = Scenarios.Keys.Concat(RaisedByTheGamesOwnCall.Keys).ToHashSet();
        Assert.True(events.SetEquals(covered),
            "Every public C# event needs a throwing-handler scenario in CallbackIsolationTests (or a reason in RaisedByTheGamesOwnCall).\n" +
            $"Missing: {string.Join(", ", events.Except(covered))}\nStale: {string.Join(", ", covered.Except(events))}");
    }

    // A [Signal] delegate's generated C# event: Godot raises it and isolates its handlers itself.
    private static bool IsGodotSignal(System.Type type, EventInfo e)
        => type.GetNestedType(e.Name + "EventHandler", BindingFlags.Public) is { } d && typeof(System.Delegate).IsAssignableFrom(d);

    public static IEnumerable<object[]> EventNames => Scenarios.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(EventNames))]
    public void AThrowingHandler_DoesWhatItsEventSays(string name) => Scenarios[name]();

    // ------------------------------------------------------------------
    //  Scenarios: a throwing handler first, a counting one after it
    // ------------------------------------------------------------------

    private static void Throw() => throw new HostileExtensionException("handler");

    // Raised inside the tick: caught there and logged; the handler after the throwing one does not run (one multicast
    // delegate), and the input that raised the event is not lost.
    private static void ActionEvent()
    {
        var jump = Make.Action("cb_jump");
        var run = Make.Action("cb_run");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(run, Key.R)));
        int seen = 0;
        rig.User.ActionEvent += _ => Throw();
        rig.User.ActionEvent += _ => seen++;
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.User.Feed(Rig.KeyEvent(Key.R, true));
        rig.Tick();
        Assert.Equal(0, seen);
        Assert.True(rig.User.IsTriggered(jump));
        Assert.True(rig.User.IsTriggered(run), "an action after the one whose handler threw still runs");
        rig.User.Feed(Rig.KeyEvent(Key.Space, false));
        rig.Tick();
        Assert.False(rig.User.IsTriggered(jump));
    }

    private static void SequenceEvent()
    {
        var combo = Make.Action("cb_combo");
        var step = Make.Action("cb_step");
        var sequence = InputSequence.Chain(Make.Step(step), EventNode.Named("hit"));
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(step, Key.S), Make.Bind(combo, Key.Space, new SequenceTrigger { Sequence = sequence })));
        int seen = 0;
        rig.User.SequenceEventRaised += _ => Throw();
        rig.User.SequenceEventRaised += _ => seen++;
        rig.User.Feed(Rig.KeyEvent(Key.S, true));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(3);
        Assert.Equal(0, seen);
        Assert.True(rig.User.IsTriggered(step), "input carries on");
    }

    // Guarded where the player raises it (Step 7, decision 7): the switch happens, the key that switches back counts.
    private static void DeviceSwitched()
    {
        var fire = Make.Action("cb_fire");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(fire, Key.Space), Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A))));
        int seen = 0;
        rig.User.Prompts.DeviceSwitched += (_, _) => Throw();
        rig.User.Prompts.DeviceSwitched += (_, _) => seen++;
        rig.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
        rig.Tick();
        rig.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.Equal(0, seen);
        Assert.True(rig.User.IsTriggered(fire), "the input that switched the device still counts");
    }

    // Raised by the game's own Rebind call: the throw goes back to that call, after the rebind is made.
    private static void RebindCompleted()
    {
        var jump = Make.Action("cb_rebind");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "cb_rebind_slot";
        using var rig = new UserRig().Add(Make.Context("C", binding));
        rig.Tick();
        int seen = 0;
        rig.User.Rebinding.RebindCompleted += _ => Throw();
        rig.User.Rebinding.RebindCompleted += _ => seen++;
        Assert.Throws<HostileExtensionException>(() => rig.User.Rebinding.Rebind("cb_rebind_slot", InputSource.ForKey(Key.J)));
        Assert.Equal(0, seen);
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(jump), "the rebind was made");
    }

    // Raised by the game's own SetOverride call: the throw goes back to that call (the multicast contract). The runtime
    // listens among the plugin's own listeners, before every Changed handler (D1 of the Step 7 closure, #146): the
    // override is used whether the throwing handler was added before or after the profile was handed to the user, and
    // the key it replaced no longer drives the action.
    private static void ProfileChanged()
    {
        foreach (bool handlerFirst in new[] { true, false })
        {
            var jump = Make.Action("cb_profile");
            var binding = Make.Bind(jump, Key.Space);
            binding.RebindId = "cb_profile_slot";
            using var rig = new UserRig().Add(Make.Context("C", binding));
            var profile = new InputProfile();
            if (handlerFirst) profile.Changed += Throw;
            rig.User.Profiles.Current = profile;
            if (!handlerFirst) profile.Changed += Throw;
            rig.Tick();
            Assert.Throws<HostileExtensionException>(() => profile.SetOverride("cb_profile_slot", InputSource.ForKey(Key.J)));
            rig.User.Feed(Rig.KeyEvent(Key.Space, true));
            rig.Tick();
            Assert.False(rig.User.IsTriggered(jump), "Space was replaced");
            rig.User.Feed(Rig.KeyEvent(Key.J, true));
            rig.Tick();
            Assert.True(rig.User.IsTriggered(jump), handlerFirst ? "handler added first" : "handler added after");
        }
    }

    [Fact]
    public void AProfileSharedByTwoUsers_RebuildsBoth_ThoughAGameHandlerThrows()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var profile = new InputProfile();
            profile.Changed += Throw;
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            var jumps = new[] { Make.Action("cb_shared0"), Make.Action("cb_shared1") };
            for (int i = 0; i < 2; i++)
            {
                var binding = Make.Bind(jumps[i], Key.Space);
                binding.RebindId = "cb_shared_slot";
                users[i].PushContext(Make.Context("C", binding));
                users[i].Profiles.Current = profile;
            }
            host.Tick(Rig.Dt);
            Assert.Equal(2, profile.PluginListeners);
            Assert.Throws<HostileExtensionException>(() => profile.SetOverride("cb_shared_slot", InputSource.ForKey(Key.J)));
            for (int i = 0; i < 2; i++)
            {
                users[i].Feed(Rig.KeyEvent(Key.Space, true));
                host.Tick(Rig.Dt);
                Assert.False(users[i].IsTriggered(jumps[i]), $"user {i}: Space was replaced");
                users[i].Feed(Rig.KeyEvent(Key.J, true));
                host.Tick(Rig.Dt);
                Assert.True(users[i].IsTriggered(jumps[i]), $"user {i}");
            }

            // Replaced: the old profile no longer reaches the user. Closed: nor the user's runtime.
            var other = new InputProfile();
            users[0].Profiles.Current = other;
            Assert.Equal(1, profile.PluginListeners);
            Assert.Equal(1, other.PluginListeners);
            users[1].Close();
            host.Tick(Rig.Dt);
            Assert.Equal(0, profile.PluginListeners);
            users[0].Close();
            host.Tick(Rig.Dt);
            Assert.Equal(0, other.PluginListeners);
        }
        finally { host.Free(); }
    }

    // Raised inside the tick: caught there (D2 of the Step 7 closure, #147). Logged once while it keeps failing and once
    // when it works again; the handler after it is not called (one multicast delegate); every frame is recorded, the
    // user's input carries on and so does the other user's tick. AddFrame, the game's own call, gets the throw.
    private static void FrameRecorded()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            var jumps = new[] { Make.Action("cb_profiler0"), Make.Action("cb_profiler1") };
            for (int i = 0; i < 2; i++) users[i].PushContext(Make.Context("C", Make.Bind(jumps[i], Key.Space)));
            var profiler = users[0].Diagnostics.StartProfiling();
            profiler.IncludeIdle = true;
            bool fail = true;
            int seen = 0;
            profiler.FrameRecorded += _ => { if (fail) Throw(); };
            profiler.FrameRecorded += _ => seen++;
            foreach (var user in users) user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int t = 0; t < 5; t++) host.Tick(Rig.Dt);
            Assert.True(users[0].IsTriggered(jumps[0]));
            Assert.True(users[1].IsTriggered(jumps[1]), "the other user ticked");
            Assert.Equal(0, seen);
            Assert.Equal(5, profiler.Frames.Count);
            Assert.Equal(1, profiler.HandlerFaultsLogged);

            fail = false;
            host.Tick(Rig.Dt);
            Assert.Equal(1, seen);
            Assert.Equal(6, profiler.Frames.Count);
            Assert.Equal(1, profiler.HandlerRecoveriesLogged);

            fail = true;
            Assert.Throws<HostileExtensionException>(() => profiler.AddFrame(new ProfiledFrame()));
            users[0].Diagnostics.StopProfiling();
        }
        finally { host.Free(); }
    }
}
