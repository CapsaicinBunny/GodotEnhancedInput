using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// Backend lifecycle and event routing defects against docs/backends.md (Lifecycle table and "Posting is open only while
/// the backend is attached"). Reproductions recovered from the PR 99 audit (SurfacesSuspectedBugTests at 12e15df2),
/// reviewed individually in Step 8. See KnownDefects/README.md.
/// </summary>
[Collection("Godot")]
public sealed class BackendLifecycleKnownDefects
{
    private sealed class Reader : InputBackend
    {
        public override string Name => "known-defect reader";
        public BackendAttachment AtAttach;
        public bool TokenCanceledInDetached;
        public bool AttachmentActiveInDetached = true;
        public int Detaches;
        public InputDeviceInfo Device;
        public System.Func<InputEvent, bool> OnEvent;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("known_defect", 0, "Known Defect", "known-defect-guid");
        }

        public override void Detached()
        {
            Detaches++;
            TokenCanceledInDetached = AtAttach.Token.IsCancellationRequested;
            AttachmentActiveInDetached = AtAttach.IsActive;
        }

        public override bool HandleEvent(InputEvent @event) => OnEvent?.Invoke(@event) ?? false;

        public bool Later(System.Action write) => Post(write);
        public InputDeviceInfo PlugAgain() => AddDevice("known_defect", 0, "Known Defect", "known-defect-guid");
    }

    // docs/backends.md: RemoveBackend "disconnects each of its devices …, calls Detached(), clears Host …. Freeing the host
    // does the same"; "When the backend is removed, that attachment ends before Detached is called: its Token is
    // canceled, and every post through it is refused". Freeing the host calls Detached without ending the attachment.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#153")]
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
        backend.Host.Should().BeNull();
    }

    // The same contract: freeing the host disconnects each of the backend's devices, as RemoveBackend does.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#153")]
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

    // EnhancedInput.DeviceConnectionChanged: "Raised when a device connects or disconnects". Adding a device that is
    // already connected keeps its record and ConnectionCount (nothing connected), yet raises the event again.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#155")]
    public void AddingAConnectedDeviceAgain_RaisesNoSecondConnection()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            var events = new System.Collections.Generic.List<bool>();
            host.DeviceConnectionChanged += (_, connected) => events.Add(connected);
            backend.PlugAgain();
            backend.Device.ConnectionCount.Should().Be(1);
            events.Should().BeEmpty("the device was connected all along");
        }
        finally { host.Free(); }
    }

    // docs/backends.md: "HandleEvent(event), once per event, before the users see it. Return true when the event was the
    // backend's own (MIDI): the users then do not get it." Under the default GuiPolicy.RespectGui, an event a backend
    // took in _Input still reaches the users when Godot offers it again in _UnhandledInput.
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#154")]
    public void AnEventABackendTakes_UnderRespectGui_ReachesNoUser()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, ReleaseStuckInput = false };
        root.AddChild(host);
        try
        {
            var key = Make.Action("known_defect_claimed_key");
            var user = host.CreateUser(InputRoute.ForWindow(root));
            user.PushContext(Make.Context("known_defect_claimed", Make.Bind(key, Key.K)));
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
