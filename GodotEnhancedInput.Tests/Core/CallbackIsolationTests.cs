using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The Callback slot of the extension contract (docs/extensions.md, "Faults"): a game's C# event handler that throws is
/// skipped and reported, the handlers after it still run, and the input that raised the event is not lost. Every public
/// C# event of the plugin needs a scenario here, or a reason it needs none: a new event fails
/// <see cref="EveryPublicEvent_HasAThrowingHandlerScenario"/> until it gets one.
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
        ["ExtensionFaults.Raised"] = FaultRaised,
        ["InputDiagnosticCodes.Reported"] = DiagnosticReported,
    };

    // Events that never run inside a tick or an input event (the game's own call raises them, and gets the exception),
    // and why.
    private static readonly Dictionary<string, string> RaisedByTheGamesOwnCall = new()
    {
        ["CalibrationSession.StageChanged"] = "raised by the calibration session's own methods, which the game or its UI calls",
        ["CalibrationWizard.Completed"] = "raised when the wizard's UI finishes, from Godot's UI callbacks",
        ["PlotGroup.Changed"] = "raised by the plot's own setters",
        ["RecordingPlayback.TickReplayed"] = "raised by the playback's own step, which the game or a tool calls",
        ["InputCapture.Sampled"] = "raised by InputCapture.Sample, which the game calls; isolated anyway (GuardedEvents)",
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
    public void AThrowingHandler_IsSkippedAndReported_AndTheNextHandlerStillRuns(string name)
    {
        ExtensionFaults.Clear();
        try { Scenarios[name](); }
        finally { ExtensionFaults.Clear(); }
    }

    // ------------------------------------------------------------------
    //  Scenarios: a throwing handler first, a counting one after it
    // ------------------------------------------------------------------

    private static void Throw() => throw new HostileExtensionException("handler");

    private static void AssertCallbackFault(long before)
        => Assert.Contains(ExtensionFaults.Recent.Skip((int)System.Math.Max(0, before - (ExtensionFaults.Count - ExtensionFaults.Recent.Count))),
            f => f.Slot == ExtensionSlot.Callback && f.Exception is HostileExtensionException && !f.IsInternal);

    private static void ActionEvent()
    {
        var jump = Make.Action("cb_jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int seen = 0;
        rig.User.ActionEvent += _ => Throw();
        rig.User.ActionEvent += _ => seen++;
        long before = ExtensionFaults.Count;
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(seen > 0, "the handler after the throwing one ran");
        Assert.True(rig.User.IsTriggered(jump));
        AssertCallbackFault(before);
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
        long before = ExtensionFaults.Count;
        rig.User.Feed(Rig.KeyEvent(Key.S, true));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(3);
        Assert.True(seen > 0, "the handler after the throwing one ran");
        AssertCallbackFault(before);
    }

    private static void DeviceSwitched()
    {
        var fire = Make.Action("cb_fire");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(fire, Key.Space), Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A))));
        int seen = 0;
        rig.User.Prompts.DeviceSwitched += (_, _) => Throw();
        rig.User.Prompts.DeviceSwitched += (_, _) => seen++;
        long before = ExtensionFaults.Count;
        rig.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
        rig.Tick();
        rig.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));   // the key that switches the device back is not lost
        rig.Tick();
        Assert.True(seen > 0, "the handler after the throwing one ran");
        Assert.True(rig.User.IsTriggered(fire), "the input that switched the device still counts");
        AssertCallbackFault(before);
    }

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
        long before = ExtensionFaults.Count;
        var result = rig.User.Rebinding.Rebind("cb_rebind_slot", InputSource.ForKey(Key.J));
        Assert.True(result.Applied);
        Assert.True(seen > 0, "the handler after the throwing one ran");
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(jump));
        AssertCallbackFault(before);
    }

    // The game subscribes before handing the profile to the user, so its handler runs before the runtime's: the
    // runtime still rebuilds.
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
        long before = ExtensionFaults.Count;
        profile.SetOverride("cb_profile_slot", InputSource.ForKey(Key.J));
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(jump), "the runtime saw the override");
        AssertCallbackFault(before);
    }

    private static void FrameRecorded()
    {
        var jump = Make.Action("cb_profiler");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var profiler = rig.User.Diagnostics.StartProfiling();
        int seen = 0;
        profiler.FrameRecorded += _ => Throw();
        profiler.FrameRecorded += _ => seen++;
        long before = ExtensionFaults.Count;
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(2);
        Assert.True(seen > 0, "the handler after the throwing one ran");
        Assert.True(rig.User.IsTriggered(jump));
        AssertCallbackFault(before);
        rig.User.Diagnostics.StopProfiling();
    }

    private static void FaultRaised()
    {
        int seen = 0;
        System.Action<ExtensionFault> throwing = _ => Throw();
        System.Action<ExtensionFault> counting = _ => seen++;
        ExtensionFaults.Raised += throwing;
        ExtensionFaults.Raised += counting;
        try
        {
            ExtensionFaults.Report(ExtensionSlot.Modifier, new HostileModifier(), "Apply", new HostileExtensionException("Apply"));
            Assert.Equal(1, seen);
        }
        finally
        {
            ExtensionFaults.Raised -= throwing;
            ExtensionFaults.Raised -= counting;
        }
    }

    private static void DiagnosticReported()
    {
        int seen = 0;
        System.Action<InputDiagnostic> throwing = _ => Throw();
        System.Action<InputDiagnostic> counting = _ => seen++;
        InputDiagnosticCodes.Reported += throwing;
        InputDiagnosticCodes.Reported += counting;
        try
        {
            InputDiagnosticCodes.Error(System.Enum.GetValues<InputDiagnosticCode>()[0], "test", "a diagnostic for a test");
            Assert.Equal(1, seen);
        }
        finally
        {
            InputDiagnosticCodes.Reported -= throwing;
            InputDiagnosticCodes.Reported -= counting;
        }
    }
}
