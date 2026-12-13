using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Small facts about Godot input events that the diagnostics, recordings and prompts all ask.</summary>
internal static class InputEvents
{
    /// <summary>The key an event stands for: its physical key when it has one, otherwise its logical key.</summary>
    internal static Key EffectiveKey(InputEventKey key) => key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;

    /// <summary>How <see cref="EffectiveKey"/> matches: physically when the event has a physical key, logically otherwise.</summary>
    internal static KeyMatch EffectiveMatch(InputEventKey key) => key.PhysicalKeycode != Key.None ? KeyMatch.Physical : KeyMatch.Logical;

    /// <summary>
    /// The device class an event came from, as a short label: "keyboard", "mouse", "joypad &lt;n&gt;", "touch",
    /// <paramref name="gestures"/> for touchpad gestures, "action events", or the event's type name.
    /// </summary>
    internal static string DeviceClass(InputEvent @event, string gestures) => @event switch
    {
        InputEventKey => "keyboard",
        InputEventMouse => "mouse",
        InputEventJoypadButton or InputEventJoypadMotion => "joypad " + @event.Device.ToString(CultureInfo.InvariantCulture),
        InputEventScreenTouch or InputEventScreenDrag => "touch",
        InputEventGesture => gestures,
        InputEventAction => "action events",
        _ => @event.GetType().Name,
    };
}
