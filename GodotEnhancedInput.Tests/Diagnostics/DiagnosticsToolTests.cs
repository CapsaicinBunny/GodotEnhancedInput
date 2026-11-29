using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-11 … TOOL-17: hardware diagnostics, output testing, recording tools, the diagnostics report.</summary>
[Collection("Godot")]
public class DiagnosticsToolTests
{
    private static InputEventJoypadMotion Axis(JoyAxis axis, float value, int device = 0) => new() { Axis = axis, AxisValue = value, Device = device };

    // ------------------------------------------------------------------
    //  Hardware diagnostics
    // ------------------------------------------------------------------

    [Fact]
    public void HardwareMonitor_MeasuresDriftNoiseRangeAndRate_PerControl()
    {
        using var rig = new Rig();
        rig.Player.HardwareMonitor.Should().BeNull("off by default");
        rig.Player.Raw.Observer.Should().BeNull();
        ulong now = 5_000_000;
        rig.Player.Clock = () => now;
        var monitor = rig.Player.StartHardwareMonitor();
        rig.Player.StartHardwareMonitor().Should().BeSameAs(monitor);

        // A worn stick: rests at 0.08 and jitters by ±0.004, one changed value every millisecond.
        for (int i = 0; i < 40; i++)
        {
            rig.Player.FeedEvent(Axis(JoyAxis.LeftX, 0.08f + (i % 2 == 0 ? 0.004f : -0.004f)));
            now += 1_000;
        }
        // Then pushed only to ±0.7.
        foreach (float v in new[] { 0.3f, 0.7f, 0.4f, -0.2f, -0.7f, 0f })
        {
            rig.Player.FeedEvent(Axis(JoyAxis.LeftX, v));
            now += 1_000;
        }
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        rig.Tick();

        var stats = monitor.Get(SourceKey.ForJoyAxis(JoyAxis.LeftX, 0));
        stats.Should().NotBeNull();
        stats.IsAnalog.Should().BeTrue();
        stats.Samples.Should().Be(47, "46 values, plus the zero a sign change passes through (0.4 → −0.2)");
        stats.Arrivals.Should().Be(46, "that zero arrived with its event");
        stats.SampleRate.Should().BeApproximately(1000.0, 1.0, "values arrived a millisecond apart (measured, not the polling rate)");
        stats.PeakRate.Should().BeApproximately(1000.0, 1.0);
        stats.RestMean.X.Should().BeApproximately(0.08f, 0.01f);
        stats.Drift.Should().BeGreaterThan(0.05f);
        stats.Noise.Should().BeInRange(0.003f, 0.02f);
        stats.Jitter.Should().BeApproximately(0.008f, 0.001f);
        stats.Min.X.Should().Be(-0.7f);
        stats.Max.X.Should().Be(0.7f);
        stats.Name.Should().Be("joypad #0 axis LeftX");

        monitor.Get(SourceKey.ForJoyButton(JoyButton.A, 0)).IsAnalog.Should().BeFalse();
        var findings = monitor.Findings();
        findings.Should().Contain(f => f.Contains("drifts"));
        findings.Should().Contain(f => f.Contains("only reached"));
        monitor.ToText().Should().Contain("not hardware polling rates");

        rig.Player.StopHardwareMonitor().Should().BeSameAs(monitor);
        rig.Player.Raw.Observer.Should().BeNull();
    }

