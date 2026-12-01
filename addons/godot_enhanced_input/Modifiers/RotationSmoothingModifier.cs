using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Smooths a quaternion by following it along the shortest arc at <see cref="SmoothingModifier.Rate"/> per second
/// (frame-rate independent). Now <see cref="SmoothingModifier"/> in Exponential mode, which follows rotations this way
/// on its own; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(SmoothingModifier))]
public partial class RotationSmoothingModifier : SmoothingModifier
{
    /// <summary>An exponential follow at 20 per second.</summary>
    public RotationSmoothingModifier()
    {
        _mode = SmoothingMode.Exponential;
        Rate = 20f;
    }

    /// <inheritdoc/>
    public override bool WorksOnRotations => true;
}
