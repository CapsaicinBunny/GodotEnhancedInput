using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-41 … TOOL-44, DEV-15: fixes from reviewing the tools round.</summary>
[Collection("Godot")]
public class ReviewFiveTests
{
    private const double Dt = 1.0 / 60.0;

    private static void AroundTheEdge(CalibrationSession session, float low, float high)
    {
        for (int i = 0; i < 64; i++)
        {
            float t = i / 16f;   // top, right, bottom, left
            var p = t < 1 ? new Vector2(Mathf.Lerp(low, high, t), low)
                : t < 2 ? new Vector2(high, Mathf.Lerp(low, high, t - 1))
                : t < 3 ? new Vector2(Mathf.Lerp(high, low, t - 2), high)
                : new Vector2(low, Mathf.Lerp(high, low, t - 3));
            session.Update(new Vector4(p.X, p.Y, 0f, 1f), Dt);
            if (session.Stage == CalibrationStage.Done) return;
        }
    }

    [Fact]
    public void Touchpad_ThatStopsShortOfItsEdges_StillCalibrates()
    {
        var session = new CalibrationSession(CalibrationTarget.Touchpad, 0) { RestSeconds = 0.2 };
        session.Start();
        for (int i = 0; i < 20; i++) session.Update(Vector4.Zero, Dt);
        AroundTheEdge(session, 0.12f, 0.88f);
        session.Stage.Should().Be(CalibrationStage.Done, "a pad reaching 0.12…0.88 is what this calibration corrects");
        session.Result.RangeMeasured.Should().BeTrue();
        session.Result.Min.X.Should().BeApproximately(0.12f, 1e-5f);
        session.Result.CreateModifiers().Should().ContainSingle(m => m is RemapModifier);
    }

    [Fact]
    public void Touchpad_FinishedWithoutATouch_ReportsNoRange()
    {
        var session = new CalibrationSession(CalibrationTarget.Touchpad, 0) { RestSeconds = 0.2 };
        session.Start();
        for (int i = 0; i < 20; i++) session.Update(Vector4.Zero, Dt);
        session.Finish();
        var r = session.Result;
        r.Min.Should().Be(Vector4.Zero);
        r.Max.Should().Be(Vector4.Zero);
        r.RangeMeasured.Should().BeFalse();
        r.CreateModifiers().Should().BeEmpty();
        r.ToString().Should().Contain("no touches").And.NotContain("E+");
    }

