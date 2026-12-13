using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-33 … TOOL-40: more calibration types, unit profiles, remembered views, XR capture.</summary>
[Collection("Godot")]
public class CalibrationTypeTests
{
    private const double Dt = 1.0 / 60.0;
    private const float G = CalibrationSession.Gravity;

    private static CalibrationSession Rested(CalibrationTarget target, Vector4 rest, int device = 0)
    {
        var session = new CalibrationSession(target, device) { RestSeconds = 0.2 };
        session.Start();
        for (int i = 0; i < 20; i++) session.Update(rest, Dt);
        session.Stage.Should().Be(CalibrationStage.Range);
        return session;
    }

    [Fact]
    public void Accelerometer_SixSides_GiveOffsetAndScale_ThatReadGravity()
    {
        var offset = new Vector3(0.2f, -0.1f, 0.3f);
        var scale = new Vector3(1.05f, 0.95f, 1f);
        Vector4 Raw(Vector3 truth) => new(truth.X * scale.X + offset.X, truth.Y * scale.Y + offset.Y, truth.Z * scale.Z + offset.Z, 0f);

        var session = Rested(CalibrationTarget.Accelerometer, Raw(new Vector3(0, 0, G)));
        foreach (var face in new[] { new Vector3(G, 0, 0), new Vector3(-G, 0, 0), new Vector3(0, G, 0), new Vector3(0, -G, 0), new Vector3(0, 0, -G), new Vector3(0, 0, G) })
            session.Update(Raw(face), Dt);
        session.Stage.Should().Be(CalibrationStage.Done, "all six sides faced down");
        var r = session.Result;
        r.RangeMeasured.Should().BeTrue();
        r.SensorOffset.X.Should().BeApproximately(0.2f, 1e-4f);
        r.SensorOffset.Y.Should().BeApproximately(-0.1f, 1e-4f);
        r.SensorScale.X.Should().BeApproximately(1f / 1.05f, 1e-4f);
        r.DownAxis.Should().Be(2);
        // AUD-14: the binding's modifier is the preview's offset and gain, in m/s², beyond the sweep too.
        var correction = r.CreateModifiers().Should().ContainSingle().Which.Should().BeOfType<RemapModifier>().Subject;
        Vector3 Corrected(Vector3 truth)
        {
            var raw = Raw(truth);
            return correction.Run(new Vector3(raw.X, raw.Y, raw.Z), new ModifierContext(ActionValueKind.Axis3D, Dt, null, new ModifierMemory()));
        }
        Corrected(new Vector3(G, 0, 0)).X.Should().BeApproximately(G, 1e-3f, "a side facing down reads gravity, not 1");
        Corrected(new Vector3(0, -G, 0)).Y.Should().BeApproximately(-G, 1e-3f);
        Corrected(new Vector3(0, 0, 3f * G)).Z.Should().BeApproximately(3f * G, 1e-2f, "a shake beyond the sweep is not cut off");
        r.ApplyTo(new DeviceProfile());   // nothing to write into a profile: it is calibrated on the binding

        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Accelerometer, AutoApply = false };
        try
        {
            wizard.Begin();
            wizard.Session.RestSeconds = 0.2;
            for (int i = 0; i < 20; i++) wizard.Feed(Raw(new Vector3(0, 0, G)), Dt);
            foreach (var face in new[] { new Vector3(G, 0, 0), new Vector3(-G, 0, 0), new Vector3(0, G, 0), new Vector3(0, -G, 0), new Vector3(0, 0, -G), new Vector3(0, 0, G) })
                wizard.Feed(Raw(face), Dt);
            var corrected = wizard.Correct(Raw(new Vector3(0, G, 0)));
            new Vector3(corrected.X, corrected.Y, corrected.Z).Length().Should().BeApproximately(G, 1e-3f, "the corrected reading is gravity, in m/s²");
            wizard.ResultText().Should().Contain("RemapModifier");
        }
        finally { wizard.Free(); }
    }

    [Fact]
    public void Accelerometer_NotTurnedEveryWay_IsIncomplete_AndAppliesNothing()
    {
        var session = Rested(CalibrationTarget.Accelerometer, new Vector4(0, 0, G, 0));
        session.Update(new Vector4(G, 0, 0, 0), Dt);
        session.Finish();
        var r = session.Result;
        r.RangeMeasured.Should().BeFalse();
        r.Warning.Should().Contain("six sides");
        r.CreateModifiers().Should().BeEmpty();
        r.SensorScale.Should().Be(Vector3.One);
    }

    [Fact]
    public void Magnetometer_TurnedEveryWay_GivesTheHardIronOffset()
    {
        var hard = new Vector3(5f, -3f, 2f);
        var session = Rested(CalibrationTarget.Magnetometer, new Vector4(30f + hard.X, hard.Y, hard.Z, 0f), SourceKey.Handheld);
        foreach (var d in new[] { new Vector3(-30, 0, 0), new Vector3(0, 30, 0), new Vector3(0, -30, 0), new Vector3(0, 0, 30), new Vector3(0, 0, -30) })
            session.Update(new Vector4(d.X + hard.X, d.Y + hard.Y, d.Z + hard.Z, 0f), Dt);
        session.Stage.Should().Be(CalibrationStage.Done);
        var r = session.Result;
        r.SensorOffset.X.Should().BeApproximately(5f, 1e-3f);
        r.SensorOffset.Y.Should().BeApproximately(-3f, 1e-3f);
        r.SensorScale.X.Should().BeApproximately(1f, 1e-3f, "every axis spanned the same");
        r.RestMagnitude.Should().BeGreaterThan(30f);
        // AUD-14: the binding's correction keeps the field's unit (here µT-like numbers), not ±1.
        var correction = r.CreateModifiers().Should().ContainSingle().Which.Should().BeOfType<RemapModifier>().Subject;
        var corrected = correction.Run(new Vector3(30f + hard.X, hard.Y, hard.Z), new ModifierContext(ActionValueKind.Axis3D, Dt, null, new ModifierMemory()));
        corrected.X.Should().BeApproximately(30f, 1e-3f);
        corrected.Y.Should().BeApproximately(0f, 1e-3f);
    }

    [Fact]
    public void PenPressure_FindsTheLightestTouch_AndTheHardestPress_AndWaitsForDone()
    {
        var session = Rested(CalibrationTarget.PenPressure, Vector4.Zero, CalibrationWizard.PenDevice);
        foreach (float p in new[] { 0.08f, 0.3f, 0.7f, 0.2f }) session.Update(new Vector4(p, 0, 0, 0), Dt);
        session.Stage.Should().Be(CalibrationStage.Range, "how light and how hard is for the person to judge");
        session.Finish();
        var r = session.Result;
        r.LightestPress.Should().BeApproximately(0.08f, 1e-6f);
        r.Max.X.Should().BeApproximately(0.7f, 1e-6f);
        r.ActivationPoint.Should().BeApproximately(0.08f / 0.7f, 1e-3f);
        var modifiers = r.CreateModifiers();
        modifiers.Should().Contain(m => m is CalibrationModifier).And.Contain(m => m is DeadzoneModifier);
        CalibrationModifier.Map(0.7f, r.CalibrationOf(0).X, r.CalibrationOf(0).Y, r.CalibrationOf(0).Z).Should().BeApproximately(1f, 1e-5f, "the hardest press reads full");
    }

    [Fact]
    public void Triggers_Pedals_AndWheels_GetTheirExtraMeasurements()
    {
        var trigger = new CalibrationResult(CalibrationTarget.Trigger, 0, new[] { 4 }, Vector4.Zero, new Vector4(0.01f, 0, 0, 0), Vector4.Zero, new Vector4(1f, 0, 0, 0), 1f, 60);
        trigger.ActivationPoint.Should().BeInRange(0.02f, 0.5f);
        trigger.ReleaseHysteresis.Should().BeInRange(0.02f, 0.2f);
        trigger.ToString().Should().Contain("activation").And.Contain("hysteresis");
        var wheel = new CalibrationResult(CalibrationTarget.Wheel, 0, new[] { 0 }, Vector4.Zero, Vector4.Zero, new Vector4(-0.8f, 0, 0, 0), new Vector4(1f, 0, 0, 0), 1f, 60);
        wheel.Asymmetry.Should().BeApproximately(1.25f, 1e-5f);
        wheel.ToString().Should().Contain("asymmetry");
    }

    [Fact]
    public void EachDevice_OffersWhatItCanCalibrate()
    {
        CalibrationWizard.Offers(SourceKey.Handheld, CalibrationTarget.Accelerometer).Should().BeTrue();
        CalibrationWizard.Offers(SourceKey.Handheld, CalibrationTarget.Magnetometer).Should().BeTrue();
        CalibrationWizard.Offers(SourceKey.Handheld, CalibrationTarget.Stick).Should().BeFalse();
        CalibrationWizard.Offers(CalibrationWizard.PenDevice, CalibrationTarget.PenPressure).Should().BeTrue();
        CalibrationWizard.Offers(CalibrationWizard.PenDevice, CalibrationTarget.Trigger).Should().BeFalse();
        CalibrationWizard.Offers(0, CalibrationTarget.Accelerometer).Should().BeTrue();
        CalibrationWizard.Offers(0, CalibrationTarget.Magnetometer).Should().BeFalse("Godot reads no magnetometer from pads");
        CalibrationWizard.ControlsFor(CalibrationTarget.PenPressure).Should().ContainSingle();
    }

    [Fact]
    public void UnitProfiles_WinOverModelProfiles_AndNeedTheSerial()
    {
        var model = new DeviceProfile { DisplayName = "model", Guids = new[] { "guid1" } };
        var unit = new DeviceProfile { DisplayName = "unit", Guids = new[] { "guid1" }, Serials = new[] { "ABC123" } };
        DeviceProfile.Find(new[] { model, unit }, "Pad", "guid1", "abc123").Should().BeSameAs(unit, "a unit profile wins (serials compare without case)");
        DeviceProfile.Find(new[] { model, unit }, "Pad", "guid1", "XYZ").Should().BeSameAs(model, "another unit of the model");
        DeviceProfile.Find(new[] { model, unit }, "Pad", "guid1", null).Should().BeSameAs(model, "no serial: only the model can match");
        unit.Matches("Pad", "guid1", null).Should().BeFalse();
        DeviceProfile.Find(new[] { unit }, "Pad", "guid2", "ABC123").Should().BeSameAs(unit);
    }

    [Fact]
    public void DeviceProfile_WithListsSetToNullInCode_MatchesAndAdjustsWithoutThrowing()
    {
        var profile = new DeviceProfile { NameContains = null, Guids = null, InvertedAxes = null, Serials = null, AxisCalibration = null };
        profile.Matches("Pad", "guid1").Should().BeFalse("a null list is an empty one");
        profile.Matches("Pad", "guid1", "abc").Should().BeFalse();
        DeviceProfile.Find(new[] { profile }, "Pad", "guid1", "abc").Should().BeNull();
        profile.AdjustAxis(0, 0.5f).Should().Be(0.5f);
        new DeviceProfile { Guids = null, NameContains = new[] { "pad" } }.Matches("Pad", "guid1").Should().BeTrue();
        new DeviceProfile { ButtonNames = null, AxisNames = null }.ButtonName(1).Should().BeNull();
        new DeviceProfile { AxisNames = null }.AxisName(1).Should().BeNull();
    }

    [Fact]
    public void PromptName_OfADeviceControlWithNoControlName_IsEmpty()
    {
        InputPrompts.GetName(new InputSource { Kind = SourceKind.DeviceControl, ControlName = null }).Should().BeEmpty();
    }

    [Fact]
    public void ScopeView_RemembersItsView_AndOpensRememberedChannelsWhenTheyAppear()
    {
        var first = new InputScopeView { AutoPlotLimit = 0 };
        Godot.Collections.Dictionary state;
        try
        {
            first.Observe(new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = 0.4f }, 1000);
            first.Observe(new InputEventMouseMotion { Relative = new Vector2(2, 0) }, 2000);
            first.SetPlotted("pad0/TriggerRight", true);
            first.SetPinned("mouse/motion", true);
            first.Values = ScopeValues.Both;
            state = first.SaveState();
        }
        finally { first.Free(); }

        var second = new InputScopeView { AutoPlotLimit = 0 };
        try
        {
            second.RestoreState(state);
            second.Values.Should().Be(ScopeValues.Both);
            second.PinnedChannels.Should().Equal("mouse/motion");
            second.PlottedChannels().Should().BeEmpty("nothing has arrived yet");
            second.Observe(new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = 0.2f }, 1000);
            second.Observe(new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = 0.2f }, 1500);
            second.Observe(new InputEventMouseMotion { Relative = new Vector2(1, 0) }, 2000);
            second.PlottedChannels().Should().BeEquivalentTo(new[] { "pad0/TriggerRight", "mouse/motion" }, "remembered channels open as they appear; others do not");
        }
        finally { second.Free(); }
    }

    [Fact]
    public void Scope_MapsChannelsToAxes_ShowsCompactValues_AndPollsXRSafely()
    {
        var capture = new InputCapture();
        capture.Observe(new InputEventJoypadMotion { Axis = JoyAxis.RightY, AxisValue = 0.5f }, 1000);
        capture.Record("pad0", "axis 7", CaptureKind.Axis, 1, "", new Vector3(0.1f, 0, 0), 2000);
        capture.Record("mouse", "position", CaptureKind.Mouse, 2, "px", new Vector3(1209.4567f, 12.3456f, 0), 3000);
        InputScopeView.AxesOf(capture.Get("pad0/RightY")).Should().Equal(3);
        InputScopeView.AxesOf(capture.Get("pad0/Right Stick")).Should().Equal(2, 3);
        InputScopeView.AxesOf(capture.Get("pad0/axis 7")).Should().Equal(7);
        InputScopeView.AxesOf(capture.Get("mouse/position")).Should().BeNull();
        capture.Get("mouse/position").FormatCompact(capture.Get("mouse/position").Last).Should().Be("1209, 12.35");
        capture.PollXR(4000).Should().Be(0, "no XR interface runs in the tests");
        InputScopeView.Presets.Should().Contain(p => p.Name == "XR");
    }
}
