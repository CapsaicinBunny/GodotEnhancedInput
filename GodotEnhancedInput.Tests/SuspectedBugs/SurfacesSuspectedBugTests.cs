using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs found by the audit of backends, API tiers, UI focus and replays. Each test asserts the
/// behavior the documentation (or the API's own contract) promises, and fails today; they are opt-in
/// (<c>-- --explicit only --filter-class "*SurfacesSuspectedBugTests"</c>) so the default suite stays green. The
/// comment on each says what was expected and what happens instead.
/// </summary>
[Collection("Godot")]
public sealed class SurfacesSuspectedBugTests
{
    private sealed class Reader : InputBackend
    {
        public override string Name => "suspect reader";
        public BackendAttachment AtAttach;
        public bool TokenCanceledInDetached;
        public bool AttachmentActiveInDetached = true;
        public int Detaches;
        public InputDeviceInfo Device;
        public Func<InputEvent, bool> OnEvent;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("suspect", 0, "Suspect", "suspect-guid");
        }

        public override void Detached()
        {
            Detaches++;
            TokenCanceledInDetached = AtAttach.Token.IsCancellationRequested;
            AttachmentActiveInDetached = AtAttach.IsActive;
        }

        public override bool HandleEvent(InputEvent @event) => OnEvent?.Invoke(@event) ?? false;

        public bool Later(Action write) => Post(write);
        public InputDeviceInfo PlugAgain() => AddDevice("suspect", 0, "Suspect", "suspect-guid");
    }

    // docs/backends.md, Lifecycle: RemoveBackend ends the attachment before Detached ("its Token is canceled"), and
    // "Freeing the host does the same". The documented Detached is `_reader.Join(); // the token is already canceled`.
    // Expected: freeing the host cancels the attachment's token and refuses further posts before Detached runs.
    // Actual: EnhancedInput's NotificationPredelete calls Detached without ending the attachment: the token is never
    // canceled (a reader thread written as documented never stops, and its Join in Detached blocks forever), the
    // attachment stays active, and Post still accepts work for a host that is gone.
    [Fact(Explicit = true)]
    public void FreeingTheHost_EndsTheBackendsAttachment_BeforeDetached()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        host.Free();
        backend.Detaches.Should().Be(1);
        backend.TokenCanceledInDetached.Should().BeTrue("Detached may join a reader thread that stops on the token");
        backend.AttachmentActiveInDetached.Should().BeFalse();
        backend.AtAttach.IsActive.Should().BeFalse();
        backend.Later(() => { }).Should().BeFalse("nothing is attached any more");
        backend.System.Should().BeNull();
    }

    // docs/backends.md, Lifecycle: freeing the host does what RemoveBackend does, which "disconnects each of its
    // devices". Expected: a backend's device reports IsDeviceConnected false (and DeviceConnectionChanged false) once
    // its host is freed. Actual: the record keeps IsDeviceConnected true and Backend set to the detached backend.
    [Fact(Explicit = true)]
    public void FreeingTheHost_DisconnectsTheBackendsDevices()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        var device = backend.Device;
        host.Free();
        device.IsDeviceConnected.Should().BeFalse();
        device.Backend.Should().BeNull();
    }

    // docs/backends.md, Lifecycle: "HandleEvent(event), once per event, before the users see it" and "A backend may
    // remove itself from Poll". Event handling is the other per-event main-thread callback, and a MIDI-style backend
    // that sees its port close in HandleEvent removes itself there. Expected: removing the backend (or adding another)
    // from HandleEvent is safe, as it is from Poll. Actual: EnhancedInput.FeedEvent iterates _backends with foreach,
    // so the next MoveNext throws InvalidOperationException ("Collection was modified") out of FeedEvent.
    [Fact(Explicit = true)]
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

    // InputBackend.AddDevice for a device that is already connected (same type, index and guid) keeps the record and
    // its ConnectionCount (nothing reconnected). Expected: DeviceConnectionChanged, a change notification, is not
    // raised again, as no connection changed. Actual: it is raised with connected == true a second time, so a handler
    // counting connections (a "controller connected" toast, a join screen) sees a connection that never happened.
    [Fact(Explicit = true)]
    public void AddingAConnectedDeviceAgain_RaisesNoSecondConnection()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            var events = new List<bool>();
            host.DeviceConnectionChanged += (_, connected) => events.Add(connected);
            backend.PlugAgain();
            backend.Device.ConnectionCount.Should().Be(1);
            events.Should().BeEmpty("the device was connected all along");
        }
        finally { host.Free(); }
    }

    // docs/backends.md, Lifecycle: "HandleEvent(event), once per event, before the users see it. Return true when the
    // event was the backend's own: the users then do not get it." Expected: under the default GuiPolicy.RespectGui an
    // event a backend took in _Input does not reach the users when Godot offers it again in _UnhandledInput. Actual:
    // EnhancedInput.FeedEvent consults the backends only for stages other than Unhandled (so HandleEvent runs once),
    // but does not remember that the event was taken: the unhandled offer routes it to the users, and since
    // RespectGui reads presses at that stage, a key a backend claimed still presses the users' actions. (MIDI events
    // hide this because no binding reads them.)
    [Fact(Explicit = true)]
    public void AnEventABackendTakes_UnderRespectGui_ReachesNoUser()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, ReleaseStuckInput = false };
        root.AddChild(host);
        try
        {
            var key = Make.Action("suspect_claimed_key");
            var user = host.CreateUser(InputRoute.ForWindow(root));
            user.PushContext(Make.Context("suspect_claimed", Make.Bind(key, Key.K)));
            var backend = new Reader { OnEvent = e => e is InputEventKey { PhysicalKeycode: Key.K } };
            host.AddBackend(backend);
            host.Tick(Rig.Dt);
            var press = Rig.KeyEvent(Key.K, true);
            host._Input(press);
            host._UnhandledInput(press);   // no control took it: Godot offers it again
            host.Tick(Rig.Dt);
            user.IsInputDown(key).Should().BeFalse("the backend took the event");
        }
        finally
        {
            root.RemoveChild(host);
            host.Free();
        }
    }
}
