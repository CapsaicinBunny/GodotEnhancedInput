#if TOOLS
using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Button-prompt glyphs (<see cref="InputGlyphs"/>) next to each input in the Mappings tab.</summary>
public partial class EnhancedInputDock
{
    private const string GlyphSettingKey = "mapping_glyphs";

    // The glyph choices, in the order of the toolbar's list. Auto follows the first connected joypad.
    private static readonly (string Label, JoypadStyle? Style)[] GlyphChoices =
    {
        ("Auto", null),
        ("Xbox", JoypadStyle.Xbox),
        ("PlayStation", JoypadStyle.PlayStation),
        ("Nintendo", JoypadStyle.Nintendo),
        ("Steam Deck", JoypadStyle.SteamDeck),
        ("Off", null),
    };

    private const int GlyphsAuto = 0;
    private const int GlyphsOff = 5;

    private OptionButton _glyphPicker;

    private float EditorScale => EditorInterface.Singleton?.GetEditorScale() ?? 1f;

    /// <summary>The size of editor class icons, which the tree's other icons keep.</summary>
    private int ClassIconSize => (int)Math.Round(16 * EditorScale);

    private int GlyphHeight => (int)Math.Round(24 * EditorScale);

    private int GlyphChoice
    {
        get
        {
            int choice = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, GlyphSettingKey, GlyphsAuto).AsInt32() ?? GlyphsAuto;
            return choice >= 0 && choice < GlyphChoices.Length ? choice : GlyphsAuto;
        }
        set => EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, GlyphSettingKey, value);
    }

    private OptionButton BuildGlyphPicker()
    {
        _glyphPicker = new OptionButton
        {
            TooltipText = "Button-prompt glyphs shown next to each input in the Mappings tab. Auto follows the first connected "
                          + "joypad (Xbox glyphs when none is connected or it is not recognised).",
        };
        for (int i = 0; i < GlyphChoices.Length; i++) _glyphPicker.AddItem("Glyphs: " + GlyphChoices[i].Label, i);
        _glyphPicker.Select(GlyphChoice);
        _glyphPicker.ItemSelected += index =>
        {
            GlyphChoice = (int)index;
            RebuildBindings();
        };
        return _glyphPicker;
    }

    /// <summary>The joypad style glyphs are drawn in, or null when glyphs are off.</summary>
    private JoypadStyle? GlyphStyle()
    {
        int choice = GlyphChoice;
        if (choice == GlyphsOff) return null;
        if (choice != GlyphsAuto) return GlyphChoices[choice].Style;
        var pads = Input.GetConnectedJoypads();
        return pads.Count > 0 ? InputPrompts.DetectStyle(pads[0]) : JoypadStyle.Generic;
    }

    /// <summary>The glyphs of a source as one strip for a tree row, or null (no glyphs, glyphs off, or a file missing).</summary>
    private Texture2D GlyphStripFor(InputSource source, JoypadStyle? style)
    {
        if (source == null || style == null) return null;
        var paths = InputGlyphs.GetGlyphPaths(source, style.Value);
        return paths.Count == 0 ? null : InputGlyphs.RenderStrip(paths, GlyphHeight);
    }

    /// <summary>Keeps a tree icon at the editor's class icon size (the tree itself lets glyph strips be wider).</summary>
    private void LimitIcon(TreeItem item, int column) => item.SetIconMaxWidth(column, ClassIconSize);
}
#endif
