using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Scales by a sensitivity the user chose, stored as a setting in their profile
/// (<see cref="InputProfile.SetSetting"/>), times <see cref="Scale"/>. <see cref="InvertYSetting"/> and
/// <see cref="InvertXSetting"/> name yes/no settings that flip an axis. Use one setting per group —
/// "mouse_sensitivity", "stick_sensitivity" — so keyboard/mouse and joypad are tuned separately.
/// <see cref="SettingX"/> and <see cref="SettingY"/> add separate horizontal and vertical sliders on top. On a quaternion
/// action it scales the rotation's angle (by the setting times <c>Scale.X</c>), as <see cref="ScaleModifier"/> does.
/// </summary>
[Tool]
[BuiltInStage("Scale and sensitivity", "Scales by the player's sensitivity setting; can invert X or Y.")]
public partial class SensitivityModifier : InputModifier
{
    /// <summary>Setting holding the multiplier (1 when not set).</summary>
    [Export] public string Setting { get; set; } = "sensitivity";

    /// <summary>
    /// Optional setting that scales X only, on top of <see cref="Setting"/> (e.g. "look_sensitivity_x"): separate
    /// horizontal and vertical sensitivity. Not set (or the setting missing): 1.
    /// </summary>
    [Help("Optional setting for X only (horizontal sensitivity), times the main setting.")]
    [Export] public string SettingX { get; set; } = string.Empty;

    /// <summary>Optional setting that scales Y only, on top of <see cref="Setting"/> (vertical sensitivity).</summary>
    [Help("Optional setting for Y only (vertical sensitivity), times the main setting.")]
    [Export] public string SettingY { get; set; } = string.Empty;

    /// <summary>Fixed multiplier applied as well.</summary>
    [Export] public Vector3 Scale { get; set; } = Vector3.One;

    /// <summary>Optional yes/no setting that flips Y (e.g. "invert_look_y").</summary>
    [Export] public string InvertYSetting { get; set; } = string.Empty;

    /// <summary>Optional yes/no setting that flips X.</summary>
    [Export] public string InvertXSetting { get; set; } = string.Empty;

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        var result = value * Scale * Multiplier(context);
        result.X *= AxisMultiplier(context, SettingX);
        result.Y *= AxisMultiplier(context, SettingY);
        return Invert(result, context);
    }

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (context.Kind != ActionValueKind.Quaternion) return base.Apply(value, context);
        // A rotation: the sensitivity scales its angle (Scale.X, as ScaleModifier does); an inverted axis mirrors the
        // turn about it (that axis's component flips).
        var turned = ActionValue.ScaleRotation(value, Scale.X * Multiplier(context));
        var xyz = Invert(new Vector3(turned.X, turned.Y, turned.Z), context);
        return new Vector4(xyz.X, xyz.Y, xyz.Z, turned.W);
    }

    private float Multiplier(in ModifierContext context) => (float)(context.Player?.GetSetting(Setting, 1.0) ?? 1.0);

    private static float AxisMultiplier(in ModifierContext context, string setting)
        => string.IsNullOrEmpty(setting) ? 1f : (float)(context.Player?.GetSetting(setting, 1.0) ?? 1.0);

    private Vector3 Invert(Vector3 result, in ModifierContext context)
    {
        var player = context.Player;
        if (player != null && !string.IsNullOrEmpty(InvertYSetting) && player.GetFlag(InvertYSetting)) result.Y = -result.Y;
        if (player != null && !string.IsNullOrEmpty(InvertXSetting) && player.GetFlag(InvertXSetting)) result.X = -result.X;
        return result;
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D => ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.TouchContact or ActionValueKind.PenSample => ValueField.Delta,
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.AngularVelocity | ValueField.Delta | ValueField.Velocity;
}
