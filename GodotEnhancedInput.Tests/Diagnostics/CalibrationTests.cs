using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-7 … TOOL-10: the calibration session, its results and the wizard.</summary>
[Collection("Godot")]
public class CalibrationTests
{
    private const double Dt = 1.0 / 60.0;

    private static void Rest(CalibrationSession session, Vector4 at, double seconds, float noise = 0f)
    {
        int n = (int)Math.Ceiling(seconds / Dt) + 1;
        for (int i = 0; i < n && session.Stage == CalibrationStage.Rest; i++)
        {
            float wobble = i % 2 == 0 ? noise : -noise;
            session.Update(at + new Vector4(wobble, -wobble, wobble, 0f), Dt);
        }
    }

    private static void Circle(CalibrationSession session, float radius, int steps = 64)
    {
        for (int i = 0; i <= steps && session.Stage == CalibrationStage.Range; i++)
        {
            float angle = Mathf.Tau * i / steps;
            session.Update(new Vector4(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f, 0f), Dt);
        }
    }

    [Fact]
    public void Stick_MeasuresDriftNoiseAndRange_AndFillsADeviceProfile()
    {
        var session = new CalibrationSession(CalibrationTarget.Stick, device: 1);
        session.Axes.Should().Equal((int)JoyAxis.LeftX, (int)JoyAxis.LeftY);
        session.Stage.Should().Be(CalibrationStage.Idle);
        var stages = new List<CalibrationStage>();
        session.StageChanged += stages.Add;

        session.Start();
        session.Instructions.Should().Contain("Let go");
        Rest(session, new Vector4(0.1f, -0.05f, 0f, 0f), 1.6, noise: 0.01f);
        session.Stage.Should().Be(CalibrationStage.Range, "1.5 s at rest");
        session.Coverage.Should().Be(0f);
        Circle(session, 1f);
        session.Stage.Should().Be(CalibrationStage.Done, "every direction reached the edge");
        stages.Should().Equal(CalibrationStage.Rest, CalibrationStage.Range, CalibrationStage.Done);

        var result = session.Result;
        result.Device.Should().Be(1);
        result.Rest.X.Should().BeApproximately(0.1f, 0.002f);
        result.Rest.Y.Should().BeApproximately(-0.05f, 0.002f);
        result.Drift.Should().BeApproximately(new Vector2(0.1f, -0.05f).Length(), 0.003f);
        result.Noise.X.Should().BeApproximately(0.01f, 0.002f);
        result.Min.X.Should().BeApproximately(-1f, 1e-4f);
        result.Max.Y.Should().BeApproximately(1f, 1e-4f);
        result.Coverage.Should().Be(1f);
        result.SuggestedDeadzone.Should().BeInRange(0.15f, 0.2f, "drift 0.11 + 4 × noise 0.01 + 0.02");
        result.Inverted.Should().BeFalse();

        var profile = new DeviceProfile();
        result.ApplyTo(profile);
        profile.AxisCalibration[0].Should().Be(new Vector3(result.Min.X, result.Rest.X, result.Max.X));
        profile.AdjustAxis(0, result.Rest.X).Should().BeApproximately(0f, 1e-5f, "the drifted rest point reads as centred");
        profile.AdjustAxis(1, result.Max.Y).Should().BeApproximately(1f, 1e-5f);

        var deadzone = new DeadzoneModifier();
        result.ApplyTo(deadzone);
        deadzone.Lower.Should().Be(result.SuggestedDeadzone);
        result.ToString().Should().Contain("drift");
    }

    [Fact]
    public void Moving_DuringTheRestStep_StartsItAgain_AndCancelStops()
    {
        var session = new CalibrationSession(CalibrationTarget.Stick) { RestSeconds = 1.0 };
        session.Start();
        Rest(session, Vector4.Zero, 0.6);
        session.StageSeconds.Should().BeGreaterThan(0.5);
        session.Update(new Vector4(0.5f, 0f, 0f, 0f), Dt);
        session.RestRestarts.Should().Be(1);
        session.StageSeconds.Should().BeLessThan(0.05, "the rest step started over");
        session.Stage.Should().Be(CalibrationStage.Rest);
        session.Cancel();
        session.Stage.Should().Be(CalibrationStage.Canceled);
        session.Result.Should().BeNull();
    }

