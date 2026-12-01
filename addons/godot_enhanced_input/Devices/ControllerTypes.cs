using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// Kinds of controller, as a set: which pads a mapping works on (<see cref="ActionBinding.Controllers"/>). One per
/// model the plugin recognises (<see cref="ControllerFamily"/>), plus Steam Input's virtual pad and every other pad.
/// None: any controller.
/// </summary>
[Flags]
public enum ControllerTypes
{
    /// <summary>Any controller: the mapping is not limited.</summary>
    None = 0,
    /// <summary>Xbox 360 controller.</summary>
    Xbox360 = 1 << 0,
    /// <summary>Xbox One controller.</summary>
    XboxOne = 1 << 1,
    /// <summary>Xbox Series X|S controller.</summary>
    XboxSeries = 1 << 2,
    /// <summary>Xbox Elite controller.</summary>
    XboxElite = 1 << 3,
    /// <summary>DualShock 3.</summary>
    DualShock3 = 1 << 4,
    /// <summary>DualShock 4.</summary>
    DualShock4 = 1 << 5,
    /// <summary>DualSense.</summary>
    DualSense = 1 << 6,
    /// <summary>DualSense Edge.</summary>
    DualSenseEdge = 1 << 7,
    /// <summary>Switch Pro Controller.</summary>
    SwitchPro = 1 << 8,
    /// <summary>Two Joy-Cons used as one controller.</summary>
    JoyConPair = 1 << 9,
    /// <summary>A single left Joy-Con, held sideways.</summary>
    JoyConLeft = 1 << 10,
    /// <summary>A single right Joy-Con, held sideways.</summary>
    JoyConRight = 1 << 11,
    /// <summary>Other Nintendo controllers (GameCube adapters, NSO pads…).</summary>
    NintendoOther = 1 << 12,
    /// <summary>The Steam Deck's built-in controls.</summary>
    SteamDeck = 1 << 13,
    /// <summary>Valve's Steam Controller.</summary>
    SteamController = 1 << 14,
    /// <summary>Steam Input's virtual pad: the real controller is hidden behind it, and it presents itself as an Xbox pad.</summary>
    SteamInput = 1 << 15,
    /// <summary>Controllers the plugin does not recognise, pads seen only through a browser, and controllers not identified yet.</summary>
    OtherPads = 1 << 16,
    /// <summary>HTC Vive wands (XR).</summary>
    ViveController = 1 << 17,
    /// <summary>Valve Index controllers (XR).</summary>
    ValveIndex = 1 << 18,
    /// <summary>Meta Quest Touch controllers (XR).</summary>
    MetaTouch = 1 << 19,
    /// <summary>Windows Mixed Reality motion controllers (XR).</summary>
    MixedReality = 1 << 20,
}

/// <summary>
/// The controller families as sets of <see cref="ControllerTypes"/> (Xbox, PlayStation, Nintendo, Steam), and how a
/// connected pad's <see cref="ControllerFamily"/> fits a set.
/// </summary>
public static class ControllerTypeSets
{
    /// <summary>Every Xbox controller, and Steam Input's virtual pad (which presents itself as one).</summary>
    public const ControllerTypes Xbox = ControllerTypes.Xbox360 | ControllerTypes.XboxOne | ControllerTypes.XboxSeries | ControllerTypes.XboxElite | ControllerTypes.SteamInput;

    /// <summary>Every PlayStation controller.</summary>
    public const ControllerTypes PlayStation = ControllerTypes.DualShock3 | ControllerTypes.DualShock4 | ControllerTypes.DualSense | ControllerTypes.DualSenseEdge;

    /// <summary>Every Nintendo controller.</summary>
    public const ControllerTypes Nintendo = ControllerTypes.SwitchPro | ControllerTypes.JoyConPair | ControllerTypes.JoyConLeft | ControllerTypes.JoyConRight | ControllerTypes.NintendoOther;

    /// <summary>The Steam Deck and the Steam Controller.</summary>
    public const ControllerTypes Steam = ControllerTypes.SteamDeck | ControllerTypes.SteamController;

    /// <summary>Every XR controller the plugin recognises (from the OpenXR interaction profile).</summary>
    public const ControllerTypes XR = ControllerTypes.ViveController | ControllerTypes.ValveIndex | ControllerTypes.MetaTouch | ControllerTypes.MixedReality;

