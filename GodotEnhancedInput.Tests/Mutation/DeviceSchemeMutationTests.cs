using Godot;

namespace GodotEnhancedInput.Tests.Mutation;

/// <summary>
/// Devices, routes, haptics, control schemes and script samples: cases that no other test pinned, found by the Step 8
/// mutation sample. Each test names the source change it kills and the documented behavior it holds to.
/// </summary>
[Collection("Godot")]
public class DeviceSchemeMutationTests
{
    private const string DualSenseUsb = "030000004c050000e60c000000000000";
    private const string DualSenseBluetooth = "050000004c050000e60c000000000000";

    private static readonly InputControlScheme KeyboardMode = InputControlScheme.Create("Keyboard & mouse", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
    private static readonly InputControlScheme PadMode = InputControlScheme.Create("Gamepad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);

    private sealed class Recorder : IHapticsOutput
    {
        public readonly List<string> Calls = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add("handheld");
    }

    // Kills: MayUseJoypad answering ReceivesUnownedJoypads alone (D02). InputPlayer.ReceivesUnownedJoypads: "When on and
    // JoypadDevices is empty, the player receives joypads nobody owns" — a player given its pads uses only those.
    [Fact]
    public void APlayerGivenItsPads_UsesOnlyThose_ThoughItWouldTakeUnownedPads()
    {
        using var rig = new Rig();
        Assert.True(rig.Player.ReceivesUnownedJoypads);
        Assert.True(rig.Player.MayUseJoypad(1), "control: with no pads of its own it takes any");
        rig.Player.JoypadDevices.Add(0);
        Assert.True(rig.Player.MayUseJoypad(0));
        Assert.False(rig.Player.MayUseJoypad(1), "pad 1 is not one of its pads");
    }

    // Kills: a missing pad with a serial taken back by model alone (D07). FindReturningJoypad: "the same serial number and
    // model if both have serials" — the second of two identical pads lost goes home to its own user, not the first's.
    [Fact]
    public void OfTwoIdenticalPadsLost_TheOneWithTheOtherSerial_GoesToItsOwnUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, DualSenseUsb, "SN-1", "DualSense");
            host.NotifyJoypadConnection(1, true, DualSenseUsb, "SN-2", "DualSense");
            var one = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)), new InputUserOptions { Name = "one" });
            var two = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)), new InputUserOptions { Name = "two" });
            host.NotifyJoypadConnection(0, false);   // lost first
            host.NotifyJoypadConnection(1, false);

            host.NotifyJoypadConnection(3, true, DualSenseBluetooth, "SN-2", "DualSense");
            Assert.Equal(new[] { two }, host.GetDeviceUsers(host.GetJoypadDevice(3)));
            host.NotifyJoypadConnection(4, true, DualSenseBluetooth, "SN-1", "DualSense");
            Assert.Equal(new[] { one }, host.GetDeviceUsers(host.GetJoypadDevice(4)));
        }
        finally { host.Free(); }
    }

    // Kills: PreviousIndex set to the old index although the pad came back where it was (D12). InputDeviceInfo.PreviousIndex:
    // "The index the device had before its last disconnect (−1 if it never moved)."
    [Fact]
    public void APadBackAtItsOwnIndex_HasNoPreviousIndex_OneThatMoved_HasIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(2, true, DualSenseUsb, "SN-5", "DualSense");
            var pad = host.GetJoypadDevice(2);
            Assert.Equal(-1, pad.PreviousIndex);
            host.NotifyJoypadConnection(2, false);
            host.NotifyJoypadConnection(2, true, DualSenseUsb, "SN-5", "DualSense");
            Assert.Same(pad, host.GetJoypadDevice(2));
            Assert.Equal(-1, pad.PreviousIndex);
            host.NotifyJoypadConnection(2, false);
            host.NotifyJoypadConnection(5, true, DualSenseUsb, "SN-5", "DualSense");
            Assert.Same(pad, host.GetJoypadDevice(5));
            Assert.Equal(2, pad.PreviousIndex);   // control: a move is reported
        }
        finally { host.Free(); }
    }

    // Kills: two shared routes both polling the InputMap allowed (D21). InputRoute.WithInputMap: "only one route at a
    // time"; FindConflicts: "one at a time, shared or not".
    [Fact]
    public void TwoSharedRoutes_ThatBothPollTheInputMap_Conflict()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var setInstance = typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!;
        try
        {
            setInstance.Invoke(null, new object[] { host });
            host.CreateUser(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads).Shared().WithInputMap());
            host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).Shared());   // control: shared claims may overlap
            var e = Assert.Throws<InputRouteConflictException>(
                () => host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).Shared().WithInputMap()));
            Assert.Contains(e.Conflicts, c => c.Reason == InputRouteConflictReason.InputMapPolled);
        }
        finally
        {
            host.Free();
            setInstance.Invoke(null, new object[] { instance });
        }
    }

    // Kills: an effect aimed at a pad kept although the pad is no longer the player's (H14). The tick drops "effects whose
    // device is no longer this player's": a standalone player that is given other pads hears of it from no host.
    [Fact]
    public void AnEffectAimedAtAPad_EndsWhenThePlayerNoLongerHasThePad_AndDoesNotResumeWhenItIsBack()
    {
        using var rig = new Rig();
        var recorder = new Recorder();
        rig.Player.HapticsOutput = recorder;
        rig.Player.JoypadDevices.Add(1);
        rig.Player.JoypadDevices.Add(2);
        var aimed = rig.Player.Rumble(0.5f, 0.5f, 0f, device: 1);
        rig.Tick();
        Assert.True(aimed.IsPlaying);

        rig.Player.JoypadDevices.Remove(1);
        rig.Tick();
        Assert.False(aimed.IsPlaying, "pad 1 is no longer the player's");

        recorder.Calls.Clear();
        rig.Player.JoypadDevices.Add(1);
        rig.Tick(2);
        Assert.False(aimed.IsPlaying);
        Assert.DoesNotContain("start 1", recorder.Calls);
    }

    // The same for a user, whose pad the host transfers. HapticHandle.IsPlaying is false "once the device it was aimed at
    // left the user (a disconnect or a transfer)", and the effect does not come back with the pad. (The host's transfer
    // already ends it, so this one does not kill H14.)
    [Fact]
    public void AnEffectAimedAtAPad_EndsWhenThePadIsTransferred_AndDoesNotResumeWhenItReturns()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Xbox Wireless Controller");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Xbox Wireless Controller");
            host.NotifyJoypadConnection(2, true, "guid-2", "serial-2", "Xbox Wireless Controller");
            var pad0 = host.GetJoypadDevice(0);
            var a = host.CreateUser(InputRoute.ForDevices(pad0, host.GetJoypadDevice(1)));
            var b = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(2)));
            var recorder = new Recorder();
            a.Haptics.Output = recorder;

            var aimed = a.Haptics.Rumble(pad0, 0.5f, 0.5f, 10f);
            host.Tick(Rig.Dt);
            Assert.True(aimed.IsPlaying);
            Assert.Contains("start 0", recorder.Calls);

            host.TransferDevice(pad0, b);
            host.Tick(Rig.Dt);
            Assert.False(aimed.IsPlaying, "its pad left the user");

            recorder.Calls.Clear();
            host.TransferDevice(pad0, a);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            Assert.False(aimed.IsPlaying);
            Assert.DoesNotContain("start 0", recorder.Calls);
        }
        finally { host.Free(); }
    }

    // Kills: the scheme switch not recorded as the plan's change (S02). An action on with its key already let go (a
    // toggle) gives no input the switch can cut, so it ends with the plan's reason: ControlSchemeChanged, not the
    // ContextRemoved left from building the plan.
    [Fact]
    public void AToggledActionWhoseOnlyBindingASchemeSwitchTakesAway_EndsAsControlSchemeChanged()
    {
        var crouch = Make.Action("crouch");
        var context = Make.Context("C");
        context.Add(crouch, InputSource.ForKey(Key.C)).InGroups("kbm").Triggers.Add(new ToggleTrigger());
        using var rig = new Rig().Add(context);
        rig.Player.ControlSchemes.Add(KeyboardMode);
        rig.Player.ControlSchemes.Add(PadMode);
        rig.Player.LockMode(KeyboardMode);
        rig.Press(Key.C).Tick().Release(Key.C).Tick();
        Assert.True(rig.Player.IsTriggered(crouch), "toggled on, key let go");

        rig.Player.LockMode(PadMode);
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(crouch));
        Assert.Equal(InputEndReason.ControlSchemeChanged, rig.Player.GetState(crouch).EndReason);
    }

    // Kills: AutoSwitchModes ignored (S08). InputPlayer.AutoSwitchModes: "When on (default), using a device switches to
    // the first unlocked mode that lists it" — off, using a pad leaves the scheme as it is.
    [Fact]
    public void WithAutoSwitchOff_UsingAPad_LeavesTheScheme()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).InGroups("kbm");
        context.Add(jump, InputSource.ForJoyButton(JoyButton.A)).InGroups("pad");
        using var rig = new Rig().Add(context);
        rig.Player.ControlSchemes.Add(KeyboardMode);
        rig.Player.ControlSchemes.Add(PadMode);
        rig.Player.JoypadDevices.Add(0);
        rig.Player.ActiveMode = KeyboardMode;
        InputEventJoypadButton Pad(bool pressed) => new() { ButtonIndex = JoyButton.A, Pressed = pressed, Device = 0 };

        rig.Player.FeedEvent(Pad(true));
        Assert.Same(PadMode, rig.Player.ActiveMode);   // control: on, the pad switches it
        rig.Player.FeedEvent(Pad(false));
        rig.Press(Key.Q).Release(Key.Q);   // the keyboard was used last: a pad is a change of device again
        Assert.Same(KeyboardMode, rig.Player.ActiveMode);

        rig.Player.AutoSwitchModes = false;
        rig.Player.FeedEvent(Pad(true));
        Assert.Same(KeyboardMode, rig.Player.ActiveMode);
        Assert.False(rig.Player.IsModeLocked);
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump), "the pad's binding is outside the keyboard scheme");
    }

    // Kills: a GDScript pose's "angular_velocity" read from another key (P02, a planted parity bug). The dictionary takes
    // the keys get_pose returns.
    [Fact]
    public void AGDScriptPose_KeepsItsAngularVelocityApartFromItsLinearVelocity()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
            var data = new Godot.Collections.Dictionary
            {
                ["position"] = new Vector3(1, 2, 3),
                ["linear_velocity"] = new Vector3(1, 0, 0),
                ["angular_velocity"] = new Vector3(0, 2, 0),
            };
            Assert.True(user.Call("inject", hand, data).AsBool());
            host.Tick(Rig.Dt);
            var pose = user.Read<InputPose>(hand);
            Assert.Equal(new Vector3(1, 0, 0), pose.LinearVelocity);
            Assert.Equal(new Vector3(0, 2, 0), pose.AngularVelocity);
        }
        finally { host.Free(); }
    }
}
