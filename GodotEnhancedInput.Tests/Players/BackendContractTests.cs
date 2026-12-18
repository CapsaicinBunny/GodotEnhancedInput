using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// #48: the backend contract. The threads a backend is called on and may write from (<see cref="InputBackend.Post"/>
/// for its own threads), hardware timestamps, the features a backend declares for its devices, the order of its
/// callbacks, a failing poll, and teardown and reconnection.
/// </summary>
[Collection("Godot")]
public sealed class BackendContractTests
{
    private sealed class Pedal : InputBackend
    {
        public override string Name => "pedal";
        public readonly List<string> Calls = new();
        public InputDeviceInfo Device;
        public Action<Pedal> OnPoll;
        public bool FailPoll;
        public ControllerFeatures? FeaturesAtConnect;

        public override void Attached()
        {
            Calls.Add("attached");
            Device = FeaturesAtConnect is { } features
                ? AddDevice("pedal", 0, "Test Pedal", "pedal-guid", features)
                : AddDevice("pedal", 0, "Test Pedal", "pedal-guid");
        }

        public override void Detached() => Calls.Add("detached");

        public override void Poll(double delta)
        {
            Calls.Add("poll");
            OnPoll?.Invoke(this);
            if (FailPoll) throw new InvalidOperationException("the pedal's driver failed");
        }

        public override bool HandleEvent(InputEvent @event)
        {
            Calls.Add("event");
            return false;
        }

        public void Write(float value, ulong timestampUsec = 0) => SetControl("pedal", 0, "press", value, timestampUsec);
        public void Later(Action write) => Post(write);
        public bool TryLater(Action write) => Post(write);
        public bool Latest(object key, Action write) => PostLatest(key, write);
        public BackendAttachment Current => Attachment;
        public long Refused => RefusedPosts;
        public int Limit = 65_536;
        protected override int MaxPendingPosts => Limit;
        public int Waiting => PendingPosts;
        public void Declare(ControllerFeatures features) => SetDeviceFeatures("pedal", 0, features);
        public void Unplug() => RemoveDevice("pedal", 0);
    }

    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly Pedal Backend = new();
        public readonly EnhancedInputAction Press = Make.Action("backend_contract_press", ActionValueKind.Axis1D);
        public readonly InputUser User;

        public Setup(params Resource[] extras)
        {
            User = Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            User.PushContext(Make.Context("backend_contract", Make.Bind(Press, InputSource.ForDeviceControl("pedal", "press"), extras)));
            Host.AddBackend(Backend);
        }

        public float Value => User.Read(Press).AsFloat();

