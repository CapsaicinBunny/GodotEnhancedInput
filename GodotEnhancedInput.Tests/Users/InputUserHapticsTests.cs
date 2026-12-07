using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4: a user's Haptics (api-proposal.md §2.3). Effects reach only the devices the user's route gives
/// it, and stop when the user loses a device or closes, through the world's ownership of the device.
/// </summary>
[Collection("Godot")]
public sealed class InputUserHapticsTests
{
    private sealed class Recorder : IHapticsOutput
    {
        public readonly List<string> Calls = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add("handheld");
    }

    [Fact]
    public void Rumble_ReachesOnlyTheUsersPads_AndStopsWhenAPadGoesElsewhere()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            // A model the registry knows to rumble (an unknown one is left out of haptics).
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Xbox Wireless Controller");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Xbox Wireless Controller");
            var pad0 = host.GetJoypadDevice(0);
            var pad1 = host.GetJoypadDevice(1);
            var a = host.CreateUser(InputRoute.ForDevices(pad0));
            var b = host.CreateUser(InputRoute.ForDevices(pad1));
            var recorder = new Recorder();
            a.Haptics.Output = recorder;

            a.Haptics.Rumble(0.5f, 0.5f, 10f);
            host.Tick(Rig.Dt);
            Assert.Contains("start 0", recorder.Calls);
            Assert.DoesNotContain("start 1", recorder.Calls);   // b's pad is not a's
            Assert.Single(a.Haptics.Playing);

            recorder.Calls.Clear();
            host.TransferDevice(pad0, b);
            host.Tick(Rig.Dt);
            Assert.Contains("stop 0", recorder.Calls);           // the pad went elsewhere: it stops at once
            Assert.Single(a.Haptics.Playing);                    // an effect on all of a's pads goes on: there are just none now

            recorder.Calls.Clear();
            a.Haptics.Rumble(0.5f, 0.5f, 10f);
            host.Tick(Rig.Dt);
            Assert.DoesNotContain(recorder.Calls, c => c.StartsWith("start"));   // a has no pad left

            var recorderB = new Recorder();
            b.Haptics.Output = recorderB;
            b.Haptics.Rumble(1f, 1f, 10f);
            host.Tick(Rig.Dt);
            Assert.Contains("start 0", recorderB.Calls);
            Assert.Contains("start 1", recorderB.Calls);
            recorderB.Calls.Clear();
            b.Close();
            Assert.Contains("stop 0", recorderB.Calls);          // closing the user stops its outputs
            Assert.Contains("stop 1", recorderB.Calls);
            Assert.Empty(b.Haptics.Playing);
            Assert.Throws<ObjectDisposedException>(() => b.Haptics.Rumble(1f, 1f, 1f));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ModesAndSensors_SeeTheUsersPads()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)));
            Assert.True(user.Sensors.MayUseJoypad(1));
            Assert.False(user.Sensors.MayUseJoypad(0));
            Assert.Equal(new[] { host.GetJoypadDevice(1) }, user.Modes.GetUsableDevices().Where(d => d.IsJoypad));
            host.NotifyJoypadConnection(1, false);
            Assert.False(user.Sensors.MayUseJoypad(1), "a disconnected pad is no longer the user's to use");
        }
        finally { host.Free(); }
    }

    // A user's devices are its route's: a claimed pad stays its own while unplugged, another user's pad is no pad of
    // its own, and a window gives it the keyboard and mouse.
    [Fact]
    public void AUsersDevices_AreItsRoutes()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            var pad = host.GetJoypadDevice(0);
            var padUser = host.CreateUser(InputRoute.ForDevices(pad));
            var windowUser = host.CreateUser(InputRoute.ForWindow(window));
            var needsPad = new InputMode { Id = "pad", RequiredDevices = DeviceKinds.Joypad };
            var needsKeys = new InputMode { Id = "keys", RequiredDevices = DeviceKinds.KeyboardMouse };

            Assert.False(windowUser.Modes.RequiredDevicesAvailable(needsPad), "another user's pad is no pad of its own");
            Assert.True(windowUser.Modes.RequiredDevicesAvailable(needsKeys));
            Assert.Contains(windowUser.Modes.GetUsableDevices(), d => d.Kind == InputDeviceKind.KeyboardMouse);
            Assert.True(padUser.Modes.RequiredDevicesAvailable(needsPad));
            Assert.False(padUser.Modes.RequiredDevicesAvailable(needsKeys));

            host.NotifyJoypadConnection(0, false);
            Assert.Contains(pad, padUser.Modes.GetOwnedDevices());          // claimed: still its own while unplugged
            Assert.Contains(pad.Id, padUser.Modes.OwnedDeviceIds);
            Assert.DoesNotContain(pad, padUser.Modes.GetUsableDevices());   // but not usable
        }
        finally { host.Free(); window.Free(); }
    }

    // RouteChanged is raised once the user's runtime knows its new pad: a handler can rumble it.
    [Fact]
    public void ARouteChangedHandler_FindsTheNewPadTheUsers()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            var pad = host.GetJoypadDevice(0);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads).WithoutDevices());
            var other = host.CreateUser(InputRoute.ForDevices(pad));
            bool mayUse = false;
            user.RouteChanged += _ => mayUse = user.Sensors.MayUseJoypad(0);
            host.TransferDevice(pad, user);
            Assert.True(mayUse);
            Assert.False(other.Sensors.MayUseJoypad(0));
        }
        finally { host.Free(); }
    }
}
