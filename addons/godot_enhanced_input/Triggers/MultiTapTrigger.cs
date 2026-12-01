using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered on the release that completes <see cref="TapTrigger.Taps"/> quick taps (2 for a double tap). Now
/// <see cref="TapTrigger"/> with more than one tap; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(TapTrigger))]
public partial class MultiTapTrigger : TapTrigger
{
    /// <summary>A double tap.</summary>
    public MultiTapTrigger()
    {
        Taps = 2;
    }
}
