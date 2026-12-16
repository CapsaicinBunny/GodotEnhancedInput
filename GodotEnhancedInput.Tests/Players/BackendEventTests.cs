using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// Backend lifecycle and event routing defects against docs/backends.md (Lifecycle table and "Posting is open only while
/// the backend is attached"). Reproductions recovered from the PR 99 audit (SurfacesSuspectedBugTests at 12e15df2),
/// reviewed individually in Step 8. See KnownDefects/README.md. The two #153 reproductions (freeing the host) were
/// promoted to <c>Players/HostTeardownBackendTests</c> when the defect was fixed.
/// </summary>
[Collection("Godot")]
public sealed class BackendLifecycleKnownDefects
{
    private sealed class Reader : InputBackend
    {
        public override string Name => "known-defect reader";
        public InputDeviceInfo Device;
        public System.Func<InputEvent, bool> OnEvent;

        public override void Attached() => Device = AddDevice("known_defect", 0, "Known Defect", "known-defect-guid");

        public override bool HandleEvent(InputEvent @event) => OnEvent?.Invoke(@event) ?? false;

        public InputDeviceInfo PlugAgain() => AddDevice("known_defect", 0, "Known Defect", "known-defect-guid");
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
