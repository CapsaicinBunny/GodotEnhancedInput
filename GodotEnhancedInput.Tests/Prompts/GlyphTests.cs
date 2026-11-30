using System.Linq;
using FluentAssertions;
using Godot;
using FileAccess = Godot.FileAccess;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>PRM-6: the glyphs that ship with the plugin.</summary>
[Collection("Godot")]
public class GlyphTests
{
    private static readonly JoypadStyle[] Styles = System.Enum.GetValues<JoypadStyle>();

    private static void ShouldAllExist(System.Collections.Generic.IEnumerable<string> paths)
    {
        foreach (var path in paths)
            FileAccess.FileExists(path).Should().BeTrue($"{path} is a glyph the plugin names");
    }

    [Fact]
    public void Glyphs_EveryKeyWithAGlyph_HasItsFile_AndTheCommonKeysHaveOne()
    {
        foreach (var key in System.Enum.GetValues<Key>())
        {
            var glyph = InputGlyphs.KeyGlyph(key);
            if (glyph != null) ShouldAllExist(new[] { InputGlyphs.PathOf(glyph) });
        }

        for (var key = Key.A; key <= Key.Z; key++) InputGlyphs.KeyGlyph(key).Should().NotBeNull();
        for (var key = Key.Key0; key <= Key.Key9; key++) InputGlyphs.KeyGlyph(key).Should().NotBeNull();
        for (var key = Key.F1; key <= Key.F12; key++) InputGlyphs.KeyGlyph(key).Should().NotBeNull();
        foreach (var key in new[] { Key.Space, Key.Enter, Key.Escape, Key.Tab, Key.Shift, Key.Ctrl, Key.Alt, Key.Meta, Key.Up, Key.Down, Key.Left, Key.Right })
            InputGlyphs.KeyGlyph(key).Should().NotBeNull();

        InputGlyphs.GetGlyphNames(InputSource.ForKey(Key.Space)).Should().Equal("keyboard_mouse/keyboard_space");
        InputGlyphs.GetGlyphNames(InputSource.ForKey(Key.Shift, KeyLocation.Left)).Should().Equal("keyboard_mouse/keyboard_shift");
    }

