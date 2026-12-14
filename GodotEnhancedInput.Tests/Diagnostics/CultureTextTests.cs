using System.Globalization;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>
/// The diagnostics and editor read-outs are in the invariant culture (a point for decimals, as <see cref="Fmt"/>
/// promises): the same text whatever the current culture of the editor or the game. Player-facing text, such as
/// the calibration results' <c>Warning</c> and <c>ToString</c>, keeps its current formatting and is not checked here.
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
}
