using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Bends each component with a power curve, keeping its sign: <c>sign(v)·|v|^exponent</c>. Now <see cref="CurveModifier"/>
/// with the Exponent shape; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(CurveModifier))]
public partial class ExponentCurveModifier : CurveModifier
{
    /// <summary>A power curve.</summary>
    public ExponentCurveModifier()
    {
        _shape = CurveShape.Exponent;
    }
}
