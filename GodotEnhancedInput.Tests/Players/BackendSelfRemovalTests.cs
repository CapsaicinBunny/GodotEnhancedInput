using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// A backend that adds or removes backends (itself) from <c>HandleEvent</c>, as one may from <c>Poll</c>
/// (docs/backends.md, Lifecycle; #162, Step 8 owner decision 6). The first test is the reproduction recovered from the
/// PR 99 audit (SurfacesSuspectedBugTests.ABackendRemovingItselfFromHandleEvent_DoesNotThrow at 12e15df2); the others
/// pin what the issue says the correction keeps: the removal order, no event through a detached backend, the current
/// event, the other backends, and the devices disconnected.
/// </summary>
[Collection("Godot")]
public sealed class BackendSelfRemovalTests
{
    private sealed class Reader : InputBackend
    {
        private readonly string _name;
        public Reader(string name = "self remover") => _name = name;
        public override string Name => _name;
        public BackendAttachment AtAttach;
        public bool TokenCanceledInDetached, HostSetInDetached;
        public int Detaches, Seen;
        public InputDeviceInfo Device;
        public System.Func<InputEvent, bool> OnEvent;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("self_remover_" + _name.Replace(' ', '_'), 0, "Self Remover", "self-remover-" + _name.Replace(' ', '-'));
        }

        public override void Detached()
        {
            Detaches++;
            TokenCanceledInDetached = AtAttach.Token.IsCancellationRequested;
            HostSetInDetached = Host != null;
        }

