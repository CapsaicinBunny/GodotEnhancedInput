using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Samples.Brawler;

/// <summary>The custom modifier from docs/modifiers.md, as written there: the value's length falls slowly after a peak.</summary>
[Tool]
public partial class PeakHoldModifier : InputModifier
{
    private sealed class Peak { public float Value; }

    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var peak = context.Memory.GetCustom<Peak>();
        peak.Value = Mathf.Max(peak.Value - (float)context.Delta, value.Length());   // falls one unit per second
        return value.Length() > 0f ? value.Normalized() * peak.Value : value;
    }
}
