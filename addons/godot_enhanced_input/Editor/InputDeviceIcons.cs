#if TOOLS
using System.Diagnostics.CodeAnalysis;

namespace GodotEnhancedInput;

/// <summary>Which device an input belongs to, as the input menu groups them, and that group's editor icon.</summary>
[ExcludeFromCodeCoverage]
internal static class InputDeviceIcons
{
    /// <summary>The input menu's device group for a source ("Keyboard", "Mouse", "Gamepad"…).</summary>
    public static string GroupOf(InputSource source)
    {
        if (source == null || source.Kind == SourceKind.None) return "Other";
        var entry = InputControlCatalog.Find(InputSourcePath.Format(source));
        if (entry != null)
        {
            string top = entry.Group.Split('/')[0];
            if (top.Length > 0) return top;
        }
        return source.Kind switch
        {
            SourceKind.Key or SourceKind.KeyAxis1D or SourceKind.KeyAxis2D => "Keyboard",
            SourceKind.MouseButton or SourceKind.MouseMotion or SourceKind.MouseScreenMotion or SourceKind.MousePosition or SourceKind.MouseWheel => "Mouse",
            SourceKind.JoyButton or SourceKind.JoyAxis or SourceKind.JoyStick => "Gamepad",
            SourceKind.Touch or SourceKind.Gesture or SourceKind.Virtual => "Touchscreen",
            SourceKind.Pen => "Pen",
            SourceKind.Motion => "Device sensors",
            SourceKind.DeviceControl => "XR",
            _ => "Other",
        };
    }

    /// <summary>The editor icon of a device group (the input menu's).</summary>
    public static string IconName(string group) => group switch
    {
        "Keyboard" => "Keyboard",
        "Mouse" => "InputEventMouseButton",
        "Gamepad" => "JoyButton",
        "Touchscreen" => "InputEventScreenTouch",
        "Pen" => "InputEventMouseMotion",
        "Device sensors" => "InputEventMagnifyGesture",
        "Joysticks and wheels" => "JoyAxis",
        "Xbox" or "PlayStation" or "Nintendo Switch" or "Steam" => "JoyButton",
        "XR" => "XRController3D",
        "Eye tracker" => "GuiVisibilityVisible",
        "MIDI" => "AudioStreamPlayer",
        _ => "InputEventAction",
    };
}
#endif
