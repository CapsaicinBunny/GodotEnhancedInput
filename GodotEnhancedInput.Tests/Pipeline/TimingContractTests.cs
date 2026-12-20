using System.Text.RegularExpressions;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The time contract (docs/timing.md): one test per row of the page's table, and a test that the page names only tests
/// that exist here, and every test here, so the page and the tests cannot drift apart.
/// </summary>
[Collection("Godot")]
public class TimingContractTests(EngineFixture fixture)
{
    private const double Dt = Rig.Dt;

    private static List<string> Record(InputPlayer player, EnhancedInputAction action)
    {
        var seen = new List<string>();
        foreach (var flag in new[] { ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed, ActionEvents.Canceled })
            player.Bind(action, flag, e => seen.Add(e.EndReason is { } reason ? $"{flag} {reason}" : flag.ToString()));
        return seen;
    }

    // ---- pausing the tree ---------------------------------------------------------------------------------------

    [Fact]
    public void Pause_CancelsActionsThatDoNotRunWhenPaused_AndTheirTimersStartOverAfter()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.5f })));
        fixture.Tree.Root.AddChild(rig.Player);
        try
        {
            var seen = Record(rig.Player, jump);
            rig.Press(Key.Space).TickFor(0.3);
            fixture.Tree.Paused = true;
            rig.TickFor(2.0);
            seen.Should().Contain("Canceled Paused", "a paused action loses its input");
            fixture.Tree.Paused = false;
            seen.Clear();
            rig.TickFor(0.3);
            seen.Should().NotContain("Triggered", "the hold starts over when the pause ends: neither the 0.3 s before it nor the pause count");
            rig.TickFor(0.3);
            seen.Should().Contain("Triggered");
        }
        finally
        {
            fixture.Tree.Paused = false;
            fixture.Tree.Root.RemoveChild(rig.Player);
        }
    }

    [Fact]
    public void Pause_ActionsThatRunWhenPaused_KeepTheirTimers()
    {
        var menu = Make.Action("menu");
        menu.TriggerWhenPaused = true;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(menu, Key.Escape, new HoldTrigger { HoldSeconds = 0.5f })));
        fixture.Tree.Root.AddChild(rig.Player);
        try
        {
            var seen = Record(rig.Player, menu);
            rig.Press(Key.Escape).TickFor(0.3);
            fixture.Tree.Paused = true;
            rig.TickFor(0.3);
            seen.Should().Contain("Triggered", "its hold counts on through the pause");
            seen.Should().NotContain(s => s.StartsWith("Canceled"));
        }
        finally
        {
            fixture.Tree.Paused = false;
            fixture.Tree.Root.RemoveChild(rig.Player);
        }
    }

    // ---- Engine.TimeScale and slow motion ----------------------------------------------------------------------

    [Fact]
    public void TimeScale_HoldsAndTapsRunOnTheFrameDeltaGodotGives()
    {
        // TickMode.Auto ticks by the sum of _Process deltas, which Godot scales by Engine.TimeScale: a 0.5 s hold at time
        // scale 0.5 takes 0.5 s of game time, one second of frames that each report half their length.
        var host = new EnhancedInput();
        try
        {
            var jump = Make.Action("jump");
            var player = Hosted.Runtime(host);
            player.AddContext(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.5f })));
            var seen = Record(player, jump);
            host._Process(Dt);
            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            for (int frame = 0; frame < 55; frame++) host._Process(Dt * 0.5);   // 55 half-length frames: 0.46 s of game time
            seen.Should().NotContain("Triggered");
            for (int frame = 0; frame < 10; frame++) host._Process(Dt * 0.5);
            seen.Should().Contain("Triggered");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TimeScale_AHitchCountsAsAtMostOneSecond()
    {
        var host = new EnhancedInput();
        try
        {
            var jump = Make.Action("jump");
            var player = Hosted.Runtime(host);
            player.AddContext(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 1.5f })));
            var seen = Record(player, jump);
            host._Process(Dt);
            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            host._Process(Dt);
            host._Process(5.0);   // a five-second stall
            seen.Should().NotContain("Triggered", "a stall is at most a second of input time");
            host._Process(0.6);
            seen.Should().Contain("Triggered");
        }
        finally { host.Free(); }
    }

    // ---- low frame rates ---------------------------------------------------------------------------------------

    [Fact]
    public void LowFrameRate_APressAndReleaseInOneFrame_AreBothSeen()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
        var seen = Record(rig.Player, jump);
        rig.Press(Key.Space).Release(Key.Space).Press(Key.Space).Release(Key.Space);
        rig.Tick(1, 0.25);   // a 4 fps frame with two taps in it
        seen.Count(s => s == "Triggered").Should().Be(2, "each press is its own step within the tick");
    }

    [Fact]
    public void LowFrameRate_TimeWithinAFrame_IsSplitAtEachChange()
    {
        // A hold that ends inside a long frame is measured to the release, not to the end of the frame.
        ulong now = 1_000_000;
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.3f })));
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        var seen = Record(rig.Player, jump);
        rig.Tick();
        rig.Press(Key.Space);
        now += 200_000;
        rig.Release(Key.Space);
        now += 300_000;
        rig.Tick(1, 0.5);
        seen.Should().NotContain("Triggered", "the key was held 0.2 s of the 0.5 s frame");
    }

    // ---- several physics steps per frame -----------------------------------------------------------------------

    [Fact]
    public void PhysicsSteps_AutoTicksOncePerFrame_SoAPressTriggersOnce()
    {
        var host = new EnhancedInput();
        try
        {
            var jump = Make.Action("jump");
            var player = Hosted.Runtime(host);
            player.AddContext(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
            var seen = Record(player, jump);
            host._Process(Dt);
            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            host._PhysicsProcess(Dt);   // a frame with three physics steps
            host._PhysicsProcess(Dt);
            host._PhysicsProcess(Dt);
            host._Process(Dt * 3);
            seen.Count(s => s == "Triggered").Should().Be(1);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void PhysicsSteps_PhysicsModeTicksEachStep_AndAPressStillTriggersOnce()
    {
        var host = new EnhancedInput { TickMode = TickMode.Physics };
        try
        {
            var jump = Make.Action("jump");
            var player = Hosted.Runtime(host);
            player.AddContext(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
            var seen = Record(player, jump);
            host._PhysicsProcess(Dt);
            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            host._PhysicsProcess(Dt);
            host._PhysicsProcess(Dt);
            host._PhysicsProcess(Dt);
            host._Process(Dt * 3);
            seen.Count(s => s == "Triggered").Should().Be(1);
        }
        finally { host.Free(); }
    }

    // ---- replay -------------------------------------------------------------------------------------------------

    [Fact]
    public void Replay_RunsOnRecordedTime_NotTheLiveDelta()
    {
        var jump = Make.Action("jump");
        EnhancedInputMappingContext Context() => Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.5f }));
        InputRecording recording;
        using (var rig = new Rig().Add(Context()))
        {
            rig.Player.StartRecording();
            rig.Press(Key.Space).Tick(1, 0.1);
            rig.Tick(4, 0.1);   // 0.5 s: triggered on the fifth tick
            rig.Release(Key.Space).Tick(1, 0.1);
            recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());
        }
        using var replay = new Rig().Add(Context());
        var seen = Record(replay.Player, jump);
        replay.Player.StartReplay(recording);
        var perTick = new List<int>();
        for (int i = 0; i < 6; i++)
        {
            int before = seen.Count(s => s == "Triggered");
            replay.Tick(1, 1.0);   // the live delta is ignored while replaying
            perTick.Add(seen.Count(s => s == "Triggered") - before);
        }
        perTick.Should().Equal(0, 0, 0, 0, 1, 0);
    }

    // ---- application suspension and focus loss -----------------------------------------------------------------

    [Fact]
    public void Suspension_EndsHeldInput_AndAKeyStillDownAfterwardIsNotANewPress()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var player = Hosted.Runtime(host);
            player.AddContext(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.5f })));
            var seen = Record(player, jump);
            player.FeedEvent(Rig.KeyEvent(Key.Space, true));
            host.Tick(0.3);
            host._Notification((int)Node.NotificationApplicationPaused);
            host.Tick(Dt);
            seen.Should().Contain("Canceled ApplicationSuspended");
            seen.Clear();
            host.Tick(1.0);
            seen.Should().NotContain("Triggered", "the hold does not resume across the suspension");
        }
        finally { host.Free(); }
    }

    // ---- backend samples out of order ----------------------------------------------------------------------------

    [Fact]
    public void OutOfOrderSamples_AreAppliedInArrivalOrder_AndTimeNeverRunsBackwards()
    {
        // A sample stamped before the one before it (a backend that reorders) keeps its place in arrival order; the
        // time between the two counts as nothing, never as negative time.
        ulong now = 1_000_000;
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.2f })));
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        var seen = Record(rig.Player, jump);
        rig.Tick();
        now += 300_000;
        rig.Press(Key.Space);
        now -= 250_000;   // the release is stamped earlier than the press
        rig.Release(Key.Space);
        now += 350_000;
        rig.Tick(1, 0.4);
        rig.Player.GetState(jump).Phase.Should().Be(TriggerPhase.Idle, "the release came after the press");
        seen.Should().NotContain("Triggered", "the key was not held for any time");
        double.IsFinite(rig.Player.GetState(jump).ElapsedSeconds).Should().BeTrue();
    }

    // ---- manual deltas -----------------------------------------------------------------------------------------

    [Fact]
    public void ManualDeltas_NegativeAndNonFinite_MoveInputTimeByNothing()
    {
        // Evaluation counts a negative, NaN or infinite delta as 0 (issue #111: the recorder still keeps a negative delta
        // as given; the page states that discrepancy).
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.5f })));
        var seen = Record(rig.Player, jump);
        rig.Press(Key.Space).Tick();
        double before = rig.Player.InputTime;
        foreach (double delta in new[] { -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity }) rig.Tick(1, delta);
        rig.Player.InputTime.Should().Be(before, "none of those deltas moves input time");
        seen.Should().NotContain("Triggered");
        rig.TickFor(0.5);
        seen.Should().Contain("Triggered", "ordinary deltas still count");
    }

    // ---- activations and published state --------------------------------------------------------------------------

    [Fact]
    public void Activations_TwoTapsInOneFrame_AreTwoActivations_AndTheBufferUsesTheLatestOnce()
    {
        // The frame publishes one state, the last; how often the action triggered within it is kept apart from that
        // (TriggerCount, events). Buffering holds the latest activation, and it is used once.
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var seen = Record(rig.Player, jump);
        rig.Tick();
        ulong count = rig.Player.GetState(jump).TriggerCount;
        rig.Press(Key.Space).Release(Key.Space).Press(Key.Space).Release(Key.Space).Tick();
        seen.Count(e => e == "Triggered").Should().Be(2);
        rig.Player.GetState(jump).TriggerCount.Should().Be(count + 2);
        rig.Player.GetState(jump).Phase.Should().Be(TriggerPhase.Idle, "the frame ended released");
        rig.Player.TryConsumeBufferedTrigger(jump, 0.1).Should().BeTrue();
        rig.Player.TryConsumeBufferedTrigger(jump, 0.1).Should().BeFalse("the buffer is not a queue: both taps are used up together");
    }

    // ---- the step budget -----------------------------------------------------------------------------------------

    [Fact]
    public void StepBudget_InputPastTheBudget_WaitsOneTick_AndNoLonger()
    {
        // A frame evaluates at most MaxStepsPerTick changes. What is left waits for the next tick, which merges it to fit,
        // so a backlog never outlives one more tick, and the input's final state is kept.
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var seen = Record(rig.Player, jump);
        rig.Tick();
        for (int i = 0; i < InputPlayer.MaxStepsPerTick; i++) rig.Press(Key.Space).Release(Key.Space);
        rig.Press(Key.Space);
        rig.Tick();
        rig.Player.GetState(jump).IsTriggered.Should().BeFalse("the final press is past this frame's budget");
        int triggered = seen.Count(e => e == "Triggered");
        triggered.Should().Be(InputPlayer.MaxStepsPerTick / 2, "the budget is spent on whole taps, in order");
        rig.Tick();
        rig.Player.GetState(jump).IsTriggered.Should().BeTrue("the rest is evaluated at the next tick, ending held");
        seen.Count(e => e == "Triggered").Should().BeGreaterThan(triggered);
    }

    // ---- callbacks -----------------------------------------------------------------------------------------------

    [Fact]
    public void Callbacks_AContextAddedInACallback_AppliesFromTheNextStep()
    {
        // An event handler runs between steps. A change it makes is seen by the next step of the same tick, never by the
        // step that raised it.
        var open = Make.Action("open");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("Menu", Make.Bind(confirm, Key.Enter));
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(open, Key.Tab)));
        var confirmed = Record(rig.Player, confirm);
        rig.Player.Bind(open, ActionEvents.Triggered, _ => rig.Player.AddContext(menu));
        rig.Tick();
        rig.Press(Key.Tab).Press(Key.Enter).Tick();
        confirmed.Should().Contain("Triggered", "the Enter press is a later step than the Tab press that added the menu");
    }

    // ---- the page and the tests ----------------------------------------------------------------------------------

    [Fact]
    public void ThePage_NamesEveryTimingTest_AndOnlyTestsThatExist()
    {
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "docs", "timing.md"));
        var named = Regex.Matches(page, @"`([A-Z]\w*_\w+)`").Select(m => m.Groups[1].Value).ToHashSet();
        var tests = typeof(TimingContractTests).GetMethods()
            .Where(m => m.IsDefined(typeof(FactAttribute), true) && m.Name != nameof(ThePage_NamesEveryTimingTest_AndOnlyTestsThatExist))
            .Select(m => m.Name).ToHashSet();
        named.Except(tests).Should().BeEmpty("docs/timing.md names tests that do not exist");
        tests.Except(named).Should().BeEmpty("every timing test belongs to a row of docs/timing.md");
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        return dir?.FullName ?? throw new System.InvalidOperationException("repository root not found");
    }
}
