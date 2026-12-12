using Godot;

namespace GodotEnhancedInput;

/// <summary>The sector test shared by <see cref="DirectionTrigger"/> and <see cref="MotionNode"/>.</summary>
internal static class DirectionSector
{
    /// <summary>
    /// Whether a 2D vector lies within <paramref name="sectorDegrees"/> (full width) around <paramref name="direction"/>
    /// (length is not checked; a zero vector or direction is in no sector).
    /// </summary>
    public static bool Contains(Vector2 direction, float sectorDegrees, Vector2 value)
    {
        if (value == Vector2.Zero || direction == Vector2.Zero) return false;
        float angle = Mathf.Abs(Mathf.RadToDeg(direction.AngleTo(value)));
        return angle <= sectorDegrees * 0.5f + 1e-4f;
    }
}
