using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A project's backend or output that throws (Step 7, decision D8): the call counts as not made, as the existing
/// conventions say for each (an event not taken, a device not described, a command not sent), the other backends,
/// devices and users go on, and the failure is logged once per run (D9). Attaching and detaching keep their direct
/// contracts (an exception from <see cref="InputBackend.Attached"/> still reaches the caller of AddBackend).
/// </summary>
[Collection("Godot")]
public sealed class BackendOutputFaultTests
{
    private sealed class Boom : System.Exception
    {
        public Boom(string message) : base(message) { }
    }

    private static InputEventJoypadButton Button(JoyButton b, bool down, int device = 0) => new() { ButtonIndex = b, Pressed = down, Device = device };

    private sealed class EventBackend : InputBackend
    {
        private readonly string _name;
        public EventBackend(string name) { _name = name; }
        public override string Name => _name;
        public bool Fail, Take;
        public int Seen;
        public override bool HandleEvent(InputEvent e)
        {
            Seen++;
            if (Fail) throw new Boom(_name + " handle");
            return Take;
        }
    }

    private sealed class DeviceBackend : InputBackend
    {
        private readonly string _name;
        public DeviceBackend(string name) { _name = name; }
        public override string Name => _name;
        public override string Namespace => _name;
        public bool FailPoll, FailDescribe, FailRumble, FailForce;
        public int Polls, Rumbles, Forces;
        public float Pending = -1;
        public InputDeviceInfo Device;
        public override void Attached() => Device = AddDevice(_name, 0, "Dev " + _name, _name + "-guid");
        public override void Poll(double delta)
        {
            Polls++;
            if (Pending >= 0) { SetControl(_name, 0, "press", Pending); Pending = -1; }
            if (FailPoll) throw new Boom(_name + " poll");
        }
        public override InputDeviceLayout DescribeDevice(InputDeviceInfo device)
            => FailDescribe ? throw new Boom(_name + " describe") : new InputDeviceLayout(_name, System.Array.Empty<InputControlDescriptor>());
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
        {
            Rumbles++;
            if (FailRumble && weak > 0f) throw new Boom(_name + " rumble");
        }
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
        {
            Forces++;
            if (FailForce && force.Spring > 0f) throw new Boom(_name + " force");
        }
    }

    private sealed class Output : IHapticsOutput, IForceFeedbackOutput, IAdaptiveTriggerOutput
    {
        public bool FailStart, FailStop, FailForce, FailTriggers, FailLight;
        public int Starts, Stops;
        public void StartJoypad(int device, float weak, float strong, float seconds)
        {
            Starts++;
            if (FailStart) throw new Boom("start");
        }
        public void StopJoypad(int device)
        {
            Stops++;
            if (FailStop) throw new Boom("stop");
        }
        public void SetJoypadLight(int device, Color color) { if (FailLight) throw new Boom("light"); }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
        public void SetForceFeedback(int device, ForceFeedback force) { if (FailForce && force.Spring > 0f) throw new Boom("force"); }
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
        {
            if (FailTriggers && resistance.Mode != TriggerResistanceMode.Off) throw new Boom("triggers");
        }
    }

