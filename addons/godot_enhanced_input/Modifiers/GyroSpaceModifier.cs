using Godot;

namespace GodotEnhancedInput;

/// <summary>How <see cref="GyroSpaceModifier"/> reads a gyroscope's turning.</summary>
public enum GyroAimSpace
{
    /// <summary>
    /// The device's own axes: turning about its up axis is yaw, about its right axis pitch. Simple, but tilting the pad
    /// forward makes a turn of the body read partly as roll.
    /// </summary>
    Local,
    /// <summary>
    /// Yaw about the world's up as the device reports it through gravity, pitch about the device's right axis kept
    /// level: turning the body turns the view however the pad is held, the most natural for seated play.
    /// </summary>
    World,
    /// <summary>
    /// Between the two: yaw about gravity's up within the plane of the device's up and forward axes (a pad tilted
    /// forward or back still yaws as the body turns), pitch about the device's right axis. Leaning the pad sideways
    /// does not change what counts as yaw: suits handhelds held at any angle.
    /// </summary>
    Player,
}

/// <summary>
/// Turns a gyroscope's angular velocity (a 3D value in the device's axes, radians per second) into aim: X the yaw rate,
/// Y the pitch rate, Z the roll rate, in the space <see cref="Space"/> names. World and User need the device's
/// gravity: another action (<see cref="Gravity"/>, a 3D value pointing down in the same axes — an accelerometer or a
/// gravity sensor, best smoothed). Without a gravity reading (no action, or a zero value) it falls back to Local. Put it
/// after <see cref="GyroCalibrationModifier"/> and before the sensitivity.
/// </summary>
[Tool]
[BuiltInStage("Rotation", "Gyro aiming: a gyroscope's turning as yaw and pitch, in the pad's, the player's or the world's space.")]
public partial class GyroSpaceModifier : InputModifier
{
    /// <summary>The space yaw and pitch are measured in.</summary>
    [Export] public GyroAimSpace Space { get; set; } = GyroAimSpace.Player;

    /// <summary>The device's gravity (World and User): a 3D action pointing down in the gyroscope's axes.</summary>
    [Help("World and Player: an action giving the device's gravity (pointing down, in the gyroscope's axes). Without one, Local.")]
    [Export] public EnhancedInputAction Gravity { get; set; }

    /// <summary>The device's up axis when held normally, in the gyroscope's axes.</summary>
    [Export] public Vector3 UpAxis { get; set; } = Vector3.Up;

    /// <summary>The device's right axis when held normally, in the gyroscope's axes.</summary>
    [Export] public Vector3 RightAxis { get; set; } = Vector3.Right;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Space == GyroAimSpace.Local ? null : Gravity);

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 rate, in ModifierContext context)
    {
        var up = UpAxis.Normalized();
        var right = RightAxis.Normalized();
        if (up == Vector3.Zero || right == Vector3.Zero) return rate;
        right = (right - right.Dot(up) * up).Normalized();   // the two made square
        if (right == Vector3.Zero) return rate;

        if (Space != GyroAimSpace.Local && Gravity != null)
        {
            var raw = context.Read(Gravity).Raw;
            var down = new Vector3(raw.X, raw.Y, raw.Z);
            if (float.IsFinite(down.LengthSquared()) && down.LengthSquared() > 1e-8f)
            {
                var worldUp = -down.Normalized();
                if (Space == GyroAimSpace.World)
                {
                    // Pitch about the device's right axis laid level (square to the world's up). With the right axis
                    // straight up or down (the pad on its side), the level axis square to the pad's own up instead.
                    var level = right - right.Dot(worldUp) * worldUp;
                    if (level.LengthSquared() <= 1e-8f)
                    {
                        var flatUp = up - up.Dot(worldUp) * worldUp;
                        level = flatUp.LengthSquared() > 1e-8f ? flatUp.Normalized().Cross(worldUp) : Vector3.Zero;
                    }
                    if (level.LengthSquared() > 1e-8f)
                    {
                        up = worldUp;
                        right = level.Normalized();
                    }
                }
                else
                {
                    // Up within the device's up-forward plane: the sideways part of gravity is left out.
                    var inPlane = worldUp - worldUp.Dot(right) * right;
                    if (inPlane.LengthSquared() > 1e-8f) up = inPlane.Normalized();
                }
            }
        }
        var forward = up.Cross(right);   // −Z when up is +Y and right +X
        return new Vector3(rate.Dot(up), rate.Dot(right), rate.Dot(forward));
    }
}
