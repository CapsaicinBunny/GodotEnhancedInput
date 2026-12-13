using Godot;

namespace GodotEnhancedInput;

/// <summary>The shape of <see cref="CurveModifier"/>'s response.</summary>
public enum CurveShape
{
    /// <summary>A Godot <see cref="Curve"/> per component, drawn in the Inspector (any shape: Bezier, straight pieces…).</summary>
    Custom,
    /// <summary>A power curve per component, keeping the sign: <c>sign(v)·|v|^exponent</c>.</summary>
    Exponent,
}

/// <summary>
/// Remaps each component through a response curve: a Godot <see cref="Curve"/> (by default sampled at the component's
/// magnitude, the result taking the component's sign, so one curve covers both directions; a missing curve leaves its
/// component unchanged), or a power curve (<see cref="Exponent"/>: above 1 finer near the centre, below 1 small inputs
/// stronger). With <see cref="Radial"/> the curve shapes the vector's length and its direction stays — for sticks, whose
/// diagonals a per-axis curve would bend.
/// </summary>
[Tool]
[BuiltInStage("Response curves", "A response curve per component or on the length: drawn (Bezier, pieces) or a power curve.")]
public partial class CurveModifier : InputModifier
{
    [IgnoreMember]
    private CurveShape _shape = CurveShape.Custom;

    /// <summary>A curve drawn in the Inspector, or a power curve.</summary>
    [Export]
    public CurveShape Shape
    {
        get => _shape;
        set { _shape = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Response curve of X (none: unchanged).</summary>
    [Export] public Curve CurveX { get; set; }

    /// <summary>Response curve of Y (none: unchanged).</summary>
    [Export] public Curve CurveY { get; set; }

    /// <summary>Response curve of Z (none: unchanged).</summary>
    [Export] public Curve CurveZ { get; set; }

    /// <summary>When off, the curve is sampled at the signed value and its result used as is.</summary>
    [Export] public bool Symmetric { get; set; } = true;

    /// <summary>Exponent per component (Exponent shape; above 1: finer near the centre).</summary>
    [Export] public Vector3 Exponent { get; set; } = new(2f, 2f, 2f);

    /// <summary>
    /// Shape the vector's length instead of each component (with <see cref="CurveX"/> or <c>Exponent.X</c>); the direction
    /// stays. For sticks: a per-axis curve bends diagonals towards the axes. On a 4D value the length is of all four
    /// components.
    /// </summary>
    [Export]
    public bool Radial
    {
        get => _radial;
        set { _radial = value; NotifyPropertyListChanged(); }
    }

    [IgnoreMember]
    private bool _radial;

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        // A 4D vector keeps its direction too: its whole length is shaped, W included.
        if (!Radial || context.Kind != ActionValueKind.Axis4D) return base.Apply(value, context);
        float length = value.Length();
        return length == 0f ? value : value / length * ShapeLength(length);
    }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 v, in ModifierContext context)
    {
        if (Radial)
        {
            float length = v.Length();
            if (length == 0f) return v;
            return v / length * ShapeLength(length);
        }
        return _shape == CurveShape.Exponent
            ? new Vector3(Bend(v.X, Exponent.X), Bend(v.Y, Exponent.Y), Bend(v.Z, Exponent.Z))
            : new Vector3(Map(CurveX, v.X), Map(CurveY, v.Y), Map(CurveZ, v.Z));
    }

    [IgnoreMember]
    private float ShapeLength(float length) => _shape == CurveShape.Exponent ? Bend(length, Exponent.X) : CurveX == null ? length : CurveX.Sample(length);

    [IgnoreMember]
    private float Map(Curve curve, float v)
    {
        if (curve == null) return v;
        if (!Symmetric) return curve.Sample(v);
        if (v == 0f) return 0f;
        return Mathf.Sign(v) * curve.Sample(Mathf.Abs(v));
    }

    [IgnoreMember]
    private static float Bend(float v, float exponent) => v == 0f ? 0f : Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), exponent);

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(CurveX) => _shape == CurveShape.Custom,
            nameof(CurveY) or nameof(CurveZ) or nameof(Symmetric) => _shape == CurveShape.Custom && !Radial,
            nameof(Exponent) => _shape == CurveShape.Exponent,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
