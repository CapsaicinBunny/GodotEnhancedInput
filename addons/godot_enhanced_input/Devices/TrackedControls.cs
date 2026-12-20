using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Descriptors for the tracked controls backends report (positions, orientations, rotations, skeletons): absolute,
/// tracked and not rebindable, with the unit and range of each kind. Backends describe their devices with these so the
/// same kind of control reads the same everywhere.
/// </summary>
internal static class TrackedControls
{
    /// <summary>The path of a backend device's control ("@&lt;type&gt;:&lt;control&gt;", names quoted where they need it).</summary>
    internal static string Path(string deviceType, string control) => InputSourcePath.FormatTemporary(InputSource.ForDeviceControl(deviceType, control));

    /// <summary>A position in metres.</summary>
    internal static InputControlDescriptor Position(string deviceType, string control, string displayName)
        => new(Path(deviceType, control), control, displayName, ActionValueKind.Axis3D, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m");

    /// <summary>An orientation as a quaternion.</summary>
    internal static InputControlDescriptor Orientation(string deviceType, string control, string displayName)
        => new(Path(deviceType, control), control, displayName, ActionValueKind.Quaternion, ValueNature.Absolute, -1f, 1f, false, isTracked: true);

    /// <summary>A rotation as Euler angles in radians.</summary>
    internal static InputControlDescriptor Rotation(string deviceType, string control, string displayName)
        => new(Path(deviceType, control), control, displayName, ActionValueKind.Euler, ValueNature.Absolute, -Mathf.Pi, Mathf.Pi, false, isTracked: true, unit: "rad");

    /// <summary>A skeleton (its root position in metres).</summary>
    internal static InputControlDescriptor Skeleton(string deviceType, string control, string displayName)
        => new(Path(deviceType, control), control, displayName, ActionValueKind.Skeleton, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m");
}
