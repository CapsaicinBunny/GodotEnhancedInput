using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Reads a motion sensor from Godot: the handheld device's (<see cref="SourceKey.Handheld"/>) or a joypad's. The player,
/// the capture and the calibration session read sensors through here.
/// </summary>
internal static class MotionSensorReads
{
    /// <summary>The handheld device's reading (any other sensor reads the magnetometer).</summary>
    internal static Vector3 Handheld(MotionSensor sensor) => sensor switch
    {
        MotionSensor.Accelerometer => Input.GetAccelerometer(),
        MotionSensor.Gyroscope => Input.GetGyroscope(),
        MotionSensor.Gravity => Input.GetGravity(),
        _ => Input.GetMagnetometer(),
    };

    /// <summary>A joypad's reading (any other sensor reads the gyroscope). Turn its sensors on first (<see cref="Enable"/>).</summary>
    internal static Vector3 Joypad(int pad, MotionSensor sensor) => sensor switch
    {
        MotionSensor.Accelerometer => Input.GetJoyAccelerometer(pad),
        MotionSensor.Gravity => Input.GetJoyGravity(pad),
        _ => Input.GetJoyGyroscope(pad),
    };

    /// <summary>Turns a joypad's motion sensors on when they are off (Godot reports nothing until then).</summary>
    internal static void Enable(int pad)
    {
        if (!Input.IsJoyMotionSensorsEnabled(pad)) Input.SetJoyMotionSensorsEnabled(pad, true);
    }

    /// <summary>A reading of the handheld device or of a joypad (whose sensors are turned on), as a value with w = 0.</summary>
    internal static Vector4 Read(MotionSensor sensor, int device)
    {
        if (device == SourceKey.Handheld) return Lane(Handheld(sensor));
        Enable(device);
        return Lane(Joypad(device, sensor));
    }

    /// <summary>A reading as an input value (w = 0).</summary>
    internal static Vector4 Lane(Vector3 v) => new(v.X, v.Y, v.Z, 0f);
}
