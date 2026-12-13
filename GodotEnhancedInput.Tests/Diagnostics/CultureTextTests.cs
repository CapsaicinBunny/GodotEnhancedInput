using System.Globalization;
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
        foreach (var culture in new[] { "de-DE", "fr-FR", "en-US" })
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
}
