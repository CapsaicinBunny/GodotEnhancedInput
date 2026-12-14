using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>DEV-11 … DEV-14: joypad touchpads (Godot 4.8) as a source, recorded and replayed, captured and calibrated; Godot's own gyroscope calibration respected.</summary>
[Collection("Godot")]
public class TouchpadTests
{
    [Fact]
    public void TouchpadPaths_ParseAndFormat_AndTheClickStaysAButton()
    {
        var position = InputSourcePath.Parse("pad:touchpad/position");
        position.Kind.Should().Be(SourceKind.JoyTouchpad);
        position.TouchpadChannel.Should().Be(TouchpadChannel.Position);
        position.Device.Should().Be(SourceKey.AnyDevice);
        InputSourcePath.Format(position).Should().Be("pad:touchpad/position");

        var second = InputSourcePath.Parse("pad[1]:touchpad/second_position");
        second.Device.Should().Be(1);
        second.TouchpadChannel.Should().Be(TouchpadChannel.SecondPosition);
        InputSourcePath.Format(second).Should().Be("pad[1]:touchpad/second_position");

        var fingers = InputSourcePath.Parse("pad:touchpad1/fingers");
        fingers.TouchpadIndex.Should().Be(1);
        InputSourcePath.Format(fingers).Should().Be("pad:touchpad1/fingers");

        InputSourcePath.Parse("pad:touchpad").Kind.Should().Be(SourceKind.JoyButton, "the touchpad's click is a button");
        InputSourceJson.SameInput(InputSourceJson.FromJson(InputSourceJson.ToJson(second), out _), second).Should().BeTrue();
        InputPrompts.DeviceKindOf(position).Should().Be(InputDeviceKind.Joypad);
        position.Nature.Should().Be(ValueNature.Absolute);
    }

