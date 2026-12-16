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
        public void StartJoypad(int device, float weak, float strong, float seconds) => Calls.Add(FormattableString.Invariant($"start {device} {weak:0.##} {strong:0.##}"));
        public void StopJoypad(int device) => Calls.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) => Calls.Add($"light {device} {color.ToHtml(false)}");
        public void VibrateHandheld(int milliseconds, float amplitude) => Calls.Add($"handheld {milliseconds}");
        public void StartTriggers(int device, float left, float right, float seconds) => Calls.Add(FormattableString.Invariant($"triggers {device} {left:0.##} {right:0.##}"));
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
    public void OutputTester_ThroughAUser_UsesItsHaptics()
    {
        using var rig = new UserRig();
        rig.Host.NotifyJoypadConnection(1, true, "guid-ot", "serial-ot", "Xbox Wireless Controller");   // a model that rumbles
        rig.User.SetRoute(InputRoute.ForDevices(rig.Host.GetJoypadDevice(1)));
        var output = new FakeOutput();
        rig.User.Haptics.Output = output;
        var tester = new OutputTester(output);
        var handle = tester.Play(rig.User, HapticEffect.Constant(0.5f, 1f, 0.3f));
        handle.Should().NotBeNull();
        rig.Tick();
        output.Calls.Should().Contain(c => c.StartsWith("start 1"));
        rig.User.Close();
        tester.Play(rig.User, HapticEffect.Constant(0.5f, 1f, 0.3f)).Should().BeNull("a closed user plays nothing");
    }

    [Fact]
    public void StandaloneToolTickAdvancesAndStopsAHapticEffect()
    {
        using var rig = new UserRig();
        rig.Host.NotifyJoypadConnection(1, true, "tool-pad", "tool-serial", "Xbox Wireless Controller");
        rig.User.SetRoute(InputRoute.ForDevices(rig.Host.GetJoypadDevice(1)));
        var output = new FakeOutput();
        rig.User.Haptics.Output = output;

        var handle = new OutputTester(output).Play(rig.User, HapticEffect.Constant(0.5f, 1f, 0.3f));
        Assert.True(handle.IsPlaying);
        Assert.Contains(output.Calls, call => call.StartsWith("start 1"));
        rig.Host.TickUser(rig.User.State, 0.21);
        Assert.True(handle.IsPlaying);
        Assert.True(output.Calls.Count(call => call.StartsWith("start 1")) >= 2);
        rig.Host.TickUser(rig.User.State, 0.11);
        Assert.False(handle.IsPlaying);
        Assert.Equal("stop 1", output.Calls[^1]);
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
        using var rig = new UserRig().Add(context);
        var profiler = rig.User.Diagnostics.StartProfiling();
        var playback = new RecordingPlayback(rig.User, recording);
        var replayed = new List<int>();
        playback.TickReplayed += replayed.Add;

        playback.Restart();
        rig.User.Recording.IsReplaying.Should().BeTrue();
        for (int i = 0; i < 4; i++) playback.Step().Should().BeTrue();
        playback.Position.Should().Be(4);
        rig.User.WasTriggered(jump).Should().BeTrue("tick 3 replayed the press");
        replayed.Should().Equal(0, 1, 2, 3);
        profiler.Latest.Final("jump").Phase.Should().Be(TriggerPhase.Triggered);

        playback.Seek(1);
        playback.Position.Should().Be(2, "going back replays from the start");
        rig.User.WasTriggered(jump).Should().BeFalse();
        playback.Seek(3);
        rig.User.WasTriggered(jump).Should().BeTrue("the same tick gives the same result");

        playback.Play();
        playback.IsPlaying.Should().BeTrue();
        playback.Speed = 2.0;
        playback.Update(3 * Rig.Dt);
        playback.Position.Should().Be(10, "6 ticks at double speed, capped at the end");
        playback.IsFinished.Should().BeTrue();
        playback.IsPlaying.Should().BeFalse();
        rig.User.Recording.IsReplaying.Should().BeFalse();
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
        json["format"]!.GetValue<int>().Should().Be(2);
        json["devices"]!.AsArray().Should().NotBeEmpty();
        json["hardware"]!["controls"]!.AsArray().Should().ContainSingle();
        json["calibrations"]![0]!["target"]!.GetValue<string>().Should().Be("Gyroscope");

        string path = "user://diagnostics_test/report.json";
        report.Save(path).Should().Be(Error.Ok);
        using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)) file.GetAsText().Should().Contain("\"devices\"");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    [Fact]
    public void Report_FromAHost_ListsDevicesUsersAndContexts_WithoutSerials()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.NotifyJoypadConnection(0, true, "030000005e040000e002000000007801", "SN-12345", "Xbox Wireless Controller");
            var driver = system.CreateUser(InputRoute.ForDevices(system.GetJoypadDevice(0)), new InputUserOptions { Name = "driver" });
            driver.PushContext(Make.Context("vehicle"), 7);
            driver.Diagnostics.StartProfiling();

            var report = DiagnosticsReport.Capture(system);
            var pad = report.Devices.Single(d => d.Kind == InputDeviceKind.Joypad);
            pad.Users.Should().Equal("driver");
            pad.Id.Should().NotContain("SN-12345", "serial numbers identify a person's unit and are left out");
            pad.Serial.Should().BeEmpty();
            pad.Layout.Should().NotBeNull();
            pad.Layout.FindControl("left_stick").Should().NotBeNull();
            report.Users.Should().Contain(u => u.Name == "driver" && u.Id == driver.Id.ToString() && u.Contexts.Contains(ValueTuple.Create("vehicle", 7))
                                               && u.Devices.Contains(pad.Id));
            report.ToText().Should().Contain("context vehicle (priority 7)").And.NotContain("SN-12345");
            report.ToJson().Should().Contain("\"controls\"").And.NotContain("SN-12345");

            DiagnosticsReport.Capture(system, includeSerials: true).Devices.Single(d => d.Kind == InputDeviceKind.Joypad).Serial.Should().Be("SN-12345");
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  The tools on a user (api-proposal.md §6, §7.1)
    // ------------------------------------------------------------------

    [Fact]
    public void Calibration_ReadsAUsersRawInput()
    {
        using var rig = new UserRig();
        var session = new CalibrationSession(CalibrationTarget.Stick, device: 1);
        session.ReadUser(rig.User).Should().Be(Vector4.Zero);
        rig.User.Feed(Axis(JoyAxis.LeftX, 0.4f, 1));
        rig.User.Feed(Axis(JoyAxis.LeftY, -0.2f, 1));
        rig.Tick();
        var reading = session.ReadUser(rig.User);
        reading.X.Should().BeApproximately(0.4f, 1e-5f);
        reading.Y.Should().BeApproximately(-0.2f, 1e-5f);
        rig.User.Close();
        session.ReadUser(rig.User).Should().Be(Vector4.Zero, "a closed user reads nothing");
        session.ReadUser(null).Should().Be(Vector4.Zero);
    }

    [Fact]
    public void Profiler_NamesTheUser_AndKeepsItInJson()
    {
        using var rig = new UserRig();
        rig.User.Name = "probe";
        var jump = Make.Action("jump");
        rig.Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var profiler = rig.User.Diagnostics.StartProfiling(4);
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        var frame = profiler.Latest;
        frame.User.Should().Be(rig.User.Id.ToString());
        frame.UserName.Should().Be("probe");
        var back = InputProfiler.FrameFromJson(InputProfiler.FrameToJson(frame));
        back.User.Should().Be(frame.User);
        back.UserName.Should().Be("probe");
        profiler.ToText().Should().Contain("(probe)");
    }

    [Fact]
    public void ProfilerView_ProfilesAUser()
    {
        using var rig = new UserRig();
        var view = new InputProfilerView();
        try
        {
            view.User = rig.User;
            rig.User.Diagnostics.IsProfiling.Should().BeTrue();
            view.Profiler.Should().BeSameAs(rig.User.Diagnostics.Profiler);
            view.User.Should().BeSameAs(rig.User);
        }
        finally { view.Free(); }
    }

    // The debugger's profile stream covers the host's users: each gets a profiler while it runs, and loses it after.
    [Fact]
    public void ProfilerAndPromptsUseTheCompiledContextLocalBinding()
    {
        var action = Make.Action("inspect");
        var binding = Make.Bind(action, Key.A).Rebindable("common");
        binding.Id = "inspect_key";
        var foot = Make.Context("foot", binding);
        var vehicle = Make.Context("vehicle", binding);
        var parent = new InputBindingLayout { Id = "parent" };
        parent.SetSource(foot, binding, InputSource.ForKey(Key.J));
        parent.SetSource(vehicle, binding, InputSource.ForKey(Key.V));
        var layout = new InputBindingLayout { Id = "child", Parent = parent };
        layout.SetRebindId(foot, binding, "foot_slot");

        using var rig = new UserRig().Add(foot).Add(vehicle);
        rig.User.Layouts.Set(layout);
        rig.User.Rebinding.Rebind("foot_slot", InputSource.ForKey(Key.K));
        var profiler = rig.User.Diagnostics.StartProfiling();
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.False(rig.User.IsInputDown(action));
        rig.User.Feed(Rig.KeyEvent(Key.K, true));
        rig.Tick();

        Assert.True(rig.User.IsInputDown(action));
        // The layout view (as used by the editor) shows the authored input before user overrides.
        Assert.Equal(Key.J, layout.Resolve(foot, binding).Source.Key);
        Assert.Equal(Key.V, layout.Resolve(vehicle, binding).Source.Key);
        Assert.Equal(Key.K, rig.User.Layouts.Resolve(foot, binding).Source.Key);
        Assert.Equal(Key.V, rig.User.Layouts.Resolve(vehicle, binding).Source.Key);
        var prompts = rig.User.Prompts.List(action, InputDeviceKind.KeyboardMouse);
        Assert.Contains(prompts, prompt => prompt.Source.Key == Key.K);
        Assert.Contains(prompts, prompt => prompt.Source.Key == Key.V);
        var final = profiler.Frames[^1].Final(action.Name);
        Assert.Contains(final.Bindings, row => row.Context == foot.Name && row.Source == InputSourcePath.Format(InputSource.ForKey(Key.K)));
        Assert.Contains(final.Bindings, row => row.Context == vehicle.Name && row.Source == InputSourcePath.Format(InputSource.ForKey(Key.V)));
    }

    [Fact]
    public void TheDebuggerStream_ProfilesUsers()
    {
        using var rig = new UserRig();
        rig.Host.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 16 });
        rig.Host.StreamProfilerFrames(0.0);
        rig.User.Diagnostics.IsProfiling.Should().BeTrue();
        var late = rig.Host.CreateUser(InputRoute.Manual());
        rig.Host.StreamProfilerFrames(0.0);
        late.Diagnostics.IsProfiling.Should().BeTrue("a user made while streaming is streamed too");
        late.Close();
        rig.Host.StreamProfilerFrames(0.0);   // a closed user's runtime is let go
        rig.Host.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
        rig.User.Diagnostics.IsProfiling.Should().BeFalse("the stream attached it, so the stream takes it away");
    }

    // A calibration seeds the live memory of a user's binding (the diagnostics copy would change nothing).
    [Fact]
    public void Calibration_SeedsAUsersBinding()
    {
        using var rig = new UserRig();
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var deadzone = new DeadzoneModifier { Adaptive = true };
        var binding = Make.Bind(look, InputSourcePath.Parse("pad:left_stick"), deadzone);
        rig.Add(Make.Context("C", binding));
        rig.Tick();
        var session = new CalibrationSession(CalibrationTarget.Stick) { RestSeconds = 0.1 };
        session.Start();
        for (int i = 0; i < 30 && session.Stage == CalibrationStage.Rest; i++) session.Update(new Vector4(0.05f, -0.03f, 0, 0), Rig.Dt);
        for (int i = 0; i <= 64 && session.Stage == CalibrationStage.Range; i++)
            session.Update(new Vector4(Mathf.Cos(Mathf.Tau * i / 64), Mathf.Sin(Mathf.Tau * i / 64), 0f, 0f), Rig.Dt);
        var result = session.Result;
        result.Should().NotBeNull();

        result.ApplyTo(deadzone, rig.User, binding).Should().BeTrue();
        var seeded = rig.User.Diagnostics.GetModifierMemory(binding, deadzone, look);
        seeded.HasPrevious.Should().BeTrue();
        seeded.Previous.X.Should().BeApproximately(result.Rest.X, 1e-4f);
        deadzone.FreezeLearning.Should().BeTrue();
        result.ApplyTo(new GyroCalibrationModifier(), rig.User, binding).Should().BeFalse("not a gyroscope result");
        rig.User.Close();
        FluentActions.Invoking(() => result.ApplyTo(deadzone, rig.User, binding)).Should().Throw<ObjectDisposedException>();
    }

    // The user replayed into is ticked by its host too: the playback stops rather than drift off the recording.
    [Fact]
    public void RecordingPlayback_StopsWhenTheHostTicksTheUser()
    {
        var (context, _, recording) = RecordSession();
        using var rig = new UserRig().Add(context);
        var playback = new RecordingPlayback(rig.User, recording);
        playback.Restart();
        playback.Step().Should().BeTrue();
        playback.Step().Should().BeTrue();
        rig.Tick();   // the host ticks every user, this one too
        playback.Step().Should().BeFalse("its replay ran ahead of the playback");
        rig.User.Recording.IsReplaying.Should().BeFalse();
        playback.Restart();
        playback.Step().Should().BeTrue("a restart starts over");
        DiagnosticsReport.Capture(rig.Host).ToJson().Should().Contain("\"format\": 2");
    }

    // Playing, the host ticks the user before the first step: Update stops the playback as Step does, and does not
    // start the replay over within the same call.
    [Fact]
    public void RecordingPlayback_Update_StopsWhenTheHostTicksTheUser_EvenAtTheStart()
    {
        var (context, _, recording) = RecordSession();
        using var rig = new UserRig().Add(context);
        var playback = new RecordingPlayback(rig.User, recording);
        playback.Play();
        rig.Tick();   // the host ticks every user, this one too
        playback.Update(5 * Rig.Dt);
        playback.IsPlaying.Should().BeFalse();
        playback.Position.Should().Be(0, "no tick is replayed after the playback stopped");
        rig.User.Recording.IsReplaying.Should().BeFalse("the playback stopped its replay");
    }
    // A delta or speed that is not a finite number (a NaN from a division by zero) advances nothing, and does not stay
    // in the carried time: later updates play at the recorded pace again.
    [Theory]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(0.0, double.PositiveInfinity)]
    [InlineData(1.0 / 60.0, double.NaN)]
    public void RecordingPlayback_Update_IgnoresATimeThatIsNotANumber(double delta, double speed)
    {
        var (context, _, recording) = RecordSession();
        using var rig = new UserRig().Add(context);
        var playback = new RecordingPlayback(rig.User, recording) { Speed = speed };
        playback.Play();
        playback.Update(delta);
        playback.Position.Should().Be(0, "no time passed that can be counted");
        playback.Speed = 1.0;
        playback.Update(recording.Ticks[0].Delta);
        playback.Position.Should().Be(1, "one recorded tick's time plays one tick");
    }
}
