using System.Collections;
using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

[Collection("Godot")]
public sealed class RuntimeLifecycleTests(EngineFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CustomDeviceDisconnect_StopsForceBeforeDisconnecting(bool removeBackend)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new TestBackend();
        var other = new TestBackend("other-device");
        try
        {
            host.AddBackend(backend);
            host.AddBackend(other);
            var player = Hosted.Runtime(host, InputRoute.ForDevices(backend.Device, other.Device));
            player.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            Assert.Equal(0.5f, backend.LastForce.Spring);
            Assert.Equal(0.5f, other.LastForce.Spring);

            if (removeBackend) host.RemoveBackend(backend);
            else backend.Disconnect();

            Assert.False(backend.Device.IsDeviceConnected);
            Assert.Equal(0f, backend.LastForce.Spring);
            Assert.True(backend.ConnectedAtLastOutput);
            Assert.Equal(0.5f, other.LastForce.Spring);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RemovingBackends_ReleasesInstancesAndKeepsDeviceIdentity()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            InputDeviceInfo original = null;
            for (int cycle = 0; cycle < 16; cycle++)
            {
                var backend = new TestBackend();
                host.AddBackend(backend);
                original ??= backend.Device;
                Assert.Same(original, backend.Device);
                Assert.Same(backend, original.Backend);
                if (cycle % 2 == 0) backend.Disconnect();
                host.RemoveBackend(backend);
                Assert.False(original.IsDeviceConnected);
                Assert.Null(original.Backend);
                Assert.Null(backend.System);
            }

            Assert.Empty(host.Backends);
            Assert.Empty(Map(host, "_runtimeIndex"));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AWindowLeavingTheTree_CutsItsUsersInput_AndGivingItUpRemovesOnlyItsOwnRelay()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        var otherWindow = new Window();
        fixture.Tree.Root.AddChild(window);
        fixture.Tree.Root.AddChild(otherWindow);
        try
        {
            var firstUser = host.CreateUser(InputRoute.ForWindow(window));
            var first = firstUser.State.Runtime;
            var second = Hosted.Runtime(host, InputRoute.ForWindow(otherWindow));
            var otherRelay = Relays(otherWindow).Single();
            using var press = Rig.KeyEvent(Key.K, true);
            otherRelay._Input(press);
            otherRelay._UnhandledInput(press);
            Assert.Equal(1f, second.Raw.GetCurrent(SourceKey.ForKey(Key.K)).X);

            var original = Relays(window).Single();
            var action = Make.Action("secondary_window_hold");
            first.AddContext(Make.Context("secondary_window", Make.Bind(action, Key.J)));
            using var closingPress = Rig.KeyEvent(Key.J, true);
            original._Input(closingPress);
            original._UnhandledInput(closingPress);
            host.Tick(Rig.Dt);
            Assert.True(first.IsTriggered(action));

            fixture.Tree.Root.RemoveChild(window);
            host.Tick(Rig.Dt);
            Assert.Equal(0f, first.Raw.GetCurrent(SourceKey.ForKey(Key.J)).X);
            Assert.True(first.WasCanceled(action));
            Assert.False(first.WasReleased(action));
            Assert.Equal(InputEndReason.FocusLost, first.GetState(action).EndReason);
            Assert.Equal(1f, second.Raw.GetCurrent(SourceKey.ForKey(Key.K)).X);

            // The claim and its relay stay: back in the tree, the window works again.
            fixture.Tree.Root.AddChild(window);
            Assert.Same(original, Relays(window).Single());
            Assert.Same(host, original.System);

            // Giving the window up removes its relay, and only its.
            firstUser.SetRoute(InputRoute.Manual());
            Assert.Null(original.System);
            Assert.True(original.IsQueuedForDeletion());
            firstUser.SetRoute(InputRoute.ForWindow(window));
            Assert.Single(Relays(window), relay => !relay.IsQueuedForDeletion());
            Assert.Same(otherRelay, Relays(otherWindow).Single());
        }
        finally { host.Free(); window.Free(); otherWindow.Free(); }
    }

    [Fact]
    public void GivingUpAWindowOrFreeingItsHost_DisconnectsTreeExiting()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        fixture.Tree.Root.AddChild(window);
        try
        {
            int baseline = window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count;
            var user = host.CreateUser(InputRoute.Manual());
            for (int i = 0; i < 12; i++)
            {
                user.SetRoute(InputRoute.ForWindow(window));
                user.SetRoute(InputRoute.Manual());
            }
            Assert.Equal(baseline, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);

            user.SetRoute(InputRoute.ForWindow(window));
            Assert.Equal(baseline + 1, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);
            host.Free();
            Assert.Equal(baseline, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);

            Assert.All(Relays(window), relay => Assert.True(relay.IsQueuedForDeletion()));
        }
        finally
        {
            if (GodotObject.IsInstanceValid(host)) host.Free();
            window.Free();
        }
    }

    [Fact]
    public void RemovingXrTracker_DisconnectsItsSignals()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        using var tracker = new XRControllerTracker { Name = "gei_reusable_test_xr", Type = XRServer.TrackerType.Controller };
        var backend = new XRInputBackend();
        try
        {
            host.AddBackend(backend);
            int baseline = tracker.GetSignalConnectionList(XRPositionalTracker.SignalName.ButtonPressed).Count;
            for (int i = 0; i < 4; i++)
            {
                XRServer.AddTracker(tracker);
                int attached = tracker.GetSignalConnectionList(XRPositionalTracker.SignalName.ButtonPressed).Count;
                XRServer.RemoveTracker(tracker);
                Assert.Equal(baseline + 1, attached);
                Assert.Equal(baseline, tracker.GetSignalConnectionList(XRPositionalTracker.SignalName.ButtonPressed).Count);
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void CancelingTransientVirtualControls_ReclaimsTheirState()
    {
        using var rig = new Rig();
        var player = rig.Player;
        for (int i = 0; i < 128; i++)
        {
            string name = $"temporary_control_{i}";
            player.SetVirtualControl(name, 1f);
            rig.Tick();
            player.CancelVirtualControl(name);
            rig.Tick();
        }
        Assert.Empty(Map(player.Raw, "_pending"));
        Assert.Empty(Map(player.Raw, "_current"));
        Assert.Empty(Map(player.Raw, "_pressOrder"));
    }

    [Fact]
    public void CancelingAndReusingAVirtualControl_PreservesQueuedEdges()
    {
        using var rig = new Rig();
        var action = Make.Action("virtual_press");
        var player = rig.Player;
        rig.Add(Make.Context("virtual", Make.Bind(action, InputSource.ForVirtual("control"))));
        player.SetVirtualControl("control", 1f);
        rig.Tick();
        Assert.True(player.IsTriggered(action));

        var events = new List<ActionEvents>();
        player.Bind(action, ActionEvents.Canceled | ActionEvents.Started | ActionEvents.Completed, args => events.Add(args.Event));
        player.CancelVirtualControl("control");
        player.SetVirtualControl("control", 1f);
        rig.Tick();

        Assert.Equal(new[] { ActionEvents.Canceled, ActionEvents.Started }, events);
        Assert.True(player.IsTriggered(action));
        Assert.Single(Map(player.Raw, "_pending"));
    }

    [Fact]
    public void VirtualControlCancellation_SurvivesTheTickStepLimit()
    {
        using var rig = new Rig();
        var player = rig.Player;
        var watched = SourceKey.ForVirtual("backlogged");
        player.SetVirtualControl(watched.Name, 1f);
        rig.Tick();
        for (int i = 0; i < InputPlayer.MaxStepsPerTick; i++)
            player.SetVirtualControl($"burst_{i}", 1f);
        player.CancelVirtualControl(watched.Name);
        rig.Tick();

        var pending = Map(player.Raw, "_pending");
        Assert.True(player.Raw.HasPendingChanges);
        Assert.True(pending.Contains(watched));

        rig.Tick();
        Assert.False(player.Raw.HasPendingChanges);
        Assert.False(pending.Contains(watched));
    }

    private static IEnumerable<WindowInputRelay> Relays(Window window)
        => window.GetChildren(includeInternal: true).OfType<WindowInputRelay>();

    private static IDictionary Map(object owner, string field)
        => (IDictionary)owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private sealed class TestBackend(string guid = "audit-device") : InputBackend
    {
        public override string Name => "Lifecycle backend";
        public InputDeviceInfo Device { get; private set; }
        public ForceFeedback LastForce { get; private set; }
        public bool ConnectedAtLastOutput { get; private set; }
        public override void Attached() => Device = AddDevice("wheel", 0, Name, guid);
        public void Disconnect() => RemoveDevice("wheel", 0);
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
        {
            LastForce = force;
            ConnectedAtLastOutput = device.IsDeviceConnected;
        }
    }
}
