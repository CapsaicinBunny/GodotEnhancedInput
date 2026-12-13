using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// A set of <see cref="ControllerFamily"/> values: which pads a mapping works on (<see cref="ActionBinding.Controllers"/>).
/// Each flag has the name of the <see cref="ControllerFamily"/> it stands for; <see cref="Generic"/> also covers
/// <see cref="ControllerFamily.WebStandard"/> and pads not identified yet. None: any controller.
/// <para>
/// <see cref="ControllerFamily"/> is one pad (what a connected joypad is); this enum is a set of them (what a mapping
/// accepts). The two share member names but not numbers (<c>ControllerFamily.PlayStation5</c> is 8,
/// <c>ControllerFamilies.PlayStation5</c> is 64), so never cast one to the other: test a pad against a set with
/// <see cref="ControllerSets.Allows"/>. The flag values are stored in saved resources and do not change.
/// </para>
/// </summary>
[Flags]
public enum ControllerFamilies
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
    PlayStation3 = 1 << 4,
    /// <summary>DualShock 4.</summary>
    PlayStation4 = 1 << 5,
    /// <summary>DualSense.</summary>
    PlayStation5 = 1 << 6,
    /// <summary>DualSense Edge.</summary>
    PlayStation5Edge = 1 << 7,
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
    SteamVirtual = 1 << 15,
    /// <summary>Controllers the plugin does not recognise, pads seen only through a browser, and controllers not identified yet.</summary>
    Generic = 1 << 16,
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
/// The predefined <see cref="ControllerFamilies"/> sets that menus and filters offer (Xbox, PlayStation, Nintendo,
/// Steam, XR), and how a connected pad's <see cref="ControllerFamily"/> fits a set. They are groupings for prompts and
/// filters, not brands: <see cref="Xbox"/> includes Steam Input's virtual pad, and <see cref="XR"/> holds the XR
/// controllers of several makers.
/// </summary>
public static class ControllerSets
{
    /// <summary>Every Xbox controller, and Steam Input's virtual pad (which presents itself as one).</summary>
    public const ControllerFamilies Xbox = ControllerFamilies.Xbox360 | ControllerFamilies.XboxOne | ControllerFamilies.XboxSeries | ControllerFamilies.XboxElite | ControllerFamilies.SteamVirtual;

    /// <summary>Every PlayStation controller.</summary>
    public const ControllerFamilies PlayStation = ControllerFamilies.PlayStation3 | ControllerFamilies.PlayStation4 | ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation5Edge;

    /// <summary>Every Nintendo controller.</summary>
    public const ControllerFamilies Nintendo = ControllerFamilies.SwitchPro | ControllerFamilies.JoyConPair | ControllerFamilies.JoyConLeft | ControllerFamilies.JoyConRight | ControllerFamilies.NintendoOther;

    /// <summary>The Steam Deck and the Steam Controller.</summary>
    public const ControllerFamilies Steam = ControllerFamilies.SteamDeck | ControllerFamilies.SteamController;

    /// <summary>Every XR controller the plugin recognises (from the OpenXR interaction profile).</summary>
    public const ControllerFamilies XR = ControllerFamilies.ViveController | ControllerFamilies.ValveIndex | ControllerFamilies.MetaTouch | ControllerFamilies.MixedReality;

    /// <summary>The sets, in the order menus list them, with their types in order.</summary>
    internal static IReadOnlyList<(string Name, ControllerFamilies Set, ControllerFamilies[] Types)> Sets { get; } = new[]
    {
        ("Xbox", Xbox, new[] { ControllerFamilies.XboxSeries, ControllerFamilies.XboxElite, ControllerFamilies.XboxOne, ControllerFamilies.Xbox360, ControllerFamilies.SteamVirtual }),
        ("PlayStation", PlayStation, new[] { ControllerFamilies.PlayStation5, ControllerFamilies.PlayStation5Edge, ControllerFamilies.PlayStation4, ControllerFamilies.PlayStation3 }),
        ("Nintendo", Nintendo, new[] { ControllerFamilies.SwitchPro, ControllerFamilies.JoyConPair, ControllerFamilies.JoyConLeft, ControllerFamilies.JoyConRight, ControllerFamilies.NintendoOther }),
        ("Steam", Steam, new[] { ControllerFamilies.SteamDeck, ControllerFamilies.SteamController }),
        ("XR", XR, new[] { ControllerFamilies.MetaTouch, ControllerFamilies.ValveIndex, ControllerFamilies.ViveController, ControllerFamilies.MixedReality }),
    };

