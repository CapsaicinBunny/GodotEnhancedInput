using Godot;
using GodotEnhancedInput.Tests.Harness;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs the world harness (Harness/World*.cs) found. Each test asserts the documented behavior
/// and is opt-in (<c>Explicit</c>): run them with <c>-- --explicit only --filter-class "*HarnessSuspectedBugTests"</c>.
/// The harness keeps their invariants as known deviations (<see cref="WorldInvariants.KnownDeviations"/>): set
/// <c>GEI_REPORT_KNOWN=1</c> to have every world run report them too. When a bug is fixed, remove the Explicit flag
/// and its entry in <see cref="WorldInvariants.KnownDeviations"/>.
/// </summary>
[Collection("Godot")]
public sealed class HarnessSuspectedBugTests
{
    /// <summary>
    /// INV-TIME-3 (Contracts.md; docs/concepts.md "The tick", design.md EVT-8: each action's time advances by the
    /// frame's delta "split at the moments its input changed"; docs/timing.md "a long press within one slow frame is not
    /// a tap", and the converse: a short press is not a hold). INV-IND-2: another action's release changes nothing for
    /// this one.
    /// Expected: E (a 50 ms hold) pressed at 60 ms into a 100 ms frame has been held 40 ms when the frame ends: it is
    /// Ongoing, and its Started event reports 0 elapsed. That is what happens when E is pressed alone (the control
    /// below). Actual: when Q's release arrives at the same moment just before E's press, E is Triggered on the press,
    /// with 60 ms elapsed: the time from the frame's start counts as held. The step loop runs the "time passes up to
    /// the event" step only when the event's moment is later than the previous step's
    /// (addons/godot_enhanced_input/Runtime/InputPlayer.Tick.cs:85, <c>if (at &gt; _frameTime)</c>), so an action
    /// first evaluated at the same moment as an earlier change of another channel gets its whole unevaluated time as
    /// its delta (InputPlayer.Evaluate.cs:83) and the idle→started advance adds it (ActionState.cs:354). Scenario 01
    /// meets it at 50 ms (Jump's Space released, Ability's pad button pressed): Ability's elapsed counts from the
    /// frame's start.
    /// </summary>
    [Fact(Explicit = true)]
    public void APressSharingAStepWithAnEarlierChange_CountsItsTimeFromThePress()
    {
        var shared = Run(new WorldTimeline().At(0).Key(Key.Q, true).At(60).Key(Key.Q, false).Key(Key.E, true).At(150).Key(Key.E, false));
        var alone = Run(new WorldTimeline().At(60).Key(Key.E, true).At(150).Key(Key.E, false));

        // The control: E pressed alone.
        Assert.Equal(0.0, Started(alone).Elapsed, 6);
        Assert.Equal(TriggerPhase.Ongoing, PublishedAfterFirstFrame(alone));

        Assert.Equal(TriggerPhase.Ongoing, PublishedAfterFirstFrame(shared));
        Assert.Equal(0.0, Started(shared).Elapsed, 6);
    }

    /// <summary>
    /// INV-PUB-2 (Contracts.md), with <c>ActionSnapshot.Events</c>: "Its dispatched events, as flags",
    /// <c>TriggeredCount</c>: "How many Triggered events it raised" and <c>EventLog</c>: "Its dispatched events in order"
    /// (addons/godot_enhanced_input/Runtime/ActionSnapshot.cs:105-120).
    /// Expected: one snapshot agrees with itself and with the dispatch: its Events are exactly the events
    /// <c>InputUser.ActionEvent</c> delivered in the tick, the ones its EventLog lists. Actual: in the frame a held Down
    /// action is released at an input event, the publication's Events read [Triggered, Completed] while only Completed
    /// was dispatched, TriggeredCount is 0 and the EventLog holds only Completed (a tap's release frame: [Ongoing,
    /// Triggered] with only Triggered dispatched). The steady Triggered raised by the step before the release is held
    /// back for the frame's end (InputPlayer.Tick.cs:1474) and never sent once the action has completed, but
    /// <c>ActionState.Events</c> keeps every raised flag (ActionState.cs:368-369) and the frame publishes those
    /// (InputFrame.cs:459). Which way to fix it is the owner's call (dispatch the frame's steady event before the end,
    /// or publish only dispatched flags): either makes the snapshot consistent.
    /// </summary>
    [Fact(Explicit = true)]
    public void PublishedEvents_AreTheDispatchedEvents()
    {
        // Space held 20-50 ms at 60 fps: the release is the last moment of the frame (33.3, 50].
        var run = Run(new WorldTimeline().At(20).Key(Key.Space, true).At(50).Key(Key.Space, false), action: "jump", key: Key.Space, hold: false);
        var dispatched = ActionEvents.None;
        int checkedFrames = 0;
        foreach (var r in run.Log.Records)
        {
            if (r.Kind == WorldRecordKind.Event && r.Event.Action == "jump") dispatched |= r.Event.Event;
            if (r.Kind != WorldRecordKind.Publication) continue;
            var s = r.Snapshots.Single(x => x.Action == "jump");
            var logged = (s.Log ?? new()).Select(l => Enum.Parse<ActionEvents>(l.Split('@')[0].Split('/')[0])).Aggregate(ActionEvents.None, (a, e) => a | e);
            Assert.True(s.Events == dispatched, $"at {r.Where}: published Events [{s.Events}], dispatched [{dispatched}], log [{logged}], TriggeredCount {s.Triggered}");
            Assert.Equal(logged, s.Events);
            Assert.Equal((s.Events & ActionEvents.Triggered) != 0, s.Triggered > 0);
            if (s.Events != ActionEvents.None) checkedFrames++;
            dispatched = ActionEvents.None;
        }
        Assert.True(checkedFrames >= 2, "the press and the release frames were published");
    }

