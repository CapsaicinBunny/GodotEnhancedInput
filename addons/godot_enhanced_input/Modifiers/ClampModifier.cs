using Godot;

namespace GodotEnhancedInput;

/// <summary>Clamps each component to a range. A component whose Min is above its Max uses the two the other way round.</summary>
[Tool]
[BuiltInStage("Response curves", "Keeps each component between a lowest and a highest value.")]
public partial class ClampModifier : InputModifier
{
    /// <summary>Lowest value per component.</summary>
    [Export] public Vector3 Min { get; set; } = new(-1f, -1f, -1f);
    /// <summary>Highest value per component.</summary>
    [Export] public Vector3 Max { get; set; } = new(1f, 1f, 1f);

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 v, in ModifierContext context) => v.Clamp(Min.Min(Max), Min.Max(Max));   // Clamp throws when min > max
}