        public void Dispose()
        {
            Host.RemoveBackend(Backend);
            Host.Free();
        }
    }

    [Fact]
    public void Callbacks_ComeInOrder_OnTheThreadThatTicks()
    {
        using var s = new Setup();
        int thread = System.Environment.CurrentManagedThreadId;
        int polledOn = -1;
        s.Backend.OnPoll = _ => polledOn = System.Environment.CurrentManagedThreadId;
        s.Host.Tick(Rig.Dt);
        s.Host.FeedEvent(Rig.KeyEvent(Key.A, true));
        s.Host.Tick(Rig.Dt);
        s.Host.RemoveBackend(s.Backend);
        s.Backend.Calls.Should().Equal("attached", "poll", "event", "poll", "detached");
        polledOn.Should().Be(thread);
        s.Backend.Host.Should().BeNull();
    }

    [Fact]
    public void ATimestampedPressAndRelease_InOnePoll_KeepTheTimeBetweenThem()
    {
        // A 2 fps frame whose poll reads a press 50 ms in and its release 400 ms later from the driver's buffer.
        PlaceInOneSlowFrame(stamped: true).Should().Be((false, true), "held 0.4 s by the hardware's clock: a hold, not a tap");
    }

    [Fact]
    public void WithoutTimestamps_BothChangesArriveWhenPolled()
    {
        PlaceInOneSlowFrame(stamped: false).Should().Be((true, false), "both changes arrive at the poll, no time apart: a tap");
    }

    private static (bool Tap, bool Hold) PlaceInOneSlowFrame(bool stamped)
    {
        var tap = new TapTrigger { TapSeconds = 0.2f };
        var hold = new HoldTrigger { HoldSeconds = 0.3f };
        using var s = new Setup();
        var held = Make.Action("backend_contract_held", ActionValueKind.Axis1D);
        var tapped = Make.Action("backend_contract_tapped", ActionValueKind.Axis1D);
        s.User.PushContext(Make.Context("backend_contract_timing",
            Make.Bind(tapped, InputSource.ForDeviceControl("pedal", "press"), tap),
            Make.Bind(held, InputSource.ForDeviceControl("pedal", "press"), hold)));
        var runtime = s.User.State.Runtime;
        ulong now = 1_000_000;
        runtime.Clock = () => now;
        runtime.UseEventTimes = true;
        s.Host.Tick(Rig.Dt);

        ulong start = now;
        now += 500_000;
        s.Backend.OnPoll = b =>
        {
            b.Write(1f, stamped ? start + 50_000 : 0);
            b.Write(0f, stamped ? start + 450_000 : 0);
        };
        s.Host.Tick(0.5);
        return (s.User.WasTriggered(tapped), s.User.WasTriggered(held));
    }

    [Fact]
    public void Post_FromAnotherThread_RunsOnTheTickingThread_JustBeforePoll()
    {
        using var s = new Setup();
        int thread = System.Environment.CurrentManagedThreadId;
        int ranOn = -1;
        var worker = new System.Threading.Thread(() => s.Backend.Later(() =>
        {
            ranOn = System.Environment.CurrentManagedThreadId;
            s.Backend.Calls.Add("posted");
            s.Backend.Write(0.75f);
        }));
        worker.Start();
        worker.Join();
        s.Value.Should().Be(0f, "nothing runs until the host polls");

        s.Backend.Calls.Clear();
        s.Host.Tick(Rig.Dt);
        ranOn.Should().Be(thread);
        s.Backend.Calls.Should().Equal("posted", "poll");
        s.Value.Should().BeApproximately(0.75f, 1e-6f, "written before the players were ticked");
    }

    [Fact]
    public void Post_KeepsOrder_ReportsAFailure_AndRunsTheRest()
    {
        using var s = new Setup();
        var ran = new List<int>();
        s.Backend.Later(() => ran.Add(1));
        s.Backend.Later(() => throw new InvalidOperationException("a posted write failed"));
        s.Backend.Later(() => { ran.Add(3); s.Backend.Later(() => ran.Add(4)); });
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 3);   // one posted from a posted action waits for the next poll
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 3, 4);
        Assert.Throws<ArgumentNullException>(() => s.Backend.Later(null));
    }

    [Fact]
    public void Post_WhatIsWaiting_IsDroppedWhenTheBackendIsRemoved()
    {
        using var s = new Setup();
        bool ran = false;
        s.Backend.Later(() => ran = true);
        s.Host.RemoveBackend(s.Backend);
        s.Host.AddBackend(s.Backend);
        s.Host.Tick(Rig.Dt);
        ran.Should().BeFalse();
    }

    [Fact]
    public void Post_WhileDetached_IsDropped_SoNothingReachesTheNextAttachment()
    {
        var early = new Pedal();
        bool ranEarly = false;
        early.Later(() => ranEarly = true);   // before it was ever added
        using var s = new Setup();
        bool ranBetween = false;
        s.Host.RemoveBackend(s.Backend);
        s.Backend.Later(() => ranBetween = true);   // a reading thread still running after the removal
        s.Backend.Waiting.Should().Be(0);
        s.Host.AddBackend(s.Backend);
        s.Host.AddBackend(early);
        s.Host.Tick(Rig.Dt);
        ranBetween.Should().BeFalse();
        ranEarly.Should().BeFalse();
        s.Host.RemoveBackend(early);
    }

    private sealed class Streaming : InputBackend
    {
        public override string Name => "streaming";
        public int Attachments;
        public readonly List<int> Ran = new();
        private volatile bool _running;
        private System.Threading.Thread _reader;
        public int Waiting => PendingPosts;

        public override void Attached()
        {
            Attachments++;
            _running = true;
            _reader = new System.Threading.Thread(Read) { IsBackground = true };
            _reader.Start();
        }

        private void Read()
        {
            int mine = Attachments;
            while (_running) Post(() => Ran.Add(mine));
        }

        public override void Detached()
        {
            _running = false;
            _reader.Join();   // the contract: no thread of this attachment outlives Detached
        }
    }

    [Fact]
    public void ABackendThatJoinsItsThreadsInDetached_NeverPostsIntoTheNextAttachment()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Streaming();
        try
        {
            for (int round = 0; round < 20; round++)
            {
                host.AddBackend(backend);
                host.Tick(Rig.Dt);
                host.RemoveBackend(backend);
            }
            host.AddBackend(backend);
            backend.Ran.Clear();
            System.Threading.SpinWait.SpinUntil(() => backend.Waiting > 0, 5000).Should().BeTrue("the reader posts");
            host.Tick(Rig.Dt);
            host.RemoveBackend(backend);
            backend.Ran.Should().OnlyContain(attachment => attachment == 21);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Post_APostedActionThatReAddsTheBackend_DropsWhatWaitedFromBefore()
    {
        using var s = new Setup();
        var ran = new List<int>();
        s.Backend.Later(() =>
        {
            ran.Add(1);
            s.Host.RemoveBackend(s.Backend);
            s.Host.AddBackend(s.Backend);
            s.Backend.Later(() => ran.Add(3));   // posted in the new attachment: runs at its next poll
        });
        s.Backend.Later(() => ran.Add(2));   // from the old attachment
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1);
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 3);
    }

    [Fact]
    public void Post_APostedActionThatTicksTheHost_LeavesTheRestInOrder()
    {
        using var s = new Setup();
        var ran = new List<int>();
        s.Backend.Later(() => { ran.Add(1); s.Host.Tick(Rig.Dt); });
        s.Backend.Later(() => ran.Add(2));
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 2);
    }

    [Fact]
    public void AnAttachment_ThatEnded_RefusesPosts_EvenAfterTheBackendIsAddedAgain()
    {
        using var s = new Setup();
        var first = s.Backend.Current;
        first.Should().NotBeNull();
        first.IsActive.Should().BeTrue();
        s.Host.RemoveBackend(s.Backend);
        first.IsActive.Should().BeFalse();
        first.Token.IsCancellationRequested.Should().BeTrue("a thread watching its token stops");
        s.Backend.Current.Should().BeNull();
        s.Backend.TryLater(() => { }).Should().BeFalse("not attached");

        s.Host.AddBackend(s.Backend);
        int ran = 0;
        first.Post(() => ran += 100).Should().BeFalse("an old thread's post never reaches the new attachment");
        s.Backend.Current.Post(() => ran++).Should().BeTrue();
        s.Host.Tick(Rig.Dt);
        ran.Should().Be(1);
    }

    [Fact]
    public void PostLatest_ReplacesAWaitingReading_InItsPlace_AndButtonsKeepEveryPost()
    {
        using var s = new Setup();
        var order = new List<string>();
        s.Backend.Latest("stick", () => order.Add("stick 1")).Should().BeTrue();
        s.Backend.Later(() => order.Add("button down"));
        s.Backend.Latest("stick", () => order.Add("stick 2")).Should().BeTrue();
        s.Backend.Later(() => order.Add("button up"));
        s.Backend.Waiting.Should().Be(3, "the second stick reading replaced the first");
        s.Host.Tick(Rig.Dt);
        order.Should().Equal("stick 2", "button down", "button up");
        s.Backend.Latest("stick", () => order.Add("stick 3")).Should().BeTrue("a new poll starts a new wait");
        s.Host.Tick(Rig.Dt);
        order.Should().EndWith("stick 3");
    }

    [Fact]
    public void ABacklogPastTheLimit_IsRefused_AndCounted()
    {
        using var s = new Setup();
        s.Backend.Limit = 3;
        int ran = 0;
        for (int i = 0; i < 5; i++) s.Backend.TryLater(() => ran++).Should().Be(i < 3);
        s.Backend.Refused.Should().Be(2);
        s.Backend.Latest("stick", () => ran++).Should().BeFalse("a new key needs room too");
        s.Host.Tick(Rig.Dt);
        ran.Should().Be(3);
        s.Backend.TryLater(() => ran++).Should().BeTrue("room again after the poll");
    }

    /// <summary>
    /// Step 6 D7 (#126): a refused post can be a release. The backend can tell (Post returns false, RefusedPosts
    /// grows), and the contract is that it then writes the current state of its controls at its next poll. That
    /// recovers the input with no invented change: a control released meanwhile ends with a real release, one held
    /// all along stays held without a second press, and nothing is cut off.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefusedPost_IsRecoveredByTheNextPollsReport_WithoutAnInventedPressOrRelease(bool heldAgain)
    {
        using var s = new Setup();
        s.Backend.Limit = 1;
        var events = new List<string>();
        s.User.State.Runtime.ActionEventRaised += e => events.Add(e.Event.ToString());
        float hardware = 0f;   // what the device reports now, as the backend's reading thread knows it
        long refusalsSeen = 0;
        s.Backend.OnPoll = b =>
        {
            if (b.Refused == refusalsSeen) return;
            refusalsSeen = b.Refused;
            b.Write(hardware);   // the contract: after a refusal, write the current state
        };
        s.Host.Tick(Rig.Dt);

        hardware = 1f;
        s.Backend.TryLater(() => s.Backend.Write(1f)).Should().BeTrue();
        hardware = 0f;
        s.Backend.TryLater(() => s.Backend.Write(0f)).Should().BeFalse("the release is refused");
        if (heldAgain)
        {
            hardware = 1f;
            s.Backend.TryLater(() => s.Backend.Write(1f)).Should().BeFalse();
        }
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);

        s.Value.Should().Be(hardware, "the input ends as the device is");
        events.Count(e => e == "Started").Should().Be(1, "pressed once: " + string.Join(", ", events));
        events.Should().NotContain("Canceled", "nothing is cut off");
        if (heldAgain) events.Should().NotContain("Completed", "held all along: no release is invented");
        else events.Should().Contain("Completed", "the device was released: a real release");
    }

    // ------------------------------------------------------------------
    //  Refused posts, case by case (Step 6 follow-ups, owner decision 6). The built-in backends (XR, eye tracker, MIDI)
    //  never post: they write on the main thread in Poll or HandleEvent, so no post of theirs can be refused.
    // ------------------------------------------------------------------

    // What one test sees of the pedal action: its starts and how it ended.
    private static List<string> Lifecycle(Setup s)
    {
        var events = new List<string>();
        s.User.On(s.Press, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(e.EndReason is { } reason ? $"{e.Event} {reason}" : e.Event.ToString()));
        return events;
    }

    /// <summary>A backend that writes its whole cached state at every poll needs nothing more: a refused post heals at the next poll.</summary>
    [Fact]
    public void ARefusedPost_ToABackendThatWritesItsCachedStateEveryPoll_HealsAtTheNextPoll()
    {
        using var s = new Setup();
        s.Backend.Limit = 1;
        var events = Lifecycle(s);
        float cached = 0f;
        s.Backend.OnPoll = b => b.Write(cached);
        s.Host.Tick(Rig.Dt);
        cached = 1f;
        s.Backend.TryLater(() => s.Backend.Write(1f)).Should().BeTrue();
        cached = 0f;
        s.Backend.TryLater(() => s.Backend.Write(0f)).Should().BeFalse("the release is refused");
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f);
        events.Should().Equal("Started", "Completed Released");
    }

    /// <summary>
    /// A backend that posts only changes recovers as the contract says, however many posts were refused in a row and
    /// across ticks, and when more are refused after a recovery (the queue full again before the next poll).
    /// </summary>
    [Fact]
    public void ManyRefusedPosts_AndRefusalsAfterARecovery_AreEachRecoveredByTheNextPoll_WithNothingInvented()
    {
        using var s = new Setup();
        s.Backend.Limit = 1;
        var events = Lifecycle(s);
        float hardware = 0f;
        long refusalsSeen = 0;
        int recoveries = 0;
        s.Backend.OnPoll = b =>
        {
            if (b.Refused == refusalsSeen) return;
            refusalsSeen = b.Refused;
            recoveries++;
            b.Write(hardware);
        };
        s.Host.Tick(Rig.Dt);

        void Change(float value)
        {
            hardware = value;
            s.Backend.TryLater(() => s.Backend.Write(value));
        }

        // Pressed, then five changes refused within one tick, ending released.
        Change(1f);
        for (int i = 0; i < 5; i++) Change(i % 2 == 0 ? 0f : 1f);
        s.Backend.Refused.Should().Be(5);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f, "the device ended released");
        // Refused again before the next poll: pressed (accepted), released and pressed refused: held at the end.
        Change(1f);
        Change(0f);
        Change(1f);
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(1f, "the device ended held");
        recoveries.Should().Be(2);
        events.Should().Equal(new[] { "Started", "Completed Released", "Started" }, "what the actions saw is real transitions only");
    }

    /// <summary>
    /// A refused release, then the backend removed before it could recover: the removal ends the device's input as
    /// cut off (never as a release the runtime made up), and what was posted is dropped. Added again, it is a new
    /// attachment: refusals count from zero, and the device starts at rest.
    /// </summary>
    [Fact]
    public void ARefusedRelease_ThenARemoval_EndsTheInputAsCutOff_AndAReattachStartsClean()
    {
        using var s = new Setup();
        s.Backend.Limit = 1;
        var events = Lifecycle(s);
        s.Host.Tick(Rig.Dt);
        s.Backend.TryLater(() => s.Backend.Write(1f)).Should().BeTrue();
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(1f);
        s.Backend.TryLater(() => s.Backend.Write(1f)).Should().BeTrue();
        s.Backend.TryLater(() => s.Backend.Write(0f)).Should().BeFalse("the release is refused");
        s.Backend.Refused.Should().Be(1);

        s.Host.RemoveBackend(s.Backend);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f);
        events.Should().Equal("Started", "Canceled DeviceDisconnected");
        s.Backend.Waiting.Should().Be(0, "what was posted for the old attachment is dropped");

        s.Host.AddBackend(s.Backend);
        s.Backend.Refused.Should().Be(0, "a new attachment counts its own refusals");
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f, "the device starts at rest");
        events.Should().HaveCount(2, "nothing held over from the old attachment");
    }

    /// <summary>
    /// A reading thread that kept the old attachment posts after the backend was removed and added again: refused, not
    /// counted against the new attachment, and nothing it posted reaches the device.
    /// </summary>
    [Fact]
    public void PostsThroughAStaleAttachment_AreRefused_NotCounted_AndChangeNothing()
    {
        using var s = new Setup();
        var events = Lifecycle(s);
        s.Host.Tick(Rig.Dt);
        var stale = s.Backend.Current;
        s.Host.RemoveBackend(s.Backend);
        s.Host.AddBackend(s.Backend);
        s.Host.Tick(Rig.Dt);
        stale.IsActive.Should().BeFalse();
        stale.Post(() => s.Backend.Write(1f)).Should().BeFalse();
        stale.PostLatest("press", () => s.Backend.Write(1f)).Should().BeFalse();
        s.Backend.Refused.Should().Be(0, "a stale post is not a refusal of the current attachment");
        s.Backend.Waiting.Should().Be(0);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f);
        events.Should().BeEmpty();
    }

    [Fact]
    public void InvalidSamples_KeepTheLastValidValue_UntilTheBackendReportsTheFailure()
    {
        // docs/backends.md, "Invalid samples and failing devices" (#114): the host never guesses that a device failed.
        // Only invalid samples after a valid one keep that value, however many come; a report of the failure ends it.
        using var s = new Setup();
        var ends = new List<InputEndReason?>();
        s.User.On(s.Press, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add(e.EndReason));
        s.Backend.Write(0.8f);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0.8f);
        for (int i = 0; i < 600; i++)
        {
            s.Backend.Write(i % 2 == 0 ? float.NaN : float.PositiveInfinity);
            s.Host.Tick(Rig.Dt);
        }
        s.Value.Should().Be(0.8f, "no count of bad samples and no timeout: the last valid value stays");
        ends.Should().BeEmpty();
        s.Backend.Unplug();
        s.Host.Tick(Rig.Dt);
        ends.Should().Equal(InputEndReason.DeviceDisconnected);
        s.Value.Should().Be(0f);
    }

    [Fact]
    public void PendingPosts_CountsWhatWaits_AndNothingIsDroppedWhileAttached()
    {
        using var s = new Setup();
        int ran = 0;
        var worker = new System.Threading.Thread(() =>
        {
            for (int i = 0; i < 10_000; i++) s.Backend.Later(() => ran++);
        });
        worker.Start();
        worker.Join();
        s.Backend.Waiting.Should().Be(10_000);
        s.Host.Tick(Rig.Dt);   // warns once: more than 4,096 waited for one poll
        ran.Should().Be(10_000);
        s.Backend.Waiting.Should().Be(0);
    }

    [Fact]
    public void Timestamps_PlaceChanges_ButNeverReorderThem_AndAReplayGivesTheSameEvents()
    {
        // A release whose timestamp is earlier than the press written before it: still taken after the press, at the
        // press's moment (no time held), and the action ends released.
        var first = RunOutOfOrder(null, out var recording);
        first.Should().Equal("Started 0", "Canceled 0");   // held no time: never triggered (the value is read once it ended)
        RunOutOfOrder(recording, out _).Should().Equal(first);
    }

    private static List<string> RunOutOfOrder(InputRecording replay, out InputRecording recorded)
    {
        using var s = new Setup(new HoldTrigger { HoldSeconds = 0.1f });
        var runtime = s.User.State.Runtime;
        ulong now = 1_000_000;
        runtime.Clock = () => now;
        runtime.UseEventTimes = true;
        var log = new List<string>();
        s.User.On(s.Press, ActionEvents.All & ~ActionEvents.Ongoing, e => log.Add($"{e.Event} {e.Value.AsFloat()}"));
        s.Host.Tick(Rig.Dt);
        if (replay != null) s.User.Recording.StartReplay(replay);
        else s.User.Recording.Start();

        ulong start = now;
        now += 500_000;
        s.Backend.OnPoll = b =>
        {
            b.OnPoll = null;
            b.Write(1f, start + 400_000);
            b.Write(0f, start + 100_000);
        };
        s.Host.Tick(0.5);
        now += 500_000;
        s.Host.Tick(0.5);
        s.Value.Should().Be(0f, "the release, written last, is taken last");
        recorded = replay == null ? s.User.Recording.Stop() : null;
        return log;
    }

    [Fact]
    public void Features_AreNoneUntilDeclared_AndAreReportedOnTheDevice()
    {
        using var s = new Setup();
        var device = s.Backend.Device;
        device.CanVibrate.Should().BeFalse();
        device.HardwareFeatures.Should().Be(ControllerFeatures.None);

        s.Backend.Declare(ControllerFeatures.Rumble | ControllerFeatures.Light);
        device.HardwareFeatures.Should().Be(ControllerFeatures.Rumble | ControllerFeatures.Light);
        device.CanVibrate.Should().BeTrue();
        device.HasLight.Should().BeTrue();
        device.HasMotionSensors.Should().BeFalse();

        s.Backend.Unplug();
        s.Backend.Declare(ControllerFeatures.MotionSensors);   // a removed device is not the backend's to describe
        device.HasMotionSensors.Should().BeFalse();
    }

    [Fact]
    public void Features_DeclaredWhenAdded_AreSeenByConnectionHandlers()
    {
        using var s = new Setup();
        s.Host.RemoveBackend(s.Backend);
        s.Backend.FeaturesAtConnect = ControllerFeatures.Rumble | ControllerFeatures.MotionSensors;
        var seen = new List<(bool Connected, bool CanVibrate, bool Motion)>();
        s.Host.DeviceConnectionChanged += (device, connected) => seen.Add((connected, device.CanVibrate, device.HasMotionSensors));
        s.Host.AddBackend(s.Backend);
        seen.Should().Equal((true, true, true));
    }

    [Fact]
    public void AFailingPoll_IsReported_AndTheBackendIsPolledAgain()
    {
        using var s = new Setup();
        var other = new Pedal();
        s.Host.AddBackend(other);
        try
        {
            s.Backend.FailPoll = true;
            s.Host.Tick(Rig.Dt);
            s.Host.Tick(Rig.Dt);
            s.Backend.Calls.Count(c => c == "poll").Should().Be(2);
            other.Calls.Count(c => c == "poll").Should().Be(2, "one backend failing does not stop the others");
        }
        finally { s.Host.RemoveBackend(other); }
    }

    [Fact]
    public void Removing_DisconnectsItsDevices_AndAddingAgain_ReconnectsThemUnderTheSameIdAndUser()
    {
        using var s = new Setup();
        var device = s.Backend.Device;
        string id = device.Id;
        var events = new List<(string, bool)>();
        s.Host.DeviceConnectionChanged += (d, connected) => events.Add((d.Id, connected));
        s.Backend.OnPoll = b => b.Write(0.5f);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.5f, 1e-6f);

        s.Host.RemoveBackend(s.Backend);
        device.IsDeviceConnected.Should().BeFalse();
        device.Backend.Should().BeNull();
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f, "a removed backend's controls are released");

        s.Host.AddBackend(s.Backend);
        s.Backend.Device.Should().BeSameAs(device, "the hardware's guid keeps its record");
        device.Id.Should().Be(id);
        device.IsDeviceConnected.Should().BeTrue();
        device.ConnectionCount.Should().Be(2);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.5f, 1e-6f, "the same user reads it again");
        events.Should().Equal((id, false), (id, true));
    }
}
