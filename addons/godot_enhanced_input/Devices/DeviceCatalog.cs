using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>How the editor groups <see cref="DeviceCatalog"/> models.</summary>
public enum DeviceGroup
{
    /// <summary>Gamepads and their variants.</summary>
    Gamepads,
    /// <summary>Handhelds with their controls built in.</summary>
    Handhelds,
    /// <summary>Keyboard and mouse, touchscreens, pens.</summary>
    DesktopTouch,
    /// <summary>Arcade sticks, wheels, flight sticks.</summary>
    Specialty,
    /// <summary>XR headsets' controllers.</summary>
    XR,
}

/// <summary>
/// One model of input device the editor can show without it being connected: its name, group, controller family
/// (when the plugin recognises it), prompt style, glyph family, hardware features, the drawing it gets
/// (<see cref="DeviceVisualizer"/>) and its layout of controls.
/// </summary>
public sealed class DeviceModel
{
    internal DeviceModel(string name, DeviceGroup group, ControllerFamily family, JoypadStyle style, string glyphFamily,
        ControllerFeatures features, DeviceView view, string description)
    {
        Name = name;
        Group = group;
        Family = family;
        Style = style;
        GlyphFamily = glyphFamily;
        Features = features;
        View = view;
        Description = description;
    }

    /// <summary>The model's name ("DualShock 4").</summary>
    public string Name { get; }

    /// <summary>Its group in the editor's list.</summary>
    public DeviceGroup Group { get; }

    /// <summary>The family a connected pad of this model is detected as; <see cref="ControllerFamily.Unknown"/> when the plugin does not tell it apart.</summary>
    public ControllerFamily Family { get; }

    /// <summary>The prompt style its buttons are named in.</summary>
    public JoypadStyle Style { get; }

    /// <summary>The glyph family its prompts draw from (a folder of <see cref="InputGlyphs.Folder"/>), or null.</summary>
    public string GlyphFamily { get; }

    /// <summary>What the hardware has.</summary>
    public ControllerFeatures Features { get; }

    /// <summary>How <see cref="DeviceVisualizer"/> draws it.</summary>
    public DeviceView View { get; }

    /// <summary>A line about it.</summary>
    public string Description { get; }

    /// <summary>
    /// Its controls: a gamepad layout with its features in its style, the keyboard and mouse, touch or pen layouts;
    /// null for devices whose controls depend on the hardware (wheels, flight sticks) or a backend (XR).
    /// </summary>
    public InputDeviceLayout Layout => View switch
    {
        DeviceView.KeyboardMouse => InputDeviceLayout.KeyboardMouse,
        DeviceView.Touch => InputDeviceLayout.Touch,
        DeviceView.Pen => InputDeviceLayout.Pen,
        DeviceView.Wheel or DeviceView.Flight or DeviceView.XR => null,
        _ => InputDeviceLayout.Gamepad(Features, Style),
    };

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// The device models the editor's Devices workspace lists — every gamepad, handheld, desktop, specialty and XR device
/// it can preview without the hardware — and the model of a connected pad (<see cref="For(ControllerFamily)"/>).
/// </summary>
public static class DeviceCatalog
{
    private static List<DeviceModel> _models;

    /// <summary>Every model, grouped and in display order.</summary>
    public static IReadOnlyList<DeviceModel> Models => _models ??= Build();

    /// <summary>The model a recognised controller family is (the first listed), or null.</summary>
    public static DeviceModel For(ControllerFamily family)
    {
        if (family is ControllerFamily.Unknown) return null;
        foreach (var model in Models)
            if (model.Family == family) return model;
        return null;
    }

    /// <summary>The model with this name, or null.</summary>
    public static DeviceModel Find(string name)
    {
        foreach (var model in Models)
            if (model.Name == name) return model;
        return null;
    }

