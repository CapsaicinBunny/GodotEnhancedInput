using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// What the output commands' results mean since 1.0.0-alpha.6 (docs/sources-and-devices.md, "What a command's result
/// means"): SetLight, SetTriggerResistance, SetForceFeedback and VibrateHandheld say whether the command went to at least
/// one output that reports the capability, not merely that an output exists; the device forms are false for a device
/// that is disconnected or another user's; and the GDScript forms answer the same bools as C#. Each true is checked
/// against the output actually being called, each false against it not being called.
/// </summary>
[Collection("Godot")]
public sealed class HapticsResultTests
{
    // Every optional output interface, recording each call.
    private class FullOutput : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public readonly List<string> Calls = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add("handheld");
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance) => Calls.Add($"resistance {device}");
        public void SetForceFeedback(int device, ForceFeedback force) => Calls.Add($"force {device}");
    }

    // Only the base interface: no adaptive triggers, no force feedback.
    private sealed class BasicOutput : IHapticsOutput
    {
        public readonly List<string> Calls = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add("handheld");
    }

    private sealed class Wheel : InputBackend
    {
        public override string Name => "Result wheel";
        public InputDeviceInfo Device { get; private set; }
        public int Forces { get; private set; }
        public override void Attached() => Device = AddDevice("wheel", 0, Name, "result-wheel");
        public void Unplug() => RemoveDevice("wheel", 0);
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force) => Forces++;
    }

    // Pad 0 a DualSense (light, adaptive triggers), pad 1 an Xbox pad (neither).
    private sealed class Host : System.IDisposable
    {
        public EnhancedInput System { get; } = new() { TickMode = TickMode.Manual };
        public InputDeviceInfo DualSense { get; }
        public InputDeviceInfo Xbox { get; }

        public Host()
        {
            System.NotifyJoypadConnection(0, true, "guid-ds", "serial-ds", "DualSense Wireless Controller");
            System.NotifyJoypadConnection(1, true, "guid-xb", "serial-xb", "Xbox Wireless Controller");
            DualSense = System.GetJoypadDevice(0);
            Xbox = System.GetJoypadDevice(1);
            // What the tests assume of the two pads (from their names): else a true or false below would prove nothing.
            Assert.NotEqual(ControllerFeatures.None, DualSense.HardwareFeatures & ControllerFeatures.Light);
            Assert.NotEqual(ControllerFeatures.None, DualSense.HardwareFeatures & ControllerFeatures.AdaptiveTriggers);
            Assert.Equal(ControllerFeatures.None, Xbox.HardwareFeatures & ControllerFeatures.Light);
            Assert.Equal(ControllerFeatures.None, Xbox.HardwareFeatures & ControllerFeatures.AdaptiveTriggers);
        }

        public InputUser User(params InputDeviceInfo[] devices) => System.CreateUser(InputRoute.ForDevices(devices));

        public void Dispose() => System.Free();
    }

    // ------------------------------------------------------------------
    //  SetLight
    // ------------------------------------------------------------------

    [Fact]
    public void SetLight_IsTrueOnlyWhenAPadThatReportsALightGotIt()
    {
        using var h = new Host();
        var both = h.User(h.DualSense, h.Xbox);
        var outBoth = new FullOutput();
        both.Haptics.Output = outBoth;
        Assert.True(both.Haptics.SetLight(Colors.Red));
        Assert.Equal(new[] { "light 0" }, outBoth.Calls);   // the Xbox pad reports no light: not sent

        outBoth.Calls.Clear();
        Assert.True(both.Haptics.SetLight(h.DualSense, Colors.Red));
        Assert.False(both.Haptics.SetLight(h.Xbox, Colors.Red));
        Assert.Equal(new[] { "light 0" }, outBoth.Calls);

        // A user whose only pad has no light, and one with no pad at all.
        using var h2 = new Host();
        var xbox = h2.User(h2.Xbox);
        var outXbox = new FullOutput();
        xbox.Haptics.Output = outXbox;
        Assert.False(xbox.Haptics.SetLight(Colors.Red));
        var none = h2.System.CreateUser(InputRoute.Manual());
        var outNone = new FullOutput();
        none.Haptics.Output = outNone;
        Assert.False(none.Haptics.SetLight(Colors.Red));
        Assert.Empty(outXbox.Calls);
        Assert.Empty(outNone.Calls);
    }

    [Fact]
    public void SetLight_IsFalseForADisconnectedPad_AndForAnotherUsersPad()
    {
        using var h = new Host();
        var a = h.User(h.DualSense);
        var b = h.User(h.Xbox);
        var output = new FullOutput();
        b.Haptics.Output = output;
        Assert.False(b.Haptics.SetLight(h.DualSense, Colors.Red));   // a's pad
        h.System.NotifyJoypadConnection(0, false);
        var outA = new FullOutput();
        a.Haptics.Output = outA;
        Assert.False(a.Haptics.SetLight(Colors.Red));                // its only pad is unplugged
        Assert.False(a.Haptics.SetLight(h.DualSense, Colors.Red));
        Assert.Empty(output.Calls);
        Assert.Empty(outA.Calls);
    }

    // ------------------------------------------------------------------
    //  SetTriggerResistance
    // ------------------------------------------------------------------

    [Fact]
    public void SetTriggerResistance_NeedsAdaptiveTriggers_AndAnOutputThatDrivesThem()
    {
        using var h = new Host();
        var user = h.User(h.DualSense, h.Xbox);
        var basic = new BasicOutput();
        user.Haptics.Output = basic;
        var stiff = TriggerResistance.Feedback(0.2f, 0.8f);
        Assert.False(user.Haptics.SetTriggerResistance(TriggerSide.Right, stiff));   // the output cannot drive them
        Assert.False(user.Haptics.SetTriggerResistance(h.DualSense, TriggerSide.Right, stiff));
        Assert.Empty(basic.Calls);

        var full = new FullOutput();
        user.Haptics.Output = full;
        Assert.True(user.Haptics.SetTriggerResistance(TriggerSide.Right, stiff));
        Assert.Equal(new[] { "resistance 0" }, full.Calls);                         // the Xbox pad has none
        Assert.True(user.Haptics.SetTriggerResistance(h.DualSense, TriggerSide.Left, stiff));
        Assert.False(user.Haptics.SetTriggerResistance(h.Xbox, TriggerSide.Left, stiff));
        Assert.Equal(new[] { "resistance 0", "resistance 0" }, full.Calls);

        h.System.NotifyJoypadConnection(0, false);
        full.Calls.Clear();
        Assert.False(user.Haptics.SetTriggerResistance(TriggerSide.Right, stiff));
        Assert.False(user.Haptics.SetTriggerResistance(h.DualSense, TriggerSide.Right, stiff));
        Assert.Empty(full.Calls);
    }

    // ------------------------------------------------------------------
    //  SetForceFeedback
    // ------------------------------------------------------------------

    [Fact]
    public void SetForceFeedback_OnPads_NeedsAForceFeedbackOutput()
    {
        using var h = new Host();
        var user = h.User(h.Xbox);
        var basic = new BasicOutput();
        user.Haptics.Output = basic;
        Assert.False(user.Haptics.SetForceFeedback(ForceFeedback.Centering()));
        Assert.False(user.Haptics.SetForceFeedback(h.Xbox, ForceFeedback.Centering()));
        Assert.Empty(basic.Calls);

        var full = new FullOutput();
        user.Haptics.Output = full;
        Assert.True(user.Haptics.SetForceFeedback(ForceFeedback.Centering()));
        Assert.True(user.Haptics.SetForceFeedback(h.Xbox, ForceFeedback.Centering()));
        Assert.Equal(new[] { "force 1", "force 1" }, full.Calls);
        Assert.False(user.Haptics.SetForceFeedback(h.DualSense, ForceFeedback.Centering()));   // not the user's
    }

    [Fact]
    public void SetForceFeedback_SkipsADisconnectedPad_AndIsFalseWhenItWasTheOnlyOne()
    {
        using var h = new Host();
        var user = h.User(h.Xbox);
        var full = new FullOutput();
        user.Haptics.Output = full;
        h.System.NotifyJoypadConnection(1, false);
        full.Calls.Clear();
        Assert.False(user.Haptics.SetForceFeedback(ForceFeedback.Centering()));
        Assert.False(user.Haptics.SetForceFeedback(h.Xbox, ForceFeedback.Centering()));
        Assert.DoesNotContain(full.Calls, c => c.StartsWith("force", System.StringComparison.Ordinal));
    }

    [Fact]
    public void SetForceFeedback_ReachesABackendWheel_AndIsFalseOnceItIsGone()
    {
        using var h = new Host();
        var wheel = new Wheel();
        h.System.AddBackend(wheel);
        var user = h.User(wheel.Device);
        user.Haptics.Output = new BasicOutput();   // no pad force feedback: only the backend can take it
        Assert.True(user.Haptics.SetForceFeedback(ForceFeedback.Centering()));
        Assert.Equal(1, wheel.Forces);
        // The device form is for wheels Godot sees as joypads: a backend wheel is refused, and nothing is sent.
        Assert.False(user.Haptics.SetForceFeedback(wheel.Device, ForceFeedback.Centering()));
        Assert.Equal(1, wheel.Forces);

        wheel.Unplug();   // the runtime releases the wheel as it leaves (one more call)
        int released = wheel.Forces;
        Assert.False(user.Haptics.SetForceFeedback(ForceFeedback.Centering()));
        Assert.Equal(released, wheel.Forces);
    }

    // ------------------------------------------------------------------
    //  VibrateHandheld
    // ------------------------------------------------------------------

    [Fact]
    public void VibrateHandheld_NeedsTheTouchscreen_AndAVibrationStrengthAboveZero()
    {
        using var h = new Host();
        var window = new Window();
        try
        {
            var padUser = h.User(h.Xbox);
            var padOut = new FullOutput();
            padUser.Haptics.Output = padOut;
            Assert.False(padUser.Haptics.VibrateHandheld());
            Assert.Empty(padOut.Calls);

            var touchUser = h.System.CreateUser(InputRoute.ForWindow(window));
            var touchOut = new FullOutput();
            touchUser.Haptics.Output = touchOut;
            Assert.True(touchUser.Haptics.VibrateHandheld(50, 0.5f));
            Assert.Equal(new[] { "handheld" }, touchOut.Calls);

            touchUser.Settings.SetValue(touchUser.Haptics.VibrationStrengthSetting, 0);
            Assert.False(touchUser.Haptics.VibrateHandheld(50, 0.5f));
            Assert.Equal(new[] { "handheld" }, touchOut.Calls);
        }
        finally { window.Free(); }
    }

    // ------------------------------------------------------------------
    //  Play, Rumble and their handles
    // ------------------------------------------------------------------

    [Fact]
    public void PlayAndRumble_WithoutADevice_AlwaysGiveAHandle_AndTheDeviceFormTakesABackendDevice()
    {
        // The device forms' null for another user's or a disconnected pad is InputUserHapticsTests'
        // DeviceOverloads_FollowThePadsCurrentIndex_AndSkipOthersAndDisconnected.
        using var h = new Host();
        var wheel = new Wheel();
        h.System.AddBackend(wheel);
        var user = h.User(h.Xbox, wheel.Device);
        user.Haptics.Output = new FullOutput();
        var effect = HapticEffect.Constant(0.5f, 0.5f, 1f);
        Assert.NotNull(user.Haptics.Play(wheel.Device, effect));          // a backend device of the user's
        Assert.NotNull(user.Haptics.Rumble(wheel.Device, 0.5f, 0.5f, 1f));

        h.System.NotifyJoypadConnection(1, false);
        wheel.Unplug();
        Assert.Null(user.Haptics.Play(wheel.Device, effect));
        Assert.NotNull(user.Haptics.Play(effect));                        // nothing connected: still a handle,
        Assert.NotNull(user.Haptics.Rumble(0.5f, 0.5f, 1f));              // for the devices to come
        var nobody = h.System.CreateUser(InputRoute.Manual());
        Assert.NotNull(nobody.Haptics.Rumble(0.5f, 0.5f, 1f));
    }

    // ------------------------------------------------------------------
    //  GDScript answers the same
    // ------------------------------------------------------------------

    private const string Source = """
        extends RefCounted

        func run(user, ds, xb) -> Dictionary:
            var hp = user.haptics
            var stiff := {"mode": 0, "start": 0.2, "strength": 0.8}
            var spring := {"spring": 0.5}
            return {
                "light": hp.set_light(Color.RED),
                "light_ds": hp.set_light_on(ds, Color.RED),
                "light_xb": hp.set_light_on(xb, Color.RED),
                "res": hp.set_trigger_resistance(1, stiff),
                "res_ds": hp.set_trigger_resistance_on(ds, 1, stiff),
                "res_xb": hp.set_trigger_resistance_on(xb, 1, stiff),
                "force": hp.set_force_feedback(spring),
                "force_xb": hp.set_force_feedback_on(xb, spring),
                "handheld": hp.vibrate_handheld(50, 0.5),
            }
        """;

    [Fact]
    public void TheGdscriptForms_AnswerAsCSharpDoes()
    {
        using var h = new Host();
        var user = h.User(h.DualSense, h.Xbox);
        var output = new FullOutput();
        user.Haptics.Output = output;
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        var r = runner.Call("run", user, h.DualSense, h.Xbox).AsGodotDictionary();

        Assert.True(r["light"].AsBool());
        Assert.True(r["light_ds"].AsBool());
        Assert.False(r["light_xb"].AsBool());
        Assert.True(r["res"].AsBool());
        Assert.True(r["res_ds"].AsBool());
        Assert.False(r["res_xb"].AsBool());
        Assert.True(r["force"].AsBool());
        Assert.True(r["force_xb"].AsBool());
        Assert.False(r["handheld"].AsBool());   // a pad user has no touchscreen

        // The same answers from C#, on the same user.
        Assert.Equal(r["light_xb"].AsBool(), user.Haptics.SetLight(h.Xbox, Colors.Red));
        Assert.Equal(r["res_xb"].AsBool(), user.Haptics.SetTriggerResistance(h.Xbox, TriggerSide.Right, TriggerResistance.Feedback(0.2f, 0.8f)));
        Assert.Equal(r["handheld"].AsBool(), user.Haptics.VibrateHandheld(50, 0.5f));

        user.Haptics.Output = new BasicOutput();
        var basic = runner.Call("run", user, h.DualSense, h.Xbox).AsGodotDictionary();
        Assert.False(basic["res"].AsBool());
        Assert.False(basic["res_ds"].AsBool());
        Assert.False(basic["force"].AsBool());
        Assert.False(basic["force_xb"].AsBool());
        Assert.True(basic["light"].AsBool());
    }
}
