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

    // A device as the routing API gives it addresses the pad under its current index, reaches only the user's own pads,
    // and is skipped once disconnected (never sent to whatever pad takes its old index).
    [Fact]
    public void DeviceOverloads_FollowThePadsCurrentIndex_AndSkipOthersAndDisconnected()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "DualSense Wireless Controller");
            var pad0 = host.GetJoypadDevice(0);
            var pad1 = host.GetJoypadDevice(1);
            var a = host.CreateUser(InputRoute.ForDevices(pad1));
            var recorder = new Recorder();
            a.Haptics.Output = recorder;

            Assert.NotNull(a.Haptics.Rumble(pad1, 0.5f, 0.5f, 10f));
            Assert.True(a.Haptics.SetLight(pad1, Colors.Red));
            host.Tick(Rig.Dt);
            Assert.Contains("start 1", recorder.Calls);
            Assert.Contains("light 1", recorder.Calls);

            recorder.Calls.Clear();
            Assert.Null(a.Haptics.Play(pad0, HapticEffect.Constant(1f, 1f, 1f)));   // not a's: no handle at all
            host.Tick(Rig.Dt);
            Assert.DoesNotContain("start 0", recorder.Calls);   // pad 0 is not a's

            Assert.True(a.Haptics.StopRumble(pad1));
            Assert.Contains("stop 1", recorder.Calls);

            recorder.Calls.Clear();
            host.NotifyJoypadConnection(1, false);
            Assert.Null(a.Haptics.Rumble(pad1, 1f, 1f, 1f));       // disconnected: skipped, not "every pad"
            Assert.Null(a.Haptics.Play(pad1, HapticEffect.Constant(1f, 1f, 1f)));
            Assert.False(a.Haptics.SetLight(pad1, Colors.Blue));
            Assert.DoesNotContain(recorder.Calls, c => c.StartsWith("light"));
            Assert.Throws<ArgumentNullException>(() => a.Haptics.Rumble((InputDeviceInfo)null, 1f, 1f, 1f));
        }
        finally { host.Free(); }
    }

    // Two hosts can each have a pad at index 0: another host's device object never reaches this host's pad.
    [Fact]
    public void DeviceOverloads_RejectAnotherHostsDevice()
    {
        var hostA = new EnhancedInput { TickMode = TickMode.Manual };
        var hostB = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            hostA.NotifyJoypadConnection(0, true, "guid-a", "serial-a", "DualSense Wireless Controller");
            hostB.NotifyJoypadConnection(0, true, "guid-b", "serial-b", "DualSense Wireless Controller");
            var user = hostB.CreateUser(InputRoute.ForDevices(hostB.GetJoypadDevice(0)));
            var recorder = new Recorder();
            user.Haptics.Output = recorder;
            var foreign = hostA.GetJoypadDevice(0);

            Assert.Null(user.Haptics.Rumble(foreign, 1f, 1f, 1f));
            Assert.Null(user.Haptics.Play(foreign, HapticEffect.Constant(1f, 1f, 1f)));
            Assert.False(user.Haptics.SetLight(foreign, Colors.Red));
            Assert.Null(user.Haptics.rumble_on(foreign, 1f, 1f, 1f));
            hostB.Tick(Rig.Dt);
            Assert.Empty(recorder.Calls);
            Assert.NotNull(user.Haptics.Rumble(hostB.GetJoypadDevice(0), 1f, 1f, 1f));   // its own pad at the same index
        }
        finally
        {
            hostA.Free();
            hostB.Free();
        }
    }

    // A pad that comes back under another index is followed there; whatever took its old index is never reached.
    [Fact]
    public void DeviceOverload_FollowsAReconnectedPad_AndNeverReachesItsOldIndex()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(1);
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            var recorder = new Recorder();
            user.Haptics.Output = recorder;

            host.NotifyJoypadConnection(1, false);
            host.NotifyJoypadConnection(1, true, "guid-2", "serial-2", "DualSense Wireless Controller");   // another pad, at the old index
            Assert.Null(user.Haptics.Rumble(pad, 1f, 1f, 10f));
            host.Tick(Rig.Dt);
            Assert.DoesNotContain("start 1", recorder.Calls);

            host.NotifyJoypadConnection(2, true, "guid-1", "serial-1", "DualSense Wireless Controller");   // the user's pad, back at 2
            Assert.Equal(2, pad.Index);
            Assert.NotNull(user.Haptics.Rumble(pad, 1f, 1f, 10f));
            host.Tick(Rig.Dt);
            Assert.Contains("start 2", recorder.Calls);
            Assert.DoesNotContain("start 1", recorder.Calls);
        }
        finally { host.Free(); }
    }

    // Called by name, as a script does: a command reaches every device of the user's, its _on form one device.
    [Fact]
    public void SnakeCaseForms_CalledByName_TakeTheDevice()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "DualSense Wireless Controller");
            var pad1 = host.GetJoypadDevice(1);
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0), pad1));
            var recorder = new Recorder();
            user.Haptics.Output = recorder;
            Assert.True(user.Haptics.Call("set_light_on", pad1, Colors.Red).AsBool());
            Assert.Contains("light 1", recorder.Calls);
            Assert.DoesNotContain("light 0", recorder.Calls);
            Assert.True(user.Haptics.Call("stop_rumble_on", pad1).AsBool());
            recorder.Calls.Clear();
            Assert.True(user.Haptics.Call("set_light", Colors.Blue).AsBool());
            Assert.Contains("light 0", recorder.Calls);
            Assert.Contains("light 1", recorder.Calls);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GdscriptNullDevice_IsAnError_NotEveryPad()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
            var recorder = new Recorder();
            user.Haptics.Output = recorder;
            Assert.Null(user.Haptics.rumble_on(null, 1f, 1f, 1f));
            Assert.Null(user.Haptics.play_on(null, HapticEffect.Constant(1f, 1f, 1f), 1f, false));
            Assert.False(user.Haptics.set_light_on(null, Colors.Red));
            host.Tick(Rig.Dt);
            Assert.Empty(recorder.Calls);
            Assert.NotNull(user.Haptics.rumble(1f, 1f, 1f));   // every device is the command without _on
            host.Tick(Rig.Dt);
            Assert.Contains("start 0", recorder.Calls);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GdscriptDeviceForms_TakeADevice_AndSkipADisconnectedOne()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
            var pad0 = host.GetJoypadDevice(0);
            var a = host.CreateUser(InputRoute.ForDevices(pad0));
            var recorder = new Recorder();
            a.Haptics.Output = recorder;

            Assert.NotNull(a.Haptics.rumble_on(pad0, 0.5f, 0.5f, 10f));
            host.Tick(Rig.Dt);
            Assert.Contains("start 0", recorder.Calls);
            Assert.True(a.Haptics.stop_rumble());
            Assert.Contains("stop 0", recorder.Calls);
            Assert.True(a.Haptics.set_light_on(pad0, Colors.Red));
            Assert.Contains("light 0", recorder.Calls);
            host.NotifyJoypadConnection(0, false);
            Assert.Null(a.Haptics.rumble_on(pad0, 1f, 1f, 1f));
            Assert.False(a.Haptics.set_light_on(pad0, Colors.Red));
        }
        finally { host.Free(); }
    }

    // Two systems playing the same effect get their own instances, in C# and in GDScript: one stops without the other.
    [Fact]
    public void Handles_AreIndividual_InBothLanguages()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
            var pad0 = host.GetJoypadDevice(0);
            var user = host.CreateUser(InputRoute.ForDevices(pad0));
            user.Haptics.Output = new Recorder();
            var engine = HapticEffect.Constant(0.5f, 0.5f, 1f);

            var first = user.Haptics.Play(engine, loop: true);
            var second = user.Haptics.play(engine, 1f, true);
            Assert.NotSame(first, second);
            Assert.Null(first.Device);                          // every device of the user's
            Assert.Same(pad0, user.Haptics.Play(pad0, engine).Device);
            second.set_strength(2f);
            Assert.Equal(1f, second.get_strength());            // clamped
            second.stop();
            Assert.False(second.is_playing());
            Assert.True(first.IsPlaying);
            Assert.Contains(first, user.Haptics.Playing);
            Assert.DoesNotContain(second, user.Haptics.Playing);
            Assert.Equal(2, user.Haptics.ScriptArray<HapticHandle>("get_playing").Count);

            user.Haptics.StopEffect(engine);                    // every instance of the effect, whoever played it
            Assert.False(first.IsPlaying);
            Assert.Empty(user.Haptics.Playing);
            first.Stop();                                       // once stopped, nothing more

            var scope = user.CreateScope();
            var looping = scope.PlayHaptic(engine, loop: true);
            var oneShot = scope.play_haptic(engine, 1f, false);
            Assert.True(looping.IsPlaying && oneShot.IsPlaying);
            scope.Release();                                    // a scope stops what it played
            Assert.False(looping.IsPlaying);
            Assert.False(oneShot.IsPlaying);
            Assert.Empty(user.Haptics.Playing);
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
            Assert.Equal(new[] { host.GetJoypadDevice(1) }, user.ControlSchemes.GetUsableDevices().Where(d => d.IsJoypad));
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
            var needsPad = new InputControlScheme { Id = "pad", RequiredDevices = DeviceKinds.Joypad };
            var needsKeys = new InputControlScheme { Id = "keys", RequiredDevices = DeviceKinds.KeyboardMouse };

            Assert.False(windowUser.ControlSchemes.RequiredDevicesAvailable(needsPad), "another user's pad is no pad of its own");
            Assert.True(windowUser.ControlSchemes.RequiredDevicesAvailable(needsKeys));
            Assert.Contains(windowUser.ControlSchemes.GetUsableDevices(), d => d.Kind == InputDeviceKind.KeyboardMouse);
            Assert.True(padUser.ControlSchemes.RequiredDevicesAvailable(needsPad));
            Assert.False(padUser.ControlSchemes.RequiredDevicesAvailable(needsKeys));

            host.NotifyJoypadConnection(0, false);
            Assert.Contains(pad, padUser.ControlSchemes.GetOwnedDevices());          // claimed: still its own while unplugged
            Assert.Contains(pad.Id, padUser.ControlSchemes.OwnedDeviceIds);
            Assert.DoesNotContain(pad, padUser.ControlSchemes.GetUsableDevices());   // but not usable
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

    // One physical pad, as the hardware sees it: what was last sent to its motors, triggers and wheel.
    private sealed class Pad : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public readonly Dictionary<int, (float Weak, float Strong)> Motors = new();
        public readonly Dictionary<(int, TriggerSide), TriggerResistance> Triggers = new();
        public readonly Dictionary<int, ForceFeedback> Forces = new();
        public bool Throws;
        public void StartJoypad(int device, float weak, float strong, float seconds) { Fail(); Motors[device] = (weak, strong); }
        public void StopJoypad(int device) { Fail(); Motors[device] = (0f, 0f); }
        public void SetJoypadLight(int device, Color color) => Fail();
        public void VibrateHandheld(int milliseconds, float amplitude) { }
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance) { Fail(); Triggers[(device, side)] = resistance; }
        public void SetForceFeedback(int device, ForceFeedback force) { Fail(); Forces[device] = force; }
        public float Strong(int device) => Motors.TryGetValue(device, out var m) ? m.Strong : 0f;
        private void Fail() { if (Throws) throw new InvalidOperationException("the output failed"); }
    }

    // Two users share one pad: its outputs are its output owner's, the first of its users. The other's effects are
    // kept but not sent, and its stops never touch the owner's motors; when the owner closes, the other drives the pad.
    [Fact]
    public void ASharedPad_HasOneOutputOwner_TheFirstOfItsUsers()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-s", "serial-s", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            Assert.True((pad.HardwareFeatures & ControllerFeatures.AdaptiveTriggers) != 0, "a pad with adaptive triggers");
            var output = new Pad();
            var a = host.CreateUser(InputRoute.ForDevices(pad).Shared());
            var b = host.CreateUser(InputRoute.ForDevices(pad).Shared());
            a.Haptics.Output = output;
            b.Haptics.Output = output;

            b.Haptics.Rumble(0f, 0.8f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(0f, output.Strong(0));   // b is not the pad's output owner: its effect waits
            Assert.Single(b.Haptics.Playing);
            a.Haptics.Rumble(0f, 0.3f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(0.3f, output.Strong(0), 3);

            b.Haptics.StopRumble();               // b's stop is b's: the owner's motor keeps running
            host.Tick(Rig.Dt);
            Assert.Equal(0.3f, output.Strong(0), 3);
            b.Haptics.Rumble(0f, 0.8f, 10f);

            b.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.2f, 0.9f));
            b.Haptics.SetForceFeedback(ForceFeedback.Centering());
            Assert.Empty(output.Triggers);         // persistent outputs are the owner's too
            Assert.Empty(output.Forces);
            a.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.1f, 0.5f));
            a.Haptics.SetForceFeedback(ForceFeedback.Centering(0.4f));
            Assert.Equal(TriggerResistanceMode.Feedback, output.Triggers[(0, TriggerSide.Left)].Mode);
            Assert.Equal(0.4f, output.Forces[0].Spring, 3);

            a.Close();                             // the owner's outputs stop with it; b drives the pad from now on
            Assert.Equal(TriggerResistanceMode.Off, output.Triggers[(0, TriggerSide.Left)].Mode);
            Assert.Equal(ForceFeedback.None, output.Forces[0]);
            host.Tick(Rig.Dt);
            Assert.Equal(0.8f, output.Strong(0), 3);
        }
        finally { host.Free(); }
    }

    // A pad transferred from an action callback: the old owner's outputs on it stop when the step ends (rule 8), and
    // the new user drives it.
    [Fact]
    public void APadTransferredFromACallback_StopsTheOldUsersOutputs()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-t", "serial-t", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            var output = new Pad();
            var jump = Make.Action("jump");
            var a = host.CreateUser(InputRoute.ForDevices(pad));
            var b = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR));   // a device route: it can be given the pad
            a.Haptics.Output = output;
            b.Haptics.Output = output;
            a.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
            a.Haptics.Rumble(0f, 0.6f, 10f);
            a.Haptics.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.6f, 1f));
            a.Haptics.SetForceFeedback(ForceFeedback.Centering());
            host.Tick(Rig.Dt);
            Assert.Equal(0.6f, output.Strong(0), 3);
            a.On(jump, ActionEvents.Started, _ => host.TransferDevice(pad, b));

            host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            host.Tick(Rig.Dt);
            Assert.Equal(0f, output.Strong(0));
            Assert.Equal(TriggerResistanceMode.Off, output.Triggers[(0, TriggerSide.Right)].Mode);
            Assert.Equal(ForceFeedback.None, output.Forces[0]);
            b.Haptics.Rumble(0f, 0.9f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(0.9f, output.Strong(0), 3);
        }
        finally { host.Free(); }
    }

    // An output that throws while the user closes: the close completes all the same (Closed raised, the world lets go
    // of the user), and the failure is reported, not left half torn down.
    [Fact]
    public void AnOutputThatThrows_DoesNotStopAUserClosing()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-x", "serial-x", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            var output = new Pad();
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            user.Haptics.Output = output;
            user.Haptics.Rumble(0f, 0.5f, 10f);
            user.Haptics.SetForceFeedback(ForceFeedback.Centering());
            host.Tick(Rig.Dt);
            var id = user.Id;
            int closed = 0, hostClosed = 0;
            user.Closed += () => closed++;
            host.UserClosed += _ => hostClosed++;
            output.Throws = true;   // from here every command fails, the cut-off tick's too
            user.Close();
            Assert.Equal(1, closed);
            Assert.Equal(1, hostClosed);
            Assert.False(user.IsOpen);
            Assert.Null(host.GetUser(id));
            Assert.Empty(host.Users);
        }
        finally { host.Free(); }
    }

    // The output owner of a shared pad changes (an older user starts reading it) and the old owner's output throws as it
    // is stopped: the route change completes and is announced, and the new owner drives the pad.
    [Fact]
    public void AThrowingOutputAtAHandover_DoesNotStopARouteChange()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-h", "serial-h", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            var older = host.CreateUser(InputRoute.Manual());
            var owner = host.CreateUser(InputRoute.ForDevices(pad).Shared());
            var failing = new Pad();
            var good = new Pad();
            owner.Haptics.Output = failing;
            older.Haptics.Output = good;
            owner.Haptics.Rumble(0f, 0.5f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(0.5f, failing.Strong(0), 3);
            int changed = 0;
            older.RouteChanged += _ => changed++;
            failing.Throws = true;
            older.SetRoute(InputRoute.ForDevices(pad).Shared());   // older: it drives the pad from now on
            Assert.Equal(1, changed);
            older.Haptics.Rumble(0f, 0.7f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(0.7f, good.Strong(0), 3);
        }
        finally { host.Free(); }
    }

    // The host leaves the tree, then is deleted: what its users started on their pads stops, as for its players.
    [Fact]
    public void AHostLeavingTheTree_StopsItsUsersOutputs()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(host);
            host.NotifyJoypadConnection(0, true, "guid-e", "serial-e", "DualSense Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            var output = new Pad();
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            user.Haptics.Output = output;
            user.Haptics.Rumble(0f, 0.6f, 10f);
            user.Haptics.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.1f, 0.5f));
            user.Haptics.SetForceFeedback(ForceFeedback.Centering());
            host.Tick(Rig.Dt);
            Assert.Equal(0.6f, output.Strong(0), 3);

            tree.Root.RemoveChild(host);
            Assert.Equal(0f, output.Strong(0));
            Assert.Equal(TriggerResistanceMode.Off, output.Triggers[(0, TriggerSide.Left)].Mode);
            Assert.Equal(ForceFeedback.None, output.Forces[0]);
        }
        finally
        {
            host.GetParent()?.RemoveChild(host);
            host.Free();
        }
    }

    // The host's connection signal is raised after the users' devices follow the change: a handler finds a pad that
    // just connected its user's, and one that just went no one's.
    [Fact]
    public void AConnectionHandler_FindsTheUsersDevicesUpToDate()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            var seen = new List<string>();
            host.DeviceConnectionChanged += (id, connected) => seen.Add($"{connected} {user.Sensors.MayUseJoypad(0)}");
            host.NotifyJoypadConnection(0, true, "guid-c", "serial-c", "Pad");
            host.NotifyJoypadConnection(0, false);
            Assert.Equal(new[] { "True True", "False False" }, seen);
        }
        finally { host.Free(); }
    }
}
