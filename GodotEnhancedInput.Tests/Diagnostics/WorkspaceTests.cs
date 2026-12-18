using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-25 … TOOL-32: the reorganised tools — live input statistics and graph tools, the device drawing, guided calibration, the pipeline view.</summary>
[Collection("Godot")]
public class WorkspaceTests
{
    private static InputEventJoypadMotion Axis(int axis, float value, int device = 0) => new() { Axis = (JoyAxis)axis, AxisValue = value, Device = device };

    [Fact]
    public void Channel_KeepsGapPercentiles_Rms_AndTheLogCountsWhatItOverwrote()
    {
        var capture = new InputCapture(logCapacity: 16);
        ulong t = 1_000_000;
        // 100 arrivals 2 ms apart, then one 50 ms gap.
        for (int i = 0; i < 100; i++) capture.Record("pad0", "LeftX", CaptureKind.Axis, 1, "", new Vector3(i % 2 == 0 ? 0.5f : -0.5f, 0f, 0f), t += 2000);
        capture.Record("pad0", "LeftX", CaptureKind.Axis, 1, "", new Vector3(0.5f, 0f, 0f), t += 50_000);
        var c = capture.Get("pad0/LeftX");
        var gaps = c.Gaps();
        gaps.Count.Should().Be(100);
        gaps.Min.Should().BeApproximately(2f, 1e-3f);
        gaps.Median.Should().BeApproximately(2f, 1e-3f);
        gaps.P99.Should().BeApproximately(2f, 1e-3f, "one long gap in a hundred stays out of the 99th percentile");
        gaps.Max.Should().BeApproximately(50f, 1e-3f);
        c.Rms.X.Should().BeApproximately(0.5f, 1e-4f, "±0.5 has an RMS of 0.5 though its mean is about 0");
        capture.LogTotal.Should().Be(101);
        capture.LogCount.Should().Be(16);
        capture.Overwritten.Should().Be(85);
    }

