using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The opposite of a deadzone: lifts small non-zero values up to <see cref="Minimum"/> and scales the
/// rest into <c>Minimum…1</c>, to cancel a deadzone that a game, driver or accessibility device applies
/// later. Radial keeps the direction; axial works per component. It works on all four components, as
/// <see cref="DeadzoneModifier"/> does: a 4D value's W is lifted with the rest (W is zero for fewer). On a
/// <see cref="ActionValueKind.Quaternion"/> value it lifts X, Y and Z and leaves W as it is.
/// </summary>
[Tool]
[BuiltInStage("Deadzones and calibration", "Lifts small values, to cancel a deadzone applied later.")]
public partial class AntiDeadzoneModifier : InputModifier
{
    /// <summary>Per component (axial) or on the vector's length (radial).</summary>
    [Export] public DeadzoneShape Shape { get; set; } = DeadzoneShape.Radial;
    /// <summary>The smallest non-zero output.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Minimum { get; set; } = 0.2f;

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (context.Kind == ActionValueKind.Quaternion) return base.Apply(value, context);   // X, Y and Z (ApplyXyz); W passes through
        if (Shape == DeadzoneShape.Axial) return new Vector4(Lift(value.X), Lift(value.Y), Lift(value.Z), Lift(value.W));
        float length = value.Length();
        return length == 0f ? Vector4.Zero : value / length * Lift(length);
    }

    // A quaternion's X, Y and Z, reached only through base.Apply: Apply handles every other kind on all four components.
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        if (Shape == DeadzoneShape.Axial) return new Vector3(Lift(value.X), Lift(value.Y), Lift(value.Z));
        float length = value.Length();
        return length == 0f ? Vector3.Zero : value / length * Lift(length);
    }

    [IgnoreMember]
    private float Lift(float v) => v == 0f ? 0f : Mathf.Sign(v) * (ModifierMath.FiniteOr(Minimum, 0f) + (1f - ModifierMath.FiniteOr(Minimum, 0f)) * Mathf.Min(Mathf.Abs(v), 1f));
}
