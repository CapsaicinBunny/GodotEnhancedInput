using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A radial deadzone that adapts to the stick: it learns where a drifting stick rests and how much it jitters there,
/// and centres the deadzone on that rest point with a radius just above the jitter. Now <see cref="DeadzoneModifier"/>
/// with <see cref="DeadzoneModifier.Adaptive"/>; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(DeadzoneModifier))]
public partial class AdaptiveDeadzoneModifier : DeadzoneModifier
{
    /// <summary>An adaptive deadzone.</summary>
    public AdaptiveDeadzoneModifier()
    {
        _adaptive = true;
    }
}
