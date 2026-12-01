using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Makes pointer motion independent of screen density: multiplies by <see cref="ScaleModifier.ReferenceDpi"/> divided by
/// the screen DPI, so the same hand movement turns the camera equally on a 1080p and a 4K screen
/// (<see cref="InputPlayer.ScreenDpiOverride"/> wins when set). Now <see cref="ScaleModifier"/> with
/// <see cref="ScaleModifier.ByScreenDpi"/>; this type stays so saved mappings keep working.
/// </summary>
[Tool]
[Superseded(typeof(ScaleModifier))]
public partial class DpiScaleModifier : ScaleModifier
{
    /// <summary>Scales by the screen's density.</summary>
    public DpiScaleModifier()
    {
        _byScreenDpi = true;
    }
}
