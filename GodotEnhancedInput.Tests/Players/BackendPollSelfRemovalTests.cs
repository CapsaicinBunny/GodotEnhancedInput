using System.Runtime.CompilerServices;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// The fault bookkeeping of <c>Poll</c> when a backend removes itself during the call (docs/backends.md: "A backend
/// may remove itself from Poll"), found while working on #162 and fixed with it (owner, 2026-12-19). A failure belongs
/// to the attachment the call was made in: when that attachment ended during the call, the failure is logged and kept
/// for none, so the host neither keeps the removed backend alive nor lets the old call change a later attachment's
/// failure run. The failure-run contract itself (logged once per run, recoveries logged) is unchanged.
/// </summary>
[Collection("Godot")]
public sealed class BackendPollSelfRemovalTests
{
    private sealed class Poller : InputBackend
    {
        private readonly string _name;
        public Poller(string name) => _name = name;
        public override string Name => _name;
        public int Polls, Events;
        public InputDeviceInfo Device;
        public System.Action OnPoll;

        public override void Attached() => Device = AddDevice("poll_" + _name, 0, "Poller " + _name, "poller-" + _name);

        public override void Poll(double delta)
        {
            Polls++;
            OnPoll?.Invoke();
        }

        public override bool HandleEvent(InputEvent @event)
        {
            Events++;
            return false;
        }
    }

