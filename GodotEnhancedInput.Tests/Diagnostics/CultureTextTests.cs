using System.Globalization;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// The diagnostics and editor read-outs are in the invariant culture (a point for decimals, as <see cref="Fmt"/>
/// promises): the same text whatever the current culture of the editor or the game.
/// </summary>
[Collection("Godot")]
public class CultureTextTests
{
    private static string In(string culture, System.Func<string> make)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            return make();
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private static void SameInEveryCulture(System.Func<string> make)
    {
        string invariant = In(string.Empty, make);
        foreach (var culture in new[] { "de-DE", "fr-FR", "en-US", "tr-TR", "sv-SE" })
            In(culture, make).Should().Be(invariant, $"the text in {culture} is the invariant one");
    }

    [Fact]
    public void GodotVectors_AreWrittenInTheInvariantCulture()
    {
        // The calibration wizard writes modifiers' vectors as they are: that is only right if Godot writes them invariantly.
        In("de-DE", () => new Vector3(0.5f, -1.25f, 2f).ToString()).Should().Be(In(string.Empty, () => new Vector3(0.5f, -1.25f, 2f).ToString()));
    }

    [Theory]
    [InlineData(CalibrationTarget.Stick, 0.5f)]
    [InlineData(CalibrationTarget.Magnetometer, 0.5f)]
    [InlineData(CalibrationTarget.Touchpad, 0.5f)]
    [InlineData(CalibrationTarget.Accelerometer, 1f)]
    [InlineData(CalibrationTarget.Trigger, 1f)]
    public void CalibrationResults_ReadTheSameInEveryCulture(CalibrationTarget target, float coverage)
    {
        var rest = target == CalibrationTarget.Accelerometer ? new Vector4(0f, -5.25f, 0f, 0f) : new Vector4(0.125f, 0.25f, 0f, 0f);
        var result = new CalibrationResult(target, 0, new[] { 0, 1 }, rest, new Vector4(0.0125f, 0.0125f, 0f, 0f),
            new Vector4(-0.75f, -0.5f, 0f, 0f), new Vector4(0.75f, 0.5f, 0f, 0f), coverage, 100);
        if (target != CalibrationTarget.Trigger) result.Warning.Should().NotBeEmpty();
        SameInEveryCulture(() => result.Warning);
        SameInEveryCulture(() => result.ToString());
    }
    [Fact]
    public void ThePipelineView_ReadsTheSameInEveryCulture()
    {
        var frame = new ProfiledFrame { Tick = 3, EndUsec = 11_500, ProcessUsec = 250 };
        frame.Events.Add(new ProfiledEventStep { ArrivalUsec = 10_000 });
        var action = new ProfiledAction { Action = "jump", TimeInTick = 0.0015 };
        var view = new InputPipelineView();
        try
        {
            SameInEveryCulture(() =>
            {
                view.Show(frame, action);
                return string.Join("\n", view.Stages);
            });
            view.Stages.Should().Contain(s => s.Detail.Contains("up to 1.75 ms"));
        }
        finally { view.Free(); }
    }
    [Fact]
    public void MacroStepTimings_ReadTheSameInEveryCulture()
    {
        var press = new PressNode { MinSeconds = 0.25f, MaxSeconds = 1.5f };
        var late = new PressNode { MinSeconds = 0.75f };
        var wait = new WaitNode { Seconds = 0.5f };
        SequenceWorkspace.StepTiming(press).Should().Be(" · within 0.25–1.5 s");
        SameInEveryCulture(() => SequenceWorkspace.StepTiming(press));
        SameInEveryCulture(() => SequenceWorkspace.StepTiming(late));
        SameInEveryCulture(() => SequenceWorkspace.StepSummary(wait));
        SequenceWorkspace.StepSummary(wait).Should().Be("0.5 s");
    }

    // Turkish lower-cases I to a dotless ı and upper-cases i to a dotted İ; Swedish writes a decimal comma and a minus
    // sign (U+2212) for negative numbers. Both broke culture-dependent identity text before.
    [Theory]
    [InlineData("tr-TR")]
    [InlineData("sv-SE")]
    public void SourcePaths_ParseAndFormatTheSameInTurkishAndSwedish(string culture)
    {
        string[] paths =
        {
            "key:i", "key:I", "key:left_shift", "key:insert", "mouse:wheel_up", "pad:axis1", "pad[2]:left_x+", "pad:rt", "pad:right_stick_press", "pad:button12",
            "pad:touchpad/position", "touch[1]:drag", "axis1d(key:i, key:k)", "WASD", "ANYOF(key:i | pad:a)", "@ps5[0]:x", "key:ctrl + key:i",
        };
        foreach (var path in paths)
        {
            string invariant = In(string.Empty, () => InputSourcePath.Format(InputSourcePath.Parse(path)));
            In(culture, () => InputSourcePath.Format(InputSourcePath.Parse(path))).Should().Be(invariant, $"'{path}' reads the same in {culture}");
            In(culture, () => InputSourcePath.Format(InputSourcePath.Parse(invariant))).Should().Be(invariant, $"'{invariant}' round-trips in {culture}");
        }
    }

    [Fact]
    public void NegativeValues_UseAPlainMinusAndAPoint_InSwedish()
    {
        In("sv-SE", () => new ActionValue(ActionValueKind.Axis1D, new Vector4(-0.5f, 0f, 0f, 0f)).ToString()).Should().Be("-0.5");
        In("sv-SE", () => new ActionValue(ActionValueKind.Axis2D, new Vector4(0.25f, -1.5f, 0f, 0f)).ToString())
            .Should().NotContain("\u2212").And.NotContain("0,25");
    }

