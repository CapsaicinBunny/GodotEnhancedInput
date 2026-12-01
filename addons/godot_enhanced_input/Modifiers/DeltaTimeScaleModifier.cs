using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Multiplies the value by the tick's delta time, turning a rate (a stick held at 0.5) into a per-tick amount. Now
/// <see cref="ScaleModifier"/> with <see cref="ScaleModifier.ByDeltaTime"/>; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ScaleModifier))]
public partial class DeltaTimeScaleModifier : ScaleModifier
{
    /// <summary>Scales by delta time.</summary>
    public DeltaTimeScaleModifier()
    {
        _byDeltaTime = true;
    }
}
