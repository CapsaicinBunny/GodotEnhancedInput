using System.Collections.Generic;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// Which attachments a tick polls (owner, 2026-12-20, found while working on #162): the tick's polling snapshot holds
/// the attachments current when the tick began. An attachment that ends during the tick is not polled again, and one
/// that begins during it, a new backend or the same one removed and added again, is first polled, and its posts first
/// run, on the next tick. The same rule as for events (BackendSelfRemovalTests): an attachment starts with the next.
/// </summary>
[Collection("Godot")]
public sealed class BackendPollAttachmentTests
{
    private sealed class Poller : InputBackend
    {
        private readonly string _name;
        private readonly List<string> _log;
        public Poller(string name, List<string> log) { _name = name; _log = log; }
        public override string Name => _name;
        public BackendAttachment AtAttach;
        public readonly List<double> Deltas = new();
        public System.Action OnPoll;
        public bool Fail;
        public InputDeviceInfo Device;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("poll_attach_" + _name, 0, "Poller " + _name, "poll-attach-" + _name);
        }

        public override void Poll(double delta)
        {
            Deltas.Add(delta);
            _log.Add(_name);
            OnPoll?.Invoke();
            if (Fail) throw new System.InvalidOperationException($"{_name} fails");
        }

        public bool Later(System.Action write) => Post(write);
    }

    private const double First = 0.1, Second = 0.25;

    // 1. A removes B before B's turn: B is not polled, what B posted never runs, the backends after it go on.
    [Fact]
    public void ABackendRemovedBeforeItsTurn_IsNotPolled_AndItsPostsNeverRun()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log);
            var d = new Poller("d", log);
            host.AddBackend(a);
            host.AddBackend(b);
            host.AddBackend(d);
            int ran = 0;
            b.Later(() => ran++);
            a.OnPoll = () => host.RemoveBackend(b);
            host.Tick(First);
            log.Should().Equal("a", "d");
            ran.Should().Be(0, "b's posts ended with its attachment");
            b.Device.IsDeviceConnected.Should().BeFalse();
            host.Tick(Second);
            log.Should().Equal("a", "d", "a", "d");
        }
        finally { host.Free(); }
    }

    // 2 and 6. A removes B and adds the same B again before B's turn: B's new attachment is first polled next tick,
    // with that tick's delta, and what was posted through it waits until then.
    [Fact]
    public void ABackendRemovedAndAddedAgainBeforeItsTurn_IsFirstPolledNextTick_AndItsNewPostsWaitUntilThen()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log);
            host.AddBackend(a);
            host.AddBackend(b);
            var first = b.AtAttach;
            var ran = new List<string>();
            b.Later(() => ran.Add("old"));
            bool once = true;
            a.OnPoll = () =>
            {
                if (!once) return;
                once = false;
                host.RemoveBackend(b);
                host.AddBackend(b);
                b.AtAttach.Post(() => ran.Add("new")).Should().BeTrue();
            };
            host.Tick(First);
            first.IsActive.Should().BeFalse();
            b.AtAttach.Should().NotBeSameAs(first);
            log.Should().Equal("a");
            ran.Should().BeEmpty("the new attachment's posts wait for its first poll; the old one's are gone");

            host.Tick(Second);
            log.Should().Equal("a", "a", "b");
            ran.Should().Equal("new");
            b.Deltas.Should().Equal(Second);
        }
        finally { host.Free(); }
    }

    // 3. A adds a backend that was never attached: the same rule as a re-attached one.
    [Fact]
    public void ANewBackendAndAReattachedOne_AddedDuringATick_FollowTheSameRule()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log);
            var c = new Poller("c", log);
            host.AddBackend(a);
            host.AddBackend(b);
            bool once = true;
            a.OnPoll = () =>
            {
                if (!once) return;
                once = false;
                host.RemoveBackend(b);
                host.AddBackend(b);
                host.AddBackend(c);
            };
            host.Tick(First);
            log.Should().Equal("a");
            host.Tick(Second);
            log.Should().Equal("a", "a", "b", "c");
            b.Deltas.Should().Equal(Second);
            c.Deltas.Should().Equal(Second);
        }
        finally { host.Free(); }
    }

    // 4. A posted action (run on the main thread just before its backend's Poll) removes, or removes and re-adds,
    // another backend: the same as from Poll itself.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APostedActionRemovingOrReattachingAnotherBackend_FollowsTheSameRule(bool reattach)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log);
            var d = new Poller("d", log);
            host.AddBackend(a);
            host.AddBackend(b);
            host.AddBackend(d);
            a.Later(() =>
            {
                host.RemoveBackend(b);
                if (reattach) host.AddBackend(b);
            });
            host.Tick(First);
            log.Should().Equal("a", "d");
            host.Tick(Second);
            if (reattach)
            {
                log.Should().Equal("a", "d", "a", "d", "b");   // added again: last in the order
                b.Deltas.Should().Equal(Second);
            }
            else log.Should().Equal("a", "d", "a", "d");
        }
        finally { host.Free(); }
    }

    // 4. A backend's own posted action removes and re-adds it: its attachment ends while its posts run. The rest of the
    // old attachment's posts never run, its Poll is not called in this tick, and the new attachment starts next tick.
    [Fact]
    public void APostedActionReattachingItsOwnBackend_EndsThePostsOfTheOldAttachment_AndPollWaitsForTheNextTick()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var d = new Poller("d", log);
            host.AddBackend(a);
            host.AddBackend(d);
            var ran = new List<string>();
            a.Later(() =>
            {
                ran.Add("old 1");
                host.RemoveBackend(a);
                host.AddBackend(a);
                a.AtAttach.Post(() => ran.Add("new")).Should().BeTrue();
            });
            a.Later(() => ran.Add("old 2"));
            host.Tick(First);
            ran.Should().Equal("old 1");
            log.Should().Equal("d");   // the re-attached backend is not polled in the tick its attachment began

            host.Tick(Second);
            ran.Should().Equal("old 1", "new");
            log.Should().Equal("d", "d", "a");   // added again: last in the order
            a.Deltas.Should().Equal(Second);
        }
        finally { host.Free(); }
    }

    // 5. A backend removing and adding itself again in its own Poll: that call was its old attachment's turn; the new
    // attachment is polled from the next tick, once per tick.
    [Fact]
    public void ABackendReattachingItselfInPoll_IsPolledByItsNewAttachmentFromTheNextTick()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var d = new Poller("d", log);
            host.AddBackend(a);
            host.AddBackend(d);
            bool once = true;
            a.OnPoll = () =>
            {
                if (!once) return;
                once = false;
                host.RemoveBackend(a);
                host.AddBackend(a);
            };
            host.Tick(First);
            log.Should().Equal("a", "d");
            host.Tick(Second);
            log.Should().Equal("a", "d", "d", "a");   // added again, it is polled last, as any backend added later
            a.Deltas.Should().Equal(First, Second);
        }
        finally { host.Free(); }
    }

    // 7. A re-attached backend: its old attachment's run of failures does not carry over, its first poll gets the delta
    // of the tick it is polled in, and its own failures follow the failure-run contract.
    [Fact]
    public void AReattachedBackend_GetsTheDeltaOfItsFirstTick_AndItsOwnFaultBookkeeping()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log) { Fail = true };
            host.AddBackend(a);
            host.AddBackend(b);
            host.Tick(First);
            host.Tick(First);
            host.BackendFaults.Logged.Should().Be(1, "a run of failures is logged once");

            bool once = true;
            a.OnPoll = () =>
            {
                if (!once) return;
                once = false;
                host.RemoveBackend(b);
                host.AddBackend(b);
            };
            b.Deltas.Clear();
            host.Tick(First);
            b.Deltas.Should().BeEmpty();
            host.BackendFaults.Kept.Should().Be(0, "removing b forgot its old attachment's failures");

            host.Tick(Second);
            b.Deltas.Should().Equal(Second);
            host.BackendFaults.Logged.Should().Be(2, "the new attachment's first failure starts a run of its own");
            b.Fail = false;
            host.Tick(Second);
            host.BackendFaults.Recoveries.Should().Be(1);
        }
        finally { host.Free(); }
    }

    // 8. Backends that nothing touched are polled every tick, in order, with every tick's delta, while others come and
    // go around them; their posts run just before their own Poll.
    [Fact]
    public void UnaffectedBackends_ArePolledEveryTickInOrder_WithEveryDelta()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new List<string>();
            var a = new Poller("a", log);
            var b = new Poller("b", log);
            var c = new Poller("c", log);
            var d = new Poller("d", log);
            host.AddBackend(d);
            host.AddBackend(a);
            host.AddBackend(b);
            int tick = 0;
            a.OnPoll = () =>
            {
                if (tick == 0) host.RemoveBackend(b);
                if (tick == 1) { host.AddBackend(b); host.AddBackend(c); }
                if (tick == 2) { host.RemoveBackend(c); host.AddBackend(c); }
            };
            var ran = new List<string>();
            for (; tick < 4; tick++)
            {
                int t = tick;
                d.Later(() => ran.Add($"d{t}"));
                host.Tick(tick % 2 == 0 ? First : Second);
            }
            d.Deltas.Should().Equal(First, Second, First, Second);
            ran.Should().Equal("d0", "d1", "d2", "d3");
            log.Should().Equal("d", "a", "d", "a", "d", "a", "b", "d", "a", "b", "c");
            d.Device.IsDeviceConnected.Should().BeTrue();
            host.BackendFaults.Kept.Should().Be(0);
        }
        finally { host.Free(); }
    }
}