    /// <summary>The families, in the order menus list them, with their types in order.</summary>
    public static IReadOnlyList<(string Name, ControllerTypes Set, ControllerTypes[] Types)> Families { get; } = new[]
    {
        ("Xbox", Xbox, new[] { ControllerTypes.XboxSeries, ControllerTypes.XboxElite, ControllerTypes.XboxOne, ControllerTypes.Xbox360, ControllerTypes.SteamInput }),
        ("PlayStation", PlayStation, new[] { ControllerTypes.DualSense, ControllerTypes.DualSenseEdge, ControllerTypes.DualShock4, ControllerTypes.DualShock3 }),
        ("Nintendo", Nintendo, new[] { ControllerTypes.SwitchPro, ControllerTypes.JoyConPair, ControllerTypes.JoyConLeft, ControllerTypes.JoyConRight, ControllerTypes.NintendoOther }),
        ("Steam", Steam, new[] { ControllerTypes.SteamDeck, ControllerTypes.SteamController }),
        ("XR", XR, new[] { ControllerTypes.MetaTouch, ControllerTypes.ValveIndex, ControllerTypes.ViveController, ControllerTypes.MixedReality }),
    };

    /// <summary>The type of a pad of this family; pads not recognised or not identified yet are <see cref="ControllerTypes.OtherPads"/>.</summary>
    public static ControllerTypes TypeOf(ControllerFamily family) => family switch
    {
        ControllerFamily.Xbox360 => ControllerTypes.Xbox360,
        ControllerFamily.XboxOne => ControllerTypes.XboxOne,
        ControllerFamily.XboxSeries => ControllerTypes.XboxSeries,
        ControllerFamily.XboxElite => ControllerTypes.XboxElite,
        ControllerFamily.PlayStation3 => ControllerTypes.DualShock3,
        ControllerFamily.PlayStation4 => ControllerTypes.DualShock4,
        ControllerFamily.PlayStation5 => ControllerTypes.DualSense,
        ControllerFamily.PlayStation5Edge => ControllerTypes.DualSenseEdge,
        ControllerFamily.SwitchPro => ControllerTypes.SwitchPro,
        ControllerFamily.JoyConPair => ControllerTypes.JoyConPair,
        ControllerFamily.JoyConLeft => ControllerTypes.JoyConLeft,
        ControllerFamily.JoyConRight => ControllerTypes.JoyConRight,
        ControllerFamily.NintendoOther => ControllerTypes.NintendoOther,
        ControllerFamily.SteamDeck => ControllerTypes.SteamDeck,
        ControllerFamily.SteamController => ControllerTypes.SteamController,
        ControllerFamily.SteamVirtual => ControllerTypes.SteamInput,
        ControllerFamily.ViveController => ControllerTypes.ViveController,
        ControllerFamily.ValveIndex => ControllerTypes.ValveIndex,
        ControllerFamily.MetaTouch => ControllerTypes.MetaTouch,
        ControllerFamily.MixedReality => ControllerTypes.MixedReality,
        _ => ControllerTypes.OtherPads,
    };

    /// <summary>The family of one type (<see cref="ControllerFamily.Generic"/> for <see cref="ControllerTypes.OtherPads"/>).</summary>
    public static ControllerFamily FamilyOf(ControllerTypes type) => type switch
    {
        ControllerTypes.Xbox360 => ControllerFamily.Xbox360,
        ControllerTypes.XboxOne => ControllerFamily.XboxOne,
        ControllerTypes.XboxSeries => ControllerFamily.XboxSeries,
        ControllerTypes.XboxElite => ControllerFamily.XboxElite,
        ControllerTypes.DualShock3 => ControllerFamily.PlayStation3,
        ControllerTypes.DualShock4 => ControllerFamily.PlayStation4,
        ControllerTypes.DualSense => ControllerFamily.PlayStation5,
        ControllerTypes.DualSenseEdge => ControllerFamily.PlayStation5Edge,
        ControllerTypes.SwitchPro => ControllerFamily.SwitchPro,
        ControllerTypes.JoyConPair => ControllerFamily.JoyConPair,
        ControllerTypes.JoyConLeft => ControllerFamily.JoyConLeft,
        ControllerTypes.JoyConRight => ControllerFamily.JoyConRight,
        ControllerTypes.NintendoOther => ControllerFamily.NintendoOther,
        ControllerTypes.SteamDeck => ControllerFamily.SteamDeck,
        ControllerTypes.SteamController => ControllerFamily.SteamController,
        ControllerTypes.SteamInput => ControllerFamily.SteamVirtual,
        ControllerTypes.ViveController => ControllerFamily.ViveController,
        ControllerTypes.ValveIndex => ControllerFamily.ValveIndex,
        ControllerTypes.MetaTouch => ControllerFamily.MetaTouch,
        ControllerTypes.MixedReality => ControllerFamily.MixedReality,
        _ => ControllerFamily.Generic,
    };