    /// <summary>
    /// INV-TIME-4 (Contracts.md: "the same timestamped input gives the same logical outcome (events, order, phases,
    /// end reasons; values within tolerance) at any cadence"; design.md PRF-2).
    /// Expected: Scenario 01's events carry the same values at every cadence of the timing matrix (steady repeats
    /// collapsed). Actual: at 15 fps Move (W and D both pressed at 0 ms, released at 100 ms) never dispatches the
    /// diagonal (1, -1): its only Triggered is the one raised with Started at W's step, carrying (0, -1); D's step in
    /// the same frame raises a steady Triggered held back to the frame's end, where the frame has already dispatched
    /// one (InputPlayer.Tick.cs:1474), and the next frame ends in the release, which drops its steady Triggered (as in
    /// <see cref="PublishedEvents_AreTheDispatchedEvents"/>). At 60 fps a frame in between dispatches (1, -1). An
    /// event-driven listener sees a different value stream at 15 fps. Same root cause as the published flags; also
    /// arguable under EVT-9 ("at most once per frame") whether a frame's one Triggered should carry its final value:
    /// proposed resolution: the frame's steady event carries the frame's last value, and a release frame dispatches it
    /// before Completed.
    /// </summary>
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEventValues_AreTheSameAtEveryCadence(bool timed) => Scenario01MultiDeviceTests.CheckCadences(timed, values: true);

    /// <summary>
    /// The pinned world regressions (Harness/Regressions/World) with the known deviations reported: a pinned trace of
    /// a suspected bug (published-flags-release-frame.json: <see cref="PublishedEvents_AreTheDispatchedEvents"/>,
    /// shrunk by the harness from Scenario 01) fails here until the bug is fixed. The default run checks the same
    /// files with the known deviations left out (WorldHarnessTests.APinnedWorldRegression_StillHolds).
    /// </summary>
    [Fact(Explicit = true)]
    public void PinnedWorldRegressions_HoldWithKnownDeviationsReported()
    {
        bool saved = WorldInvariants.ReportKnownDeviations;
        WorldInvariants.ReportKnownDeviations = true;
        try
        {
            var failures = new List<string>();
            foreach (var file in Directory.GetFiles(Path.Combine(TraceFiles.RegressionDir, "World"), "*.json"))
                if (WorldChecks.CheckAll(InputTrace.FromJson(File.ReadAllText(file)), PairedChecks.None) is { } f)
                    failures.Add($"{Path.GetFileName(file)}: {f}");
            Assert.True(failures.Count == 0, string.Join("\n\n", failures));
        }
        finally { WorldInvariants.ReportKnownDeviations = saved; }
    }

    private static WorldRun Run(WorldTimeline timeline, string action = "e", Key key = Key.E, bool hold = true)
    {
        var world = new WorldBuilder("suspected")
            .Keyboard().User("P1", window: true).Starts("c")
            .Action(action).Action("q")
            .Context("c")
            .Bind(action, InputSource.ForKey(key), action, hold ? new[] { WorldStages.Hold(0.05) } : null)
            .Bind("q", InputSource.ForKey(Key.Q), "q")
            .Spec;
        return WorldRunner.Run(timeline.Compile(world, hold ? ScheduleSpec.FixedFps(10) : ScheduleSpec.FixedFps(60)));
    }

    private static EventRecord Started(WorldRun run)
        => run.Log.EventsOf(0, "e").Select(r => r.Event).First(e => e.Event == ActionEvents.Started);

    // The publication of the first 100 ms frame.
    private static TriggerPhase PublishedAfterFirstFrame(WorldRun run)
        => run.Log.OfKind(WorldRecordKind.Publication).First(r => r.Clock == WorldTimeline.Usec(100)).Snapshots.Single(s => s.Action == "e").Phase;
}
