using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// The backend contract of docs/backends.md, where <see cref="BackendContractTests"/> leaves it open: the queue as it
/// drains per tick (a post made during a poll, a host ticked from a poll), backends and devices attached and detached
/// in the middle of a tick (by another backend's poll, by its own, by a handler), users created and closed from a poll,
/// events a poll feeds, requests for things that were never attached, and an event offered at both GUI stages.
/// </summary>
[Collection("Godot")]
public sealed class BackendQueueAuditTests
{
    private sealed class Probe : InputBackend
    {
        private readonly string _type;
        public Probe(string type = "probe") => _type = type;
        public override string Name => "probe " + _type;
        public readonly List<string> Calls = new();
        public Action<Probe> OnPoll;
        public Func<InputEvent, bool> OnEvent;
        public bool AddOnAttach = true;
        public InputDeviceInfo Device;

        public override void Attached()
        {
            Calls.Add("attached");
            if (AddOnAttach) Device = AddDevice(_type, 0, "Probe " + _type, _type + "-guid");
        }

        public override void Detached() => Calls.Add("detached");

        public override void Poll(double delta)
        {
            Calls.Add("poll");
            OnPoll?.Invoke(this);
        }

        public override bool HandleEvent(InputEvent @event)
        {
            Calls.Add("event");
            return OnEvent?.Invoke(@event) ?? false;
        }

        public void Write(float value) => SetControl(_type, 0, "press", value);
        public void WriteAt(int index, float value) => SetControl(_type, index, "press", value);
        public InputDeviceInfo Plug(int index = 0) => AddDevice(_type, index, "Probe " + _type, _type + "-guid-" + index);
        public InputDeviceInfo PlugAgain() => AddDevice(_type, 0, "Probe " + _type, _type + "-guid");
        public void Unplug(int index = 0) => RemoveDevice(_type, index);
        public bool Later(Action write) => Post(write);
        public int Waiting => PendingPosts;
        public BackendAttachment Current => Attachment;
        public int Polls => Calls.Count(c => c == "poll");
    }

    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly EnhancedInputAction Press = Make.Action("backend_audit_press", ActionValueKind.Axis1D);
        public readonly EnhancedInputAction Key = Make.Action("backend_audit_key");
        public readonly InputUser User;
        public readonly List<string> Seen = new();

        // windowed: the host is in the tree and the user's route also takes the main window's keyboard.
        public Setup(string type = "probe", bool windowed = false)
        {
            if (windowed)
            {
                var root = ((SceneTree)Engine.GetMainLoop()).Root;
                Host.ReleaseStuckInput = false;   // the fed keys are not down in Godot's own Input
                root.AddChild(Host);
                User = Host.CreateUser(InputRoute.ForWindow(root).WithDevices(DeviceFilter.AnyBackendDevice));
            }
            else User = Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            User.PushContext(Make.Context("backend_audit",
                Make.Bind(Press, InputSource.ForDeviceControl(type, "press")),
                Make.Bind(Key, Godot.Key.K)));
            User.On(Press, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => Seen.Add(e.EndReason is { } r ? $"{e.Event} {r}" : e.Event.ToString()));
        }