    /// <summary>The type of a pad of this family; pads not recognised or not identified yet are <see cref="ControllerFamilies.Generic"/>.</summary>
    internal static ControllerFamilies TypeOf(ControllerFamily family) => ControllerModels.Of(family).Type;

    /// <summary>The family of one type (<see cref="ControllerFamily.Generic"/> for <see cref="ControllerFamilies.Generic"/>).</summary>
    internal static ControllerFamily FamilyOf(ControllerFamilies type) => ControllerModels.FamilyOf(type);

    /// <summary>Whether a mapping limited to <paramref name="set"/> works on a pad of <paramref name="family"/> (always, when the set is empty).</summary>
    public static bool Allows(ControllerFamilies set, ControllerFamily family) => set == ControllerFamilies.None || (set & TypeOf(family)) != 0;

    /// <summary>Whether two limits share a controller (an empty one shares every controller).</summary>
    internal static bool Overlap(ControllerFamilies a, ControllerFamilies b) => a == ControllerFamilies.None || b == ControllerFamilies.None || (a & b) != 0;

    /// <summary>The types in a set, one by one, in menu order.</summary>
    internal static IEnumerable<ControllerFamilies> Each(ControllerFamilies set)
    {
        foreach (var (_, _, types) in Sets)
            foreach (var type in types)
                if ((set & type) != 0) yield return type;
        if ((set & ControllerFamilies.Generic) != 0) yield return ControllerFamilies.Generic;
    }

    /// <summary>A name for one type ("DualSense", "Xbox Series X|S", "Other pads").</summary>
    internal static string NameOf(ControllerFamilies type) => type switch
    {
        ControllerFamilies.Xbox360 => "Xbox 360",
        ControllerFamilies.XboxOne => "Xbox One",
        ControllerFamilies.XboxSeries => "Xbox Series X|S",
        ControllerFamilies.XboxElite => "Xbox Elite",
        ControllerFamilies.PlayStation3 => "DualShock 3",
        ControllerFamilies.PlayStation4 => "DualShock 4",
        ControllerFamilies.PlayStation5 => "DualSense",
        ControllerFamilies.PlayStation5Edge => "DualSense Edge",
        ControllerFamilies.SwitchPro => "Switch Pro",
        ControllerFamilies.JoyConPair => "Joy-Con pair",
        ControllerFamilies.JoyConLeft => "Joy-Con (L)",
        ControllerFamilies.JoyConRight => "Joy-Con (R)",
        ControllerFamilies.NintendoOther => "Other Nintendo",
        ControllerFamilies.SteamDeck => "Steam Deck",
        ControllerFamilies.SteamController => "Steam Controller",
        ControllerFamilies.SteamVirtual => "Steam Input",
        ControllerFamilies.Generic => "Other pads",
        ControllerFamilies.ViveController => "Vive",
        ControllerFamilies.ValveIndex => "Valve Index",
        ControllerFamilies.MetaTouch => "Meta Quest",
        ControllerFamilies.MixedReality => "Windows Mixed Reality",
        _ => type.ToString(),
    };

    /// <summary>
    /// A set in a few words: "Any controller", a family's name when the set holds all of it ("PlayStation",
    /// "Xbox, PlayStation"), else the types ("DualSense, DualShock 4").
    /// </summary>
    public static string Describe(ControllerFamilies set)
    {
        if (set == ControllerFamilies.None) return "Any controller";
        var names = new List<string>();
        var left = set;
        foreach (var (name, family, _) in Sets)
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
    internal static string SetNameOf(ControllerFamilies set)
    {
        if (set == ControllerFamilies.None) return null;
        foreach (var (name, family, _) in Sets)
            if ((set & ~family) == 0) return name;
        return null;
    }

    /// <summary>The prompt style every pad of a set shares (PlayStation for any PlayStation pads), or null.</summary>
    internal static JoypadStyle? StyleOf(ControllerFamilies set)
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

    /// <summary>The family set a type belongs to (the type itself for <see cref="ControllerFamilies.Generic"/>).</summary>
    internal static ControllerFamilies SetOf(ControllerFamilies type)
    {
        foreach (var (_, family, _) in Sets)
            if ((family & type) != 0) return family;
        return type;
    }
}