    [Fact]
    public void Player_ReadsTheTouchpad_OfAnyPadOrOne()
    {
        var swipe = Make.Action("swipe", ActionValueKind.Axis2D);
        var press = Make.Action("press", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(swipe, InputSourcePath.Parse("pad:touchpad/position")),
            Make.Bind(press, InputSourcePath.Parse("pad[0]:touchpad/pressure"))));
        rig.Player.PollMotionSensors = false;   // fed by hand, as a replay would
        rig.Player.Raw.Set(SourceKey.ForTouchpad(TouchpadChannel.Position, 0), new Vector4(0.25f, 0.75f, 0f, 0f));
        rig.Player.Raw.Set(SourceKey.ForTouchpad(TouchpadChannel.Pressure, 0), new Vector4(0.6f, 0f, 0f, 0f));
        rig.Tick();
        var v = rig.Player.ReadVector2(swipe);
        v.X.Should().BeApproximately(0.25f, 1e-5f);
        v.Y.Should().BeApproximately(0.75f, 1e-5f);
        rig.Player.ReadFloat(press).Should().BeApproximately(0.6f, 1e-5f);
        SourceKey.ForTouchpad(TouchpadChannel.Fingers, 0).IsJoypad.Should().BeTrue("a pad's touchpad goes with the pad");
    }

    [Fact]
    public void TouchpadReadings_AreRecordedAsChannels_AndReplay()
    {
        var input = new RecordedInput
        {
            Kind = RecordedInputKind.Channel, ChannelKind = RawKind.JoyTouchpad, Code = (long)TouchpadChannel.Position, Device = 0,
            Value = new Vector4(0.4f, 0.6f, 0f, 0f),
        };
        var recording = new InputRecording();
        var tick = new RecordedTick { Delta = 1.0 / 60.0 };
        tick.Inputs.Add(input);
        recording.Ticks.Add(tick);
        recording.Ticks.Add(new RecordedTick { Delta = 1.0 / 60.0 });   // the replay ends (and lets go) after this one
        var back = InputRecording.FromJson(recording.ToJson());
        var read = back.Ticks[0].Inputs[0];
        read.Kind.Should().Be(RecordedInputKind.Channel);
        read.ChannelKind.Should().Be(RawKind.JoyTouchpad);
        read.Value.X.Should().BeApproximately(0.4f, 1e-5f);
        RecordingInspector.Describe(read).Should().Contain("Touchpad");

        var swipe = Make.Action("swipe", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(swipe, InputSourcePath.Parse("pad[0]:touchpad/position"))));
        rig.Player.StartReplay(back);
        rig.Player.Tick(0);
        var raw = rig.Player.Raw.GetCurrent(SourceKey.ForTouchpad(TouchpadChannel.Position, 0));
        raw.X.Should().BeApproximately(0.4f, 1e-5f, "the replay sets the touchpad channel");
        rig.Player.ReadVector2(swipe).X.Should().BeApproximately(0.4f, 1e-5f, "the action reads it (raw {0})", raw);
    }

    [Fact]
    public void LayoutsAndCapture_ShowTheTouchpad()
    {
        var layout = InputDeviceLayout.Gamepad(ControllerFeatures.Touchpad, JoypadStyle.PlayStation);
        layout.FindControl("pad:touchpad/position").Should().NotBeNull();
        layout.FindControl("pad:touchpad/position").CreateSource().Kind.Should().Be(SourceKind.JoyTouchpad);
        layout.FindControl("pad:touchpad/fingers").Should().NotBeNull();
        InputDeviceLayout.Gamepad().FindControl("pad:touchpad/position").Should().BeNull("only pads with a touchpad");

        var view = new InputScopeView();
        try
        {
            view.Capture.Record("pad0", "touchpad finger 1", CaptureKind.Touchpad, 2, "", new Vector3(0.3f, 0.4f, 0f), 1000);
            view.Capture.Record("pad0", "touchpad fingers", CaptureKind.Touchpad, 1, "", new Vector3(1f, 0f, 0f), 1000);
            view.PlottedChannels().Should().Contain("pad0/touchpad finger 1").And.NotContain("pad0/touchpad fingers");
        }
        finally { view.Free(); }
    }

    [Fact]
    public void TouchpadCalibration_MapsTheEdgesReached_ToZeroAndOne()
    {
        var session = new CalibrationSession(CalibrationTarget.Touchpad, 0) { RestSeconds = 0.2 };
        session.Start();
        for (int i = 0; i < 20; i++) session.Update(Vector4.Zero, 1.0 / 60.0);   // no finger
        session.Stage.Should().Be(CalibrationStage.Range);
        const float left = 0.04f, right = 0.95f, top = 0.05f, bottom = 0.95f;
        for (int i = 0; i < 64; i++)
        {
            float t = i / 16f;   // around the edge: top, right, bottom, left
            var p = t < 1 ? new Vector2(Mathf.Lerp(left, right, t), top)
                : t < 2 ? new Vector2(right, Mathf.Lerp(top, bottom, t - 1))
                : t < 3 ? new Vector2(Mathf.Lerp(right, left, t - 2), bottom)
                : new Vector2(left, Mathf.Lerp(bottom, top, t - 3));
            session.Update(new Vector4(p.X, p.Y, 0f, 1f), 1.0 / 60.0);
            if (i % 8 == 0) session.Update(Vector4.Zero, 1.0 / 60.0);   // lifted: not a position
        }
        session.Stage.Should().Be(CalibrationStage.Done);
        var r = session.Result;
        r.RangeMeasured.Should().BeTrue();
        r.Min.X.Should().BeApproximately(left, 1e-5f, "lifting the finger is not a touch at (0, 0)");
        r.Max.Y.Should().BeApproximately(bottom, 1e-5f);
        var remap = r.CreateModifiers().Should().ContainSingle().Which.Should().BeOfType<RemapModifier>().Subject;
        remap.InputMin.X.Should().BeApproximately(left, 1e-5f);
        remap.OutputMax.Should().Be(Vector3.One);
        r.ApplyTo(new DeviceProfile());   // nothing for a device profile

        CalibrationWizard.ControlsFor(CalibrationTarget.Touchpad).Should().ContainSingle();
        CalibrationWizard.Offers(0, CalibrationTarget.Touchpad).Should().BeFalse("no pad with a touchpad is connected in the tests");
    }

    [Fact]
    public void GyroscopeGodotCalibrates_GetsNoSecondCorrection()
    {
        var bias = new Vector4(0.01f, -0.02f, 0.005f, 0f);
        var calibrated = new CalibrationResult(CalibrationTarget.Gyroscope, 0, System.Array.Empty<int>(), bias, new Vector4(0.002f, 0.002f, 0.002f, 0f), bias, bias, 1f, 90)
        {
            EngineCalibrates = true,
        };
        calibrated.Warning.Should().Contain("twice");
        calibrated.CreateModifiers().Should().BeEmpty();
        var memory = new ModifierMemory();
        calibrated.ApplyTo(new GyroCalibrationModifier(), memory);
        memory.HasPrevious.Should().BeFalse("Godot's calibration is not stacked with another");
        calibrated.ToString().Should().Contain("Godot calibrates it already");

        var own = new CalibrationResult(CalibrationTarget.Gyroscope, 0, System.Array.Empty<int>(), bias, new Vector4(0.002f, 0.002f, 0.002f, 0f), bias, bias, 1f, 90);
        own.CreateModifiers().Should().ContainSingle(m => m is GyroCalibrationModifier);
    }
}
