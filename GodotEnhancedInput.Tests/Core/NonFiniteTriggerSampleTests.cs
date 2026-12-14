using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// A device sample that is not a finite number (a NaN axis reading) reaches the triggers that keep history as no input,
/// the way the stateful modifiers take it: the phases are those of a zero sample in its place.
/// </summary>
[Collection("Godot")]
public sealed class NonFiniteTriggerSampleTests
{
    private static InputTrigger Create(string name) => name switch
    {
        "release_velocity" => new ReleaseVelocityTrigger { MinSpeed = 2f },
        "release_velocity_motion" => new ReleaseVelocityTrigger { MinSpeed = 2f, Measure = VelocityMeasure.Motion },
        "changed" => new ChangedTrigger(),
        "changed_tolerance" => new ChangedTrigger { Tolerance = 0.05f },
        "flick" => new FlickTrigger(),
        _ => throw new System.ArgumentException(name),
    };

    // A backend device's control (InputTester): a device the plug-in cannot refuse, giving the samples as they come.
    private static string Phases(string trigger, float broken, float[] samples, bool onAction)
    {
        var axis = Make.Action("tester_axis", ActionValueKind.Axis1D);
        var binding = Make.Bind(axis, InputSource.ForDeviceControl("pedals", "gas"));
        if (onAction) axis.Triggers.Add(Create(trigger));
        else binding.Triggers.Add(Create(trigger));
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_pedals", binding));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        var phases = new System.Text.StringBuilder();
        foreach (float sample in samples)
        {
            tester.SetControl(pedals, "gas", float.IsNaN(sample) ? broken : sample).Tick();
            phases.Append(tester.User.GetPhase(axis).ToString()[0]);
        }
        return phases.ToString();
    }

    [Theory]
    [InlineData("release_velocity", false)]
    [InlineData("release_velocity", true)]
    [InlineData("release_velocity_motion", false)]
    [InlineData("changed", false)]
    [InlineData("changed", true)]
    [InlineData("changed_tolerance", false)]
    [InlineData("flick", false)]
    [InlineData("flick", true)]
    public void ABrokenSample_IsNoInput(string trigger, bool onAction)
    {
        // NaN marks where the device gives a broken reading.
        var samples = new[] { 0f, 0.3f, 0.95f, float.NaN, float.NaN, 0.95f, 0.5f, 0f, float.NaN, 0.95f, 0.95f, float.NaN, 0f, 0f };
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Phases(trigger, bad, samples, onAction).Should().Be(Phases(trigger, 0f, samples, onAction),
                $"{bad} reads as no input, like 0 in its place");
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ABrokenJoypadAxisEvent_IsNoInput_AndDoesNotThrow(float bad)
    {
        var axis = Make.Action("axis", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(axis, InputSource.ForJoyAxis(JoyAxis.LeftX))));
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.8f });
        rig.Tick();
        rig.Player.IsTriggered(axis).Should().BeTrue();
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = bad });
        rig.Tick();
        rig.Player.IsTriggered(axis).Should().BeFalse("a broken reading is no input");
        rig.Player.GetState(axis).Value.Raw.Should().Be(Vector4.Zero);
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = -0.8f });
        rig.Tick();
        rig.Player.GetState(axis).Value.AsFloat().Should().Be(-0.8f);
    }
}
