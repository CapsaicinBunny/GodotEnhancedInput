using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// #48: the backend contract. The threads a backend is called on and may write from (<see cref="InputBackend.Post"/>
/// for its own threads), hardware timestamps, the features a backend declares for its devices, the order of its
/// callbacks, a failing poll, and teardown and reconnection.
/// </summary>
[Collection("Godot")]
public sealed class BackendContractTests
{
    private sealed class Pedal : InputBackend
    {
        public override string Name => "pedal";
        public readonly List<string> Calls = new();
        public InputDeviceInfo Device;
        public Action<Pedal> OnPoll;
        public bool FailPoll;

        public override void Attached()
        {
            Calls.Add("attached");
            Device = AddDevice("pedal", 0, "Test Pedal", "pedal-guid");
        }

        public override void Detached() => Calls.Add("detached");

        public override void Poll(double delta)
        {
            Calls.Add("poll");
            OnPoll?.Invoke(this);
            if (FailPoll) throw new InvalidOperationException("the pedal's driver failed");
        }

        public override bool HandleEvent(InputEvent @event)
        {
            Calls.Add("event");
            return false;
        }

        public void Write(float value, ulong timestampUsec = 0) => SetControl("pedal", 0, "press", value, timestampUsec);
        public void Later(Action write) => Post(write);
        public void Declare(ControllerFeatures features) => SetDeviceFeatures("pedal", 0, features);
        public void Unplug() => RemoveDevice("pedal", 0);
    }

    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly Pedal Backend = new();
        public readonly EnhancedInputAction Press = Make.Action("backend_contract_press", ActionValueKind.Axis1D);
        public readonly InputUser User;

        public Setup(params Resource[] extras)
        {
            User = Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            User.PushContext(Make.Context("backend_contract", Make.Bind(Press, InputSource.ForDeviceControl("pedal", "press"), extras)));
            Host.AddBackend(Backend);
        }

        public float Value => User.Read(Press).AsFloat();