    /// <summary>Whether a mapping limited to <paramref name="set"/> works on a pad of <paramref name="family"/> (always, when the set is empty).</summary>
    public static bool Allows(ControllerTypes set, ControllerFamily family) => set == ControllerTypes.None || (set & TypeOf(family)) != 0;

    /// <summary>Whether two limits share a controller (an empty one shares every controller).</summary>
    public static bool Overlap(ControllerTypes a, ControllerTypes b) => a == ControllerTypes.None || b == ControllerTypes.None || (a & b) != 0;

    /// <summary>The types in a set, one by one, in menu order.</summary>
    public static IEnumerable<ControllerTypes> Each(ControllerTypes set)
    {
        foreach (var (_, _, types) in Families)
            foreach (var type in types)
                if ((set & type) != 0) yield return type;
        if ((set & ControllerTypes.OtherPads) != 0) yield return ControllerTypes.OtherPads;
    }

    /// <summary>A name for one type ("DualSense", "Xbox Series X|S", "Other pads").</summary>
    public static string NameOf(ControllerTypes type) => type switch
    {
        ControllerTypes.Xbox360 => "Xbox 360",
        ControllerTypes.XboxOne => "Xbox One",
        ControllerTypes.XboxSeries => "Xbox Series X|S",
        ControllerTypes.XboxElite => "Xbox Elite",
        ControllerTypes.DualShock3 => "DualShock 3",
        ControllerTypes.DualShock4 => "DualShock 4",
        ControllerTypes.DualSense => "DualSense",
        ControllerTypes.DualSenseEdge => "DualSense Edge",
        ControllerTypes.SwitchPro => "Switch Pro",
        ControllerTypes.JoyConPair => "Joy-Con pair",
        ControllerTypes.JoyConLeft => "Joy-Con (L)",
        ControllerTypes.JoyConRight => "Joy-Con (R)",
        ControllerTypes.NintendoOther => "Other Nintendo",
        ControllerTypes.SteamDeck => "Steam Deck",
        ControllerTypes.SteamController => "Steam Controller",
        ControllerTypes.SteamInput => "Steam Input",
        ControllerTypes.OtherPads => "Other pads",
        ControllerTypes.ViveController => "Vive",
        ControllerTypes.ValveIndex => "Valve Index",
        ControllerTypes.MetaTouch => "Meta Quest",
        ControllerTypes.MixedReality => "Windows Mixed Reality",
        _ => type.ToString(),
    };

    /// <summary>
    /// A set in a few words: "Any controller", a family's name when the set holds all of it ("PlayStation",
    /// "Xbox, PlayStation"), else the types ("DualSense, DualShock 4").
    /// </summary>
    public static string Describe(ControllerTypes set)
    {
        if (set == ControllerTypes.None) return "Any controller";
        var names = new List<string>();
        var left = set;
        foreach (var (name, family, _) in Families)
            if ((set & family) == family)
            {
                names.Add(name);
                left &= ~family;
            }
        foreach (var type in Each(left)) names.Add(NameOf(type));
        return string.Join(", ", names);
    }

    /// <summary>
    /// The family a set lies within ("PlayStation" for DualSense and DualShock 4), or null when it spans several or holds
    /// other pads. Its glyphs and prompt style fit every pad of the set.
    /// </summary>
    public static string FamilyNameOf(ControllerTypes set)
    {
        if (set == ControllerTypes.None) return null;
        foreach (var (name, family, _) in Families)
            if ((set & ~family) == 0) return name;
        return null;
    }

    /// <summary>The prompt style every pad of a set shares (PlayStation for any PlayStation pads), or null.</summary>
    public static JoypadStyle? StyleOf(ControllerTypes set)
    {
        JoypadStyle? style = null;
        foreach (var type in Each(set))
        {
            var own = ControllerDetection.StyleOf(FamilyOf(type));
            if (style != null && style != own) return null;
            style = own;
        }
        return style;
    }

    /// <summary>The family set a type belongs to (the type itself for <see cref="ControllerTypes.OtherPads"/>).</summary>
    public static ControllerTypes FamilySetOf(ControllerTypes type)
    {
        foreach (var (_, family, _) in Families)
            if ((family & type) != 0) return family;
        return type;
    }
}
