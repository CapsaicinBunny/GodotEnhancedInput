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
/// angle), or to its strongest axis only. <see cref="StickyDegrees"/> and <see cref="AxisMargin"/> keep the last
/// direction or axis near a border, so a stick held near a diagonal does not flicker between two.
/// </summary>
[Tool]
[BuiltInStage("Response curves", "Snaps to steps or to a few directions (only near them, if set), or keeps the strongest axis.")]
public partial class QuantizeModifier : InputModifier
{
    [IgnoreMember]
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

    /// <summary>
    /// Keep the direction chosen last until the input is this many degrees past the border with the next one
    /// (directions mode): a stick held near a diagonal no longer flips between two directions every frame. 0: off.
    /// </summary>
    [Help("Directions: keep the last direction until the stick is this far past the border with the next (no flicker near a diagonal). 0: off.")]
    [Export(PropertyHint.Range, "0,45,0.5,suffix:°")] public float StickyDegrees { get; set; }

    /// <summary>
    /// Keep the axis chosen last until another one is stronger by this much (dominant-axis mode): a stick held near a
    /// diagonal no longer switches axes every frame. 0: always the strongest.
    /// </summary>
    [Help("Dominant axis: keep the last axis until another is stronger by this much (no flicker near a diagonal). 0: off.")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float AxisMargin { get; set; }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 v, in ModifierContext context)
    {
        switch (_mode)
        {
            case QuantizeMode.Steps:
                return !(Step > 0f) || !float.IsFinite(Step) ? v : new Vector3(Mathf.Snapped(v.X, Step), Mathf.Snapped(v.Y, Step), Mathf.Snapped(v.Z, Step));
            case QuantizeMode.DominantAxis:
                return Dominant(v, context.Memory);
        }
        var m = context.Memory;   // Previous.X: the direction chosen last (radians) · HasPrevious: one was chosen
        var flat = new Vector2(v.X, v.Y);
        float length = flat.Length();
        if (length == 0f || Directions < 2 || !float.IsFinite(length))
        {
            m.HasPrevious = false;
            return v;
        }
        float slice = Mathf.Tau / Directions;
        float offset = Mathf.DegToRad(AngleOffset);
        float angle = flat.Angle();
        float nearest = Mathf.Snapped(angle - offset, slice) + offset;
        if (StickyDegrees > 0f && m.HasPrevious
            && Mathf.Abs(Mathf.AngleDifference(angle, m.Previous.X)) <= slice * 0.5f + Mathf.DegToRad(StickyDegrees))
            nearest = m.Previous.X;   // still within the last direction's sector widened by the stickiness
        m.Previous.X = nearest;
        m.HasPrevious = true;
        if (SnapAngle > 0f && Mathf.Abs(Mathf.AngleDifference(angle, nearest)) > Mathf.DegToRad(SnapAngle)) return v;
        var snapped = Vector2.FromAngle(nearest) * length;
        if (Mathf.IsZeroApprox(snapped.X)) snapped.X = 0f;
        if (Mathf.IsZeroApprox(snapped.Y)) snapped.Y = 0f;
        return new Vector3(snapped.X, snapped.Y, v.Z);
    }

    // The strongest component, or (with AxisMargin) the one chosen last until another is stronger by the margin.
    private Vector3 Dominant(Vector3 v, ModifierMemory m)   // Previous.Y: the axis chosen last (0, 1, 2) · HasPrevious
    {
        float x = Mathf.Abs(v.X), y = Mathf.Abs(v.Y), z = Mathf.Abs(v.Z);
        int axis = x >= y && x >= z ? 0 : y >= z ? 1 : 2;
        if (x == 0f && y == 0f && z == 0f)
        {
            m.HasPrevious = false;
            return Vector3.Zero;
        }
        if (AxisMargin > 0f && m.HasPrevious)
        {
            int kept = (int)m.Previous.Y;
            if (kept is >= 0 and <= 2 && Mathf.Abs(v[kept]) > 0f && Mathf.Abs(v[axis]) < Mathf.Abs(v[kept]) + AxisMargin) axis = kept;
        }
        m.Previous.Y = axis;
        m.HasPrevious = true;
        var result = Vector3.Zero;
        result[axis] = v[axis];
        return result;
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D => ValueField.Position,
        ActionValueKind.TouchContact or ActionValueKind.PenSample => ValueField.Position,
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.Position;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(Step) => _mode == QuantizeMode.Steps,
            nameof(Directions) or nameof(AngleOffset) or nameof(SnapAngle) or nameof(StickyDegrees) => _mode == QuantizeMode.Directions,
            nameof(AxisMargin) => _mode == QuantizeMode.DominantAxis,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