        public void Dispose()
        {
            Host.RemoveBackend(Backend);
            Host.Free();
        }
    }

    [Fact]
    public void Callbacks_ComeInOrder_OnTheThreadThatTicks()
    {
        using var s = new Setup();
        int thread = System.Environment.CurrentManagedThreadId;
        int polledOn = -1;
        s.Backend.OnPoll = _ => polledOn = System.Environment.CurrentManagedThreadId;
        s.Host.Tick(Rig.Dt);
        s.Host.FeedEvent(Rig.KeyEvent(Key.A, true));
        s.Host.Tick(Rig.Dt);
        s.Host.RemoveBackend(s.Backend);
        s.Backend.Calls.Should().Equal("attached", "poll", "event", "poll", "detached");
        polledOn.Should().Be(thread);
        s.Backend.System.Should().BeNull();
    }

    [Fact]
    public void ATimestampedPressAndRelease_InOnePoll_KeepTheTimeBetweenThem()
    {
        // A 2 fps frame whose poll reads a press 50 ms in and its release 400 ms later from the driver's buffer.
        PlaceInOneSlowFrame(stamped: true).Should().Be((false, true), "held 0.4 s by the hardware's clock: a hold, not a tap");
    }

    [Fact]
    public void WithoutTimestamps_BothChangesArriveWhenPolled()
    {
        PlaceInOneSlowFrame(stamped: false).Should().Be((true, false), "both changes arrive at the poll, no time apart: a tap");
    }

    private static (bool Tap, bool Hold) PlaceInOneSlowFrame(bool stamped)
    {
        var tap = new TapTrigger { TapSeconds = 0.2f };
        var hold = new HoldTrigger { HoldSeconds = 0.3f };
        using var s = new Setup();
        var held = Make.Action("backend_contract_held", ActionValueKind.Axis1D);
        var tapped = Make.Action("backend_contract_tapped", ActionValueKind.Axis1D);
        s.User.PushContext(Make.Context("backend_contract_timing",
            Make.Bind(tapped, InputSource.ForDeviceControl("pedal", "press"), tap),
            Make.Bind(held, InputSource.ForDeviceControl("pedal", "press"), hold)));
        var runtime = s.User.State.Runtime;
        ulong now = 1_000_000;
        runtime.Clock = () => now;
        runtime.UseEventTimes = true;
        s.Host.Tick(Rig.Dt);

        ulong start = now;
        now += 500_000;
        s.Backend.OnPoll = b =>
        {
            b.Write(1f, stamped ? start + 50_000 : 0);
            b.Write(0f, stamped ? start + 450_000 : 0);
        };
        s.Host.Tick(0.5);
        return (s.User.WasTriggered(tapped), s.User.WasTriggered(held));
    }

    [Fact]
    public void Post_FromAnotherThread_RunsOnTheTickingThread_JustBeforePoll()
    {
        using var s = new Setup();
        int thread = System.Environment.CurrentManagedThreadId;
        int ranOn = -1;
        var worker = new System.Threading.Thread(() => s.Backend.Later(() =>
        {
            ranOn = System.Environment.CurrentManagedThreadId;
            s.Backend.Calls.Add("posted");
            s.Backend.Write(0.75f);
        }));
        worker.Start();
        worker.Join();
        s.Value.Should().Be(0f, "nothing runs until the host polls");

        s.Backend.Calls.Clear();
        s.Host.Tick(Rig.Dt);
        ranOn.Should().Be(thread);
        s.Backend.Calls.Should().Equal("posted", "poll");
        s.Value.Should().BeApproximately(0.75f, 1e-6f, "written before the players were ticked");
    }

    [Fact]
    public void Post_KeepsOrder_ReportsAFailure_AndRunsTheRest()
    {
        using var s = new Setup();
        var ran = new List<int>();
        s.Backend.Later(() => ran.Add(1));
        s.Backend.Later(() => throw new InvalidOperationException("a posted write failed"));
        s.Backend.Later(() => { ran.Add(3); s.Backend.Later(() => ran.Add(4)); });
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 3);   // one posted from a posted action waits for the next poll
        s.Host.Tick(Rig.Dt);
        ran.Should().Equal(1, 3, 4);
        Assert.Throws<ArgumentNullException>(() => s.Backend.Later(null));
    }

    [Fact]
    public void Post_WhatIsWaiting_IsDroppedWhenTheBackendIsRemoved()
    {
        using var s = new Setup();
        bool ran = false;
        s.Backend.Later(() => ran = true);
        s.Host.RemoveBackend(s.Backend);
        s.Host.AddBackend(s.Backend);
        s.Host.Tick(Rig.Dt);
        ran.Should().BeFalse();
    }

    [Fact]
    public void Features_AreNoneUntilDeclared_AndAreReportedOnTheDevice()
    {
        using var s = new Setup();
        var device = s.Backend.Device;
        device.CanVibrate.Should().BeFalse();
        device.HardwareFeatures.Should().Be(ControllerFeatures.None);

        s.Backend.Declare(ControllerFeatures.Rumble | ControllerFeatures.Light);
        device.HardwareFeatures.Should().Be(ControllerFeatures.Rumble | ControllerFeatures.Light);
        device.CanVibrate.Should().BeTrue();
        device.HasLight.Should().BeTrue();
        device.HasMotionSensors.Should().BeFalse();

        s.Backend.Unplug();
        s.Backend.Declare(ControllerFeatures.MotionSensors);   // a removed device is not the backend's to describe
        device.HasMotionSensors.Should().BeFalse();
    }

    [Fact]
    public void AFailingPoll_IsReported_AndTheBackendIsPolledAgain()
    {
        using var s = new Setup();
        var other = new Pedal();
        s.Host.AddBackend(other);
        try
        {
            s.Backend.FailPoll = true;
            s.Host.Tick(Rig.Dt);
            s.Host.Tick(Rig.Dt);
            s.Backend.Calls.Count(c => c == "poll").Should().Be(2);
            other.Calls.Count(c => c == "poll").Should().Be(2, "one backend failing does not stop the others");
        }
        finally { s.Host.RemoveBackend(other); }
    }

    [Fact]
    public void Removing_DisconnectsItsDevices_AndAddingAgain_ReconnectsThemUnderTheSameIdAndUser()
    {
        using var s = new Setup();
        var device = s.Backend.Device;
        string id = device.Id;
        var events = new List<(string, bool)>();
        s.Host.DeviceConnectionChanged += (d, connected) => events.Add((d.Id, connected));
        s.Backend.OnPoll = b => b.Write(0.5f);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.5f, 1e-6f);

        s.Host.RemoveBackend(s.Backend);
        device.IsDeviceConnected.Should().BeFalse();
        device.Backend.Should().BeNull();
        s.Host.Tick(Rig.Dt);
        s.Value.Should().Be(0f, "a removed backend's controls are released");

        s.Host.AddBackend(s.Backend);
        s.Backend.Device.Should().BeSameAs(device, "the hardware's guid keeps its record");
        device.Id.Should().Be(id);
        device.IsDeviceConnected.Should().BeTrue();
        device.ConnectionCount.Should().Be(2);
        s.Host.Tick(Rig.Dt);
        s.Value.Should().BeApproximately(0.5f, 1e-6f, "the same user reads it again");
        events.Should().Equal((id, false), (id, true));
    }
}
