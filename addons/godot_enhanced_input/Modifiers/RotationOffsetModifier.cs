using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Turns a quaternion by a fixed offset — for a controller's grip angle, a sensor mounted sideways, or a
/// user's "recenter" (store the inverse of the rest pose as the offset, e.g. from a user setting).
/// The offset is given as Euler angles in degrees, or read from three user settings when
/// <see cref="SettingPrefix"/> is set ("&lt;prefix&gt;_x", "_y", "_z", in degrees).
/// </summary>
[Tool]
[BuiltInStage("Rotation", "Turns a rotation by a fixed offset (a grip angle, recentring).")]
public partial class RotationOffsetModifier : InputModifier
{
    /// <summary>The offset as Euler angles in degrees (YXZ order).</summary>
    [Export] public Vector3 OffsetDegrees { get; set; } = Vector3.Zero;

    /// <summary>Apply the offset in the rotation's own frame (after it) instead of before it.</summary>
    [Export] public bool Local { get; set; } = true;

    /// <summary>Optional user settings prefix for the offset (replaces <see cref="OffsetDegrees"/> when set).</summary>
    [Export] public string SettingPrefix { get; set; } = string.Empty;

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var degrees = OffsetDegrees;
        if (!string.IsNullOrEmpty(SettingPrefix) && context.Player != null)
            degrees = new Vector3(
                (float)context.Player.GetSetting(SettingPrefix + "_x", degrees.X),
                (float)context.Player.GetSetting(SettingPrefix + "_y", degrees.Y),
                (float)context.Player.GetSetting(SettingPrefix + "_z", degrees.Z));
        if (degrees == Vector3.Zero) return value;
        // All zero is no rotation at all (nothing reported yet), not the identity (0, 0, 0, 1): there is nothing to turn.
        if (value == Vector4.Zero) return value;
        var offset = Quaternion.FromEuler(new Vector3(Mathf.DegToRad(degrees.X), Mathf.DegToRad(degrees.Y), Mathf.DegToRad(degrees.Z)));
        var q = ActionValue.ToQuaternion(value);
        return ActionValue.FromQuaternion((Local ? q * offset : offset * q).Normalized());
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose3D => ValueField.Rotation,
        ActionValueKind.Pose2D => ValueField.Heading,
        ActionValueKind.Ray3D => ValueField.Direction,
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.Direction | ValueField.Heading | ValueField.Rotation;

    /// <inheritdoc/>
    public override bool WorksOnRotations => true;
}