    [Fact]
    public void ValuesAndStates_ReadTheSameInEveryCulture()
    {
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Axis1D, new Vector4(0.5f, 0f, 0f, 0f)).ToString());
        In("de-DE", () => new ActionValue(ActionValueKind.Axis1D, new Vector4(0.5f, 0f, 0f, 0f)).ToString()).Should().Be("0.5");
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Axis2D, new Vector4(0.25f, -1.5f, 0f, 0f)).ToString());
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Axis3D, new Vector3(0.25f, -1.5f, 2.125f)).ToString());
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Digital, new Vector4(0.5f, 0f, 0f, 0f)).ToString());
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Euler, new Vector4(0.5f, 0.25f, 0.125f, 0f)).ToString());
        SameInEveryCulture(() => new ActionValue(ActionValueKind.Quaternion, new Vector4(0.5f, 0.5f, 0.5f, 0.5f)).ToString());
        SameInEveryCulture(() => new InputSample(new ActionValue(ActionValueKind.Axis1D, new Vector4(0.5f, 0f, 0f, 0f)), true, true, 1.25).ToString());
        SameInEveryCulture(() => new ActionEventRecord(ActionEvents.Triggered, 1.2345, null, default).ToString());
        SameInEveryCulture(() => new ActionEventRecord(ActionEvents.Completed, 1.2345, InputEndReason.Released, default).ToString());
        SameInEveryCulture(() => new InputSampleInfo(1_234_567, 3, 1).ToString());
        SameInEveryCulture(() => new InputPose2D { Position = new Vector2(0.5f, 1.5f), Heading = 0.5f }.ToString());
        SameInEveryCulture(() => new PenSample { Position = new Vector2(0.5f, 1.5f), Pressure = 0.75f }.ToString());
        SameInEveryCulture(() => new TriggerProgress(0.25, 1.5).ToString());
    }

    [Fact]
    public void ThePlayersStateText_ReadsTheSameInEveryCulture()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(move, Key.D, new HoldTrigger { HoldSeconds = 10f })));
        rig.Press(Key.D).Tick(1, 0.25).Tick(1, 0.25);
        rig.Player.DescribeState().Should().Contain("0.500s");
        SameInEveryCulture(() => rig.Player.DescribeState());
        var state = rig.Player.GetAllStates().Single(s => s.Action == move);
        SameInEveryCulture(() => state.ToString());
        state.ToString().Should().Contain("0.5s");
    }

    [Fact]
    public void ValidatorMessages_ReadTheSameInEveryCulture()
    {
        var jump = Make.Action("jump");
        var sequence = InputSequence.Chain(new PressNode { Source = StepSource.Action, Action = jump, MinSeconds = 1.5f, MaxSeconds = 0.5f });
        var context = Make.Context("C",
            Make.Bind(jump, Key.A, new HoldTrigger { HoldSeconds = 1.5f, MaxSeconds = 0.5f, FireOnRelease = true }),
            Make.Bind(jump, Key.B, new DeadzoneModifier { Lower = 0.5f, Upper = 0.25f }),
            Make.Bind(jump, Key.C, new QuantizeModifier { Mode = QuantizeMode.Steps, Step = -0.5f }),
            Make.Bind(jump, Key.D, new PulseTrigger { IntervalSeconds = -0.5f }),
            Make.Bind(Make.Action("special"), InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }));
        string Messages() => string.Join("\n", BindingValidator.Validate(new[] { context }).Select(i => i.Message));
        var text = Messages();
        foreach (var expected in new[] { "after 1.5 s but only up to 0.5 s", "Upper (0.25)", "Step (-0.5)", "IntervalSeconds (-0.5)", "opens at 1.5 s but closes at 0.5 s" })
            text.Should().Contain(expected);
        SameInEveryCulture(Messages);
    }

    [Fact]
    public void StepsAndConditions_DescribeThemselvesTheSameInEveryCulture()
    {
        var jump = Make.Action("jump");
        var texts = new System.Func<string>[]
        {
            () => new WaitNode { Seconds = 0.5f }.Describe(),
            () => new PressNode { Moment = PressMoment.Hold, HoldSeconds = 0.75f }.Describe(),
            () => new PressNode { Source = StepSource.Action, Action = jump, ActionMoment = ActionStepMoment.InputHeld, HoldSeconds = 0.75f }.Describe(),
            () => new MotionNode { Kind = MotionKind.Charge, ChargeSeconds = 1.25f }.Describe(),
            () => new EventNode { Kind = SequenceEventKind.SetVariable, Variable = "v", Value = 0.5f }.Describe(),
            () => new ActionEventEffect { Kind = SequenceEventKind.SetVariable, Variable = "v", Value = 0.5f }.Describe(),
            () => new TimeCondition { Action = jump, MinSeconds = 0.5f, MaxSeconds = 1.5f }.Describe(),
            () => new TimeCondition { Action = jump, MinSeconds = 0.5f }.Describe(),
            () => new ActionValueCondition { Action = jump, Level = 0.5f }.Describe(),
            () => new ActionValueCondition { Action = jump, Comparison = ValueComparison.Between, Level = 0.25f, UpperLevel = 0.75f }.Describe(),
            () => new SettingCondition { Setting = "s", Level = 0.5f }.Describe(),
        };
        foreach (var text in texts)
        {
            In("de-DE", text).Should().NotContain("0,", "decimals are written with a point");
            SameInEveryCulture(text);
        }
    }
}
