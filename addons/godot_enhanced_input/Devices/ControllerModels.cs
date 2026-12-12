using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// One row per <see cref="ControllerFamily"/>: its <see cref="ControllerTypes"/> flag, prompt style, display name and
/// hardware. <see cref="ControllerTypeSets"/> and <see cref="ControllerDetection"/> answer from this table, so a new
/// model is added in one place.
/// </summary>
internal static class ControllerModels
{
    internal readonly record struct Model(ControllerFamily Family, ControllerTypes Type, JoypadStyle Style, string Name, ControllerFeatures Hardware);

    private const ControllerFeatures Rumble = ControllerFeatures.Rumble;
    private const ControllerFeatures XboxOneHardware = Rumble | ControllerFeatures.TriggerRumble;
    private const ControllerFeatures DualSenseHardware = Rumble | ControllerFeatures.HDHaptics | ControllerFeatures.AdaptiveTriggers | ControllerFeatures.Light
        | ControllerFeatures.MotionSensors | ControllerFeatures.Touchpad | ControllerFeatures.Microphone;
    private const ControllerFeatures JoyConHardware = Rumble | ControllerFeatures.HDHaptics | ControllerFeatures.MotionSensors;
    private const ControllerFeatures SteamControllerHardware = Rumble | ControllerFeatures.HDHaptics | ControllerFeatures.MotionSensors | ControllerFeatures.BackButtons
        | ControllerFeatures.Trackpads;

    /// <summary>What a family not in the table answers (unknown, generic and browser pads).</summary>
    internal static readonly Model Fallback = new(ControllerFamily.Generic, ControllerTypes.OtherPads, JoypadStyle.Generic, "Gamepad", ControllerFeatures.None);

    private static readonly Model[] Rows =
    {
        new(ControllerFamily.Xbox360, ControllerTypes.Xbox360, JoypadStyle.Xbox, "Xbox 360 Controller", Rumble),
        new(ControllerFamily.XboxOne, ControllerTypes.XboxOne, JoypadStyle.Xbox, "Xbox Controller", XboxOneHardware),
        new(ControllerFamily.XboxSeries, ControllerTypes.XboxSeries, JoypadStyle.Xbox, "Xbox Series Controller", XboxOneHardware | ControllerFeatures.ShareButton),
        new(ControllerFamily.XboxElite, ControllerTypes.XboxElite, JoypadStyle.Xbox, "Xbox Elite Controller", XboxOneHardware | ControllerFeatures.BackButtons),
        new(ControllerFamily.PlayStation3, ControllerTypes.DualShock3, JoypadStyle.PlayStation, "DualShock 3", Rumble | ControllerFeatures.MotionSensors),
        new(ControllerFamily.PlayStation4, ControllerTypes.DualShock4, JoypadStyle.PlayStation, "DualShock 4",
            Rumble | ControllerFeatures.Light | ControllerFeatures.MotionSensors | ControllerFeatures.Touchpad),
        new(ControllerFamily.PlayStation5, ControllerTypes.DualSense, JoypadStyle.PlayStation, "DualSense", DualSenseHardware),
        new(ControllerFamily.PlayStation5Edge, ControllerTypes.DualSenseEdge, JoypadStyle.PlayStation, "DualSense Edge", DualSenseHardware | ControllerFeatures.BackButtons),
        new(ControllerFamily.SwitchPro, ControllerTypes.SwitchPro, JoypadStyle.Nintendo, "Switch Pro Controller",
            Rumble | ControllerFeatures.HDHaptics | ControllerFeatures.MotionSensors | ControllerFeatures.ShareButton),
        new(ControllerFamily.JoyConLeft, ControllerTypes.JoyConLeft, JoypadStyle.Nintendo, "Joy-Con (L)", JoyConHardware),
        new(ControllerFamily.JoyConRight, ControllerTypes.JoyConRight, JoypadStyle.Nintendo, "Joy-Con (R)", JoyConHardware),
        new(ControllerFamily.JoyConPair, ControllerTypes.JoyConPair, JoypadStyle.Nintendo, "Joy-Con pair", JoyConHardware),
        new(ControllerFamily.NintendoOther, ControllerTypes.NintendoOther, JoypadStyle.Nintendo, "Nintendo controller", ControllerFeatures.None),
        new(ControllerFamily.SteamDeck, ControllerTypes.SteamDeck, JoypadStyle.SteamDeck, "Steam Deck", SteamControllerHardware | ControllerFeatures.ShareButton),
        new(ControllerFamily.SteamController, ControllerTypes.SteamController, JoypadStyle.Xbox, "Steam Controller", SteamControllerHardware),
        new(ControllerFamily.SteamVirtual, ControllerTypes.SteamInput, JoypadStyle.Xbox, "Steam Input controller", Rumble),
        new(ControllerFamily.WebStandard, ControllerTypes.OtherPads, JoypadStyle.Generic, "Gamepad (browser)", ControllerFeatures.None),
        new(ControllerFamily.ViveController, ControllerTypes.ViveController, JoypadStyle.Generic, "Vive Controller", ControllerFeatures.None),
        new(ControllerFamily.ValveIndex, ControllerTypes.ValveIndex, JoypadStyle.Generic, "Valve Index Controller", ControllerFeatures.None),
        new(ControllerFamily.MetaTouch, ControllerTypes.MetaTouch, JoypadStyle.Generic, "Meta Quest Touch Controller", ControllerFeatures.None),
        new(ControllerFamily.MixedReality, ControllerTypes.MixedReality, JoypadStyle.Generic, "Mixed Reality Controller", ControllerFeatures.None),
    };

    private static readonly Dictionary<ControllerFamily, Model> ByFamily = new();
    private static readonly Dictionary<ControllerTypes, ControllerFamily> ByType = new();

    static ControllerModels()
    {
        foreach (var row in Rows)
        {
            ByFamily.Add(row.Family, row);
            if (row.Type != ControllerTypes.OtherPads) ByType.Add(row.Type, row.Family);
        }
    }

    /// <summary>The row of a family, or <see cref="Fallback"/>.</summary>
    internal static Model Of(ControllerFamily family) => ByFamily.TryGetValue(family, out var row) ? row : Fallback;

    /// <summary>The family of one type flag; <see cref="ControllerFamily.Generic"/> for <see cref="ControllerTypes.OtherPads"/>, none or several.</summary>
    internal static ControllerFamily FamilyOf(ControllerTypes type) => ByType.TryGetValue(type, out var family) ? family : ControllerFamily.Generic;
}
