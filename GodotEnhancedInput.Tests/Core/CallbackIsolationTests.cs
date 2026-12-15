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

    // Raised by the game's own SetOverride call: the throw goes back to that call.
    // NOT DECIDED (reported to the owner, Step 7): the runtime listens on the same event, so a game handler added before
    // the profile is handed to the user runs first, and when it throws the runtime never rebuilds: the override is not
    // used until something else rebuilds. Pinned so a change to it is a visible decision.
    private static void ProfileChanged()
    {
        var jump = Make.Action("cb_profile");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "cb_profile_slot";
        using var rig = new UserRig().Add(Make.Context("C", binding));
        var profile = new InputProfile();
        profile.Changed += Throw;
        rig.User.Profiles.Current = profile;
        rig.Tick();
        Assert.Throws<HostileExtensionException>(() => profile.SetOverride("cb_profile_slot", InputSource.ForKey(Key.J)));
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.False(rig.User.IsTriggered(jump), "NOT DECIDED: the runtime did not see the override");

        // A handler added after the profile is handed over runs after the runtime's: the override is used.
        var jump2 = Make.Action("cb_profile2");
        var binding2 = Make.Bind(jump2, Key.Space);
        binding2.RebindId = "cb_profile_slot2";
        using var rig2 = new UserRig().Add(Make.Context("C", binding2));
        var profile2 = new InputProfile();
        rig2.User.Profiles.Current = profile2;
        profile2.Changed += Throw;
        rig2.Tick();
        Assert.Throws<HostileExtensionException>(() => profile2.SetOverride("cb_profile_slot2", InputSource.ForKey(Key.J)));
        rig2.User.Feed(Rig.KeyEvent(Key.J, true));
        rig2.Tick();
        Assert.True(rig2.User.IsTriggered(jump2));
    }

    // NOT DECIDED (reported to the owner, Step 7): the profiler raises FrameRecorded inside the tick, unguarded, so a
    // handler that throws escapes the tick (the host rethrows it). The tick's input is already published. Pinned so a
    // change to it is a visible decision.
    private static void FrameRecorded()
    {
        var jump = Make.Action("cb_profiler");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var profiler = rig.User.Diagnostics.StartProfiling();
        int seen = 0;
        profiler.FrameRecorded += _ => Throw();
        profiler.FrameRecorded += _ => seen++;
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        Assert.Throws<HostileExtensionException>(() => rig.Tick());
        Assert.Equal(0, seen);
        Assert.True(rig.User.IsTriggered(jump));
        rig.User.Diagnostics.StopProfiling();
    }
}