    [Fact]
    public void Pedal_RestingAtOne_IsInverted_AndReadsZeroToOneAfterCalibration()
    {
        var session = new CalibrationSession(CalibrationTarget.Pedal, 0, 2);
        session.Start();
        Rest(session, new Vector4(1f, 0f, 0f, 0f), 1.6);
        session.Stage.Should().Be(CalibrationStage.Range);
        for (float v = 1f; v >= -1f && session.Stage == CalibrationStage.Range; v -= 0.1f)
            session.Update(new Vector4(v, 0f, 0f, 0f), Dt);
        session.Stage.Should().Be(CalibrationStage.Done);

        var result = session.Result;
        result.Inverted.Should().BeTrue("pressing moves the reading down from its rest at 1");
        result.Drift.Should().Be(0f, "pedals have no centre to drift from");
        var profile = new DeviceProfile { InvertedAxes = new[] { 5 } };
        result.ApplyTo(profile);
        profile.InvertedAxes.Should().BeEquivalentTo(new[] { 5, 2 });
        profile.AdjustAxis(2, 1f).Should().BeApproximately(0f, 1e-5f, "released");
        profile.AdjustAxis(2, result.Min.X).Should().BeApproximately(1f, 1e-5f, "pressed as far as it went");
        profile.AdjustAxis(2, 0f).Should().BeApproximately(1f / (1f - result.Min.X), 1e-4f, "in between, scaled to the measured travel");

        var modifiers = result.CreateModifiers();
        modifiers.Should().HaveCount(2);
        modifiers[0].Should().BeOfType<CalibrationModifier>();
        modifiers[1].Should().BeOfType<NegateModifier>().Which.Y.Should().BeFalse();
    }

    [Fact]
    public void Trigger_And_Wheel_Calibrate_AndAWheelCanFinishEarly()
    {
        var trigger = new CalibrationSession(CalibrationTarget.Trigger);
        trigger.Axes.Should().Equal((int)JoyAxis.TriggerLeft);
        trigger.Start();
        Rest(trigger, Vector4.Zero, 1.6);
        for (float v = 0f; v <= 1f && trigger.Stage == CalibrationStage.Range; v += 0.05f)
            trigger.Update(new Vector4(v, 0f, 0f, 0f), Dt);
        trigger.Stage.Should().Be(CalibrationStage.Done);
        trigger.Result.CalibrationOf(0).Should().Be(new Vector3(0f, 0f, trigger.Result.Max.X));
        var calibration = (CalibrationModifier)trigger.Result.CreateModifiers().Single();
        calibration.Center.X.Should().Be(0f);

        var wheel = new CalibrationSession(CalibrationTarget.Wheel);
        wheel.Start();
        Rest(wheel, new Vector4(0.05f, 0f, 0f, 0f), 1.6);
        foreach (float v in new[] { 0.3f, 0.7f, 0.2f, -0.4f, -0.75f, 0f })
            wheel.Update(new Vector4(v, 0f, 0f, 0f), Dt);
        wheel.Stage.Should().Be(CalibrationStage.Range, "the wheel never reached full lock");
        wheel.Coverage.Should().BeLessThan(1f);
        wheel.Finish();
        wheel.Stage.Should().Be(CalibrationStage.Done);
        var c = wheel.Result.CalibrationOf(0);
        c.Should().Be(new Vector3(-0.75f, 0.05f, 0.7f));
        CalibrationModifier.Map(0.7f, c.X, c.Y, c.Z).Should().BeApproximately(1f, 1e-5f);
        CalibrationModifier.Map(0.05f, c.X, c.Y, c.Z).Should().BeApproximately(0f, 1e-5f);
        wheel.Result.Drift.Should().BeApproximately(0.05f, 1e-4f);
    }

    [Fact]
    public void Gyroscope_Bias_SeedsTheGyroCalibrationModifier()
    {
        var bias = new Vector4(0.01f, -0.02f, 0.005f, 0f);
        var session = new CalibrationSession(CalibrationTarget.Gyroscope);
        session.Axes.Should().BeEmpty();
        session.Start();
        session.Instructions.Should().Contain("flat surface");
        Rest(session, bias, 1.6, noise: 0.001f);
        session.Stage.Should().Be(CalibrationStage.Done, "a gyroscope only needs the rest step");
        var result = session.Result;
        result.GyroBias.X.Should().BeApproximately(0.01f, 5e-4f);
        result.GyroBias.Y.Should().BeApproximately(-0.02f, 5e-4f);
        result.Coverage.Should().Be(1f);

        var turn = Make.Action("turn", ActionValueKind.Axis3D);
        var gyro = new GyroCalibrationModifier();
        var context = Make.Context("gameplay");
        var binding = context.Add(turn, InputSource.ForVirtual("gyro"), gyro);
        using var rig = new Rig().Add(context);
        var memory = rig.Player.GetModifierMemory(binding, gyro);
        memory.Should().NotBeNull();
        result.ApplyTo(gyro, memory);

        rig.Player.SetVirtualControl("gyro", new Vector3(0.51f, -0.02f, 0.005f));
        rig.Tick();
        var value = rig.Player.GetValue(turn).AsVector3();
        value.X.Should().BeApproximately(0.5f, 0.002f, "the measured bias is removed from the first reading on");
        value.Y.Should().BeApproximately(0f, 0.002f);
    }

