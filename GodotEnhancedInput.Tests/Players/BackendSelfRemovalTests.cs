using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// A backend that adds or removes backends (itself) from <c>HandleEvent</c>, as one may from <c>Poll</c>
/// (docs/backends.md, Lifecycle; #162, Step 8 owner decision 6). The first test is the reproduction recovered from the
/// PR 99 audit (SurfacesSuspectedBugTests.ABackendRemovingItselfFromHandleEvent_DoesNotThrow at 12e15df2); the others
/// pin what the issue says the correction keeps: the removal order, no event through a detached backend, the current
/// event, the other backends, and the devices disconnected. An event goes to the attachments (BackendAttachment) current
/// when it came: a backend added meanwhile, or removed and added again, starts with the next one (owner, 2026-12-19).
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
        public System.Action OnAttached;
        public System.Collections.Generic.List<string> Log;   // "name:key", in the order the events were offered

        public override void Attached()
        {
            AtAttach = Attachment;
            OnAttached?.Invoke();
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
            Log?.Add($"{_name}:{(@event as InputEventKey)?.PhysicalKeycode}");
            return OnEvent?.Invoke(@event) ?? false;
        }

        public bool Later(System.Action write) => Post(write);

        public void Write(float value) => SetControl(Device.DeviceType, 0, "c", value);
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

    // The snapshot is of attachments, not of backend objects: A removes B and adds the same B again before B's turn.
    // The event was offered while B's old attachment was current; the new attachment starts with the next event.
    [Fact]
    public void ABackendRemovedAndAddedAgainByAnEarlierOne_BeforeItsTurn_StartsWithTheNextEvent()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var a = new Reader("a");
            var b = new Reader("b");
            host.AddBackend(a);
            host.AddBackend(b);
            var first = b.AtAttach;
            bool once = false;
            a.OnEvent = _ =>
            {
                if (once) return false;
                once = true;
                host.RemoveBackend(b);
                host.AddBackend(b);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            first.IsActive.Should().BeFalse();
            b.AtAttach.Should().NotBeSameAs(first);
            b.Seen.Should().Be(0, "the event was offered before b's new attachment began");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            b.Seen.Should().Be(1, "the new attachment starts with the next event");
        }
        finally { host.Free(); }
    }

    // The normal case, nothing added or removed: every backend is offered every event once, in the order they were
    // added, and the users get what none took.
    [Fact]
    public void WithNothingAddedOrRemoved_EveryBackendGetsEveryEventOnce_InOrder()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var log = new System.Collections.Generic.List<string>();
            var a = new Reader("a") { Log = log };
            var b = new Reader("b") { Log = log };
            var c = new Reader("c") { Log = log };
            host.AddBackend(a);
            host.AddBackend(b);
            host.AddBackend(c);
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.FeedEvent(Rig.KeyEvent(Key.J, true));
            host.Tick(Rig.Dt);
            log.Should().Equal("a:K", "b:K", "c:K", "a:J", "b:J", "c:J");
            user.IsInputDown(key).Should().BeTrue();
            host.BackendFaults.Kept.Should().Be(0);
        }
        finally { Free(host); }
    }

    [Fact]
    public void ABackendRemovingAnotherAndAddingAThird_NeitherGetsTheCurrentEvent_TheNewOneGetsTheNext()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var log = new System.Collections.Generic.List<string>();
            var a = new Reader("a") { Log = log };
            var b = new Reader("b") { Log = log };
            var c = new Reader("c") { Log = log };
            host.AddBackend(a);
            host.AddBackend(b);
            bool once = false;
            a.OnEvent = _ =>
            {
                if (once) return false;
                once = true;
                host.RemoveBackend(b);
                host.AddBackend(c);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            log.Should().Equal("a:K");
            b.Detaches.Should().Be(1);
            b.Device.IsDeviceConnected.Should().BeFalse();
            c.Host.Should().Be(host);
            user.IsInputDown(key).Should().BeTrue("the users still get the event");

            host.FeedEvent(Rig.KeyEvent(Key.J, true));
            log.Should().Equal("a:K", "a:J", "c:J");
        }
        finally { Free(host); }
    }

    // A nested FeedEvent (a backend that turns an event into another one) is offered at once, to the backends attached
    // at that moment: one added just before it gets it, one removed just before it does not. The outer event then goes
    // on with the backends of its own copy that are still in the same attachment. Same order as before the fix for
    // nesting: the nested event is handled inside the outer one's call.
    [Fact]
    public void ANestedFeedEvent_AfterAnAddAndARemove_GoesToTheBackendsAttachedThen_AndTheOuterEventGoesOn()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var log = new System.Collections.Generic.List<string>();
            var a = new Reader("a") { Log = log };
            var b = new Reader("b") { Log = log };
            var c = new Reader("c") { Log = log };
            var d = new Reader("d") { Log = log };
            host.AddBackend(a);
            host.AddBackend(b);
            host.AddBackend(d);
            a.OnEvent = e =>
            {
                if (e is not InputEventKey { PhysicalKeycode: Key.K }) return false;
                host.RemoveBackend(b);
                host.AddBackend(c);
                host.FeedEvent(Rig.KeyEvent(Key.J, true));
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            log.Should().Equal("a:K", "a:J", "d:J", "c:J", "d:K");
            user.IsInputDown(key).Should().BeTrue();
        }
        finally { Free(host); }
    }

    // A new attachment begins in AddBackend, before Attached: an event fed from Attached itself (or from anything after
    // it) reaches the new backend, also while the outer event is still being offered.
    [Fact]
    public void AnEventFedOnceANewAttachmentStarted_ReachesTheNewBackend_ButTheOuterEventDoesNot()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var log = new System.Collections.Generic.List<string>();
            var a = new Reader("a") { Log = log };
            var c = new Reader("c") { Log = log };
            c.OnAttached = () => host.FeedEvent(Rig.KeyEvent(Key.J, true));
            host.AddBackend(a);
            bool once = false;
            a.OnEvent = _ =>
            {
                if (once) return false;
                once = true;
                host.AddBackend(c);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            log.Should().Equal("a:K", "a:J", "c:J");
        }
        finally { host.Free(); }
    }

    // Removing and adding itself again, then throwing: the failure is logged, and kept by neither attachment, so the
    // new attachment starts clean (its next failure is logged as a new one, its next success is no "recovery").
    [Fact]
    public void ABackendRemovingAndAddingItselfAgain_ThenThrowing_IsLogged_AndItsNewAttachmentStartsClean()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var a = new Reader("a");
            var b = new Reader("b");
            host.AddBackend(a);
            host.AddBackend(b);
            var first = a.AtAttach;
            int calls = 0;
            a.OnEvent = _ =>
            {
                calls++;
                if (calls == 1)
                {
                    host.RemoveBackend(a);
                    host.AddBackend(a);
                    throw new System.InvalidOperationException("reopened, then failed");
                }
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            first.IsActive.Should().BeFalse();
            a.Host.Should().Be(host);
            host.BackendFaults.Logged.Should().Be(1);
            host.BackendFaults.Kept.Should().Be(0, "the failure was the old attachment's");
            b.Seen.Should().Be(1, "the other backend still gets the event");
            user.IsInputDown(key).Should().BeTrue("a backend that throws has not taken the event");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            host.BackendFaults.Recoveries.Should().Be(0, "the new attachment had not failed");
        }
        finally { Free(host); }
    }

    // A run of failures belongs to the attachment it happened in: once the backend is removed and added again (here by
    // another backend, before its turn), its next failure is logged as a new one and a success is no recovery.
    [Fact]
    public void TheFailuresOfAnOldAttachment_DoNotCountForTheNewOne()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var a = new Reader("a");
            var b = new Reader("b");
            host.AddBackend(a);
            host.AddBackend(b);
            bool fail = true, reattach = false;
            b.OnEvent = _ => fail ? throw new System.InvalidOperationException("fails") : false;
            a.OnEvent = _ =>
            {
                if (!reattach) return false;
                reattach = false;
                host.RemoveBackend(b);
                host.AddBackend(b);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            host.BackendFaults.Logged.Should().Be(1, "a run of failures is logged once");
            host.BackendFaults.Kept.Should().Be(1);

            reattach = true;
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            b.Seen.Should().Be(2, "b's new attachment was not offered the event it began during");
            host.BackendFaults.Kept.Should().Be(0, "removing b forgot its old attachment's failures");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            host.BackendFaults.Logged.Should().Be(2, "the new attachment's first failure is a new one");
            fail = false;
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.BackendFaults.Recoveries.Should().Be(1);
        }
        finally { host.Free(); }
    }

    // What a backend posted before it removed itself inside HandleEvent is dropped, and its old attachment refuses
    // posts, even once it is added again; the new attachment's posts run.
    [Fact]
    public void ABackendRemovedInsideHandleEvent_ItsPostsAreDropped_AndItsOldAttachmentRefusesPosts()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var a = new Reader("a");
            host.AddBackend(a);
            var first = a.AtAttach;
            int ran = 0;
            a.OnEvent = _ =>
            {
                a.Later(() => ran++).Should().BeTrue("posting is open while attached");
                host.RemoveBackend(a);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            ran.Should().Be(0, "what it posted was dropped with its attachment");
            first.Post(() => ran++).Should().BeFalse("an ended attachment refuses posts");

            a.OnEvent = null;
            host.AddBackend(a);
            first.Post(() => ran++).Should().BeFalse("even once the backend is attached again");
            a.AtAttach.Post(() => ran += 10).Should().BeTrue();
            host.Tick(Rig.Dt);
            ran.Should().Be(10);
        }
        finally { host.Free(); }
    }

    // Under GuiPolicy.RespectGui an event is offered to the backends at the early stage, and Godot offers it again,
    // unhandled: an event the removing backend took reaches no user there either; one it did not take reaches them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnderRespectGui_ARemovingBackendsAnswer_DecidesWhetherTheUsersGetTheEvent(bool takes)
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            host.GuiPolicy.Should().Be(GuiPolicy.RespectGui);
            var a = new Reader("a");
            var b = new Reader("b");
            host.AddBackend(a);
            host.AddBackend(b);
            a.OnEvent = _ =>
            {
                host.RemoveBackend(a);
                return takes;
            };
            var press = Rig.KeyEvent(Key.K, true);
            host._Input(press);
            host._UnhandledInput(press);   // no control took it: Godot offers it again
            host.Tick(Rig.Dt);
            user.IsInputDown(key).Should().Be(!takes);
            b.Seen.Should().Be(takes ? 0 : 1);
            a.Seen.Should().Be(1, "the unhandled offer goes to no backend");
        }
        finally { Free(host); }
    }

    // Two users and a backend unrelated to the removal: the keyboard user gets the key, and the user of the other
    // backend's device gets what that backend wrote from the same event, as the backend that removed itself goes.
    [Fact]
    public void WithTwoUsers_TheUnrelatedBackendAndBothUsersKeepGettingTheirEvents()
    {
        var (host, user, key) = HostWithAUser();
        try
        {
            var a = new Reader("a");
            var c = new Reader("c");
            host.AddBackend(a);
            host.AddBackend(c);
            var pad = Make.Action("self_remover_pad");
            var second = host.CreateUser(InputRoute.ForDevices(c.Device));
            second.PushContext(Make.Context("self_remover_pad", Make.Bind(pad, InputSource.ForDeviceControl(c.Device.DeviceType, "c"))));
            c.OnEvent = e =>
            {
                c.Write(e.IsPressed() ? 1f : 0f);   // a MIDI-style backend: the event drives its own control
                return false;
            };
            a.OnEvent = _ =>
            {
                host.RemoveBackend(a);
                return false;
            };
            host.FeedEvent(Rig.KeyEvent(Key.K, true));
            host.Tick(Rig.Dt);
            user.IsInputDown(key).Should().BeTrue();
            second.IsInputDown(pad).Should().BeTrue();
            user.IsInputDown(pad).Should().BeFalse("the other user's device is not the keyboard user's");

            host.FeedEvent(Rig.KeyEvent(Key.K, false));
            host.Tick(Rig.Dt);
            user.IsInputDown(key).Should().BeFalse();
            second.IsInputDown(pad).Should().BeFalse();
            c.Seen.Should().Be(2);
            a.Seen.Should().Be(1);
        }
        finally { Free(host); }
    }
}