    private static (EnhancedInput Host, InputUser User, Output Output) PadHost()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        host.NotifyJoypadConnection(0, true, "fault-guid", "fault-serial", "DualSense Wireless Controller");
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
        var output = new Output();
        user.State.Runtime.HapticsOutput = output;
        return (host, user, output);
    }

    // --- HandleEvent ----------------------------------------------------------------------------------------------

    [Fact]
    public void ABackendThatFailsOnAnEvent_HasNotTakenIt_TheOtherBackendsAndTheUsersStillGetIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        var failing = new EventBackend("fails") { Fail = true };
        var next = new EventBackend("next");
        try
        {
            host.NotifyJoypadConnection(0, true, "ev-guid", "ev-serial", "Xbox Controller");
            var jump = Make.Action("bo_jump");
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
            user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
            host.AddBackend(failing);
            host.AddBackend(next);
            host.FeedEvent(Button(JoyButton.A, true));
            host.Tick(Rig.Dt);
            Assert.Equal(1, next.Seen);
            Assert.True(user.IsTriggered(jump), "the user got the event");

            for (int i = 0; i < 200; i++) host.FeedEvent(Button(JoyButton.A, i % 2 == 1));
            Assert.Equal(1, host.BackendFaults.Logged);

            next.Take = true;   // a backend that does take it still takes it
            host.FeedEvent(Button(JoyButton.A, false));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump), "the release was taken by the second backend");

            failing.Fail = false;
            host.FeedEvent(Button(JoyButton.B, true));
            Assert.Equal(1, host.BackendFaults.Recoveries);
        }
        finally { host.Free(); }
    }

    // --- Poll and DescribeDevice ----------------------------------------------------------------------------------

    [Fact]
    public void APollThatKeepsFailing_IsLoggedOnce_AndAnotherBackendKeepsReporting()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        var a = new DeviceBackend("fa");
        var b = new DeviceBackend("fb");
        try
        {
            var pressB = Make.Action("bo_b", ActionValueKind.Axis1D);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            user.PushContext(Make.Context("game", Make.Bind(pressB, InputSource.ForDeviceControl("fb", "press"))));
            host.AddBackend(a);
            host.AddBackend(b);
            a.FailPoll = true;
            for (int i = 0; i < 1_000; i++)
            {
                if (i == 500) b.Pending = 0.5f;
                host.Tick(Rig.Dt);
            }
            Assert.Equal(1_000, a.Polls);
            Assert.Equal(0.5f, user.Read(pressB).AsFloat());
            Assert.Equal(1, host.BackendFaults.Logged);
            Assert.Equal(0, host.BackendFaults.Recoveries);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void APollFault_IsNotTakenForRecovered_WhenTheSameBackendDescribesADevice()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        var a = new DeviceBackend("fd");
        try
        {
            host.AddBackend(a);
            a.FailPoll = true;
            host.Tick(Rig.Dt);
            Assert.NotNull(a.Device.Layout);   // DescribeDevice works
            host.Tick(Rig.Dt);
            Assert.Equal(1, host.BackendFaults.Logged);
            Assert.Equal(0, host.BackendFaults.Recoveries);
            a.FailPoll = false;
            host.Tick(Rig.Dt);
            Assert.Equal(1, host.BackendFaults.Recoveries);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADescriptionThatFails_IsTheDefault_NotDescribed_AndLoggedOnce()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        var a = new DeviceBackend("fe") { FailDescribe = true };
        try
        {
            host.AddBackend(a);
            for (int i = 0; i < 50; i++) Assert.Null(a.Device.Layout);
            Assert.Equal(1, host.BackendFaults.Logged);
            var entry = DiagnosticsReport.FromInfo(a.Device);   // the report still lists the device
            Assert.Null(entry.Layout);
            a.FailDescribe = false;
            Assert.NotNull(a.Device.Layout);
            Assert.Equal(1, host.BackendFaults.Recoveries);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RemovingABackend_ForgetsItsFailures()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            for (int i = 0; i < 10; i++)
            {
                var a = new DeviceBackend("fr") { FailPoll = true };
                host.AddBackend(a);
                host.Tick(Rig.Dt);
                Assert.Equal(1, host.BackendFaults.Kept);
                host.RemoveBackend(a);
                Assert.Equal(0, host.BackendFaults.Kept);
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnAttachThatThrows_StillReachesTheCaller()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var backend = new FailingAttach();
            Assert.Throws<Boom>(() => host.AddBackend(backend));
            Assert.Null(backend.Host);
        }
        finally { host.Free(); }
    }

    private sealed class FailingAttach : InputBackend
    {
        public override string Name => "attach";
        public override void Attached() => throw new Boom("attach");
    }

    // --- Haptic outputs -------------------------------------------------------------------------------------------

    [Fact]
    public void AHapticStartThatThrows_OnAConnectedPad_LeavesTheCallerAndTheTicks_AndIsLoggedOnce()
    {
        var (host, user, output) = PadHost();
        try
        {
            var jump = Make.Action("bo_jump2");
            var other = host.CreateUser(InputRoute.Manual());
            other.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            output.FailStart = true;
            var handle = user.Haptics.Rumble(0.5f, 0.5f, 10f);   // at 95d80fa5 this threw out of Rumble
            Assert.NotNull(handle);
            Assert.Equal(1, output.Starts);
            other.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 300; i++) host.Tick(Rig.Dt);   // at 95d80fa5 every refresh threw out of the tick
            Assert.True(output.Starts > 5, "the refresh still sends the effect");
            Assert.True(other.IsTriggered(jump));
            var log = user.State.Runtime.OutputFaultLog;
            Assert.Equal(1, log.Logged);

            output.FailStart = false;
            host.Tick(Rig.Dt * 20);
            Assert.Equal(1, log.Recoveries);
            user.Haptics.StopRumble();
            Assert.True(output.Stops > 0, "the motors are stopped");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AForceOrResistanceThatThrows_IsNotSent_AndTheOtherCommandsGoOn()
    {
        var (host, user, output) = PadHost();
        try
        {
            output.FailForce = true;
            output.FailTriggers = true;
            Assert.False(user.Haptics.SetForceFeedback(new ForceFeedback { Spring = 0.5f }));
            Assert.False(user.Haptics.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Feedback(0.3f, 0.8f)));
            Assert.Equal(1, user.State.Runtime.SetJoypadLight(Colors.Red));   // other commands to the same output
            Assert.Equal(2, user.State.Runtime.OutputFaultLog.Logged);       // one per operation
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ABackendDevicesRumbleOrForceThatThrows_LeavesTheTicks()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        var wheel = new DeviceBackend("fw") { FailRumble = true, FailForce = true };
        try
        {
            host.AddBackend(wheel);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            host.Tick(Rig.Dt);
            Assert.NotNull(user.Haptics.Rumble(0.5f, 0.5f, 10f));
            for (int i = 0; i < 300; i++) host.Tick(Rig.Dt);
            Assert.True(wheel.Rumbles > 5);
            Assert.False(user.Haptics.SetForceFeedback(new ForceFeedback { Spring = 0.5f }));
            Assert.Equal(2, user.State.Runtime.OutputFaultLog.Logged);
            user.Haptics.StopRumble();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AStopThatKeepsFailing_IsTriedAgainEachTick_ButLoggedOnce()
    {
        var (host, user, output) = PadHost();
        try
        {
            user.Haptics.Rumble(0.5f, 0.5f, 10f);
            host.Tick(Rig.Dt);
            output.FailStop = true;
            user.Haptics.StopRumble();
            int stops = output.Stops;
            for (int i = 0; i < 100; i++) host.Tick(Rig.Dt);
            Assert.True(output.Stops > stops + 50, "the pending stop is tried again (as at 95d80fa5)");
            Assert.Equal(1, user.State.Runtime.OutputFaultLog.Logged);
            output.FailStop = false;
            host.Tick(Rig.Dt);
            Assert.Equal(1, user.State.Runtime.OutputFaultLog.Recoveries);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ReplacingTheOutput_ForgetsItsFailures()
    {
        var (host, user, output) = PadHost();
        try
        {
            output.FailLight = true;
            Assert.Equal(0, user.State.Runtime.SetJoypadLight(Colors.Red));
            Assert.Equal(1, user.State.Runtime.OutputFaultLog.Kept);
            user.State.Runtime.HapticsOutput = new Output();
            Assert.Equal(0, user.State.Runtime.OutputFaultLog.Kept);
        }
        finally { host.Free(); }
    }
}