    [Fact]
    public void Monitor_CanBeFedWithoutAPlayer_AndFiltersKinds()
    {
        var monitor = new InputChannelMonitor { Kinds = new HashSet<RawKind> { RawKind.JoyAxis } };
        monitor.Observe(Axis(JoyAxis.RightY, 0.5f, 2), 100);
        monitor.Observe(new InputEventKey { PhysicalKeycode = Key.W, Pressed = true }, 200);
        monitor.Controls.Should().ContainSingle().Which.Key.Should().Be(SourceKey.ForJoyAxis(JoyAxis.RightY, 2));
        monitor.Enabled = false;
        monitor.Observe(Axis(JoyAxis.RightY, 0.6f, 2), 300);
        monitor.Get(SourceKey.ForJoyAxis(JoyAxis.RightY, 2)).Samples.Should().Be(1);
        monitor.Clear();
        monitor.Controls.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    //  Output testing
    // ------------------------------------------------------------------

    private class FakeOutput : IHapticsOutput
    {
        public readonly List<string> Calls = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add($"start {device} {weak:0.##} {strong:0.##}");
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device} {color.ToHtml(false)}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add($"handheld {milliseconds}");
        public void StartTriggers(int device, float left, float right, float seconds) => Calls.Add($"triggers {device} {left:0.##} {right:0.##}");
    }

