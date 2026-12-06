using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Like <see cref="DownTrigger"/>, but turns on at <see cref="PressThreshold"/> and off only below
/// <see cref="ReleaseThreshold"/>, so an analog trigger or stick hovering near one threshold does not
/// flicker between pressed and released. Now <see cref="ThresholdTrigger"/> with
/// <see cref="CrossingDirection.WhileAbove"/> (threshold halfway between the two, band their distance); this type
/// stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ThresholdTrigger))]
public partial class HysteresisTrigger : ThresholdTrigger
{
    private float _press = 0.6f;

    /// <summary>A threshold that triggers while above.</summary>
    public HysteresisTrigger()
    {
        Direction = CrossingDirection.WhileAbove;
        ReleaseThreshold = 0.4f;   // syncs the band
    }

    /// <summary>Turns on at this magnitude.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float PressThreshold
    {
        get => _press;
        set { _press = value; Sync(); }
    }

    // The release level is the trigger's own ReleaseThreshold (one property, saved once under the name older files use):
    // it also sets the bottom of the band.
    /// <inheritdoc/>
    protected override void OnReleaseThresholdChanged() => Sync();

    private void Sync()
    {
        Threshold = (_press + ReleaseThreshold) * 0.5f;
        Band = Mathf.Max(0f, _press - ReleaseThreshold);
    }

    // The original edges exactly: on at the press level, off strictly below the release level.
    /// <inheritdoc/>
    protected override bool TurnsOn(float magnitude) => magnitude > 0f && magnitude >= _press;

    /// <inheritdoc/>
    protected override bool TurnsOff(float magnitude) => magnitude == 0f || magnitude < ReleaseThreshold;
}