    [Fact]
    public void Glyphs_KeyComposites_ShowEachKey_OrOneArrowGlyph()
    {
        InputGlyphs.GetGlyphNames(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)).Should().Equal(
            "keyboard_mouse/keyboard_w", "keyboard_mouse/keyboard_a", "keyboard_mouse/keyboard_s", "keyboard_mouse/keyboard_d");
        InputGlyphs.GetGlyphNames(InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right)).Should().Equal("keyboard_mouse/keyboard_arrows_all");
        InputGlyphs.GetGlyphNames(InputSource.ForKeyAxis1D(Key.Right, Key.Left)).Should().Equal("keyboard_mouse/keyboard_arrows_horizontal");
        InputGlyphs.GetGlyphNames(InputSource.ForKeyAxis1D(Key.E, Key.Q)).Should().Equal("keyboard_mouse/keyboard_q", "keyboard_mouse/keyboard_e");
        InputGlyphs.GetGlyphNames(InputSource.WithModifiers(Key.S, Key.Ctrl)).Should().Equal("keyboard_mouse/keyboard_ctrl", "keyboard_mouse/keyboard_s");

        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right)));
        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis1D(Key.Down, Key.Up)));
    }

    [Fact]
    public void Glyphs_MouseTouchAndGestures_HaveTheirFiles()
    {
        foreach (var button in System.Enum.GetValues<MouseButton>())
            ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForMouseButton(button)));
        foreach (var channel in System.Enum.GetValues<TouchChannel>())
            InputGlyphs.GetGlyphPaths(InputSource.ForTouch(channel)).Should().ContainSingle().Which.Should().Match(p => FileAccess.FileExists(p));
        foreach (var channel in System.Enum.GetValues<GestureChannel>())
            InputGlyphs.GetGlyphPaths(InputSource.ForGesture(channel)).Should().ContainSingle().Which.Should().Match(p => FileAccess.FileExists(p));

        InputGlyphs.GetGlyphNames(InputSource.ForMouseButton(MouseButton.Left)).Should().Equal("keyboard_mouse/mouse_left");
        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForMouseMotion()));
        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForMousePosition()));
        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForMouseWheel()));
    }

    [Fact]
    public void Glyphs_EveryJoypadControl_InEveryStyle_HasItsFile_AndTheStandardLayoutIsCovered()
    {
        foreach (var style in Styles)
        {
            for (var button = JoyButton.A; button <= JoyButton.Touchpad; button++)
                ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForJoyButton(button), style));
            foreach (var axis in new[] { JoyAxis.LeftX, JoyAxis.LeftY, JoyAxis.RightX, JoyAxis.RightY, JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
            foreach (var range in System.Enum.GetValues<JoyAxisRange>())
                InputGlyphs.GetGlyphPaths(InputSource.ForJoyAxis(axis, range: range), style).Should().ContainSingle().Which.Should().Match(p => FileAccess.FileExists(p));
            foreach (var side in System.Enum.GetValues<JoyStickSide>())
                InputGlyphs.GetGlyphPaths(InputSource.ForJoyStick(side), style).Should().ContainSingle().Which.Should().Match(p => FileAccess.FileExists(p));
            ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForJoyTouchpad(TouchpadChannel.Position), style));

            // The buttons every pad has.
            foreach (var button in new[]
                     {
                         JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y, JoyButton.LeftShoulder, JoyButton.RightShoulder, JoyButton.Back,
                         JoyButton.Start, JoyButton.LeftStick, JoyButton.RightStick, JoyButton.DpadUp, JoyButton.DpadDown, JoyButton.DpadLeft, JoyButton.DpadRight,
                     })
                InputGlyphs.GetGlyphNames(InputSource.ForJoyButton(button), style).Should().ContainSingle($"{button} in the {style} style has a glyph");
        }
    }

    [Theory]
    [InlineData(JoypadStyle.Generic, "xbox/xbox_button_a", "xbox/xbox_lb", "xbox/xbox_rt")]
    [InlineData(JoypadStyle.Xbox, "xbox/xbox_button_a", "xbox/xbox_lb", "xbox/xbox_rt")]
    [InlineData(JoypadStyle.PlayStation, "playstation/playstation_button_cross", "playstation/playstation_trigger_l1", "playstation/playstation_trigger_r2")]
    [InlineData(JoypadStyle.Nintendo, "nintendo_switch/switch_button_b", "nintendo_switch/switch_button_l", "nintendo_switch/switch_button_zr")]
    [InlineData(JoypadStyle.SteamDeck, "steam_deck/steamdeck_button_a", "steam_deck/steamdeck_button_l1", "steam_deck/steamdeck_button_r2")]
    public void Glyphs_JoypadButtons_ArePositional_InTheStylesLabels(JoypadStyle style, string south, string leftShoulder, string rightTrigger)
    {
        InputGlyphs.GetGlyphNames(InputSource.ForJoyButton(JoyButton.A), style).Should().Equal(south);
        InputGlyphs.GetGlyphNames(InputSource.ForJoyButton(JoyButton.LeftShoulder), style).Should().Equal(leftShoulder);
        InputGlyphs.GetGlyphNames(InputSource.ForJoyAxis(JoyAxis.TriggerRight), style).Should().Equal(rightTrigger);
    }

    [Fact]
    public void Glyphs_SticksAndHalfAxes_ShowTheirDirection()
    {
        InputGlyphs.GetGlyphNames(InputSource.ForJoyStick(JoyStickSide.Left), JoypadStyle.Xbox).Should().Equal("xbox/xbox_stick_l");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyAxis(JoyAxis.LeftY, range: JoyAxisRange.Negative), JoypadStyle.Xbox).Should().Equal("xbox/xbox_stick_l_up");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyAxis(JoyAxis.RightX, range: JoyAxisRange.Positive), JoypadStyle.PlayStation).Should().Equal("playstation/playstation_stick_r_right");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyAxis(JoyAxis.RightY), JoypadStyle.Nintendo).Should().Equal("nintendo_switch/switch_stick_r_vertical");
    }

    [Fact]
    public void Glyphs_SourcesWithoutArtwork_HaveNone_AndACompositeNeedsEveryPart()
    {
        InputGlyphs.GetGlyphNames(null).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForVirtual("touch_jump")).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForInputMapAction("ui_accept")).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForPen(PenChannel.Pressure)).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForMotion(MotionSensor.Gyroscope, 0)).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForDeviceControl("wheel", "steer")).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForJoyButtonIndex(40)).Should().BeEmpty("a raw index past the standard layout");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyAxisIndex(8)).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForJoyTouchpad(TouchpadChannel.Position), JoypadStyle.Xbox).Should().BeEmpty("an Xbox pad has no touchpad");
        InputGlyphs.GetGlyphNames(InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.E), InputSource.ForVirtual("use"))).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.E), InputSource.ForJoyButton(JoyButton.X)), JoypadStyle.Xbox)
            .Should().Equal("keyboard_mouse/keyboard_e", "xbox/xbox_button_x");
    }

    [Fact]
    public void Glyphs_RenderAsOneStrip_AtTheAskedHeight_Cached()
    {
        var paths = InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        var strip = InputGlyphs.RenderStrip(paths, 24);
        strip.Should().NotBeNull();
        strip.GetHeight().Should().Be(24);
        strip.GetWidth().Should().Be(4 * 24, "the glyphs are square and drawn side by side");
        InputGlyphs.RenderStrip(paths, 24).Should().BeSameAs(strip);
        InputGlyphs.RenderStrip(paths, 48).GetWidth().Should().Be(4 * 48);

        var many = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 10; i++) many.Add(paths[0]);
        InputGlyphs.RenderStrip(many, 16, maxGlyphs: 3).GetWidth().Should().Be(3 * 16);

        InputGlyphs.RenderStrip(new[] { InputGlyphs.PathOf("xbox/no_such_glyph") }, 24).Should().BeNull();
        InputGlyphs.RenderStrip(System.Array.Empty<string>(), 24).Should().BeNull();
    }

    [Fact]
    public void Glyphs_DifferentGlyphs_RenderDifferentStrips()
    {
        var space = InputGlyphs.RenderStrip(InputGlyphs.GetGlyphPaths(InputSource.ForKey(Key.Space)), 20);
        var shift = InputGlyphs.RenderStrip(InputGlyphs.GetGlyphPaths(InputSource.ForKey(Key.Shift)), 20);
        var south = InputGlyphs.RenderStrip(InputGlyphs.GetGlyphPaths(InputSource.ForJoyButton(JoyButton.A), JoypadStyle.Xbox), 20);
        space.Should().NotBeSameAs(shift);
        south.Should().NotBeSameAs(space).And.NotBeSameAs(shift);
        space.GetImage().GetData().Should().NotEqual(shift.GetImage().GetData(), "each strip shows its own glyph");
    }

    [Fact]
    public void Glyphs_OutlineVariant_IsUsedWhereThePackHasOne()
    {
        InputGlyphs.GetGlyphNames(InputSource.ForKey(Key.Space), JoypadStyle.Generic, outline: true).Should().Equal("keyboard_mouse/keyboard_space_outline");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyButton(JoyButton.A), JoypadStyle.Xbox, outline: true).Should().Equal("xbox/xbox_button_a_outline");
        InputGlyphs.GetGlyphNames(InputSource.ForJoyStick(JoyStickSide.Left), JoypadStyle.Xbox, outline: true).Should().Equal(new[] { "xbox/xbox_stick_l" }, "sticks have no outlined variant");
        ShouldAllExist(InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), JoypadStyle.Generic, outline: true));
    }

    [Fact]
    public void Glyphs_ABindingsOwnGlyph_WinsOverItsSource()
    {
        var binding = ActionBinding.Create(EnhancedInputAction.Create("jump"), InputSource.ForKey(Key.Space));
        InputGlyphs.GetGlyphPaths(binding).Should().Equal(InputGlyphs.PathOf("keyboard_mouse/keyboard_space"));

        var custom = new PlaceholderTexture2D { Size = new Vector2(64, 64) };
        custom.ResourcePath = "res://gei_test_custom_glyph.png";
        binding.PromptGlyph = custom;
        InputGlyphs.GetGlyphPaths(binding, JoypadStyle.Xbox).Should().Equal("res://gei_test_custom_glyph.png");

        InputGlyphs.GetGlyphPaths((ActionBinding)null).Should().BeEmpty();
        binding.PromptGlyph = new PlaceholderTexture2D();
        InputGlyphs.GetGlyphPaths(binding).Should().Equal(new[] { InputGlyphs.PathOf("keyboard_mouse/keyboard_space") }, "a texture without a file falls back to the source's glyph");
    }

    [Fact]
    public void Glyphs_ABindingsOwnGlyph_IsThePromptIcon_UntilTheBindingIsRebound()
    {
        var action = EnhancedInputAction.Create("jump");
        var binding = ActionBinding.Create(action, InputSource.ForKey(Key.Space));
        var fromSet = new PlaceholderTexture2D();
        var own = new PlaceholderTexture2D();
        var icons = new PromptIconSet();
        icons.Icons["key_space"] = fromSet;
        icons.Icons["key_e"] = fromSet;

        icons.GetIcon(new ActionPrompt(action, binding, null, binding.Source, JoypadStyle.Generic)).Should().BeSameAs(fromSet);
        binding.PromptGlyph = own;
        icons.GetIcon(new ActionPrompt(action, binding, null, binding.Source, JoypadStyle.Generic)).Should().BeSameAs(own);
        icons.GetIcon(new ActionPrompt(action, binding, null, InputSource.ForKey(Key.E), JoypadStyle.Generic))
            .Should().BeSameAs(fromSet, "a rebound binding shows what it was rebound to");
    }

    [Fact]
    public void Glyphs_FamiliesAndTheirGlyphs_AreListed()
    {
        var families = InputGlyphs.GetFamilies();
        families.Should().Contain(new[] { "keyboard_mouse", "xbox", "playstation", "nintendo_switch", "steam_deck", "touch", "generic", "flairs" });
        families.Should().HaveCount(17).And.BeInAscendingOrder(System.StringComparer.Ordinal);
        InputGlyphs.GetGlyphsIn("xbox").Should().Contain("xbox/xbox_button_a").And.Contain("xbox/xbox_button_a_outline");
        InputGlyphs.GetGlyphsIn("no_such_family").Should().BeEmpty();

        InputGlyphs.NameOf(InputGlyphs.PathOf("xbox/xbox_button_a")).Should().Be("xbox/xbox_button_a");
        InputGlyphs.NameOf("res://my_icons/a.png").Should().BeNull();
        InputGlyphs.FamilyOf(JoypadStyle.PlayStation).Should().Be("playstation");
        InputGlyphs.FamilyOf(JoypadStyle.Generic).Should().Be("xbox");
        foreach (var style in Styles) families.Should().Contain(InputGlyphs.FamilyOf(style));
    }

    [Fact]
    public void Glyphs_Tones_InvertOrTintTheLightGlyphs()
    {
        var paths = new[] { InputGlyphs.PathOf("keyboard_mouse/keyboard_e") };
        var light = InputGlyphs.RenderStrip(paths, 16, GlyphTone.Light, Colors.White).GetImage();
        var dark = InputGlyphs.RenderStrip(paths, 16, GlyphTone.Dark, Colors.White).GetImage();
        var red = InputGlyphs.RenderStrip(paths, 16, GlyphTone.Tinted, Colors.Red).GetImage();
        InputGlyphs.RenderStrip(paths, 16, GlyphTone.Tinted, Colors.Blue).Should().NotBeSameAs(InputGlyphs.RenderStrip(paths, 16, GlyphTone.Tinted, Colors.Red));

        int checkedPixels = 0;
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            var l = light.GetPixel(x, y);
            if (l.A8 == 0) continue;
            checkedPixels++;
            var d = dark.GetPixel(x, y);
            d.R8.Should().Be(255 - l.R8);
            d.A8.Should().Be(l.A8, "only the colour is inverted");
            var r = red.GetPixel(x, y);
            r.R8.Should().Be(l.R8);
            r.G8.Should().Be(0);
            r.B8.Should().Be(0);
        }
        checkedPixels.Should().BePositive();
    }

    [Fact]
    public void Glyphs_ABindingsOwnTint_WinsOverTheTone()
    {
        var binding = ActionBinding.Create(EnhancedInputAction.Create("use"), InputSource.ForKey(Key.E));
        binding.HasPromptTint.Should().BeFalse("bindings have no tint of their own by default");
        var plain = InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 16, GlyphTone.Light, Colors.White);
        plain.Should().BeSameAs(InputGlyphs.RenderStrip(InputGlyphs.GetGlyphPaths(InputSource.ForKey(Key.E)), 16, GlyphTone.Light, Colors.White));

        binding.PromptTint = Colors.Green;
        binding.HasPromptTint.Should().BeTrue();
        var green = InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 16, GlyphTone.Dark, Colors.Red).GetImage();
        var light = plain.GetImage();
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            var l = light.GetPixel(x, y);
            if (l.A8 == 0) continue;
            var g = green.GetPixel(x, y);
            g.R8.Should().Be(0, "its own tint wins over the dark tone and the red tint");
            g.G8.Should().Be(l.G8);
        }

        binding.PromptTint = ActionBinding.NoTint;
        InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 16, GlyphTone.Light, Colors.White).Should().BeSameAs(plain);
        InputGlyphs.RenderStrip(ActionBinding.Create(null, InputSource.ForVirtual("x")), JoypadStyle.Generic, 16, GlyphTone.Light, Colors.White).Should().BeNull();
    }

    [Fact]
    public void Glyphs_Flairs_AreListed_WithoutTheControllerPictures()
    {
        var flairs = InputGlyphs.GetFlairs();
        flairs.Should().NotBeEmpty().And.OnlyContain(f => f.StartsWith("flairs/flair_"));
        flairs.Should().Contain(new[] { "flairs/flair_arrows_all", "flairs/flair_circle_4", "flairs/flair_number_2", "flairs/flair_small_check", "flairs/flair_disabled" });
        flairs.Should().NotContain(f => f.Contains("controller_"));
        ShouldAllExist(flairs.Select(InputGlyphs.PathOf));
        InputGlyphs.GetGlyphsIn(InputGlyphs.FlairFamily).Should().Contain("flairs/controller_battery_full", "the controller pictures stay glyphs");
    }

    [Fact]
    public void Glyphs_AFlair_IsDrawnOverTheLastGlyph()
    {
        var wasd = InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        var flair = InputGlyphs.PathOf("flairs/flair_number_2");
        var plain = InputGlyphs.RenderStrip(wasd, 16, GlyphTone.Light, Colors.White).GetImage();
        var withFlair = InputGlyphs.RenderStrip(wasd, 16, GlyphTone.Light, Colors.White, flair: flair);
        withFlair.Should().BeSameAs(InputGlyphs.RenderStrip(wasd, 16, GlyphTone.Light, Colors.White, flair: flair));
        var flaired = withFlair.GetImage();
        flaired.GetSize().Should().Be(plain.GetSize(), "a flair adds no width");

        bool Same(int x0, int x1)
        {
            for (int y = 0; y < 16; y++)
            for (int x = x0; x < x1; x++)
                if (plain.GetPixel(x, y) != flaired.GetPixel(x, y)) return false;
            return true;
        }
        Same(0, 48).Should().BeTrue("the first three glyphs are untouched");
        Same(48, 64).Should().BeFalse("the flair is on the last glyph");
    }

    [Fact]
    public void Glyphs_AFlair_KeepsItsColourInTheDarkTone()
    {
        var e = InputGlyphs.GetGlyphPaths(InputSource.ForKey(Key.E));
        var dark = InputGlyphs.RenderStrip(e, 32, GlyphTone.Dark, Colors.White, flair: InputGlyphs.PathOf("flairs/flair_disabled")).GetImage();
        bool red = false;
        for (int y = 0; y < 32 && !red; y++)
        for (int x = 0; x < 32 && !red; x++)
        {
            var c = dark.GetPixel(x, y);
            red = c.A8 > 200 && c.R8 > 180 && c.G8 < 100;
        }
        red.Should().BeTrue("the disabled sign stays red where the glyph is inverted");
    }

    [Fact]
    public void Glyphs_ABindingsFlair_IsDrawnWithItsGlyphs()
    {
        var binding = ActionBinding.Create(EnhancedInputAction.Create("charge"), InputSource.ForKey(Key.R));
        InputGlyphs.FlairPathOf(binding).Should().BeNull();
        var plain = InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 16, GlyphTone.Light, Colors.White);

        var flair = new PlaceholderTexture2D();
        flair.ResourcePath = InputGlyphs.PathOf("flairs/flair_circle_4");
        binding.PromptFlair = flair;
        InputGlyphs.FlairPathOf(binding).Should().Be(InputGlyphs.PathOf("flairs/flair_circle_4"));
        var flaired = InputGlyphs.RenderStrip(binding, JoypadStyle.Generic, 16, GlyphTone.Light, Colors.White);
        flaired.Should().NotBeSameAs(plain);
        flaired.Should().BeSameAs(InputGlyphs.RenderStrip(binding.Source is { } s ? InputGlyphs.GetGlyphPaths(s) : null, 16, GlyphTone.Light, Colors.White, flair: flair.ResourcePath));

        binding.PromptFlair = new PlaceholderTexture2D();
        InputGlyphs.FlairPathOf(binding).Should().BeNull("a texture without a file is no flair");
    }

    [Fact]
    public void Glyphs_StructuredSources_TouchContactsAndCounts()
    {
        InputGlyphs.GetGlyphNames(InputSource.ForTouch(TouchChannel.Contact)).Should().Equal("touch/touch_finger_one");
        InputGlyphs.GetGlyphNames(InputSource.ForTouch(TouchChannel.Count)).Should().Equal("touch/touch_finger_two");
        InputGlyphs.GetGlyphNames(InputSource.ForTouch(TouchChannel.Pressure)).Should().Equal("touch/touch_tap_hold");
        InputGlyphs.GetGlyphNames(InputSource.ForTouch(TouchChannel.Velocity)).Should().Equal("touch/touch_swipe_move");
        InputGlyphs.GetGlyphNames(InputSource.ForPen(PenChannel.Sample)).Should().BeEmpty("pens have no artwork");
    }

    [Fact]
    public void Glyphs_StructuredSources_PosesAndRays_ShowTheirDeviceOnce()
    {
        InputGlyphs.GetGlyphNames(InputSource.Ray(InputSource.ForMousePosition())).Should().Equal("keyboard_mouse/mouse");
        InputGlyphs.GetGlyphNames(InputSource.Pose("xr", "aim")).Should().Equal("meta_quest/controller_quest_right");
        InputGlyphs.GetGlyphNames(InputSource.Ray("xr", "aim")).Should().Equal("meta_quest/controller_quest_right");
        InputGlyphs.GetGlyphNames(InputSource.Pose2D(InputSource.ForVirtual("p"), InputSource.ForVirtual("h"))).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.Pose("eye", "head")).Should().BeEmpty("eye trackers have no artwork");
    }

    [Fact]
    public void Glyphs_XRControls_ShowHandsAndTheQuestSet()
    {
        foreach (var (control, glyph) in new[]
                 {
                     ("hand", "touch/touch_hand_open"), ("hand/grab", "touch/touch_hand_closed"), ("hand/pinch", "touch/touch_zoom_out"),
                     ("trigger", "meta_quest/quest_trigger_right"), ("grip", "meta_quest/quest_grip_right"), ("primary", "meta_quest/quest_stick_r"),
                     ("primary_click", "meta_quest/quest_stick_r_press"), ("ax_button", "meta_quest/quest_button_a"),
                     ("by_button", "meta_quest/quest_button_b"), ("menu_button", "meta_quest/quest_button_menu"),
                     ("grip/orientation", "meta_quest/controller_quest_right"),
                 })
        {
            InputGlyphs.GetGlyphNames(InputSource.ForDeviceControl("xr", control)).Should().Equal(new[] { glyph }, control);
            FileAccess.FileExists(InputGlyphs.PathOf(glyph)).Should().BeTrue(glyph);
        }
        InputGlyphs.GetGlyphNames(InputSource.ForDeviceControl("xr", "body")).Should().BeEmpty();
        InputGlyphs.GetGlyphNames(InputSource.ForDeviceControl("xr", "hand/index_tip/position")).Should().BeEmpty("hand joints are not controllers");
        InputGlyphs.GetGlyphNames(InputSource.ForDeviceControl("xr", "eyes/gaze")).Should().BeEmpty();
    }
}