    [Fact]
    public void Revert_PutsBackWhatTheProfileHeld_EvenWithNothingAppliedBefore()
    {
        var profile = new DeviceProfile();
        profile.AxisCalibration[0] = new Vector3(-0.9f, 0f, 0.9f);
        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Stick, RestSeconds = 0.2, Profile = profile };
        try
        {
            wizard.Begin();
            for (int i = 0; i < 20; i++) wizard.Feed(new Vector4(0.05f, -0.03f, 0f, 0f), Dt);
            for (int i = 0; i <= 64; i++)
            {
                float a = i / 64f * Mathf.Tau;
                wizard.Feed(new Vector4(Mathf.Cos(a), Mathf.Sin(a), 0f, 0f), Dt);
            }
            wizard.Applied.Should().NotBeNull("AutoApply wrote it into the profile");
            profile.AxisCalibration[0].Should().NotBe(new Vector3(-0.9f, 0f, 0.9f));
            profile.AxisCalibration.Should().ContainKey(1);

            wizard.Revert();
            wizard.Applied.Should().BeNull();
            profile.AxisCalibration[0].Should().Be(new Vector3(-0.9f, 0f, 0.9f), "Revert puts back what the profile held");
            profile.AxisCalibration.Should().NotContainKey(1);
        }
        finally { wizard.Free(); }
    }

    [Fact]
    public void Calibration_IsCanceled_WhenItsPadDisconnects_NotWhenAnotherComesOrGoes()
    {
        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Stick, Device = 3, RestSeconds = 0.5 };
        try
        {
            wizard.Begin();
            wizard.OnJoyConnectionChanged(5, true);
            wizard.OnJoyConnectionChanged(5, false);
            wizard.Session.Stage.Should().Be(CalibrationStage.Rest, "another pad does not disturb it");
            wizard.OnJoyConnectionChanged(3, false);
            wizard.Session.Stage.Should().Be(CalibrationStage.Canceled, "a pad that is gone reads zeros, not a measurement");
        }
        finally { wizard.Free(); }
    }

    [Fact]
    public void MouseDrags_AreNotPenPressure_UntilAPenShowsItself()
    {
        using var rig = new Rig();
        var pressure = SourceKey.ForPen(PenChannel.Pressure);
        rig.Player.FeedEvent(new InputEventMouseMotion { Pressure = 1f, Relative = new Vector2(3, 0) });
        rig.Player.Raw.GetCurrent(pressure).X.Should().Be(0f, "a mouse dragged with its left button reports pressure 1");
        rig.Player.Raw.PenSeen.Should().BeFalse();

        rig.Player.FeedEvent(new InputEventMouseMotion { Pressure = 0.4f });
        rig.Player.Raw.PenSeen.Should().BeTrue();
        rig.Player.Raw.GetCurrent(pressure).X.Should().BeApproximately(0.4f, 1e-5f);
        rig.Player.FeedEvent(new InputEventMouseMotion { Pressure = 1f });
        rig.Player.Raw.GetCurrent(pressure).X.Should().Be(1f, "a pen pressed all the way");
    }

    [Fact]
    public void EditorProfiling_GivesBackTheGamesOwnProfiler()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var own = Hosted.Runtime(system);
            var other = Hosted.Runtime(system);
            var profiler = own.StartProfiling();
            var mine = new System.Collections.Generic.HashSet<string> { "jump" };
            profiler.Actions = mine;

            system.OnDebuggerMessage("profile_start", new Godot.Collections.Array { 60, "fire" });
            system.StreamProfilerFrames(0);
            own.Profiler.Should().BeSameAs(profiler);
            own.Profiler.Actions.Should().Contain("fire");
            other.Profiler.Should().NotBeNull();

            system.OnDebuggerMessage("profile_stop", new Godot.Collections.Array());
            own.Profiler.Should().BeSameAs(profiler, "the game attached it: stopping the editor's profiling keeps it");
            own.Profiler.Actions.Should().BeSameAs(mine);
            own.IsProfiling.Should().BeTrue();
            other.Profiler.Should().BeNull("the editor attached that one");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Capture_AfterAReset_RecordsUnchangedPolledValues_AndExportsSafeCsv()
    {
        var capture = new InputCapture();
        capture.Record("xr:left, hand", "trigger \"a\"", CaptureKind.Axis, 1, "", Vector3.Zero, 1000);
        capture.ResetStatistics();
        // Polled channels record only changes, but an emptied channel takes its next reading.
        var poll = typeof(InputCapture).GetMethod("RecordChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        poll.Invoke(capture, new object[] { "xr:left, hand", "trigger \"a\"", CaptureKind.Axis, 1, "", Vector3.Zero, 2000UL });
        capture.Get("xr:left, hand/trigger \"a\"").Count.Should().Be(1);

        var csv = capture.ToCsv().Split('\n');
        csv[1].Should().Contain("\"xr:left, hand\",\"trigger \"\"a\"\"\"");
    }

    [Fact]
    public void TouchpadPaths_RejectAMistypedTouchpad()
    {
        InputSourcePath.Parse("pad:touchpad_2/fingers").TouchpadIndex.Should().Be(2);
        var parse = () => InputSourcePath.Parse("pad:touchpadx/position");
        parse.Should().Throw<System.FormatException>();
    }

    [Fact]
    public void Profiler_ShowsABindingsSource_AsItIsNow()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, InputSourcePath.Parse("pad:a"));
        var profiler = new InputProfiler();
        profiler.SourceName(binding, binding.Source).Should().Be("pad:a");
        binding.Source.JoyButton = JoyButton.B;
        profiler.SourceName(binding, binding.Source).Should().Be("pad:b", "a source edited while profiling shows its new path");
    }
}