        public override bool HandleEvent(InputEvent @event)
        {
            Seen++;
            return OnEvent?.Invoke(@event) ?? false;
        }
    }

    private static Window Root => ((SceneTree)Engine.GetMainLoop()).Root;

    // A host in the tree with one user reading K from the main window.
    private static (EnhancedInput Host, InputUser User, EnhancedInputAction Key) HostWithAUser()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, ReleaseStuckInput = false };
        Root.AddChild(host);
        var key = Make.Action("self_remover_key");
        var user = host.CreateUser(InputRoute.ForWindow(Root));
        user.PushContext(Make.Context("self_remover", Make.Bind(key, Key.K)));
        host.Tick(Rig.Dt);
        return (host, user, key);
    }

    private static void Free(EnhancedInput host)
    {
        if (host.IsInsideTree()) Root.RemoveChild(host);
        host.Free();
    }

    [Fact]
    public void ABackendRemovingItselfFromHandleEvent_DoesNotThrow()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            backend.OnEvent = _ =>
            {
                host.RemoveBackend(backend);
                return false;
            };
            var feed = () => host.FeedEvent(Rig.KeyEvent(Key.K, true));
            feed.Should().NotThrow();
            backend.Detaches.Should().Be(1);
        }
        finally { host.Free(); }
    }

    // The removal is RemoveBackend's own, in its order: devices disconnected, the attachment ended before Detached,
    // Host cleared after it. The event the backend did not take goes on to the users.
    [Fact]
    public void ABackendRemovingItself_IsRemovedInTheUsualOrder_AndTheUsersStillGetTheEvent()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            var device = backend.Device;
            backend.OnEvent = _ =>
            {
                host.RemoveBackend(backend);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);

            host.Backends.Should().BeEmpty();
            backend.Host.Should().BeNull();
            backend.Detaches.Should().Be(1);
            backend.TokenCanceledInDetached.Should().BeTrue("the attachment ends before Detached");
            backend.HostSetInDetached.Should().BeTrue("Host is cleared after Detached");
            device.IsDeviceConnected.Should().BeFalse();
            device.Backend.Should().BeNull();
            user.IsInputDown(key).Should().BeTrue("the backend did not take the event");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            backend.Seen.Should().Be(1, "a removed backend gets no more events");
        }
        finally { Free(host); }
    }

    [Fact]
    public void WhenTheFirstOfTwoBackendsRemovesItself_TheSecondAndTheUsersStillGetTheEvent()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var first = new Reader("first");
            var second = new Reader("second");
            host.AddBackend(first);
            host.AddBackend(second);
            first.OnEvent = _ =>
            {
                host.RemoveBackend(first);
                return false;
            };
            var feed = () => host.FeedEvent(Rig.KeyEvent(Key.K, true));
            feed.Should().NotThrow();
            host.Tick(Rig.Dt);

            second.Seen.Should().Be(1, "the other backend still gets the event");
            second.Device.IsDeviceConnected.Should().BeTrue("only the removed backend's devices disconnect");
            host.Backends.Should().Equal(second);
            user.IsInputDown(key).Should().BeTrue();
        }
        finally { Free(host); }
    }

    // A backend that removes another one: the removed one is detached and is not offered the event.
    [Fact]
    public void ABackendRemovedByAnEarlierOne_IsNotOfferedTheEvent()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var first = new Reader("first");
            var second = new Reader("second");
            host.AddBackend(first);
            host.AddBackend(second);
            first.OnEvent = _ =>
            {
                host.RemoveBackend(second);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);

            second.Seen.Should().Be(0, "no event goes through a detached backend");
            second.Detaches.Should().Be(1);
            host.Backends.Should().Equal(first);
            user.IsInputDown(key).Should().BeTrue();
        }
        finally { Free(host); }
    }

    // What the backend answers for the event it was handling counts, as before: an event it took is not the users'.
    [Fact]
    public void ABackendRemovingItself_AndTakingTheEvent_StillTakesIt()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var first = new Reader("first");
            var second = new Reader("second");
            host.AddBackend(first);
            host.AddBackend(second);
            first.OnEvent = _ =>
            {
                host.RemoveBackend(first);
                return true;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);

            first.Detaches.Should().Be(1);
            second.Seen.Should().Be(0, "a taken event goes to no later backend");
            user.IsInputDown(key).Should().BeFalse("the backend took the event");
        }
        finally { Free(host); }
    }

    // One that throws after it removed itself is logged as a failure of HandleEvent, the event was not taken, and the
    // host keeps nothing of it: RemoveBackend forgot its failures, and the failure does not bring it back.
    [Fact]
    public void ABackendThrowingAfterItRemovedItself_IsLogged_NotKept_AndTheEventGoesOn()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var first = new Reader("first");
            var second = new Reader("second");
            host.AddBackend(first);
            host.AddBackend(second);
            first.OnEvent = _ =>
            {
                host.RemoveBackend(first);
                throw new System.InvalidOperationException("port closed");
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);

            host.BackendFaults.Logged.Should().Be(1);
            host.BackendFaults.Kept.Should().Be(0, "a removed backend's failures are not kept");
            second.Seen.Should().Be(1);
            user.IsInputDown(key).Should().BeTrue("a backend that throws has not taken the event");
        }
        finally { Free(host); }
    }

    // A backend added from HandleEvent is attached at once and gets the events after the current one.
    [Fact]
    public void ABackendAddedFromHandleEvent_GetsTheNextEvent()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var first = new Reader("first");
            var added = new Reader("added");
            host.AddBackend(first);
            first.OnEvent = _ =>
            {
                if (added.Host == null) host.AddBackend(added);
                return false;
            };
            var feed = () => host.FeedEvent(Rig.KeyEvent(Key.K, true));
            feed.Should().NotThrow();
            added.Host.Should().Be(host);
            added.Seen.Should().Be(0, "it was added while the event was being offered");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            added.Seen.Should().Be(1);
            first.Seen.Should().Be(2);
        }
        finally { host.Free(); }
    }

    // A backend that removes itself and is added again from the same HandleEvent is attached anew (a new attachment)
    // and is offered the next event once, as any attached backend.
    [Fact]
    public void ABackendRemovedAndAddedAgainFromHandleEvent_IsAttachedAnew()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            var firstAttachment = backend.AtAttach;
            bool once = false;
            backend.OnEvent = _ =>
            {
                if (once) return false;
                once = true;
                host.RemoveBackend(backend);
                host.AddBackend(backend);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            backend.Detaches.Should().Be(1);
            backend.Host.Should().Be(host);
            backend.AtAttach.Should().NotBeSameAs(firstAttachment);
            firstAttachment.IsActive.Should().BeFalse();
            backend.Seen.Should().Be(1, "the event was offered to it once");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            backend.Seen.Should().Be(2);
        }
        finally { host.Free(); }
    }
}
