using System.Linq;
using FluentAssertions;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// DEV-5, DEV-7, DEV-16, PRM-2: controller detection (USB id table, name keywords, vendor fallbacks, SDL GUIDs, model
/// keys, XR interaction profiles), what each family has and is called, and controller-type sets.
/// </summary>
[Collection("Godot")]
public class ControllerDetectionCoverageTests
{
    private static readonly ControllerFamily[] AllFamilies = System.Enum.GetValues<ControllerFamily>();

    // ------------------------------------------------------------------
    //  USB ids
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(ControllerDetection.VendorValve, 0x1205, ControllerFamily.SteamDeck)]
    [InlineData(ControllerDetection.VendorValve, 0x1102, ControllerFamily.SteamController)]
    [InlineData(ControllerDetection.VendorValve, 0x1142, ControllerFamily.SteamController)]
    [InlineData(ControllerDetection.VendorValve, 0x11FF, ControllerFamily.SteamVirtual)]
    [InlineData(ControllerDetection.VendorSony, 0x0268, ControllerFamily.PlayStation3)]
    [InlineData(ControllerDetection.VendorSony, 0x05C4, ControllerFamily.PlayStation4)]
    [InlineData(ControllerDetection.VendorSony, 0x09CC, ControllerFamily.PlayStation4)]
    [InlineData(ControllerDetection.VendorSony, 0x0BA0, ControllerFamily.PlayStation4)]
    [InlineData(ControllerDetection.VendorSony, 0x0CE6, ControllerFamily.PlayStation5)]
    [InlineData(ControllerDetection.VendorSony, 0x0DF2, ControllerFamily.PlayStation5Edge)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x028E, ControllerFamily.Xbox360)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x028F, ControllerFamily.Xbox360)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0719, ControllerFamily.Xbox360)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02E3, ControllerFamily.XboxElite)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0B00, ControllerFamily.XboxElite)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0B05, ControllerFamily.XboxElite)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0B22, ControllerFamily.XboxElite)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0B12, ControllerFamily.XboxSeries)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0B13, ControllerFamily.XboxSeries)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02D1, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02DD, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02EA, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02E0, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x02FD, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorNintendo, 0x2009, ControllerFamily.SwitchPro)]
    [InlineData(ControllerDetection.VendorNintendo, 0x2006, ControllerFamily.JoyConLeft)]
    [InlineData(ControllerDetection.VendorNintendo, 0x2007, ControllerFamily.JoyConRight)]
    [InlineData(ControllerDetection.VendorNintendo, 0x2008, ControllerFamily.JoyConPair)]
    public void FromIds_KnowsEveryPadInTheTable(int vendor, int product, ControllerFamily family)
    {
        ControllerDetection.FromIds(vendor, product).Should().Be(family);
        ControllerDetection.Detect("Generic Gamepad", vendor, product).Should().Be(family, "known ids win over the name");
    }

    [Theory]
    [InlineData(ControllerDetection.VendorValve, 0x0001)]
    [InlineData(ControllerDetection.VendorSony, 0x0001)]
    [InlineData(ControllerDetection.VendorMicrosoft, 0x0001)]
    [InlineData(ControllerDetection.VendorNintendo, 0x0001)]
    [InlineData(0x046D, 0xC216)]
    [InlineData(0, 0)]
    public void FromIds_AnUnlistedPad_IsUnknown(int vendor, int product)
        => ControllerDetection.FromIds(vendor, product).Should().Be(ControllerFamily.Unknown);

    [Theory]
    [InlineData(ControllerDetection.VendorValve, ControllerFamily.SteamController)]
    [InlineData(ControllerDetection.VendorSony, ControllerFamily.PlayStation4)]
    [InlineData(ControllerDetection.VendorMicrosoft, ControllerFamily.XboxOne)]
    [InlineData(ControllerDetection.VendorNintendo, ControllerFamily.NintendoOther)]
    [InlineData(0x046D, ControllerFamily.Generic)]
    [InlineData(0, ControllerFamily.Generic)]
    public void Detect_AnUnlistedProductWithANamelessName_FallsBackToItsVendorsFamily(int vendor, ControllerFamily family)
        => ControllerDetection.Detect("Wireless Gamepad", vendor, 0x0001).Should().Be(family);

    [Fact]
    public void Detect_AnUnlistedProduct_StillReadsItsName()
        => ControllerDetection.Detect("DualSense Wireless Controller", ControllerDetection.VendorSony, 0x0001).Should().Be(ControllerFamily.PlayStation5);

    // ------------------------------------------------------------------
    //  Names
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("Steam Deck", ControllerFamily.SteamDeck)]
    [InlineData("Steam Virtual Gamepad", ControllerFamily.SteamVirtual)]
    [InlineData("Steam Input Controller", ControllerFamily.SteamVirtual)]
    [InlineData("Steam Controller", ControllerFamily.SteamController)]
    [InlineData("Valve Corporation pad", ControllerFamily.SteamController)]
    [InlineData("DualSense Edge Wireless Controller", ControllerFamily.PlayStation5Edge)]
    [InlineData("DualSense Wireless Controller", ControllerFamily.PlayStation5)]
    [InlineData("PS5 Controller", ControllerFamily.PlayStation5)]
    [InlineData("DUALSHOCK 4 Wireless Controller", ControllerFamily.PlayStation4)]
    [InlineData("PS4 Controller", ControllerFamily.PlayStation4)]
    [InlineData("PS3 Controller", ControllerFamily.PlayStation3)]
    [InlineData("Sony DualShock 3", ControllerFamily.PlayStation3)]
    [InlineData("PLAYSTATION(R)3 Controller SIXAXIS", ControllerFamily.PlayStation3)]
    [InlineData("PlayStation Classic controller", ControllerFamily.PlayStation4)]
    [InlineData("Some DualShock", ControllerFamily.PlayStation4)]
    [InlineData("Xbox Elite Wireless Controller", ControllerFamily.XboxElite)]
    [InlineData("Xbox Series X Controller", ControllerFamily.XboxSeries)]
    [InlineData("Xbox 360 Controller", ControllerFamily.Xbox360)]
    [InlineData("X360 Wireless", ControllerFamily.Xbox360)]
    [InlineData("Xbox Wireless Controller", ControllerFamily.XboxOne)]
    [InlineData("XInput Controller", ControllerFamily.XboxOne)]
    [InlineData("Nintendo Switch Pro Controller", ControllerFamily.SwitchPro)]
    [InlineData("Joy-Con (L)", ControllerFamily.JoyConLeft)]
    [InlineData("JoyCon L", ControllerFamily.JoyConLeft)]
    [InlineData("Joy-Con L", ControllerFamily.JoyConLeft)]
    [InlineData("Joy-Con (R)", ControllerFamily.JoyConRight)]
    [InlineData("joycon r", ControllerFamily.JoyConRight)]
    [InlineData("Joy-Con R", ControllerFamily.JoyConRight)]
    [InlineData("Joy-Con (L/R)", ControllerFamily.JoyConPair)]
    [InlineData("Combined Joy-Cons", ControllerFamily.JoyConPair)]
    [InlineData("JoyCon pair", ControllerFamily.JoyConPair)]
    [InlineData("Nintendo GameCube adapter", ControllerFamily.NintendoOther)]
    [InlineData("Switch NSO N64 Controller", ControllerFamily.NintendoOther)]
    [InlineData("Standard Gamepad", ControllerFamily.WebStandard)]
    [InlineData("Logitech Dual Action", ControllerFamily.Generic)]
    [InlineData("", ControllerFamily.Generic)]
    [InlineData(null, ControllerFamily.Generic)]
    public void Detect_ReadsTheName_WhenTheIdsSayNothing(string name, ControllerFamily family)
        => ControllerDetection.Detect(name).Should().Be(family);

    [Fact]
    public void Detect_NamesAreCaseInsensitive_AndTheMoreSpecificKeywordWins()
    {
        ControllerDetection.Detect("dualsense edge").Should().Be(ControllerFamily.PlayStation5Edge, "Edge before plain DualSense");
        ControllerDetection.Detect("XBOX ELITE SERIES 2").Should().Be(ControllerFamily.XboxElite, "Elite before Xbox Series");
        ControllerDetection.Detect("steam deck controller").Should().Be(ControllerFamily.SteamDeck, "Deck before Steam Controller");
    }

    [Fact]
    public void ANegativeDevice_IsNotRead()
    {
        ControllerDetection.Detect(-1).Should().Be(ControllerFamily.Unknown);
        ControllerDetection.ReadIds(-1).Should().Be((0, 0));
        ControllerDetection.AvailableFeatures(-1, ControllerFamily.PlayStation5).Should().Be(ControllerFeatures.None);
        InputPrompts.DetectStyle(-1).Should().Be(JoypadStyle.Generic);
    }

    // ------------------------------------------------------------------
    //  GUIDs and model keys
    // ------------------------------------------------------------------

    [Fact]
    public void TryParseGuid_ReadsBusVendorAndProduct_LittleEndian()
    {
        // bus 0x0005 (Bluetooth), checksum, vendor 054c, 0, product 0ce6, 0, version, driver.
        ControllerDetection.TryParseGuid("05001234" + "4c050000" + "e60c0000" + "00010000", out int bus, out int vendor, out int product).Should().BeTrue();
        bus.Should().Be(5);
        vendor.Should().Be(0x054C);
        product.Should().Be(0x0CE6);

        ControllerDetection.TryParseGuid("030000005E040000120B000000000000".ToLowerInvariant(), out bus, out vendor, out product).Should().BeTrue();
        (bus, vendor, product).Should().Be((3, 0x045E, 0x0B12));
        ControllerDetection.TryParseGuid("030000005E040000120B000000000000", out _, out vendor, out _).Should().BeTrue("hex digits in either case");
        vendor.Should().Be(0x045E);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("03000000" + "7e05" + "0000" + "0920" + "0000" + "000000")]   // 30 digits
    [InlineData("03000000" + "7e05" + "0000" + "0920" + "0000" + "0000000000")]   // 34 digits
    [InlineData("03000000" + "7e05" + "0000" + "0920" + "0000" + "000000zz")]   // not hex
    [InlineData("03000000" + "7e05" + "0100" + "0920" + "0000" + "00000000")]   // byte 6 not 0: not an SDL id layout
    [InlineData("03000000" + "7e05" + "0000" + "0920" + "0100" + "00000000")]   // byte 10 not 0
    [InlineData("03000000" + "0000" + "0000" + "0920" + "0000" + "00000000")]   // vendor 0: no ids
    [InlineData("xinput")]
    public void TryParseGuid_RejectsWhatCarriesNoIds_AndClearsTheOutputs(string guid)
    {
        ControllerDetection.TryParseGuid(guid, out int bus, out int vendor, out int product).Should().BeFalse();
        if (guid == null || guid.Length != 32) (bus, vendor, product).Should().Be((0, 0, 0));
        else vendor.Should().Be(0, "vendor 0 means no ids, and the other layouts report none");
    }

    [Fact]
    public void ModelKey_GroupsAPadsConnections_AndFallsBackToIdsThenTheGuid()
    {
        const string usb = "030000004c050000e60c000000000000";
        const string bluetooth = "050000004c050000e60c000000810000";
        ControllerDetection.ModelKey(usb, 0, 0).Should().Be("054c/PlayStation5");
        ControllerDetection.ModelKey(bluetooth, 0, 0).Should().Be(ControllerDetection.ModelKey(usb, 0, 0));
        ControllerDetection.ModelKey("anything", 0x054C, 0x0CE6).Should().Be("054c/PlayStation5", "ids given win over the GUID");
        ControllerDetection.ModelKey("anything", 0x046D, 0xC216).Should().Be("046d:c216", "a pad not in the table: its ids");
        ControllerDetection.ModelKey("030000006d04000016c2000000000000", 0, 0).Should().Be("046d:c216");
        ControllerDetection.ModelKey("__XINPUT_DEVICE__", 0, 0).Should().Be("__XINPUT_DEVICE__", "no ids: the GUID itself");
        ControllerDetection.ModelKey(null, 0, 0).Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    //  XR profiles
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("/interaction_profiles/htc/vive_controller", ControllerFamily.ViveController)]
    [InlineData("/interaction_profiles/valve/index_controller", ControllerFamily.ValveIndex)]
    [InlineData("/interaction_profiles/oculus/touch_controller", ControllerFamily.MetaTouch)]
    [InlineData("/interaction_profiles/meta/touch_pro_controller", ControllerFamily.MetaTouch)]
    [InlineData("/interaction_profiles/meta/touch_plus_controller", ControllerFamily.MetaTouch)]
    [InlineData("/interaction_profiles/microsoft/motion_controller", ControllerFamily.MixedReality)]
    [InlineData("/INTERACTION_PROFILES/VALVE/INDEX_CONTROLLER", ControllerFamily.ValveIndex)]
    [InlineData("/interaction_profiles/khr/simple_controller", ControllerFamily.Generic)]
    [InlineData("", ControllerFamily.Unknown)]
    [InlineData(null, ControllerFamily.Unknown)]
    public void FromXRProfile_NamesTheController(string profile, ControllerFamily family)
        => ControllerDetection.FromXRProfile(profile).Should().Be(family);

    // ------------------------------------------------------------------
    //  What each family has and is called
    // ------------------------------------------------------------------

    [Fact]
    public void StyleOf_EveryFamily()
    {
        foreach (var family in AllFamilies)
        {
            var expected = family switch
            {
                ControllerFamily.Xbox360 or ControllerFamily.XboxOne or ControllerFamily.XboxSeries or ControllerFamily.XboxElite
                    or ControllerFamily.SteamController or ControllerFamily.SteamVirtual => JoypadStyle.Xbox,
                ControllerFamily.PlayStation3 or ControllerFamily.PlayStation4 or ControllerFamily.PlayStation5 or ControllerFamily.PlayStation5Edge => JoypadStyle.PlayStation,
                ControllerFamily.SwitchPro or ControllerFamily.JoyConLeft or ControllerFamily.JoyConRight or ControllerFamily.JoyConPair
                    or ControllerFamily.NintendoOther => JoypadStyle.Nintendo,
                ControllerFamily.SteamDeck => JoypadStyle.SteamDeck,
                _ => JoypadStyle.Generic,
            };
            ControllerDetection.StyleOf(family).Should().Be(expected, family.ToString());
        }
    }

    [Fact]
    public void DisplayName_EveryRecognisedFamilyHasItsOwn_AndTheRestAreAGamepad()
    {
        var named = AllFamilies.Where(f => f is not (ControllerFamily.Unknown or ControllerFamily.Generic)).ToArray();
        named.Select(ControllerDetection.DisplayName).Should().OnlyHaveUniqueItems().And.NotContain("Gamepad");
        ControllerDetection.DisplayName(ControllerFamily.Unknown).Should().Be("Gamepad");
        ControllerDetection.DisplayName(ControllerFamily.Generic).Should().Be("Gamepad");
        ControllerDetection.DisplayName(ControllerFamily.JoyConLeft).Should().Be("Joy-Con (L)");
        ControllerDetection.DisplayName(ControllerFamily.WebStandard).Should().Be("Gamepad (browser)");
        ControllerDetection.DisplayName(ControllerFamily.MetaTouch).Should().Be("Meta Quest Touch Controller");
    }

    [Fact]
    public void HardwareFeatures_PerFamily()
    {
        ControllerDetection.HardwareFeatures(ControllerFamily.Xbox360).Should().Be(ControllerFeatures.Rumble);
        ControllerDetection.HardwareFeatures(ControllerFamily.XboxOne).Should().Be(ControllerFeatures.Rumble | ControllerFeatures.TriggerRumble);
        ControllerDetection.HardwareFeatures(ControllerFamily.XboxSeries).Should().Be(ControllerFeatures.Rumble | ControllerFeatures.TriggerRumble | ControllerFeatures.ShareButton);
        ControllerDetection.HardwareFeatures(ControllerFamily.PlayStation3).Should().Be(ControllerFeatures.Rumble | ControllerFeatures.MotionSensors);
        ControllerDetection.HardwareFeatures(ControllerFamily.PlayStation4).Should().Be(
            ControllerFeatures.Rumble | ControllerFeatures.Light | ControllerFeatures.MotionSensors | ControllerFeatures.Touchpad);
        ControllerDetection.HardwareFeatures(ControllerFamily.PlayStation5Edge).Should().Be(
            ControllerDetection.HardwareFeatures(ControllerFamily.PlayStation5) | ControllerFeatures.BackButtons, "an Edge is a DualSense with back buttons");
        ControllerDetection.HardwareFeatures(ControllerFamily.PlayStation5).Should().NotHaveFlag(ControllerFeatures.BackButtons);
        foreach (var joyCon in new[] { ControllerFamily.JoyConLeft, ControllerFamily.JoyConRight, ControllerFamily.JoyConPair })
            ControllerDetection.HardwareFeatures(joyCon).Should().Be(ControllerFeatures.Rumble | ControllerFeatures.HDHaptics | ControllerFeatures.MotionSensors);
        ControllerDetection.HardwareFeatures(ControllerFamily.SteamVirtual).Should().Be(ControllerFeatures.Rumble, "Steam hides the real pad");
        foreach (var family in new[]
                 {
                     ControllerFamily.Unknown, ControllerFamily.Generic, ControllerFamily.NintendoOther, ControllerFamily.WebStandard,
                     ControllerFamily.ViveController, ControllerFamily.ValveIndex, ControllerFamily.MetaTouch, ControllerFamily.MixedReality,
                 })
            ControllerDetection.HardwareFeatures(family).Should().Be(ControllerFeatures.None, family.ToString());
    }

    // ------------------------------------------------------------------
    //  Controller-type sets
    // ------------------------------------------------------------------

    [Fact]
    public void TypeOfAndFamilyOf_RoundTripForEveryRecognisedFamily()
    {
        foreach (var family in AllFamilies)
        {
            var type = ControllerBrands.TypeOf(family);
            if (family is ControllerFamily.Unknown or ControllerFamily.Generic or ControllerFamily.WebStandard)
            {
                type.Should().Be(ControllerFamilies.Generic, family.ToString());
                continue;
            }
            System.Numerics.BitOperations.PopCount((uint)type).Should().Be(1, $"{family} is one type");
            ControllerBrands.FamilyOf(type).Should().Be(family);
        }
        ControllerBrands.FamilyOf(ControllerFamilies.Generic).Should().Be(ControllerFamily.Generic);
        ControllerBrands.FamilyOf(ControllerFamilies.None).Should().Be(ControllerFamily.Generic);
        ControllerBrands.FamilyOf(ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation4).Should().Be(ControllerFamily.Generic, "a set is not one type");
    }

    [Fact]
    public void Families_PartitionEveryTypeButOtherPads_InMenuOrder()
    {
        var all = System.Enum.GetValues<ControllerFamilies>().Where(t => t is not (ControllerFamilies.None or ControllerFamilies.Generic)).ToArray();
        foreach (var type in all)
            ControllerBrands.Brands.Count(f => (f.Set & type) != 0).Should().Be(1, $"{type} is in one family");
        foreach (var (name, set, types) in ControllerBrands.Brands)
            types.Aggregate(ControllerFamilies.None, (a, t) => a | t).Should().Be(set, name);
        ControllerBrands.Brands.Select(f => f.Name).Should().Equal("Xbox", "PlayStation", "Nintendo", "Steam", "XR");
        ControllerBrands.Xbox.Should().HaveFlag(ControllerFamilies.SteamVirtual, "Steam Input presents itself as an Xbox pad");
    }

    [Fact]
    public void AllowsAndOverlap_TreatAnEmptySetAsEveryController()
    {
        ControllerBrands.Allows(ControllerFamilies.None, ControllerFamily.Unknown).Should().BeTrue();
        ControllerBrands.Allows(ControllerBrands.PlayStation, ControllerFamily.PlayStation5Edge).Should().BeTrue();
        ControllerBrands.Allows(ControllerBrands.PlayStation, ControllerFamily.XboxSeries).Should().BeFalse();
        ControllerBrands.Allows(ControllerBrands.PlayStation, ControllerFamily.Unknown).Should().BeFalse("an unidentified pad is another pad");
        ControllerBrands.Allows(ControllerFamilies.Generic, ControllerFamily.Unknown).Should().BeTrue();
        ControllerBrands.Allows(ControllerFamilies.Generic, ControllerFamily.WebStandard).Should().BeTrue();
        ControllerBrands.Allows(ControllerBrands.Xbox, ControllerFamily.SteamVirtual).Should().BeTrue();

        ControllerBrands.Overlap(ControllerFamilies.None, ControllerFamilies.PlayStation5).Should().BeTrue();
        ControllerBrands.Overlap(ControllerFamilies.PlayStation5, ControllerFamilies.None).Should().BeTrue();
        ControllerBrands.Overlap(ControllerFamilies.PlayStation5, ControllerBrands.PlayStation).Should().BeTrue();
        ControllerBrands.Overlap(ControllerFamilies.PlayStation5, ControllerBrands.Xbox).Should().BeFalse();
    }

    [Fact]
    public void Each_ListsTypesInMenuOrder_WithOtherPadsLast()
    {
        ControllerBrands.Each(ControllerFamilies.None).Should().BeEmpty();
        ControllerBrands.Each(ControllerFamilies.Generic | ControllerFamilies.PlayStation3 | ControllerFamilies.XboxOne | ControllerFamilies.PlayStation5)
            .Should().Equal(ControllerFamilies.XboxOne, ControllerFamilies.PlayStation5, ControllerFamilies.PlayStation3, ControllerFamilies.Generic);
        ControllerBrands.Each(ControllerBrands.XR).Should().Equal(
            ControllerFamilies.MetaTouch, ControllerFamilies.ValveIndex, ControllerFamilies.ViveController, ControllerFamilies.MixedReality);
    }

    [Fact]
    public void Describe_NamesWholeFamiliesThenTheRest()
    {
        ControllerBrands.Describe(ControllerFamilies.None).Should().Be("Any controller");
        ControllerBrands.Describe(ControllerBrands.PlayStation).Should().Be("PlayStation");
        ControllerBrands.Describe(ControllerBrands.Xbox | ControllerBrands.PlayStation).Should().Be("Xbox, PlayStation");
        ControllerBrands.Describe(ControllerBrands.Steam | ControllerFamilies.PlayStation5 | ControllerFamilies.Generic).Should().Be("Steam, DualSense, Other pads");
        ControllerBrands.Describe(ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation4).Should().Be("DualSense, DualShock 4");
        ControllerBrands.Describe(ControllerFamilies.Generic).Should().Be("Other pads");
    }

    [Fact]
    public void NameOf_EveryType_IsItsOwn()
    {
        var types = System.Enum.GetValues<ControllerFamilies>().Where(t => t != ControllerFamilies.None).ToArray();
        var names = types.Select(ControllerBrands.NameOf).ToArray();
        names.Should().OnlyHaveUniqueItems();
        names.Should().NotContain(types.Select(t => t.ToString()).Where(n => n != "DualSense"),
            "every type has a name for people, not its enum name");
        ControllerBrands.NameOf(ControllerFamilies.XboxSeries).Should().Be("Xbox Series X|S");
        ControllerBrands.NameOf(ControllerFamilies.None).Should().Be("None", "not one type: the enum's text");
    }

    [Fact]
    public void FamilyNameOfAndStyleOf_OnlyForASetWithinOneFamily()
    {
        ControllerBrands.BrandNameOf(ControllerFamilies.None).Should().BeNull();
        ControllerBrands.BrandNameOf(ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation4).Should().Be("PlayStation");
        ControllerBrands.BrandNameOf(ControllerFamilies.SteamVirtual).Should().Be("Xbox");
        ControllerBrands.BrandNameOf(ControllerFamilies.PlayStation5 | ControllerFamilies.XboxOne).Should().BeNull();
        ControllerBrands.BrandNameOf(ControllerFamilies.PlayStation5 | ControllerFamilies.Generic).Should().BeNull();
        ControllerBrands.BrandNameOf(ControllerFamilies.Generic).Should().BeNull();

        ControllerBrands.StyleOf(ControllerFamilies.None).Should().BeNull();
        ControllerBrands.StyleOf(ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation3).Should().Be(JoypadStyle.PlayStation);
        ControllerBrands.StyleOf(ControllerFamilies.XboxElite | ControllerFamilies.SteamVirtual | ControllerFamilies.SteamController)
            .Should().Be(JoypadStyle.Xbox, "the Steam Controller and Steam Input are drawn as Xbox pads");
        ControllerBrands.StyleOf(ControllerBrands.Steam).Should().BeNull("the Deck has its own style, the Steam Controller the Xbox one");
        ControllerBrands.StyleOf(ControllerFamilies.Generic).Should().Be(JoypadStyle.Generic);
        ControllerBrands.StyleOf(ControllerFamilies.SwitchPro | ControllerFamilies.PlayStation5).Should().BeNull();
    }

    [Fact]
    public void FamilySetOf_GivesTheWholeFamilyOfAType()
    {
        ControllerBrands.BrandSetOf(ControllerFamilies.PlayStation3).Should().Be(ControllerBrands.PlayStation);
        ControllerBrands.BrandSetOf(ControllerFamilies.SteamVirtual).Should().Be(ControllerBrands.Xbox);
        ControllerBrands.BrandSetOf(ControllerFamilies.ValveIndex).Should().Be(ControllerBrands.XR);
        ControllerBrands.BrandSetOf(ControllerFamilies.Generic).Should().Be(ControllerFamilies.Generic);
        ControllerBrands.BrandSetOf(ControllerFamilies.None).Should().Be(ControllerFamilies.None);
    }
}