    [Fact]
    public void StickResult_SeedsAnAdaptiveDeadzone_AndFreezesIt()
    {
        var session = new CalibrationSession(CalibrationTarget.Stick);
        session.Start();
        Rest(session, new Vector4(0.1f, -0.05f, 0f, 0f), 1.6, noise: 0.005f);
        Circle(session, 1f);
        var result = session.Result;

        var look = Make.Action("look", ActionValueKind.Axis2D);
        var adaptive = new DeadzoneModifier { Adaptive = true, MinDeadzone = 0.02f };
        var context = Make.Context("gameplay");
        var binding = context.Add(look, InputSource.ForVirtual("stick"), adaptive);
        using var rig = new Rig().Add(context);
        rig.Player.GetModifierMemory(binding, new ScaleModifier()).Should().BeNull("not on that binding");
        var memory = rig.Player.GetModifierMemory(binding, adaptive);
        result.ApplyTo(adaptive, memory);
        adaptive.FreezeLearning.Should().BeTrue();
        DeadzoneModifier.LearnedCenter(memory).X.Should().BeApproximately(0.1f, 0.002f);

        rig.Player.SetVirtualControl("stick", new Vector3(0.1f, -0.05f, 0f));
        rig.Tick();
        rig.Player.GetValue(look).AsVector2().Should().Be(Vector2.Zero, "the drifting rest point is inside the seeded deadzone");
    }

    [Fact]
    public void Wizard_RunsASession_ReportsIt_AndWritesTheProfile()
    {
        var profile = new DeviceProfile();
        var wizard = new CalibrationWizard { ReadDevice = false, Target = CalibrationTarget.Trigger, Device = 3, RestSeconds = 0.5, Profile = profile };
        try
        {
            CalibrationResult reported = null;
            wizard.Completed += r => reported = r;
            wizard.Begin();
            wizard.Session.Stage.Should().Be(CalibrationStage.Rest);
            for (int i = 0; i < 40; i++) wizard.Feed(Vector4.Zero, Dt);
            wizard.Session.Stage.Should().Be(CalibrationStage.Range);
            for (float v = 0f; v <= 1.01f; v += 0.1f) wizard.Feed(new Vector4(v, 0f, 0f, 0f), Dt);

            reported.Should().NotBeNull();
            wizard.Result.Should().BeSameAs(reported);
            reported.Device.Should().Be(3);
            profile.AxisCalibration.Should().ContainKey((int)JoyAxis.TriggerLeft);
        }
        finally { wizard.Free(); }
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }

    /// <summary>
    /// #175: the wizard connects its controls to its own methods (a delegate whose target is the wizard node), which
    /// Godot restores when the editor reloads the C# assembly and keeps a [Tool] wizard open in a scene, never to an
    /// object Godot cannot restore, such as a closure that captures a delegate (the deadzone sliders did). Both sliders
    /// still set their deadzone.
    /// </summary>
    [Fact]
    public void Wizard_ConnectsItsControlsToItsOwnMethods_SoAnEditorReloadKeepsThem()
    {
        var wizard = new CalibrationWizard { ReadDevice = false };
        try
        {
            var notRestorable = new List<string>();
            var sliderTargets = new List<object>();
            foreach (var node in Descendants(wizard))
                foreach (var signal in node.GetSignalList())
                {
                    var name = signal["name"].AsStringName();
                    foreach (var connection in node.GetSignalConnectionList(name))
                    {
                        if (connection["callable"].AsCallable().Delegate is not { } handler) continue;
                        if (node is HSlider && name == Godot.Range.SignalName.ValueChanged) sliderTargets.Add(handler.Target);
                        if (handler.Target is not GodotObject)
                            notRestorable.Add($"{node.GetType().Name} {name} -> {handler.Method.DeclaringType?.Name}.{handler.Method.Name}");
                    }
                }

            notRestorable.Should().BeEmpty();
            sliderTargets.Should().HaveCount(2).And.OnlyContain(t => ReferenceEquals(t, wizard));
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(wizard);   // a Range emits value_changed only in the tree
            var sliders = Descendants(wizard).OfType<HSlider>().ToList();
            sliders[0].Value = 0.2;
            sliders[1].Value = 0.8;
            wizard.InnerDeadzone.Should().BeApproximately(0.2f, 1e-6f);
            wizard.OuterDeadzone.Should().BeApproximately(0.8f, 1e-6f);
        }
        finally { wizard.Free(); }
    }
}
