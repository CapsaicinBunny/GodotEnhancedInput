using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-21 … TOOL-24: input capture for every device, the graph's statistics, the live view, the wizard's controls.</summary>
[Collection("Godot")]
public class CaptureTests
{
    private static InputEventJoypadMotion Axis(int axis, float value, int device = 0) => new() { Axis = (JoyAxis)axis, AxisValue = value, Device = device };

    [Fact]
    public void Capture_RecordsEveryKindOfDevice_WithStatistics()
    {
        var capture = new InputCapture();
        ulong t = 1_000_000;
        // Both sticks of pad 0, a wheel on pad 1 (axis 0) and its pedal on axis 7, a trigger, a button.
        capture.Observe(Axis(0, 0.5f), t).Should().Be(2, "the axis and its stick");
        capture.Observe(Axis(1, -0.25f), t += 1000);
        capture.Observe(Axis(2, 0.8f), t += 1000);
        capture.Observe(Axis(3, 0.1f), t += 1000);
        capture.Observe(Axis(5, 0.6f), t += 1000).Should().Be(1);
        capture.Observe(Axis(0, -0.3f, device: 1), t += 1000);
        capture.Observe(Axis(7, 0.9f, device: 1), t += 1000);
        capture.Observe(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 }, t += 1000);
        // Mouse, wheel, key, touch, sensors.
        capture.Observe(new InputEventMouseMotion
        {
            Relative = new Vector2(3, -2), ScreenRelative = new Vector2(6, -4),
            Velocity = new Vector2(300, -200), Position = new Vector2(10, 20),
        }, t += 1000).Should().Be(4);
        capture.Observe(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 1f }, t += 1000);
        capture.Observe(new InputEventKey { PhysicalKeycode = Key.W, Pressed = true }, t += 1000);
        capture.Observe(new InputEventKey { PhysicalKeycode = Key.W, Pressed = true, Echo = true }, t += 1000).Should().Be(0, "repeats are not input");
        capture.Observe(new InputEventScreenDrag { Index = 1, Position = new Vector2(5, 6), Relative = new Vector2(1, 0) }, t += 1000).Should().Be(2);
        capture.RecordSensor(0, MotionSensor.Gyroscope, new Vector3(0.1f, 0f, 0f), t += 1000).Should().BeTrue();
        capture.RecordSensor(0, MotionSensor.Gyroscope, new Vector3(0.1f, 0f, 0f), t += 1000).Should().BeFalse("unchanged readings are not recorded");
        capture.RecordSensor(SourceKey.Handheld, MotionSensor.Accelerometer, new Vector3(0f, -9.8f, 0f), t += 1000);

        capture.Get("pad0/Left Stick").Last.Should().Be(new Vector3(0.5f, -0.25f, 0f));
        capture.Get("pad0/Left Stick").Kind.Should().Be(CaptureKind.Stick);
        capture.Get("pad0/Right Stick").Last.Should().Be(new Vector3(0.8f, 0.1f, 0f));
        capture.Get("pad0/TriggerRight").Last.X.Should().Be(0.6f);
        capture.Get("pad1/LeftX").Last.X.Should().Be(-0.3f);
        capture.Get("pad1/axis 7").Should().NotBeNull("axes past the standard six (pedals, throttles) are captured by index");
        capture.Get("pad0/A").Kind.Should().Be(CaptureKind.Button);
        capture.Get("mouse/motion").Unit.Should().Be("px");
        capture.Get("mouse/motion").Last.Should().Be(new Vector3(3, -2, 0));
        capture.Get("mouse/screen_motion").Last.Should().Be(new Vector3(6, -4, 0));
        capture.Get("mouse/velocity").Last.Should().Be(new Vector3(300, -200, 0));
        capture.Get("mouse/wheel").Last.Y.Should().Be(1f, "the capture uses the runtime wheel channel's signs: down is +Y");
        capture.Get("keyboard/W").Count.Should().Be(1);
        capture.Get("touch/drag 1").Last.X.Should().Be(1f);
        capture.Get("pad0/gyroscope").Unit.Should().Be("rad/s");
        capture.Get("pad0/gyroscope").Count.Should().Be(1);
        capture.Get("device/accelerometer").Unit.Should().Be("m/s²");
        capture.Channels().Select(c => c.Device).Should().BeInAscendingOrder(StringComparer.Ordinal);

        capture.CaptureKeys = false;
        capture.Observe(new InputEventKey { PhysicalKeycode = Key.E, Pressed = true }, t += 1000).Should().Be(0);
    }

    [Fact]
    public void Capture_Statistics_Log_AndExports()
    {
        var capture = new InputCapture(logCapacity: 50);
        ulong t = 0;
        for (int i = 0; i < 100; i++) capture.Observe(Axis(4, i % 2 == 0 ? 0.2f : 0.4f), t += 2_000);   // 500 per second

        var trigger = capture.Get("pad0/TriggerLeft");
        trigger.Count.Should().Be(100);
        trigger.Rate.Should().BeApproximately(500.0, 0.5, "measured from arrival times");
        trigger.Mean.X.Should().BeApproximately(0.3f, 1e-4f);
        trigger.StdDev.X.Should().BeApproximately(0.1f, 0.002f);
        trigger.Min.X.Should().Be(0.2f);
        trigger.Max.X.Should().Be(0.4f);
        trigger.MinIntervalUsec.Should().Be(2_000UL);
        trigger.ToString().Should().Contain("measured");

        var log = new List<CapturedSample>();
        capture.LogCount.Should().Be(50, "the log keeps the newest samples");
        capture.CopyLog(log, max: 10).Should().Be(10);
        log[^1].Usec.Should().Be(t, "newest last");
        capture.CopyLog(log, filter: "gyro").Should().Be(0);

        var csv = capture.ToCsv().Split('\n');
        csv[0].Should().Be("time_s,gap_ms,device,control,x,y,z,unit");
        csv[2].Should().Contain(",2,\"pad0\",\"TriggerLeft\",");
        var json = JsonNode.Parse(capture.ToJson())!.AsObject();
        json["channels"]![0]!["rate_kind"]!.GetValue<string>().Should().Be("measured_arrival");
        json["log"]!.AsArray().Should().HaveCount(50);
        capture.Summary().Should().Contain("not hardware polling rates");

        string path = "user://capture_test/log.csv";
        capture.Save(path).Should().Be(Error.Ok);
        using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)) file.GetAsText().Should().StartWith("time_s,");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));

        capture.ResetStatistics();
        capture.Get("pad0/TriggerLeft").Count.Should().Be(0, "the channel stays, its statistics start again");
        capture.LogCount.Should().Be(0);
        capture.Clear();
        capture.Channels().Should().BeEmpty();
    }

    [Fact]
    public void HistoryPlot_KeepsStatistics_FitsItsRange_AndReadsValuesBack()
    {
        var plot = new AxisHistoryPlot { WindowSeconds = 2.0 };
        try
        {
            plot.SetChannels("X", "Y", "Z");
            for (int i = 0; i < 200; i++) plot.Add(new Vector4(i % 2 == 0 ? 9f : 11f, -3f, 0f, 0f), i / 100.0);
            var (mean, sd, count, rate) = plot.StatsOf(0);
            mean.Should().BeApproximately(10.0, 1e-6);
            sd.Should().BeApproximately(1.0, 0.01);
            count.Should().Be(200);
            rate.Should().BeApproximately(100.0, 0.01);
            plot.VisibleRange().Should().Be((-1f, 1f), "a fixed range until asked to fit");
            plot.AutoRange = true;
            var (lo, hi) = plot.VisibleRange();
            lo.Should().BeLessThan(-3f);
            hi.Should().BeGreaterThan(11f);
            plot.ValueAt(0, 1.005).Should().Be(9f, "the value at 1.00 s holds until 1.01 s");
            plot.ValueAt(1, -5).Should().BeNull("nothing before the first sample");
            plot.Paused = true;
            double paused = plot.Now();
            plot.Add(new Vector4(1f, 1f, 1f, 0f), 5.0);
            plot.Now().Should().Be(paused, "a paused graph stays where it was");
            plot.Paused = false;
            plot.Now().Should().Be(5.0);
        }
        finally { plot.Free(); }
    }

    [Fact]
    public void ScopeView_OpensLanesForNewDevices_AndLogsSamples()
    {
        var view = new InputScopeView { AutoPlotLimit = 4 };
        try
        {
            ulong t = 1_000_000;
            view.Observe(Axis(0, 0.5f), t);
            view.Observe(Axis(2, 0.5f), t += 1000);
            view.Observe(Axis(5, 0.7f), t += 1000);
            view.Observe(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true }, t += 1000);
            view.Capture.RecordSensor(0, MotionSensor.Accelerometer, new Vector3(0f, -9.8f, 0f), t += 1000);
            view.Observe(new InputEventMouseMotion { Relative = new Vector2(4, 0) }, t += 1000);

            view.PlottedChannels().Should().BeEquivalentTo(new[] { "pad0/Left Stick", "pad0/Right Stick", "pad0/TriggerRight", "pad0/accelerometer" },
                "sticks, triggers and sensors open lanes on their own (up to the limit); buttons and stick axes do not");
            view.SetPlotted("pad0/B", true);
            view.PlottedChannels().Should().Contain("pad0/B");
            view.SetPlotted("pad0/Left Stick", false);
            view.PlottedChannels().Should().NotContain("pad0/Left Stick");
            view.SetPlotted("pad0/Left Stick", true);
            view.PlottedChannels().Should().Contain("pad0/Left Stick");

            view.Refresh();
            view.RefreshLog();
            view.Capture.LogCount.Should().BeGreaterThan(6);
        }
        finally { view.Free(); }
    }

    [Fact]
    public void Wizard_OffersBothSides_AndEveryAxis()
    {
        CalibrationWizard.ControlsFor(CalibrationTarget.Stick).Select(c => c.Label).Should().Equal("Left Stick", "Right Stick");
        CalibrationWizard.ControlsFor(CalibrationTarget.Trigger).Select(c => c.Axes).Should().Equal("4", "5");
        CalibrationWizard.ControlsFor(CalibrationTarget.Pedal).Should().HaveCount(10, "wheels and pedals use axes past the standard six");

        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Stick, Axes = new[] { 2, 3 }, RestSeconds = 0.1 };
        try
        {
            wizard.Begin();
            wizard.Session.Axes.Should().Equal(2, 3);
            wizard.StickView.Title.Should().Be("Raw input — Right Stick");
            wizard.CorrectedStickView.Visible.Should().BeTrue("the corrected preview is shown next to the raw input");
        }
        finally { wizard.Free(); }
    }

    [Fact]
    public void Wizard_ListsEveryDevice_GreyingOutThoseWithNothingToCalibrate()
    {
        var choices = CalibrationWizard.DeviceChoices();
        foreach (var name in new[] { "Keyboard and mouse", "Touchscreen" })
            choices.Should().ContainSingle(c => c.Label.StartsWith(name)).Which.Unavailable.Should().NotBeEmpty("{0} has nothing to calibrate, and says why", name);
        choices.Should().ContainSingle(c => c.Label.StartsWith("Pen")).Which.Unavailable.Should().BeEmpty("a pen's pressure can be calibrated");
        choices.Should().ContainSingle(c => c.Device == SourceKey.Handheld, "this device's own gyroscope is offered on phones and tablets");
        foreach (int pad in Godot.Input.GetConnectedJoypads())
            choices.Should().ContainSingle(c => c.Device == pad).Which.Unavailable.Should().BeEmpty();
    }

    [Fact]
    public void HandheldGyroscope_IsNamedAsThisDevice()
    {
        var session = new CalibrationSession(CalibrationTarget.Gyroscope, SourceKey.Handheld) { RestSeconds = 0.1 };
        session.Start();
        session.Instructions.Should().Contain("device down");
        session.Update(new Vector4(0.01f, -0.02f, 0f, 0f), 0.2);
        session.Result.Should().NotBeNull();
        session.Result.ToString().Should().StartWith("Gyroscope (this device)");
        session.Result.GyroBias.X.Should().BeApproximately(0.01f, 1e-6f);
    }
}
