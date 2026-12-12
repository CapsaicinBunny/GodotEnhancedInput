using Godot;

namespace GodotEnhancedInput;

/// <summary>How <see cref="QuantizeModifier"/> rounds.</summary>
public enum QuantizeMode
{
    /// <summary>Each component to a multiple of <see cref="QuantizeModifier.Step"/>.</summary>
    Steps,
    /// <summary>
    /// A 2D direction to the nearest of <see cref="QuantizeModifier.Directions"/> directions, keeping its length (turned by
    /// <see cref="QuantizeModifier.AngleOffset"/>).
    /// </summary>
    Directions,
    /// <summary>Only the strongest component stays (X, Y or Z), the others become zero: four-way movement with analog strength.</summary>
    DominantAxis,
}

/// <summary>
/// Rounds values: to steps (a throttle in 10 % notches), a stick to 4 or 8 directions (or any number, turned by an
/// angle), or to its strongest axis only.
/// </summary>
[Tool]
[BuiltInStage]
public partial class QuantizeModifier : InputModifier
{
    private QuantizeMode _mode = QuantizeMode.Steps;

    /// <summary>Round to steps, snap a direction, or keep the strongest axis.</summary>
    [Export]
    public QuantizeMode Mode
    {
        get => _mode;
        set { _mode = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Step size (steps mode).</summary>
    [Export(PropertyHint.Range, "0.001,1,0.001,or_greater")] public float Step { get; set; } = 0.25f;

    /// <summary>Number of directions (directions mode: 4, 8…).</summary>
    [Export(PropertyHint.Range, "2,64,1")] public int Directions { get; set; } = 8;

    /// <summary>
    /// Turns the directions (directions mode), in degrees: 0 puts one along +X (right); 45 with 4 directions gives the
    /// diagonals only.
    /// </summary>
    [Export(PropertyHint.Range, "-180,180,0.5,suffix:°")] public float AngleOffset { get; set; }

    /// <summary>
    /// Snap only within this many degrees of a direction (directions mode), else keep the direction as it is — makes
    /// walking straight easy while the stick still moves freely in between. 0 always snaps.
    /// </summary>
    [Export(PropertyHint.Range, "0,90,0.5,suffix:°")] public float SnapAngle { get; set; }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 v, in ModifierContext context)
    {
        switch (_mode)
        {
            case QuantizeMode.Steps:
                return Step <= 0f ? v : new Vector3(Mathf.Snapped(v.X, Step), Mathf.Snapped(v.Y, Step), Mathf.Snapped(v.Z, Step));
            case QuantizeMode.DominantAxis:
            {
                float x = Mathf.Abs(v.X), y = Mathf.Abs(v.Y), z = Mathf.Abs(v.Z);
                if (x >= y && x >= z) return new Vector3(v.X, 0f, 0f);
                return y >= z ? new Vector3(0f, v.Y, 0f) : new Vector3(0f, 0f, v.Z);
            }
        }
        var flat = new Vector2(v.X, v.Y);
        float length = flat.Length();
        if (length == 0f || Directions < 2) return v;
        float slice = Mathf.Tau / Directions;
        float offset = Mathf.DegToRad(AngleOffset);
        float angle = flat.Angle();
        float nearest = Mathf.Snapped(angle - offset, slice) + offset;
        if (SnapAngle > 0f && Mathf.Abs(Mathf.AngleDifference(angle, nearest)) > Mathf.DegToRad(SnapAngle)) return v;
        var snapped = Vector2.FromAngle(nearest) * length;
        if (Mathf.IsZeroApprox(snapped.X)) snapped.X = 0f;
        if (Mathf.IsZeroApprox(snapped.Y)) snapped.Y = 0f;
        return new Vector3(snapped.X, snapped.Y, v.Z);
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D => ValueField.Position,
        ActionValueKind.TouchContact or ActionValueKind.PenSample => ValueField.Position,
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    protected override ValueField StructuredFields => ValueField.Position;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(Step) => _mode == QuantizeMode.Steps,
            nameof(Directions) or nameof(AngleOffset) or nameof(SnapAngle) => _mode == QuantizeMode.Directions,
            _ => true,
        };
        if (!shown) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