        public float Value => User.Read(Press).AsFloat();

        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(Host))
            {
                foreach (var backend in Host.Backends.ToArray()) Host.RemoveBackend(backend);
                Host.GetParent()?.RemoveChild(Host);
                Host.Free();
            }
        }
    }

    // ------------------------------------------------------------------
    //  The queue, tick by tick
    // ------------------------------------------------------------------

    [Fact]
    public void APostMadeDuringPoll_RunsAtTheNextTick_BeforeThatTicksPoll()
    {
        using var s = new Setup();
        var probe = new Probe();
        s.Host.AddBackend(probe);
        var order = new List<string>();
        probe.OnPoll = p =>
        {
            order.Add("poll " + p.Polls);
            if (p.Polls == 1) p.Later(() => { order.Add("posted"); p.Write(1f); });
        };
        s.Host.Tick(Rig.Dt);
        order.Should().Equal("poll 1");
        probe.Waiting.Should().Be(1, "a post from Poll waits for the next poll");
        s.Value.Should().Be(0f);
        s.Host.Tick(Rig.Dt);
        order.Should().Equal("poll 1", "posted", "poll 2");
        s.Value.Should().Be(1f, "it ran before the users of that tick");
    }

    [Fact]
    public void TickingTheHostFromPoll_PollsNoBackendAgain_AndTheUsersStillTickOncePerCall()
    {
        using var s = new Setup();
        var probe = new Probe();
        s.Host.AddBackend(probe);
        bool nested = false;
        probe.OnPoll = p =>
        {
            if (nested) return;
            nested = true;
            p.Write(1f);
            s.Host.Tick(Rig.Dt);   // a backend that ticks its host (a test harness, a blocking reader)
        };
        s.Host.Tick(Rig.Dt);
        probe.Polls.Should().Be(1, "the nested tick does not poll again");
        s.User.Diagnostics.TickCount.Should().Be(2ul, "the nested tick and the outer one each ticked the users");
        s.Value.Should().Be(1f);
    }

    // ------------------------------------------------------------------
    //  Backends attached and detached during a tick
    // ------------------------------------------------------------------

    [Fact]
    public void ABackendAddedDuringAnotherPoll_IsPolledFromTheNextTick_AndItsDeviceIsLiveAtOnce()
    {
        using var s = new Setup("late");
        var first = new Probe("first");
        var late = new Probe("late");
        s.Host.AddBackend(first);
        first.OnPoll = p =>
        {
            if (p.Polls != 1) return;
            s.Host.AddBackend(late);
            late.Write(1f);   // its Attached added the device: writable in the same tick
        };
        s.Host.Tick(Rig.Dt);
        late.Calls.Should().Equal("attached");
        s.Value.Should().Be(1f, "the device it attached is the users' before they tick");
        s.Host.Tick(Rig.Dt);
        late.Calls.Should().Equal("attached", "poll");
    }

    [Fact]
    public void ABackendRemovedByAnotherDuringPoll_IsNotPolledThatTick_AndItsPostsAreDropped()
    {
        using var s = new Setup("second");
        var first = new Probe("first");
        var second = new Probe("second");
        s.Host.AddBackend(first);
        s.Host.AddBackend(second);
        s.Host.Tick(Rig.Dt);
        bool ran = false;
        second.Later(() => ran = true);
        first.OnPoll = _ => s.Host.RemoveBackend(second);
        s.Host.Tick(Rig.Dt);
        second.Calls.Should().Equal("attached", "poll", "detached");
        ran.Should().BeFalse("what it posted is dropped with it");
        second.Device.IsDeviceConnected.Should().BeFalse();
        s.Host.Backends.Should().Equal(first);
    }

    [Fact]
    public void ABackendRemovingItselfInPoll_IsDetachedOnce_AndTheOthersAreStillPolled()
    {
        using var s = new Setup("first");
        var first = new Probe("first");
        var second = new Probe("second");
        s.Host.AddBackend(first);
        s.Host.AddBackend(second);
        first.OnPoll = p =>
        {
            p.Write(1f);
            s.Host.RemoveBackend(p);
            p.Write(0.5f);   // after its removal: ignored
        };
        s.Host.Tick(Rig.Dt);
        first.Calls.Should().Equal("attached", "poll", "detached");
        first.System.Should().BeNull();
        second.Polls.Should().Be(1);
        s.Value.Should().Be(0f, "its device disconnected in that poll, so the press it wrote first ended with it");
        s.Seen.Should().Equal("Started", "Canceled DeviceDisconnected");
    }

    // ------------------------------------------------------------------
    //  Devices attached and detached during a tick
    // ------------------------------------------------------------------

    [Fact]
    public void ADeviceAddedAndWrittenInOnePoll_IsReadThatTick_AndRemovedInALaterPoll_EndsWithItsReason()
    {
        using var s = new Setup();
        var probe = new Probe { AddOnAttach = false };
        s.Host.AddBackend(probe);
        s.Host.Tick(Rig.Dt);
        probe.OnPoll = p =>
        {
            p.Plug();
            p.Write(0.75f);
        };
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.75f, 1e-6f);
        probe.OnPoll = p => p.Unplug();
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f);
        s.Seen.Should().Equal("Started", "Canceled DeviceDisconnected");
    }

    [Fact]
    public void AUserCreatedFromPoll_GetsTheWritesThatFollowInThatPoll_AndOneClosedFromPollGetsNone()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var press = Make.Action("backend_audit_join", ActionValueKind.Axis1D);
            var context = Make.Context("backend_audit_join", Make.Bind(press, InputSource.ForDeviceControl("probe", "press")));
            var probe = new Probe();
            host.AddBackend(probe);
            InputUser joined = null;
            var leaving = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            leaving.PushContext(context);
            probe.OnPoll = p =>
            {
                leaving.Close();
                joined = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
                joined.PushContext(context);
                p.Write(1f);
            };
            host.Tick(Rig.Dt);
            joined.Should().NotBeNull();
            joined.Read(press).AsFloat().Should().Be(1f, "a user created before the write receives it in the same tick");
            leaving.IsOpen.Should().BeFalse();
            host.Users.Should().Equal(joined);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnEventFedFromPoll_ReachesTheUsersInThatTick_AndIsOfferedToTheBackendsOnce()
    {
        using var s = new Setup(windowed: true);
        var probe = new Probe();
        s.Host.AddBackend(probe);
        probe.OnPoll = p =>
        {
            if (p.Polls == 2) s.Host.FeedEvent(Rig.KeyEvent(Key.K, true));
        };
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);
        s.User.IsTriggered(s.Key).Should().BeTrue("fed before the users ticked");
        probe.Calls.Should().Equal("attached", "poll", "poll", "event");
    }

    // ------------------------------------------------------------------
    //  What was never attached, and what is attached twice
    // ------------------------------------------------------------------

    [Fact]
    public void RemovingABackendNeverAdded_OrOfAnotherHost_DoesNothing()
    {
        using var s = new Setup();
        var stranger = new Probe();
        s.Host.RemoveBackend(stranger);
        s.Host.RemoveBackend(null);
        stranger.Calls.Should().BeEmpty("never attached: no Detached either");

        var other = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var theirs = new Probe();
            other.AddBackend(theirs);
            s.Host.RemoveBackend(theirs);
            theirs.System.Should().BeSameAs(other, "another host's backend stays attached there");
            theirs.Current.IsActive.Should().BeTrue();
            theirs.Device.IsDeviceConnected.Should().BeTrue();
            theirs.Calls.Should().Equal("attached");
            other.RemoveBackend(theirs);
        }
        finally { other.Free(); }
    }

    [Fact]
    public void WritesAndRemovalsForADeviceNeverAdded_AreIgnored_AndRaiseNothing()
    {
        using var s = new Setup();
        var probe = new Probe();
        s.Host.AddBackend(probe);
        int unclaimed = 0, connections = 0;
        s.Host.UnclaimedDeviceUsed += (_, _) => unclaimed++;
        s.Host.DeviceConnectionChanged += (_, _) => connections++;
        probe.OnPoll = p =>
        {
            p.WriteAt(7, 1f);   // index 7 was never added
            p.Unplug(7);
        };
        s.Host.Tick(Rig.Dt);
        unclaimed.Should().Be(0);
        connections.Should().Be(0);
        s.Value.Should().Be(0f);
        s.Host.GetCustomDevice("probe", 7).Should().BeNull();
        probe.Device.IsDeviceConnected.Should().BeTrue("removing another index leaves this one");
    }

    [Fact]
    public void AddingAConnectedDeviceAgain_KeepsTheRecordAndItsConnectionCount_AndItsUserKeepsReading()
    {
        using var s = new Setup();
        var probe = new Probe();
        s.Host.AddBackend(probe);
        var device = probe.Device;
        probe.OnPoll = p => p.Write(0.5f);
        s.Host.Tick(Rig.Dt);
        probe.PlugAgain().Should().BeSameAs(device);
        device.ConnectionCount.Should().Be(1, "it never disconnected");
        device.IsDeviceConnected.Should().BeTrue();
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.5f, 1e-6f, "the same user still owns and reads it");
        s.Seen.Should().Equal("Started");
    }

    [Fact]
    public void ADeviceUnpluggedAndPluggedInOnePoll_EndsTheHeldInput_AndReadsAgainAfterwards()
    {
        using var s = new Setup();
        var probe = new Probe();
        s.Host.AddBackend(probe);
        probe.OnPoll = p => p.Write(1f);
        s.Host.Tick(Rig.Dt);
        probe.OnPoll = p =>
        {
            p.Unplug();
            p.PlugAgain();
            p.Write(1f);
        };
        s.Host.Tick(Rig.Dt);
        probe.Device.ConnectionCount.Should().Be(2);
        s.Seen.Should().StartWith(new[] { "Started", "Canceled DeviceDisconnected" }, "the old press ended with the disconnection");
        s.Value.Should().Be(1f, "the press written after the reconnection counts");
    }

    // ------------------------------------------------------------------
    //  Events offered to backends
    // ------------------------------------------------------------------

    [Fact]
    public void AnEvent_IsOfferedOnceAcrossTheGuiStages_AndOneTheBackendTakesDirectly_ReachesNoUser()
    {
        using var s = new Setup(windowed: true);
        var probe = new Probe();
        s.Host.AddBackend(probe);
        s.Host.Tick(Rig.Dt);
        var press = Rig.KeyEvent(Key.K, true);
        s.Host._Input(press);           // early (RespectGui)
        s.Host._UnhandledInput(press);  // the GUI declined it: offered again, unhandled
        probe.Calls.Count(c => c == "event").Should().Be(1, "HandleEvent runs once per event, not once per stage");
        s.Host.Tick(Rig.Dt);
        s.User.IsTriggered(s.Key).Should().BeTrue("not taken: the users read it");
        s.Host._Input(Rig.KeyEvent(Key.K, false));
        s.Host.Tick(Rig.Dt);

        // Taken (ReadEverything feeds each event once, directly): the users never see it. The two-stage RespectGui
        // case is SurfacesSuspectedBugTests.AnEventABackendTakes_UnderRespectGui_ReachesNoUser.
        probe.OnEvent = e => e is InputEventKey { PhysicalKeycode: Key.K };
        s.Host.GuiPolicy = GuiPolicy.ReadEverything;
        s.Host._Input(Rig.KeyEvent(Key.K, true));
        s.Host.Tick(Rig.Dt);
        s.User.IsInputDown(s.Key).Should().BeFalse("the backend took it");
    }
}