    private static EnhancedInput NewHost() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    [Fact]
    public void ABackendRemovingItselfFromPoll_AndReturning_IsRemoved_AndNothingIsKept()
    {
        var host = NewHost();
        try
        {
            var a = new Poller("a");
            var b = new Poller("b");
            host.AddBackend(a);
            host.AddBackend(b);
            a.OnPoll = () => host.RemoveBackend(a);
            host.Tick(Rig.Dt);
            a.Host.Should().BeNull();
            a.Device.IsDeviceConnected.Should().BeFalse();
            b.Polls.Should().Be(1, "the other backend is polled in the same tick");
            host.BackendFaults.Logged.Should().Be(0);
            host.BackendFaults.Kept.Should().Be(0);
            host.Tick(Rig.Dt);
            a.Polls.Should().Be(1, "a removed backend is not polled again");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ABackendRemovingItselfFromPoll_ThenThrowing_IsLogged_AndNoRecordIsKept()
    {
        var host = NewHost();
        try
        {
            var a = new Poller("a");
            var b = new Poller("b");
            host.AddBackend(a);
            host.AddBackend(b);
            a.OnPoll = () =>
            {
                host.RemoveBackend(a);
                throw new System.InvalidOperationException("closed, then failed");
            };
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(1, "the failure is logged");
            host.BackendFaults.Kept.Should().Be(0, "the failure was the ended attachment's: no record is kept");
            b.Polls.Should().Be(1);
            a.Host.Should().BeNull();
        }
        finally { host.Free(); }
    }

    // Fault bookkeeping keeps no reference to a backend that removed itself and threw.
    [Fact]
    public void ABackendRemovingItselfFromPoll_ThenThrowing_IsNotKeptAliveByTheHost()
    {
        var host = NewHost();
        try
        {
            var weak = AddAQuitter(host);
            host.Tick(Rig.Dt);
            host.Backends.Should().BeEmpty();
            for (int i = 0; i < 3; i++)
            {
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
            }
            weak.IsAlive.Should().BeFalse("nothing in the host holds the removed backend");
        }
        finally { host.Free(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static System.WeakReference AddAQuitter(EnhancedInput host)
    {
        var quitter = new Poller("quitter");
        quitter.OnPoll = () =>
        {
            host.RemoveBackend(quitter);
            throw new System.InvalidOperationException("closed, then failed");
        };
        host.AddBackend(quitter);
        return new System.WeakReference(quitter);
    }

    // Removed and added again in the same Poll call, then throwing: the failure is the old attachment's. The new
    // attachment starts clean: its own first failure is logged, and its recovery too, by the failure-run contract.
    [Fact]
    public void ABackendRemovingAndAddingItselfAgainInPoll_ThenThrowing_LeavesTheNewAttachmentClean()
    {
        var host = NewHost();
        try
        {
            var a = new Poller("a");
            host.AddBackend(a);
            int calls = 0;
            bool fail = false;
            a.OnPoll = () =>
            {
                if (++calls == 1)
                {
                    host.RemoveBackend(a);
                    host.AddBackend(a);
                    throw new System.InvalidOperationException("reopened, then failed");
                }
                if (fail) throw new System.InvalidOperationException("the new attachment fails");
            };
            host.Tick(Rig.Dt);
            a.Host.Should().Be(host);
            host.BackendFaults.Logged.Should().Be(1);
            host.BackendFaults.Kept.Should().Be(0, "the old call's failure is kept by neither attachment");

            host.Tick(Rig.Dt);
            host.BackendFaults.Recoveries.Should().Be(0, "the new attachment had not failed: its success is no recovery");

            fail = true;
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(2, "the new attachment's first failure is logged");
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(2, "and not again while the run goes on");
            fail = false;
            host.Tick(Rig.Dt);
            host.BackendFaults.Recoveries.Should().Be(1, "its recovery is logged");
        }
        finally { host.Free(); }
    }

    // Removed and failing, then added again from outside: the new attachment's failure is a new run and is logged.
    [Fact]
    public void AReattachedBackend_ItsIndependentFailureIsLogged()
    {
        var host = NewHost();
        try
        {
            var a = new Poller("a");
            host.AddBackend(a);
            bool quit = true;
            a.OnPoll = () =>
            {
                if (quit)
                {
                    quit = false;
                    host.RemoveBackend(a);
                }
                throw new System.InvalidOperationException("fails");
            };
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(1);

            host.AddBackend(a);
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(2, "the new attachment's failure starts a run of its own");
            host.BackendFaults.Kept.Should().Be(1, "the new attachment's run is kept");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RepeatedRemovalAndFailureFromPoll_LeavesNoRecords()
    {
        var host = NewHost();
        try
        {
            for (int i = 0; i < 50; i++) AddAQuitter(host);
            host.Tick(Rig.Dt);
            for (int i = 0; i < 50; i++)
            {
                AddAQuitter(host);
                host.Tick(Rig.Dt);
            }
            host.Backends.Should().BeEmpty();
            host.BackendFaults.Logged.Should().Be(100, "every failure is logged");
            host.BackendFaults.Kept.Should().Be(0, "none is kept");
        }
        finally { host.Free(); }
    }

    // Another backend's removal and failure in Poll changes nothing for the others: polled every tick, offered every
    // event, their devices connected, their users' input intact.
    [Fact]
    public void OtherBackends_KeepPollingAndGettingEvents()
    {
        var host = NewHost();
        try
        {
            var b = new Poller("b");
            var c = new Poller("c");
            host.AddBackend(b);
            AddAQuitter(host);
            host.AddBackend(c);
            for (int i = 0; i < 3; i++)
            {
                host.Tick(Rig.Dt);
                host.FeedEvent(Rig.KeyEvent(Key.K, i % 2 == 0));
            }
            b.Polls.Should().Be(3);
            c.Polls.Should().Be(3);
            b.Events.Should().Be(3);
            c.Events.Should().Be(3);
            b.Device.IsDeviceConnected.Should().BeTrue();
            c.Device.IsDeviceConnected.Should().BeTrue();
            host.Backends.Should().Equal(b, c);
        }
        finally { host.Free(); }
    }

    // The failure-run contract for a backend that stays attached: logged when a run starts, silent while it goes on,
    // "works again" when it ends, "failed again" once when the same failure comes back, then quiet.
    [Fact]
    public void ForABackendThatStaysAttached_SuppressionAndRecoveryAreUnchanged()
    {
        var host = NewHost();
        try
        {
            var a = new Poller("a");
            host.AddBackend(a);
            bool fail = true;
            a.OnPoll = () =>
            {
                if (fail) throw new System.InvalidOperationException("fails");
            };
            for (int i = 0; i < 5; i++) host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(1);
            host.BackendFaults.Kept.Should().Be(1);
            fail = false;
            host.Tick(Rig.Dt);
            host.BackendFaults.Recoveries.Should().Be(1);
            fail = true;
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(2, "the same failure coming back is logged once more");
            fail = false;
            host.Tick(Rig.Dt);
            fail = true;
            host.Tick(Rig.Dt);
            host.BackendFaults.Logged.Should().Be(2, "and then no longer");
            host.BackendFaults.Recoveries.Should().Be(1, "nor its recoveries");
            a.Polls.Should().Be(9);
        }
        finally { host.Free(); }
    }
}
