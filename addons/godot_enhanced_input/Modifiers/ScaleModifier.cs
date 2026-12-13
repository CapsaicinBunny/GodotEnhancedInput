using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Multiplies each component by <see cref="Scale"/> (and W by <see cref="ScaleW"/>). On a quaternion action it scales
/// the rotation angle by <c>Scale.X</c> instead (2 = twice the turn, 0.5 = half). It can also scale by the screen's
/// density (<see cref="ByScreenDpi"/>: the same hand movement turns the camera equally on a 1080p and a 4K screen), by
/// the camera's field of view (<see cref="ByFieldOfView"/>: aiming feels the same zoomed in) and by delta time
/// (<see cref="ByDeltaTime"/>: a rate into a per-tick amount).
/// </summary>
[Tool]
[BuiltInStage("Scale and sensitivity", "Multiplies each component; can also scale by screen DPI, camera FOV or delta time.")]
public partial class ScaleModifier : InputModifier
{
    [IgnoreMember]
    private bool _byScreenDpi, _byFieldOfView, _byDeltaTime;

    /// <summary>Factor per component (rotations: X scales the angle).</summary>
    [Export] public Vector3 Scale { get; set; } = Vector3.One;

    /// <summary>Multiplier for the fourth component of 4D values.</summary>
    [Export] public float ScaleW { get; set; } = 1f;

    /// <summary>
    /// Also multiply by <see cref="ReferenceDpi"/> divided by the screen's DPI (<see cref="InputUserView.ScreenDpiOverride"/>
    /// wins when set), so pointer motion does not depend on the screen's density.
    /// </summary>
    [Export]
    public bool ByScreenDpi
    {
        get => _byScreenDpi;
        set { _byScreenDpi = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The screen density the sensitivity was tuned on.</summary>
    [Export(PropertyHint.Range, "24,600,1")] public float ReferenceDpi { get; set; } = 96f;

    /// <summary>
    /// Also multiply by the view camera's field of view relative to <see cref="ReferenceFov"/>: <c>tan(fov/2) /
    /// tan(reference/2)</c>. Without a camera or <see cref="InputUserView.FovOverride"/>, no change.
    /// </summary>
    [Export]
    public bool ByFieldOfView
    {
        get => _byFieldOfView;
        set { _byFieldOfView = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The vertical field of view, in degrees, at which the factor is 1.</summary>
    [Export(PropertyHint.Range, "1,179,0.1")] public float ReferenceFov { get; set; } = 75f;

    /// <summary>
    /// Also multiply by the tick's delta time, turning a rate (a stick held at 0.5) into a per-tick amount. Values that
    /// already are per-tick amounts (mouse motion, drags) are left alone unless <see cref="ScaleDeltaValues"/>.
    /// </summary>
    [Export]
    public bool ByDeltaTime
    {
        get => _byDeltaTime;
        set { _byDeltaTime = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Also scale delta values (mouse motion, drags) by delta time.</summary>
    [Export] public bool ScaleDeltaValues { get; set; }

    /// <summary>The factor from the screen, the camera and delta time (1 when none is on).</summary>
    protected float FactorFor(in ModifierContext context)
    {
        float factor = 1f;
        if (_byScreenDpi)
        {
            float dpi = context.Player?.ScreenDpiOverride ?? DisplayServer.ScreenGetDpi();
            if (dpi > 0) factor *= ReferenceDpi / dpi;
        }
        if (_byFieldOfView && context.Player?.GetViewFov() is float fov && fov > 0f && ReferenceFov > 0f)
            factor *= Mathf.Tan(Mathf.DegToRad(fov) * 0.5f) / Mathf.Tan(Mathf.DegToRad(ReferenceFov) * 0.5f);
        // The tick's delta, not the time since this action's last evaluation: an input event part-way through the
        // frame evaluates it again, and the final sample would then cover only the rest of the frame.
        if (_byDeltaTime && (context.Nature != ValueNature.Delta || ScaleDeltaValues)) factor *= (float)context.FrameDelta;
        return factor;
    }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context) => value * Scale * FactorFor(context);

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        float factor = FactorFor(context);
        if (context.Kind == ActionValueKind.Quaternion) return ActionValue.ScaleRotation(value, Scale.X * factor);
        return new Vector4(value.X * Scale.X, value.Y * Scale.Y, value.Z * Scale.Z, value.W * ModifierMath.FiniteOr(ScaleW, 1f)) * factor;
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D => ValueField.Position | ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.Ray3D => ValueField.Direction | ValueField.Origin,
        ActionValueKind.Skeleton => ValueField.Position,
        ActionValueKind.TouchContact => ValueField.Position | ValueField.Delta | ValueField.Velocity | ValueField.Pressure,
        ActionValueKind.PenSample => ValueField.Position | ValueField.Delta | ValueField.Pressure,   // a pen sample has no velocity
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.AngularVelocity | ValueField.Delta | ValueField.Direction | ValueField.Origin | ValueField.Position | ValueField.Pressure | ValueField.Velocity;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(ReferenceDpi) => _byScreenDpi,
            nameof(ReferenceFov) => _byFieldOfView,
            nameof(ScaleDeltaValues) => _byDeltaTime,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
