using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// SRX-3 (motion sensors): the orientation filter's edges — a tilted or upside-down start, shaking readings left out of
/// the tilt correction (unless the reading is gravity itself), no correction without time or rate, and a reset of one
/// device leaving the others.
/// </summary>
[Collection("Godot")]
public class SensorFusionCoverageTests
{
    private static readonly Vector3 Down = new(0, -9.81f, 0);

    [Theory]
    [InlineData(9.81f, 0f, 0f)]
    [InlineData(0f, 9.81f, 0f)]
    [InlineData(0f, 0f, -9.81f)]
    [InlineData(3f, -7f, 5f)]
    public void AFreshOrientation_StartsWithTheMeasuredTilt(float x, float y, float z)
    {
        var down = new Vector3(x, y, z);
        var q = InputPlayer.FuseStep(Quaternion.Identity, Vector3.Zero, down, 0.01f, 1f, fresh: true);
        q.IsNormalized().Should().BeTrue();
        (q * down.Normalized()).DistanceTo(Vector3.Down).Should().BeLessThan(1e-4f, "the measured down is the world's down");
    }

    [Fact]
    public void Shaking_IsNotUsedForTheTilt_ButGravityAlwaysIs()
    {
        var shake = new Vector3(0, -30f, 0);   // 3 g
        InputPlayer.FuseStep(Quaternion.Identity, Vector3.Zero, new Vector3(30f, 0, 0), 0.01f, 1f, fresh: true)
            .Should().Be(Quaternion.Identity, "an accelerometer reading far from 1 g says nothing about the tilt");
        var gravity = InputPlayer.FuseStep(Quaternion.Identity, Vector3.Zero, new Vector3(30f, 0, 0), 0.01f, 1f, fresh: true, downIsGravity: true);
        (gravity * Vector3.Right).DistanceTo(Vector3.Down).Should().BeLessThan(1e-4f, "a gravity sensor's reading is used whatever its size");

        var tilted = Quaternion.FromEuler(new Vector3(0.4f, 0f, 0f));
        InputPlayer.FuseStep(tilted, Vector3.Zero, shake, 0.01f, 50f, fresh: false).IsEqualApprox(tilted).Should().BeTrue("shaking does not correct");
        InputPlayer.FuseStep(tilted, Vector3.Zero, Down, 0.01f, 50f, fresh: false).IsEqualApprox(tilted).Should().BeFalse("1 g does");
    }

    [Fact]
    public void NoTimeOrNoRate_NoCorrection_AndNoReading_StartsLevel()
    {
        var tilted = Quaternion.FromEuler(new Vector3(0.4f, 0f, 0f));
        InputPlayer.FuseStep(tilted, Vector3.Zero, Down, 0f, 5f, fresh: false).IsEqualApprox(tilted).Should().BeTrue("no time passed");
        InputPlayer.FuseStep(tilted, Vector3.Zero, Down, 0.1f, 0f, fresh: false).IsEqualApprox(tilted).Should().BeTrue("rate 0: the gyroscope alone");
        InputPlayer.FuseStep(tilted, Vector3.Zero, Vector3.Zero, 0.1f, 5f, fresh: true).Should().Be(Quaternion.Identity);
    }

    [Fact]
    public void TheGravityCorrection_ConvergesFasterWithAHigherRate()
    {
        var tilted = Quaternion.FromEuler(new Vector3(0.6f, 0f, 0f));
        float Error(float rate)
        {
            var q = tilted;
            for (int i = 0; i < 10; i++) q = InputPlayer.FuseStep(q, Vector3.Zero, Down, 0.01f, rate, fresh: false);
            return (q * Vector3.Down).AngleTo(Vector3.Down);
        }
        float start = (tilted * Vector3.Down).AngleTo(Vector3.Down);
        Error(1f).Should().BeLessThan(start);
        Error(10f).Should().BeLessThan(Error(1f));
        // One step at rate r over dt removes 1 − e^(−r·dt) of the error.
        var once = InputPlayer.FuseStep(tilted, Vector3.Zero, Down, 0.1f, 10f, fresh: false);
        (once * Vector3.Down).AngleTo(Vector3.Down).Should().BeApproximately(start * Mathf.Exp(-1f), 1e-3f);
    }

    [Fact]
    public void ResetOrientation_OfOneDevice_LeavesTheOthers()
    {
        using var rig = new Rig();
        var a = Make.Action("a", ActionValueKind.Quaternion);
        var b = Make.Action("b", ActionValueKind.Quaternion);
        rig.Add(Make.Context("C", Make.Bind(a, InputSourcePath.Parse("pad[0]:orientation")), Make.Bind(b, InputSourcePath.Parse("pad[1]:orientation"))));
        rig.Player.PollMotionSensors = false;
        foreach (int pad in new[] { 0, 1 })
        {
            rig.Player.Raw.Set(SourceKey.ForMotion(MotionSensor.Accelerometer, pad), new Vector4(0, -9.81f, 0, 0));
            rig.Player.Raw.Set(SourceKey.ForMotion(MotionSensor.Gyroscope, pad), new Vector4(0, Mathf.Pi / 2f, 0, 0));
        }
        rig.Tick(30, 1.0 / 30.0);
        foreach (int pad in new[] { 0, 1 }) rig.Player.Raw.Set(SourceKey.ForMotion(MotionSensor.Gyroscope, pad), Vector4.Zero);

        rig.Player.ResetOrientation(0);
        rig.Player.GetOrientation(0).Should().Be(Quaternion.Identity, "forgotten until the next reading");
        rig.Tick();
        (rig.Player.GetOrientation(0) * Vector3.Forward).DistanceTo(Vector3.Forward).Should().BeLessThan(1e-3f, "recentered");
        (rig.Player.GetOrientation(1) * Vector3.Forward).DistanceTo(Vector3.Left).Should().BeLessThan(0.05f, "pad 1 keeps its heading");
        rig.Player.GetOrientation(7).Should().Be(Quaternion.Identity, "a device never read");
    }
}