    /// <summary>The group's name for people.</summary>
    public static string TitleOf(DeviceGroup group) => group switch
    {
        DeviceGroup.Gamepads => "Gamepads",
        DeviceGroup.Handhelds => "Handhelds",
        DeviceGroup.DesktopTouch => "Desktop / touch",
        DeviceGroup.Specialty => "Specialty",
        DeviceGroup.XR => "XR",
        _ => group.ToString(),
    };

    private static List<DeviceModel> Build()
    {
        var list = new List<DeviceModel>();
        void Pad(string name, ControllerFamily family, string glyphs, string text, DeviceView view = DeviceView.Gamepad)
            => list.Add(new DeviceModel(name, DeviceGroup.Gamepads, family, ControllerDetection.StyleOf(family), glyphs, ControllerDetection.HardwareFeatures(family), view, text));
        void Other(string name, DeviceGroup group, JoypadStyle style, string glyphs, ControllerFeatures features, DeviceView view, string text)
            => list.Add(new DeviceModel(name, group, ControllerFamily.Unknown, style, glyphs, features, view, text));

        const ControllerFeatures Rumble = ControllerFeatures.Rumble;
        const ControllerFeatures Motion = ControllerFeatures.MotionSensors;

        // Gamepads.
        Pad("DualShock 4", ControllerFamily.PlayStation4, "playstation", "PlayStation 4 controller: touchpad, light bar, motion sensors.");
        Pad("DualSense", ControllerFamily.PlayStation5, "playstation", "PlayStation 5 controller: adaptive triggers, haptics, touchpad, light bar.");
        Pad("DualSense Edge", ControllerFamily.PlayStation5Edge, "playstation", "DualSense with back buttons.");
        Pad("DualShock 3", ControllerFamily.PlayStation3, "playstation", "PlayStation 3 controller: pressure buttons, motion sensors.");
        Other("DualShock 2", DeviceGroup.Gamepads, JoypadStyle.PlayStation, "playstation", Rumble, DeviceView.Gamepad, "PlayStation 2 controller (through an adapter).");
        Other("PlayStation 1", DeviceGroup.Gamepads, JoypadStyle.PlayStation, "playstation", ControllerFeatures.None, DeviceView.Gamepad, "Original PlayStation controller (through an adapter).");
        Pad("Xbox Wireless Controller", ControllerFamily.XboxSeries, "xbox", "Xbox Series X|S controller: share button, trigger rumble.");
        Pad("Xbox Elite Controller", ControllerFamily.XboxElite, "xbox", "Xbox Elite controller: back paddles.");
        Pad("Xbox One Controller", ControllerFamily.XboxOne, "xbox", "Xbox One controller: trigger rumble.");
        Pad("Xbox 360 Controller", ControllerFamily.Xbox360, "xbox", "Xbox 360 controller.");
        Pad("Switch Pro Controller", ControllerFamily.SwitchPro, "nintendo_switch", "Nintendo Switch Pro Controller: motion sensors, HD rumble.");
        Other("Switch 2 Pro Controller", DeviceGroup.Gamepads, JoypadStyle.Nintendo, "nintendo_switch_2", Rumble | Motion | ControllerFeatures.BackButtons, DeviceView.Gamepad, "Nintendo Switch 2 Pro Controller: back buttons.");
        Pad("Joy-Con (pair)", ControllerFamily.JoyConPair, "nintendo_switch", "Two Joy-Cons used as one controller.");
        Pad("Joy-Con (L)", ControllerFamily.JoyConLeft, "nintendo_switch", "A single left Joy-Con, held sideways.", DeviceView.JoyCon);
        Pad("Joy-Con (R)", ControllerFamily.JoyConRight, "nintendo_switch", "A single right Joy-Con, held sideways.", DeviceView.JoyCon);
        Other("Switch 2 Joy-Con (pair)", DeviceGroup.Gamepads, JoypadStyle.Nintendo, "nintendo_switch_2", Rumble | Motion, DeviceView.Gamepad, "Two Switch 2 Joy-Cons used as one controller.");
        Other("GameCube Controller", DeviceGroup.Gamepads, JoypadStyle.Nintendo, "nintendo_gamecube", Rumble, DeviceView.Gamepad, "GameCube controller (through an adapter).");
        Other("Wii Remote + Nunchuk", DeviceGroup.Gamepads, JoypadStyle.Nintendo, "nintendo_wii", Rumble | Motion, DeviceView.Remote, "Wii Remote with its Nunchuk.");
        Pad("Steam Controller", ControllerFamily.SteamController, "steam_controller", "Valve's Steam Controller: trackpads, back grips, gyroscope.");
        Pad("Generic Gamepad", ControllerFamily.Generic, "generic", "A pad the plugin does not recognise: buttons and axes by position.");

        // Handhelds.
        Other("Wii U GamePad", DeviceGroup.Handhelds, JoypadStyle.Nintendo, "nintendo_wiiu", Rumble | Motion, DeviceView.Handheld, "Wii U GamePad: a screen between its controls.");
        list.Add(new DeviceModel("Steam Deck", DeviceGroup.Handhelds, ControllerFamily.SteamDeck, JoypadStyle.SteamDeck, "steam_deck",
            ControllerDetection.HardwareFeatures(ControllerFamily.SteamDeck), DeviceView.Handheld, "Steam Deck's built-in controls: trackpads, back buttons, gyroscope."));
        Other("Playdate", DeviceGroup.Handhelds, JoypadStyle.Generic, "playdate", Motion, DeviceView.Playdate, "Playdate: d-pad, A and B, and its crank.");

        // Desktop and touch.
        Other("Keyboard & Mouse", DeviceGroup.DesktopTouch, JoypadStyle.Generic, "keyboard_mouse", ControllerFeatures.None, DeviceView.KeyboardMouse, "Keys by physical position, mouse buttons, movement and wheel.");
        Other("Touchscreen", DeviceGroup.DesktopTouch, JoypadStyle.Generic, "touch", ControllerFeatures.None, DeviceView.Touch, "Fingers, drags and gestures.");
        Other("Pen", DeviceGroup.DesktopTouch, JoypadStyle.Generic, null, ControllerFeatures.None, DeviceView.Pen, "Pressure, tilt, eraser; hovering where the tablet reports it.");

        // Specialty.
        Other("Arcade Stick", DeviceGroup.Specialty, JoypadStyle.Generic, "generic", ControllerFeatures.None, DeviceView.Arcade, "A lever and eight buttons, usually seen as a pad.");
        Other("Racing Wheel & Pedals", DeviceGroup.Specialty, JoypadStyle.Generic, "generic", ControllerFeatures.None, DeviceView.Wheel, "Steering, pedals and buttons, as raw axes.");
        Other("Flight Stick & Throttle", DeviceGroup.Specialty, JoypadStyle.Generic, "generic", ControllerFeatures.None, DeviceView.Flight, "Stick, twist, throttle and hat, as raw axes.");

        // XR.
        Other("Valve Index", DeviceGroup.XR, JoypadStyle.Generic, "valve_index", ControllerFeatures.None, DeviceView.XR, "Index controllers: finger tracking, trackpads (through the XR backend).");
        Other("Meta Quest 1", DeviceGroup.XR, JoypadStyle.Generic, "meta_quest", ControllerFeatures.None, DeviceView.XR, "Touch controllers (through the XR backend).");
        Other("Meta Quest 2", DeviceGroup.XR, JoypadStyle.Generic, "meta_quest", ControllerFeatures.None, DeviceView.XR, "Touch controllers (through the XR backend).");
        Other("Meta Quest 3", DeviceGroup.XR, JoypadStyle.Generic, "meta_quest", ControllerFeatures.None, DeviceView.XR, "Touch Plus controllers and hand tracking (through the XR backend).");
        Other("Steam Frame", DeviceGroup.XR, JoypadStyle.Generic, "steam_frame", ControllerFeatures.None, DeviceView.XR, "Steam Frame controllers (through the XR backend).");
        return list;
    }
}
