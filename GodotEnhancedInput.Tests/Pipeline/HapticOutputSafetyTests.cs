using Godot;

namespace GodotEnhancedInput.Tests;

[Collection("Godot")]
public sealed class HapticOutputSafetyTests
{
    [Fact]
    public void ReplacingTheSinkStopsForceAndResistanceThroughTheOriginalSink()
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var original = new Sink();
            var replacement = new Sink();
            runtime.HapticsOutput = original;
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            runtime.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Feedback(0.3f, 0.8f));
            Assert.Equal(0.5f, original.Spring);
            Assert.Equal(TriggerResistanceMode.Feedback, original.Right);

            runtime.HapticsOutput = replacement;
            host.Free();

            Assert.Equal(0f, original.Spring);
            Assert.Equal(TriggerResistanceMode.Off, original.Right);
            Assert.Equal(0, replacement.ForceCommands);
        }
        finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
    }

    [Fact]
    public void HostTeardownStopsAForceCommandThatAppliedAndThenThrew()
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var output = new Sink { FailStart = true };
            runtime.HapticsOutput = output;
            ExtensionFaults.Clear();
            Assert.Equal(0, runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f }));   // isolated: not counted as sent
            Assert.Contains(ExtensionFaults.Recent, f => f.Slot == ExtensionSlot.Output && f.Exception is InvalidOperationException);
            Assert.Equal(0.5f, output.Spring);

            host.Free();

            Assert.Equal(0f, output.Spring);
            Assert.Equal(1, output.NeutralAttempts);
        }
        finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedStopIsRetriedOnlyOnTheSameDeviceConnection(bool reconnect)
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var output = new Sink { FailStopOnce = true };
            runtime.HapticsOutput = output;
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            runtime.ReleaseAllHapticOutputs();
            Assert.Equal(0.5f, output.Spring);
            Assert.Equal(1, output.NeutralAttempts);

            if (reconnect)
            {
                output.FailStopOnce = true;   // the last try as the pad leaves its user fails too: the stop stays pending
                host.NotifyJoypadConnection(0, false);
                Assert.Equal(2, output.NeutralAttempts);   // tried while it was still the same connection
                host.NotifyJoypadConnection(0, true, "other-guid", "other-serial", "DualSense Wireless Controller");
            }

            runtime.ReleaseAllHapticOutputs();
            Assert.Equal(2, output.NeutralAttempts);   // with a reconnect: never on the new connection
            Assert.Equal(reconnect ? 0.5f : 0f, output.Spring);   // with a reconnect no stop ever went through
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HandoffRetriesATemporaryStopFailureBeforeNotifyingTheNewOwner(bool failBeforeHandoff)
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var recipient = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            var output = new Sink { FailStopOnce = true };
            runtime.HapticsOutput = output;
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            if (failBeforeHandoff) runtime.ReleaseAllHapticOutputs();
            float springAtHandoff = -1f;
            recipient.RouteChanged += _ => springAtHandoff = output.Spring;

            host.TransferDevice(host.GetJoypadDevice(0), recipient);

            Assert.Equal(0f, springAtHandoff);
            Assert.Equal(2, output.NeutralAttempts);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void HostFreeRetriesATemporaryStopFailure()
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var output = new Sink { FailStopOnce = true };
            runtime.HapticsOutput = output;
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });

            host.Free();

            Assert.Equal(2, output.NeutralAttempts);
            Assert.Equal(0f, output.Spring);
        }
        finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
    }

    [Fact]
    public void ReentrantStopDoesNotInterruptRelease()
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var output = new Sink();
            runtime.HapticsOutput = output;
            runtime.Rumble(0.5f, 0.5f, 2f);
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            output.OnStop = runtime.ReleaseAllHapticOutputs;

            runtime.ReleaseAllHapticOutputs();

            Assert.Equal(0f, output.Spring);
            Assert.False(output.IsRumbling);
            Assert.Equal(1, output.RumbleStops);
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(100f)]
    public void RefreshSettingsAlwaysSendABoundedPositiveDuration(float setting)
    {
        var host = new EnhancedInput();
        try
        {
            var runtime = WithPad(host);
            var output = new Sink();
            runtime.HapticsOutput = output;
            runtime.HapticRefreshSeconds = setting;

            runtime.Rumble(0.5f, 0.5f, 2f);

            Assert.True(output.IsRumbling);
            Assert.InRange(output.LastDuration, 0.025f, 2.5f);
        }
        finally { host.Free(); }
    }

    private static InputPlayer WithPad(EnhancedInput host)
    {
        host.NotifyJoypadConnection(0, true, "safety-guid", "safety-serial", "DualSense Wireless Controller");
        return Hosted.Runtime(host, InputRoute.ForDevices(host.GetJoypadDevice(0)));
    }

    private sealed class Sink : IHapticsOutput, IForceFeedbackOutput, IAdaptiveTriggerOutput
    {
        public float Spring { get; private set; }
        public TriggerResistanceMode Right { get; private set; }
        public int ForceCommands { get; private set; }
        public int NeutralAttempts { get; private set; }
        public bool FailStart { get; init; }
        public bool FailStopOnce { get; set; }
        public Action OnStop { get; set; }
        public bool IsRumbling { get; private set; }
        public int RumbleStops { get; private set; }
        public float LastDuration { get; private set; }

        public void StartJoypad(int device, float weak, float strong, float seconds)
        {
            IsRumbling = true;
            LastDuration = seconds;
        }

        public void StopJoypad(int device)
        {
            IsRumbling = false;
            RumbleStops++;
            var callback = OnStop;
            OnStop = null;
            callback?.Invoke();
        }

        public void SetForceFeedback(int device, ForceFeedback force)
        {
            ForceCommands++;
            if (force.Spring == 0f)
            {
                NeutralAttempts++;
                if (FailStopOnce)
                {
                    FailStopOnce = false;
                    throw new InvalidOperationException("Simulated temporary stop failure");
                }
            }
            Spring = force.Spring;
            if (FailStart && Spring != 0f) throw new InvalidOperationException("Simulated send failure after applying force");
        }

        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
        {
            if (side == TriggerSide.Right) Right = resistance.Mode;
        }

        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
    }
}
