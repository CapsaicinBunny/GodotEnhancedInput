using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Scales by the view camera's field of view relative to <see cref="ScaleModifier.ReferenceFov"/>, so aiming feels the same
/// when zoomed in. Now <see cref="ScaleModifier"/> with <see cref="ScaleModifier.ByFieldOfView"/>; this type stays so saved
/// mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ScaleModifier))]
public partial class FovScaleModifier : ScaleModifier
{
    /// <summary>Scales by the camera's field of view.</summary>
    public FovScaleModifier()
    {
        _byFieldOfView = true;
    }
}
