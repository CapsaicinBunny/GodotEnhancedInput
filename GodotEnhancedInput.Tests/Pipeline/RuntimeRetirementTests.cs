using System.Collections;
using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

[Collection("Godot")]
public sealed class RuntimeRetirementTests(EngineFixture fixture)
{
    [Fact]
    public void ProfileRetainedByAnotherHostStillNotifiesItAfterTheFirstHostFrees()
    {
        var first = new EnhancedInput();
        var second = new EnhancedInput();
        var profile = new InputProfile();
        try
        {
            var retired = Hosted.Runtime(first);
            var live = Hosted.Runtime(second);
            retired.Profile = profile;
            live.Profile = profile;
            int changed = 0;
            live.BindingsChanged += () => changed++;
            first.Free();

            profile.SetSetting("retirement_profile", 0.4);

            Assert.Equal(1, changed);
        }
        finally { if (GodotObject.IsInstanceValid(first)) first.Free(); second.Free(); }
    }

    [Fact]
    public void BackendAttachFailureRollsBackItsDevice()
    {
        var host = new EnhancedInput();
        var backend = new TestBackend { FailAttach = true };
        try
        {
            Assert.Throws<InvalidOperationException>(() => host.AddBackend(backend));
            Assert.Empty(host.Backends);
            Assert.Null(backend.System);
            Assert.False(backend.First.IsDeviceConnected);
            Assert.Null(backend.First.Backend);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SelfRemovalDuringPollKeepsOtherBackendsTicking()
    {
        var host = new EnhancedInput();
        var retired = new TestBackend { RemoveOnPoll = true };
        var other = new TestBackend { DeviceType = "retirement-other" };
        try
        {
            host.AddBackend(retired);
            host.AddBackend(other);
            host.Tick(Rig.Dt);
            Assert.DoesNotContain(retired, host.Backends);
            Assert.Equal(1, other.Polls);

            // A throw from the last slot used to escape the logging path as an index exception.
            host.RemoveBackend(other);
            host.AddBackend(retired);
            host.Tick(Rig.Dt);
            Assert.Empty(host.Backends);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ABackendCanRegisterTwoPortsWithTheSameReportedGuid()
    {
        var host = new EnhancedInput();
        var backend = new TestBackend { DuplicateGuid = true };
        try
        {
            host.AddBackend(backend);
            Assert.NotSame(backend.First, backend.Second);
            Assert.NotEqual(backend.First.Index, backend.Second.Index);

            backend.Disconnect(1);
            Assert.True(backend.First.IsDeviceConnected);
            Assert.False(backend.Second.IsDeviceConnected);
            Assert.Same(backend.Second, backend.Register(1));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnXrBackendRemovedDuringRegistrationLeavesNoTrackerHandler()
    {
        var host = new EnhancedInput();
        var backend = new XRInputBackend();
        using var tracker = new XRControllerTracker
        {
            Name = "gei_retirement_xr", Type = XRServer.TrackerType.Controller
        };
        try
        {
            int baseline = tracker.GetSignalConnectionList(XRPositionalTracker.SignalName.ButtonPressed).Count;
            host.DeviceConnectionChanged += (device, connected) =>
            {
                if (connected && device.Backend == backend) host.RemoveBackend(backend);
            };
            host.AddBackend(backend);
            XRServer.AddTracker(tracker);
            Assert.DoesNotContain(backend, host.Backends);
            Assert.Equal(baseline, tracker.GetSignalConnectionList(XRPositionalTracker.SignalName.ButtonPressed).Count);
        }
        finally { XRServer.RemoveTracker(tracker); host.Free(); }
    }

    [Fact]
    public void DisconnectingCustomControlsDrainsTheirQueuesAndPreservesOtherDevices()
    {
        var host = new EnhancedInput();
        var backend = new TestBackend();
        var other = new TestBackend { DeviceType = "retirement-other" };
        try
        {
            host.AddBackend(backend);
            host.AddBackend(other);
            var player = Hosted.Backends(host);
            var action = Make.Action("retirement_control");
            player.AddContext(Make.Context("retirement", Make.Bind(action, InputSource.ForDeviceControl(backend.DeviceType, "temporary_0"))));
            for (int i = 0; i < 64; i++) backend.Publish("temporary_" + i);
            other.Publish("retained");
            host.Tick(Rig.Dt);
            Assert.True(player.IsTriggered(action));

            host.RemoveBackend(backend);
            host.Tick(Rig.Dt);

            Assert.True(player.WasCanceled(action));
            Assert.Equal(InputEndReason.DeviceDisconnected, player.GetState(action).EndReason);
            Assert.False(player.Raw.HasPendingChanges);
            var retained = Map(player.Raw, "_pending").Keys.Cast<SourceKey>()
                .Where(key => key.Kind == RawKind.DeviceControl);
            var remaining = Assert.Single(retained);
            Assert.StartsWith(other.DeviceType + "/", remaining.Name);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void UnbindingAndFinishingAnActionRetiresItFromTheActiveCache()
    {
        using var rig = new Rig();
        var action = Make.Action("retirement_action");
        var context = Make.Context("retirement", Make.Bind(action, Key.K));
        rig.Add(context).Press(Key.K).Tick();
        var history = rig.Player.GetState(action);
        rig.Release(Key.K).Tick();
        Assert.True(rig.Player.WasCompleted(action));
        rig.Player.ForceRemoveContext(context);
        rig.Tick();

        Assert.Empty(Map(rig.Player, "_states"));
        Assert.Same(history, rig.Player.GetState(action));
        rig.Add(context).Press(Key.K).Tick();
        Assert.True(rig.Player.WasStarted(action));
        Assert.Same(history, rig.Player.GetState(action));
    }

    [Fact]
    public void ASpentInjectionLeavesTheInjectionCache()
    {
        using var rig = new Rig();
        var action = Make.Action("retirement_injected");
        rig.Player.InjectInput(action, 1f);
        rig.Tick();
        Assert.True(rig.Player.WasStarted(action));
        Assert.Empty(Map(rig.Player, "_injections"));
        rig.Tick();
        Assert.True(rig.Player.WasCompleted(action));
    }

    [Fact]
    public void StaticMirrorEntriesDisappearAfterTheirLastContribution()
    {
        using var rig = new Rig();
        const string target = "gei_retired_mirror_target";
        var action = Make.Action("retirement_mirror");
        action.MirrorToInputMap = target;
        var context = Make.Context("mirror", Make.Bind(action, Key.J));
        try
        {
            rig.Add(context).Press(Key.J).Tick();
            Assert.True(Input.IsActionPressed(target));
            rig.Player.ForceRemoveContext(context);
            rig.Tick();

            Assert.False(Input.IsActionPressed(target));
            var cache = (IDictionary)typeof(InputMapBridge).GetField("Entries", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Assert.False(cache.Contains(target));
        }
        finally { if (InputMap.HasAction(target)) InputMap.EraseAction(target); }
    }

    [Fact]
    public void OrdinaryHostKeyReachesAnUnhandledListenerThroughGodot()
    {
        using var script = new GDScript
        {
            SourceCode = """
                extends Node
                var seen := 0
                func _unhandled_key_input(event: InputEvent) -> void:
                    if event is InputEventKey and event.physical_keycode == KEY_F8 and event.pressed:
                        seen += 1
                """
        };
        Assert.Equal(Error.Ok, script.Reload());
        var observer = new Node();
        observer.SetScript(script);
        fixture.Tree.Root.AddChild(observer);
        try
        {
            Assert.True(EnhancedInput.Instance.IsInsideTree());
            using var press = Rig.KeyEvent(Key.F8, true);
            Input.ParseInputEvent(press);
            fixture.Frame(Rig.Dt);
            Assert.Equal(1, observer.Get("seen").AsInt32());
        }
        finally
        {
            observer.Free();
            using var release = Rig.KeyEvent(Key.F8, false);
            Input.ParseInputEvent(release);
            fixture.Frame(Rig.Dt);
        }
    }

    private static IDictionary Map(object instance, string name)
        => (IDictionary)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private sealed class TestBackend : InputBackend
    {
        public override string Name => "Runtime retirement test";
        public string DeviceType { get; init; } = "retirement";
        public bool RemoveOnPoll { get; init; }
        public bool FailAttach { get; init; }
        public bool DuplicateGuid { get; init; }
        public int Polls { get; private set; }
        public InputDeviceInfo First { get; private set; }
        public InputDeviceInfo Second { get; private set; }

        public override void Attached()
        {
            First = Register(0);
            if (DuplicateGuid) Second = Register(1);
            if (FailAttach) throw new InvalidOperationException("Simulated attach failure");
        }

        public override void Poll(double delta)
        {
            Polls++;
            if (!RemoveOnPoll) return;
            System.RemoveBackend(this);
            throw new InvalidOperationException("Simulated error after synchronous removal");
        }

        public InputDeviceInfo Register(int index) => AddDevice(DeviceType, index, Name, "same-reported-guid");
        public void Disconnect(int index) => RemoveDevice(DeviceType, index);
        public void Publish(string name) => SetControl(DeviceType, 0, name, 1f);
    }
}