    [Fact]
    public void Capture_ReleasesHeldButtons_WhenFocusIsLost()
    {
        var capture = new InputCapture();
        capture.Observe(new InputEventKey { PhysicalKeycode = Key.W, Keycode = Key.W, Pressed = true }, 1000);
        capture.Observe(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true }, 2000);
        capture.Observe(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = false }, 3000);
        capture.ReleaseHeld(4000).Should().Be(2, "only what was held");
        var buttons = capture.Channels().Where(c => c.IsOnOff).ToList();
        buttons.Should().HaveCount(3, "W, A and B");
        buttons.Should().OnlyContain(c => c.Last.X == 0f);
    }

    [Fact]
    public void Graphs_InAGroup_ShareClock_Window_Cursor_AndFreeze()
    {
        var group = new PlotGroup { WindowSeconds = 2 };
        var a = new AxisHistoryPlot { Group = group };
        var b = new AxisHistoryPlot { Group = group };
        try
        {
            a.SetChannels("A");
            b.SetChannels("B");
            a.Add(0, 1f, 10.0);
            b.Add(0, 2f, 9.0);
            group.Clock = 12.0;
            a.Now().Should().Be(12.0);
            b.Now().Should().Be(12.0, "every graph of the group ends at the same moment");
            a.WindowSeconds = 4;
            b.WindowSeconds.Should().Be(4, "zooming one zooms all");
            b.Paused = true;
            group.Clock = 20.0;
            a.Now().Should().Be(12.0, "frozen: the view stays where it was while capturing goes on");
            a.Paused = false;
            a.Now().Should().Be(20.0);
        }
        finally
        {
            a.Free();
            b.Free();
        }
    }

    [Fact]
    public void ScopeView_Presets_Pins_AndTriggeredCapture()
    {
        var view = new InputScopeView { AutoPlotLimit = 0 };
        try
        {
            ulong t = 1_000_000;
            view.Observe(Axis(0, 0.1f), t);
            view.Observe(Axis(4, 0.1f), t += 1000);
            view.Capture.RecordSensor(0, MotionSensor.Gyroscope, new Vector3(0.01f, 0f, 0f), t += 1000);
            view.Observe(new InputEventMouseMotion { Relative = new Vector2(3, 0) }, t += 1000);
            view.PlottedChannels().Should().BeEmpty("no lanes open on their own with a limit of 0");

            view.ApplyPreset(0);   // Controller
            view.PlottedChannels().Should().BeEquivalentTo(new[] { "pad0/Left Stick", "pad0/TriggerLeft" });
            view.ApplyPreset(3);   // Motion sensors
            view.PlottedChannels().Should().BeEquivalentTo(new[] { "pad0/gyroscope" });
            view.Observe(Axis(2, 0.3f), t += 1000);
            view.PlottedChannels().Should().NotContain("pad0/Right Stick", "the preset decides what opens");

            view.SetPinned("mouse/motion", true);
            view.PinnedChannels.Should().Equal("mouse/motion");
            view.PlottedChannels().Should().Contain("mouse/motion", "a pinned channel is graphed");

            view.SelectChannel("pad0/TriggerLeft");
            view.SelectedChannel.Should().Be("pad0/TriggerLeft");
            view.ArmTrigger("pad0/TriggerLeft", rising: true, threshold: 0.5f);
            view.TriggerArmed.Should().BeTrue();
            view.Observe(Axis(4, 0.3f), t += 1000);
            view.TriggerArmed.Should().BeTrue("still below the threshold");
            view.Observe(Axis(4, 0.8f), t += 1000);
            view.TriggerArmed.Should().BeFalse("it fired");
            view.TriggerFiredAt.Should().BeApproximately(t / 1_000_000.0, 1e-9);
            view.Graphs.Marker.Should().Be(view.TriggerFiredAt);
        }
        finally { view.Free(); }
    }

    [Fact]
    public void DeviceVisualizer_MeasuresSticks_AndCountsKeyRollover()
    {
        var v = new DeviceVisualizer { Joypad = 0 };
        try
        {
            ulong t = 0;
            for (int i = 0; i < 20; i++) v.Observe(Axis(0, 0.03f), t += 10_000);
            v.LeftStick.Samples.Should().Be(20);
            v.RightStick.Samples.Should().Be(0);
            v.Observe(Axis(0, 0.5f, device: 1), t += 10_000);
            v.LeftStick.Samples.Should().Be(20, "another pad's events are not this pad's");

            v.Joypad = -1;
            v.View = DeviceView.KeyboardMouse;
            v.EffectiveView().Should().Be(DeviceView.KeyboardMouse);
            foreach (var key in new[] { Key.A, Key.S, Key.D })
                v.Observe(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true }, t += 1000);
            v.Observe(new InputEventKey { PhysicalKeycode = Key.S, Keycode = Key.S, Pressed = false }, t += 1000);
            v.KeysHeld.Should().HaveCount(2);
            v.MostKeysHeld.Should().Be(3);
        }
        finally { v.Free(); }
    }

    [Fact]
    public void Results_ThatAreNotTrustworthy_SayWhy()
    {
        var stick = new CalibrationResult(CalibrationTarget.Stick, 0, new[] { 0, 1 }, new Vector4(0.03f, 0.02f, 0, 0), new Vector4(0.004f, 0.004f, 0, 0),
            new Vector4(-0.9f, -0.95f, 0, 0), new Vector4(0.9f, 0.97f, 0, 0), coverage: 0.57f, restSamples: 90);
        stick.RangeMeasured.Should().BeFalse();
        stick.Warning.Should().Contain("Incomplete");
        stick.CalibrationOf(0).Should().Be(new Vector3(-1f, 0.03f, 1f), "only the centre is corrected until the range is covered");
        stick.ToString().Should().Contain("incomplete");

        var still = new CalibrationResult(CalibrationTarget.Gyroscope, 0, System.Array.Empty<int>(), new Vector4(0.01f, 0, 0, 0), new Vector4(0.005f, 0.004f, 0.003f, 0), default, default, 1f, 90);
        still.Rejected.Should().BeFalse();
        var moved = new CalibrationResult(CalibrationTarget.Gyroscope, 0, System.Array.Empty<int>(), new Vector4(0.01f, 0, 0, 0), new Vector4(0.2f, 0.1f, 0.1f, 0), default, default, 1f, 90);
        moved.Rejected.Should().BeTrue("a gyroscope that moved has no trustworthy bias");
        moved.Warning.Should().Contain("moved");
    }

    [Fact]
    public void GuidedWizard_PreviewsTheCorrection_Validates_AndAppliesOnlyWhenAsked()
    {
        var profile = new DeviceProfile();
        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Stick, RestSeconds = 0.2, Profile = profile, AutoApply = false };
        try
        {
            wizard.CurrentStep.Should().Be(0);
            wizard.Begin();
            wizard.CurrentStep.Should().Be(1);
            var rest = new Vector4(0.05f, -0.03f, 0f, 0f);
            for (int i = 0; i < 20; i++) wizard.Feed(rest, 1.0 / 60.0);
            wizard.CurrentStep.Should().Be(2);
            for (int i = 0; i <= 180; i++)
                wizard.Feed(new Vector4(Mathf.Cos(Mathf.Tau * i / 180), Mathf.Sin(Mathf.Tau * i / 180), 0f, 0f), 1.0 / 60.0);
            wizard.Result.Should().NotBeNull();
            wizard.CurrentStep.Should().Be(3, "validate next");
            profile.AxisCalibration.Should().BeEmpty("nothing is applied before Apply");

            wizard.InnerDeadzone = 0f;
            var corrected = wizard.Correct(rest);
            corrected.X.Should().BeApproximately(0f, 1e-4f, "the measured rest maps to the centre");
            corrected.Y.Should().BeApproximately(0f, 1e-4f);

            // Validation: the corrected preview rests at the centre and reaches the edge everywhere.
            for (int i = 0; i < 20; i++) wizard.Feed(rest + new Vector4(i % 2 == 0 ? 1e-4f : 0f, 0f, 0f, 0f), 1.0 / 60.0);
            for (int i = 0; i <= 180; i++)
                wizard.Feed(new Vector4(Mathf.Cos(Mathf.Tau * i / 180), Mathf.Sin(Mathf.Tau * i / 180), 0f, 0f), 1.0 / 60.0);
            wizard.Validated.Should().BeTrue();
            wizard.CurrentStep.Should().Be(4, "save next");

            wizard.Apply();
            wizard.Applied.Should().BeSameAs(wizard.Result);
            profile.AxisCalibration.Should().ContainKey(0);
            wizard.Revert();
            wizard.Applied.Should().BeNull("back to what was applied before");
            wizard.MarkSaved();
            wizard.CurrentStep.Should().Be(5);
        }
        finally { wizard.Free(); }
    }

    [Fact]
    public void PipelineView_NumbersTheStages_AndTheTickIsTimed()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var context = Make.Context("gameplay");
        context.Add(move, InputSource.ForVirtual("stick"), new DeadzoneModifier { Lower = 0.2f }, new ScaleModifier { Scale = new Vector3(2f, 1f, 1f) });
        using var rig = new Rig().Add(context, 5);
        var profiler = rig.Player.StartProfiling();
        rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
        rig.Tick();
        var frame = profiler.Latest;
        frame.ProcessUsec.Should().BeGreaterThan(0, "a profiled tick is timed");
        InputProfiler.FrameFromJson(InputProfiler.FrameToJson(frame)).ProcessUsec.Should().Be(frame.ProcessUsec);

        var view = new InputPipelineView();
        try
        {
            view.Show(frame, frame.Final("move"));
            var titles = view.Stages.ConvertAll(s => s.Title);
            titles[0].Should().Be("Raw source");
            titles.Should().ContainInOrder("Raw source", "Deadzone", "Scale", "Context arbitration", "Action", "Tick");
            view.Stages.Find(s => s.Title == "Context arbitration").Value.Should().Be("Accepted");
            view.GetChildCount().Should().Be(view.Stages.Count);
        }
        finally { view.Free(); }
    }
}
