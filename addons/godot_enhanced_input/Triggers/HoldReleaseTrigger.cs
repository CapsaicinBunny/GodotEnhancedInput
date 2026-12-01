using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Ongoing while the value is actuated; on release, triggered for one tick if it was held for at least
/// <see cref="HoldTrigger.HoldSeconds"/>, otherwise idle (the action is canceled). Now <see cref="HoldTrigger"/> with
/// <see cref="HoldTrigger.FireOnRelease"/>; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(HoldTrigger))]
public partial class HoldReleaseTrigger : HoldTrigger
{
    /// <summary>A hold that fires on release.</summary>
    public HoldReleaseTrigger()
    {
        FireOnRelease = true;
    }
}