    private sealed class FakeAdaptiveOutput : FakeOutput, IAdaptiveTriggerOutput
    {
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance) => Calls.Add($"resistance {device} {side} {resistance.Mode}");
    }

    [Fact]
    public void OutputTester_DrivesMotorsLightsAndTriggers_AndLogsEachCommand()
    {
        var output = new FakeOutput();
        var tester = new OutputTester(output);
        tester.Rumble(1, 1f, 0f, 0.5f);
        tester.TriggerRumble(1, 0.5f, 0f, 0.2f);
        tester.SetLight(1, Colors.Red);
        tester.Handheld(150);
        tester.SetTriggerResistance(1, TriggerSide.Right, TriggerResistance.Feedback(0.3f, 0.8f)).Should().BeFalse("Godot's own output has no adaptive triggers");
        output.Calls.Should().Equal("start 1 1 0", "triggers 1 0.5 0", "light 1 ff0000", "handheld 150");
        tester.Log.Should().HaveCount(5);
        tester.Log[^1].Should().Contain("not supported");

        var adaptive = new FakeAdaptiveOutput();
        new OutputTester(adaptive).SetTriggerResistance(0, TriggerSide.Left, TriggerResistance.Weapon(0.2f, 0.5f, 1f)).Should().BeTrue();
        adaptive.Calls.Should().Equal("resistance 0 Left Weapon");
    }

    [Fact]
    public void OutputTester_PlaysPatterns_RampsUp_AndStopsWhenDone()
    {
        OutputTester.Patterns.Should().HaveCountGreaterThan(5);
        OutputTester.Pattern("weak motor (high frequency)").Strong.Should().Be(0f);
        var output = new FakeOutput();
        var tester = new OutputTester(output) { RefreshSeconds = 0.05f };

        tester.PlayDirect(OutputTester.Pattern("Ramp up"), 2);
        tester.IsPlaying.Should().BeTrue();
        for (int i = 0; i < 40 && tester.IsPlaying; i++) tester.Update(0.05);
        tester.IsPlaying.Should().BeFalse("the 1.5 s ramp is over");
        var levels = output.Calls.Where(c => c.StartsWith("start 2")).Select(c => float.Parse(c.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        levels.Should().HaveCountGreaterThan(25, "a send every 50 ms");
        levels.Should().BeInAscendingOrder("the ramp rises");
        levels.Last().Should().BeGreaterThan(0.9f);
        output.Calls[^1].Should().Be("stop 2");

        output.Calls.Clear();
        tester.CycleLight(0);
        tester.Update(1.0);
        tester.Update(1.0);
        output.Calls.Should().HaveCount(3);
        output.Calls.Distinct().Should().HaveCount(3, "the colour moves around the wheel");
        tester.Stop(0);
        tester.IsCyclingLight.Should().BeFalse();
    }

    [Fact]
    public void OutputTester_ThroughAPlayer_UsesItsHaptics()
    {
        using var rig = new Rig();
        var output = new FakeOutput();
        rig.Player.HapticsOutput = output;
        rig.Player.JoypadDevices.Add(1);
        var tester = new OutputTester(output);
        var handle = tester.Play(rig.Player, HapticEffect.Constant(0.5f, 1f, 0.3f));
        handle.Should().NotBeNull();
        rig.Player.UpdateHaptics(0.01);
        output.Calls.Should().Contain(c => c.StartsWith("start 1"));
    }

    // ------------------------------------------------------------------
    //  Recording tools
    // ------------------------------------------------------------------

    private static (EnhancedInputMappingContext context, EnhancedInputAction jump, InputRecording recording) RecordSession()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("gameplay", Make.Bind(jump, Key.Space, new PressedTrigger()));
        using var rig = new Rig().Add(context);
        var recording = rig.Player.StartRecording("level 1");
        rig.Tick(3);
        rig.Press(Key.Space).Tick();
        rig.Release(Key.Space).Tick(2);
        rig.Player.FeedEvent(Axis(JoyAxis.LeftX, 0.5f, 1));
        rig.Player.SetVirtualControl("stick", new Vector3(0.2f, 0f, 0f));
        rig.Tick(4);
        rig.Player.StopRecording();
        return (context, jump, recording);
    }

    [Fact]
    public void RecordingInspector_SummarizesDescribesAndCuts()
    {
        var (_, _, recording) = RecordSession();
        var summary = RecordingInspector.Summarize(recording);
        summary.Ticks.Should().Be(10);
        summary.Inputs.Should().Be(4);
        summary.TicksWithInput.Should().Be(3);
        summary.FirstInputTick.Should().Be(3);
        summary.LastInputTick.Should().Be(6);
        summary.MaxInputsPerTick.Should().Be(2);
        summary.ByDevice.Should().Contain("keyboard", 2).And.Contain("joypad 1", 1).And.Contain("virtual controls", 1);
        summary.ByKind[RecordedInputKind.Event].Should().Be(3);
        summary.Duration.Should().BeApproximately(10 * Rig.Dt, 1e-9);
        summary.Notes.Should().Be("level 1");

        var tick = recording.Ticks[3];
        RecordingInspector.Describe(tick.Inputs[0]).Should().Be("key Space down");
        RecordingInspector.Describe(recording.Ticks[6].Inputs[0]).Should().Be("joypad 1 LeftX 0.5");
        RecordingInspector.Describe(recording.Ticks[6].Inputs[1]).Should().Be("virtual stick = 0.2");
        var text = RecordingInspector.ToText(recording);
        text.Should().Contain("tick 3").And.Contain("key Space up").And.Contain("level 1");
        RecordingInspector.TickTimes(recording)[3].Should().BeApproximately(3 * Rig.Dt, 1e-9);

        var trimmed = RecordingInspector.Trim(recording);
        trimmed.Ticks.Should().HaveCount(4);
        RecordingInspector.Summarize(trimmed).Inputs.Should().Be(4);
        RecordingInspector.Slice(recording, 3, 4).Ticks.Should().HaveCount(2);
        RecordingInspector.Trim(new InputRecording()).Ticks.Should().BeEmpty();
    }

    [Fact]
    public void RecordingPlayback_StepsSeeksAndPlays_Deterministically_WithTheProfiler()
    {
        var (context, jump, recording) = RecordSession();
        using var rig = new Rig().Add(context);
        var profiler = rig.Player.StartProfiling();
        var playback = new RecordingPlayback(rig.Player, recording);
        var replayed = new List<int>();
        playback.TickReplayed += replayed.Add;

        playback.Restart();
        rig.Player.IsReplaying.Should().BeTrue();
        for (int i = 0; i < 4; i++) playback.Step().Should().BeTrue();
        playback.Position.Should().Be(4);
        rig.Player.WasTriggered(jump).Should().BeTrue("tick 3 replayed the press");
        replayed.Should().Equal(0, 1, 2, 3);
        profiler.Latest.Final("jump").Phase.Should().Be(TriggerPhase.Triggered);

        playback.Seek(1);
        playback.Position.Should().Be(2, "going back replays from the start");
        rig.Player.WasTriggered(jump).Should().BeFalse();
        playback.Seek(3);
        rig.Player.WasTriggered(jump).Should().BeTrue("the same tick gives the same result");

        playback.Play();
        playback.IsPlaying.Should().BeTrue();
        playback.Speed = 2.0;
        playback.Update(3 * Rig.Dt);
        playback.Position.Should().Be(10, "6 ticks at double speed, capped at the end");
        playback.IsFinished.Should().BeTrue();
        playback.IsPlaying.Should().BeFalse();
        rig.Player.IsReplaying.Should().BeFalse();
        playback.Step().Should().BeFalse();
    }

    // ------------------------------------------------------------------
    //  Diagnostics report
    // ------------------------------------------------------------------

    [Fact]
    public void Report_WithoutASystem_DescribesTheKeyboardAndJoypads_AsTextAndJson()
    {
        var report = DiagnosticsReport.Capture(null);
        report.Engine.Should().NotBeNullOrEmpty();
        report.OperatingSystem.Should().NotBeNullOrEmpty();
        report.PluginVersion.Should().NotBeNullOrEmpty();
        report.Devices.Should().Contain(d => d.Kind == InputDeviceKind.KeyboardMouse);
        report.Notes = "stick drifts after an hour";

        var monitor = new InputChannelMonitor();
        monitor.Observe(Axis(JoyAxis.LeftX, 0.1f), 0);
        report.Hardware = monitor;
        var session = new CalibrationSession(CalibrationTarget.Gyroscope) { RestSeconds = 0.1 };
        session.Start();
        for (int i = 0; i < 10; i++) session.Update(new Vector4(0.01f, 0f, 0f, 0f), 0.02);
        report.Calibrations.Add(session.Result);

        var text = report.ToText();
        text.Should().Contain("Keyboard and mouse").And.Contain("stick drifts").And.Contain("Gyroscope").And.Contain("not hardware polling rates");
        var json = JsonNode.Parse(report.ToJson())!.AsObject();
        json["format"]!.GetValue<int>().Should().Be(1);
        json["devices"]!.AsArray().Should().NotBeEmpty();
        json["hardware"]!["controls"]!.AsArray().Should().ContainSingle();
        json["calibrations"]![0]!["target"]!.GetValue<string>().Should().Be("Gyroscope");

        string path = "user://diagnostics_test/report.json";
        report.Save(path).Should().Be(Error.Ok);
        using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)) file.GetAsText().Should().Contain("\"devices\"");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    [Fact]
    public void Report_FromASystem_ListsDevicesPlayersAndContexts_WithoutSerials()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var p1 = system.AddPlayer();
            system.NotifyJoypadConnection(0, true, "030000005e040000e002000000007801", "SN-12345", "Xbox Wireless Controller");
            system.AssignJoypad(p1, 0, "030000005e040000e002000000007801");
            p1.AddContext(Make.Context("vehicle"), 7);
            p1.StartProfiling();

            var report = DiagnosticsReport.Capture(system);
            var pad = report.Devices.Single(d => d.Kind == InputDeviceKind.Joypad);
            pad.Owner.Should().Be(p1.PlayerIndex);
            pad.Id.Should().NotContain("SN-12345", "serial numbers identify a person's unit and are left out");
            pad.Serial.Should().BeEmpty();
            pad.Layout.Should().NotBeNull();
            pad.Layout.FindControl("left_stick").Should().NotBeNull();
            report.Players.Should().Contain(p => p.Index == p1.PlayerIndex && p.Contexts.Contains(ValueTuple.Create("vehicle", 7)));
            report.ToText().Should().Contain("context vehicle (priority 7)").And.NotContain("SN-12345");
            report.ToJson().Should().Contain("\"controls\"").And.NotContain("SN-12345");

            DiagnosticsReport.Capture(system, includeSerials: true).Devices.Single(d => d.Kind == InputDeviceKind.Joypad).Serial.Should().Be("SN-12345");
        }
        finally { system.Free(); }
    }
}
