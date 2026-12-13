using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The output-safety release contract (SECURITY.md, "Output safety"; docs/extensions.md): whatever a user leaves running
/// (pad motors, trigger rumble, adaptive trigger resistance, force feedback, a backend device's rumble and force) is
/// stopped when the device disconnects, the application loses focus or is suspended, the user is closed or loses the
/// device, or the host is freed — also when the output's first stop throws. Every output kind is tried against every
/// event, so a new output or a new way to lose a device has one row to add.
/// </summary>
[Collection("Godot")]
public sealed class OutputCleanupContractTests
{
    public enum Output { PadMotors, TriggerRumble, Resistance, PadForce, BackendRumble, BackendForce }

    public enum Ending { Disconnect, FocusOut, Suspended, UserClosed, RouteChanged, HostFreed }

    public static IEnumerable<object[]> Matrix =>
        from output in System.Enum.GetValues<Output>()
        from ending in System.Enum.GetValues<Ending>()
        from failFirstStop in new[] { false, true }
        where !(failFirstStop && ending == Ending.HostFreed && output is Output.BackendRumble or Output.BackendForce)   // a backend leaves with its host
        select new object[] { output, ending, failFirstStop };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void WhateverIsRunning_IsStopped_WhenItsDeviceOrUserOrHostGoes(Output output, Ending ending, bool failFirstStop)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var pad = new PadSink { FailFirstStop = failFirstStop };
        var wheel = new WheelBackend { FailFirstStop = failFirstStop };
        try
        {
            bool backend = output is Output.BackendRumble or Output.BackendForce;
            InputUser user;
            if (backend)
            {
                host.AddBackend(wheel);
                user = host.CreateUser(InputRoute.ForDevices(wheel.Device));
            }
            else
            {
                host.NotifyJoypadConnection(0, true, "cleanup-guid", "cleanup-serial", PadName(output));
                user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
                user.State.Runtime.HapticsOutput = pad;
            }
            var runtime = user.State.Runtime;
            switch (output)
            {
                case Output.PadMotors: runtime.Rumble(1f, 1f, 60f); break;
                case Output.TriggerRumble: runtime.PlayHaptic(new HapticEffect { Weak = 0f, Strong = 0f, TriggerLeft = 1f, TriggerRight = 1f, Duration = 60f, Handheld = false }); break;
                case Output.Resistance: runtime.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.2f, 1f)); break;
                case Output.PadForce: runtime.SetForceFeedback(new ForceFeedback { Spring = 0.7f }); break;
                case Output.BackendRumble: runtime.Rumble(1f, 1f, 60f); break;
                case Output.BackendForce: runtime.SetForceFeedback(new ForceFeedback { Spring = 0.7f }); break;
            }
            host.Tick(Rig.Dt);
            Assert.True(backend ? wheel.Active(output) : pad.Active(output), $"{output} is running before {ending}");

            switch (ending)
            {
                case Ending.Disconnect:
                    if (backend) wheel.Unplug();
                    else host.NotifyJoypadConnection(0, false, "cleanup-guid", "cleanup-serial", PadName(output));
                    break;
                case Ending.FocusOut: host._Notification((int)Node.NotificationApplicationFocusOut); break;
                case Ending.Suspended: host._Notification((int)Node.NotificationApplicationPaused); break;
                case Ending.UserClosed: user.Close(); break;
                case Ending.RouteChanged: user.SetRoute(InputRoute.Manual()); break;
                case Ending.HostFreed: host.Free(); break;
            }
            if (GodotObject.IsInstanceValid(host))
                for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);   // a failed stop is retried

            Assert.False(backend ? wheel.Active(output) : pad.Active(output), $"{output} is stopped after {ending}{(failFirstStop ? " (its first stop threw)" : "")}");
        }
        finally
        {
            if (GodotObject.IsInstanceValid(host)) host.Free();
            ExtensionFaults.Clear();
        }
    }

    // Impulse triggers are an Xbox pad's; adaptive resistance a DualSense's.
    private static string PadName(Output output) => output == Output.TriggerRumble ? "Xbox Wireless Controller" : "DualSense Wireless Controller";

    private sealed class PadSink : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public bool FailFirstStop;
        private bool _failed;
        private bool _motors, _triggers, _resistance, _force;

        public bool Active(Output output) => output switch
        {
            Output.PadMotors => _motors,
            Output.TriggerRumble => _triggers,
            Output.Resistance => _resistance,
            _ => _force,
        };

        private void MaybeFail()
        {
            if (!FailFirstStop || _failed) return;   // the first stop of something running throws
            _failed = true;
            throw new System.InvalidOperationException("the first stop fails");
        }

        public void StartJoypad(int device, float weak, float strong, float seconds)
        {
            if (weak <= 0f && strong <= 0f) { if (_motors) MaybeFail(); _motors = false; return; }
            _motors = true;
        }
        public void StopJoypad(int device) { if (_motors) MaybeFail(); _motors = false; }
        public void StartTriggers(int device, float left, float right, float seconds)
        {
            if (left <= 0f && right <= 0f) { if (_triggers) MaybeFail(); _triggers = false; return; }
            _triggers = true;
        }
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance)
        {
            if (resistance.Mode == TriggerResistanceMode.Off) { if (_resistance) MaybeFail(); _resistance = false; return; }
            _resistance = true;
        }
        public void SetForceFeedback(int device, ForceFeedback force)
        {
            if (force.Equals(ForceFeedback.None)) { if (_force) MaybeFail(); _force = false; return; }
            _force = true;
        }
        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
    }

    private sealed class WheelBackend : InputBackend
    {
        public bool FailFirstStop;
        private bool _failed;
        private bool _rumble, _force;
        public InputDeviceInfo Device { get; private set; }
        public override string Name => "Cleanup wheel";

        public bool Active(Output output) => output == Output.BackendRumble ? _rumble : _force;

        public override void Attached() => Device = AddDevice("wheel", 0, Name, "cleanup-wheel", ControllerFeatures.Rumble);
        public void Unplug() => RemoveDevice("wheel", 0);

        private void MaybeFail()
        {
            if (!FailFirstStop || _failed) return;   // the first stop of something running throws
            _failed = true;
            throw new System.InvalidOperationException("the first stop fails");
        }

        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
        {
            if (weak <= 0f && strong <= 0f) { if (_rumble) MaybeFail(); _rumble = false; return; }
            _rumble = true;
        }
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force)
        {
            if (force.Equals(ForceFeedback.None)) { if (_force) MaybeFail(); _force = false; return; }
            _force = true;
        }
    }
}
