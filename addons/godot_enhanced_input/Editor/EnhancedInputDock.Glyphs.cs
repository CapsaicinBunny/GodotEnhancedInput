#if TOOLS
using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Button-prompt glyphs (<see cref="InputGlyphs"/>) in the Mappings tab: next to each input in the tree, and the side
/// panel's <b>Glyph</b> section — a preview of the selected mapping's glyph; <i>Display</i>, how every mapping's glyphs
/// are shown (layout family, size, filled or outline, tone, tint colour); <i>Override</i>, the mapping's own glyph
/// (<see cref="ActionBinding.PromptGlyph"/>, from the glyphs that ship or any image) and own tint
/// (<see cref="ActionBinding.PromptTint"/>); and <i>Flair</i>, a flair drawn over it (<see cref="ActionBinding.PromptFlair"/>).
/// </summary>
public partial class EnhancedInputDock
{
    // Layout families, in list order. Auto follows the first connected joypad.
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
    private static readonly string[] GlyphSizes = { "Small", "Medium", "Large" };
    private static readonly int[] GlyphSizePixels = { 18, 24, 32 };
    private static readonly string[] GlyphTones = { "Auto", "Light", "Dark", "Tinted" };
    private const int MaxGridGlyphs = 400;

    private TextureRect _glyphPreview;
    private Label _glyphSource;
    private OptionButton _glyphFamily;
    private LineEdit _glyphFilter;
    private HFlowContainer _glyphGrid;
    private FoldableContainer _glyphOverride;
    private Button _glyphAuto, _glyphCustom;
    private CheckBox _ownTint;
    private ColorPickerButton _ownTintColor;
    private Color _ownTintShown;
    private string _glyphGridState, _flairGridState;
    private EditorFileDialog _glyphDialog;
    private ActionBinding _glyphGridBinding;
    private FoldableContainer _flairFold;
    private HFlowContainer _flairGrid;
    private Button _flairNone;

    private float EditorScale => EditorInterface.Singleton?.GetEditorScale() ?? 1f;

    /// <summary>The size of editor class icons, which the tree's other icons keep.</summary>
    private int ClassIconSize => (int)Math.Round(16 * EditorScale);

    private int GlyphHeight => (int)Math.Round(GlyphSizePixels[GlyphSetting("glyph_size", 1, GlyphSizes.Length)] * EditorScale);

    private static int GlyphSetting(string key, int fallback, int count)
    {
        int value = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, key, fallback).AsInt32() ?? fallback;
        return value >= 0 && value < count ? value : fallback;
    }

    private static void SaveGlyphSetting(string key, int value)
        => EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, key, value);

    private static int GlyphChoice => GlyphSetting("mapping_glyphs", GlyphsAuto, GlyphChoices.Length);

    private static bool GlyphOutline => GlyphSetting("glyph_outline", 0, 2) == 1;

    /// <summary>The tone glyphs are drawn in: Auto picks light glyphs on a dark editor theme and dark ones on a light theme.</summary>
    private GlyphTone GlyphTone => GlyphSetting("glyph_tone", 0, GlyphTones.Length) switch
    {
        1 => GlyphTone.Light,
        2 => GlyphTone.Dark,
        3 => GlyphTone.Tinted,
        _ => _theme != null && _theme.HasConstant("dark_theme", "Editor") && _theme.GetConstant("dark_theme", "Editor") == 0 ? GlyphTone.Dark : GlyphTone.Light,
    };

    /// <summary>The colour glyphs are tinted with when the tone is Tinted (a mapping's own tint wins). Default: the accent colour.</summary>
    private Color GlyphTint
    {
        get
        {
            var value = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, "glyph_tint", Accent) ?? Accent;
            return value.VariantType == Variant.Type.Color ? value.AsColor() : Accent;
        }
        set => EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, "glyph_tint", value);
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

    /// <summary>The glyphs of a mapping as one strip, or null (no glyphs, glyphs off, or a file missing).</summary>
    private Texture2D GlyphStripFor(ActionBinding binding, JoypadStyle? style, int height)
    {
        if (binding == null || style == null) return null;
        return InputGlyphs.RenderStrip(binding, style.Value, height, GlyphTone, GlyphTint, GlyphOutline);
    }

    /// <summary>Keeps a tree icon at the editor's class icon size (the tree itself lets glyph strips be wider).</summary>
    private void LimitIcon(TreeItem item, int column) => item.SetIconMaxWidth(column, ClassIconSize);

    // ------------------------------------------------------------------
    //  Side panel
    // ------------------------------------------------------------------

    private Control BuildGlyphSection()
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        box.AddChild(Heading("Glyph"));

        var previewRow = new HBoxContainer();
        previewRow.AddThemeConstantOverride("separation", 8);
        _glyphPreview = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            CustomMinimumSize = new Vector2(0, 48 * EditorScale),
        };
        previewRow.AddChild(_glyphPreview);
        _glyphSource = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        _glyphSource.AddThemeColorOverride("font_color", DimColor);
        previewRow.AddChild(_glyphSource);
        box.AddChild(previewRow);

        // How glyphs are shown (every mapping; saved per project).
        var display = new FoldableContainer { Title = "Display", Folded = true };
        var grid = new GridContainer { Columns = 2 };
        grid.AddChild(new Label { Text = "Layout" });
        grid.AddChild(GlyphOption(GlyphChoices.Length, i => GlyphChoices[i].Label, "mapping_glyphs", GlyphsAuto,
            "Which pad's glyphs joypad inputs show. Auto follows the first connected joypad (Xbox when none is connected or it is not recognised); Off hides glyphs in the tree."));
        grid.AddChild(new Label { Text = "Size" });
        grid.AddChild(GlyphOption(GlyphSizes.Length, i => GlyphSizes[i], "glyph_size", 1, "How tall glyphs are in the tree."));
        grid.AddChild(new Label { Text = "Variant" });
        grid.AddChild(GlyphOption(2, i => i == 0 ? "Filled" : "Outline", "glyph_outline", 0, "Filled glyphs, or their outlined variant where the pack has one."));
        grid.AddChild(new Label { Text = "Tone" });
        grid.AddChild(GlyphOption(GlyphTones.Length, i => GlyphTones[i], "glyph_tone", 0,
            "Light glyphs for dark themes, dark ones for light themes, or tinted with the colour below. Auto follows the editor theme."));
        grid.AddChild(new Label { Text = "Tint" });
        var tint = new ColorPickerButton
        {
            Color = GlyphTint, EditAlpha = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 24 * EditorScale),
            TooltipText = "The colour glyphs are tinted with when Tone is Tinted. A mapping's own tint (under Override) wins.",
        };
        tint.PopupClosed += () =>
        {
            if (tint.Color == GlyphTint) return;
            GlyphTint = tint.Color;
            InputGlyphs.ClearCache();   // strips in the old tint are not needed any more
            RebuildBindings();
        };
        grid.AddChild(tint);
        display.AddChild(grid);
        box.AddChild(display);

        // This mapping's own glyph.
        _glyphOverride = new FoldableContainer { Title = "Override", Folded = true };
        _glyphOverride.FoldingChanged += folded => { if (!folded) RebuildGlyphGrid(); };
        var overrideBox = new VBoxContainer();
        var hint = new Label { Text = "Pick the glyph this mapping shows (presentation only: input is unaffected).", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        hint.AddThemeColorOverride("font_color", DimColor);
        overrideBox.AddChild(hint);
        var filterRow = new HBoxContainer();
        _glyphFamily = new OptionButton { TooltipText = "Glyph family" };
        foreach (var family in InputGlyphs.GetFamilies()) _glyphFamily.AddItem(family);
        _glyphFamily.ItemSelected += _ => RebuildGlyphGrid();
        filterRow.AddChild(_glyphFamily);
        _glyphFilter = new LineEdit { PlaceholderText = "Filter glyphs…", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _glyphFilter.TextChanged += _ => RebuildGlyphGrid();
        filterRow.AddChild(_glyphFilter);
        overrideBox.AddChild(filterRow);
        var buttons = new HBoxContainer();
        _glyphAuto = new Button { Text = "Auto", TooltipText = "Show the glyph of the mapping's input again." };
        _glyphAuto.Pressed += () => SetGlyphOverride(null);
        buttons.AddChild(_glyphAuto);
        _glyphCustom = new Button { Text = "Custom image…", Icon = Icon("Load"), TooltipText = "Use your own image (SVG, PNG, WebP, JPEG) for this mapping." };
        _glyphCustom.Pressed += PickCustomGlyph;
        buttons.AddChild(_glyphCustom);
        overrideBox.AddChild(buttons);
        var tintRow = new HBoxContainer();
        _ownTint = new CheckBox { Text = "Own tint", TooltipText = "Tint this mapping's glyph with its own colour, whatever the Display tone." };
        _ownTint.Toggled += on => SetOwnTint(on ? _ownTintColor.Color : ActionBinding.NoTint);
        tintRow.AddChild(_ownTint);
        _ownTintColor = new ColorPickerButton { EditAlpha = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 24 * EditorScale) };
        // Only a colour actually picked counts: opening and closing the picker changes nothing.
        _ownTintColor.PopupClosed += () => { if (_ownTintColor.Color != _ownTintShown) SetOwnTint(_ownTintColor.Color); };
        tintRow.AddChild(_ownTintColor);
        overrideBox.AddChild(tintRow);
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 220 * EditorScale),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _glyphGrid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_glyphGrid);
        overrideBox.AddChild(scroll);
        _glyphOverride.AddChild(overrideBox);
        box.AddChild(_glyphOverride);

        // A flair drawn over this mapping's glyph.
        _flairFold = new FoldableContainer { Title = "Flair", Folded = true };
        _flairFold.FoldingChanged += folded => { if (!folded) RebuildFlairGrid(); };
        var flairBox = new VBoxContainer();
        var flairHint = new Label
        {
            Text = "Draw a flair over this mapping's glyph (over the last one when there are several): an arrow, a progress circle, a number, a badge.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        flairHint.AddThemeColorOverride("font_color", DimColor);
        flairBox.AddChild(flairHint);
        _flairNone = new Button { Text = "None", TooltipText = "No flair." };
        _flairNone.Pressed += () => SetFlair(null);
        flairBox.AddChild(_flairNone);
        var flairScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 160 * EditorScale),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _flairGrid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        flairScroll.AddChild(_flairGrid);
        flairBox.AddChild(flairScroll);
        _flairFold.AddChild(flairBox);
        box.AddChild(_flairFold);
        return box;
    }

    private OptionButton GlyphOption(int count, Func<int, string> label, string key, int fallback, string tooltip)
    {
        var option = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tooltip };
        for (int i = 0; i < count; i++) option.AddItem(label(i), i);
        option.Select(GlyphSetting(key, fallback, count));
        option.ItemSelected += index =>
        {
            SaveGlyphSetting(key, (int)index);
            RebuildBindings();   // also refreshes the side panel
        };
        return option;
    }

    /// <summary>Shows the selected mapping's glyph and where it comes from; refreshes the override grid when open.</summary>
    private void UpdateGlyphPanel(ActionBinding binding)
    {
        if (_glyphPreview == null) return;
        var style = GlyphStyle() ?? JoypadStyle.Generic;
        _glyphPreview.Texture = GlyphStripFor(binding, style, (int)Math.Round(40 * EditorScale));
        _glyphAuto.Disabled = binding?.PromptGlyph == null;
        _glyphCustom.Disabled = binding == null;
        _glyphFamily.Disabled = binding == null;
        _ownTint.Disabled = binding == null;
        _ownTintColor.Disabled = binding == null;
        _ownTint.SetPressedNoSignal(binding?.HasPromptTint ?? false);
        _ownTintColor.Color = _ownTintShown = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        _glyphFilter.Editable = binding != null;
        _flairNone.Disabled = binding?.PromptFlair == null;
        if (binding == null)
        {
            _glyphSource.Text = "Select a mapping to see its glyph.";
        }
        else if (binding.PromptGlyph != null)
        {
            var path = binding.PromptGlyph.ResourcePath;
            var name = InputGlyphs.NameOf(path);
            _glyphSource.Text = name != null ? $"Override: {name}" : $"Custom image: {(string.IsNullOrEmpty(path) ? "(embedded)" : path)}";
        }
        else
        {
            var names = InputGlyphs.GetGlyphNames(binding.Source, style, GlyphOutline);
            string layout = GlyphChoice switch
            {
                GlyphsOff => $"{style}; Layout is Off, so the tree shows none",
                GlyphsAuto => $"Auto: {style}",
                _ => GlyphChoices[GlyphChoice].Label,
            };
            _glyphSource.Text = names.Count == 0 ? "No glyph for this input: pick one under Override." : $"Automatic from the input ({layout})";
        }
        if (binding?.PromptFlair != null)
        {
            var flairPath = binding.PromptFlair.ResourcePath;
            _glyphSource.Text += $"\nFlair: {InputGlyphs.NameOf(flairPath) ?? (string.IsNullOrEmpty(flairPath) ? "(embedded)" : flairPath)}";
            var flairFile = InputGlyphs.FlairPathOf(binding);
            if (flairFile != null && !InputGlyphs.GlyphExists(flairFile)) _glyphSource.Text += " (cannot be drawn: the file is missing)";
        }
        // Say so when a glyph should show but cannot be drawn (a moved, deleted or unreadable file).
        if (binding != null && _glyphPreview.Texture == null && (binding.PromptGlyph != null || InputGlyphs.GetGlyphPaths(binding, style, GlyphOutline).Count > 0))
            _glyphSource.Text += "\nThe glyph cannot be drawn: its file is missing or unreadable.";

        if (binding != _glyphGridBinding)
        {
            _glyphGridBinding = binding;
            SelectGlyphFamily(DefaultGlyphFamily(binding, style));
        }
        if (!_glyphOverride.Folded) RebuildGlyphGrid();
        if (!_flairFold.Folded) RebuildFlairGrid();
    }

    /// <summary>The flairs that ship, each previewed over the selected mapping's glyph (alone when it has none).</summary>
    private void RebuildFlairGrid()
    {
        if (_flairGrid == null) return;
        var binding = SelectedBinding();
        var style = GlyphStyle() ?? JoypadStyle.Generic;
        bool outline = GlyphOutline;
        var tone = binding != null && binding.HasPromptTint ? GlyphTone.Tinted : GlyphTone;
        var tint = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        var glyphs = binding == null ? new List<string>() : InputGlyphs.GetGlyphPaths(binding, style, outline);
        var state = $"{binding?.GetInstanceId()}|{string.Join(",", glyphs)}|{outline}|{tone}|{tint.ToHtml()}|{InputGlyphs.FlairPathOf(binding)}";
        if (state == _flairGridState) return;
        _flairGridState = state;
        foreach (var child in _flairGrid.GetChildren()) child.QueueFree();
        if (binding == null) return;

        if (glyphs.Count > 1) glyphs = new List<string> { glyphs[^1] };   // flairs go over the last glyph
        int cell = (int)Math.Round(32 * EditorScale);
        var current = InputGlyphs.FlairPathOf(binding);
        var flairs = InputGlyphs.GetFlairs();
        var all = new HashSet<string>(flairs);
        foreach (var flair in flairs)
        {
            bool isOutline = flair.EndsWith(InputGlyphs.OutlineSuffix);
            if (outline ? !isOutline && all.Contains(flair + InputGlyphs.OutlineSuffix) : isOutline) continue;
            var path = InputGlyphs.PathOf(flair);
            var icon = glyphs.Count > 0
                ? InputGlyphs.RenderStrip(glyphs, cell, tone, tint, flair: path)
                : InputGlyphs.RenderStrip(new[] { path }, cell, tone == GlyphTone.Dark ? GlyphTone.Dark : GlyphTone.Light, tint);
            var button = new Button
            {
                Icon = icon,
                TooltipText = flair.Substring(InputGlyphs.FlairFamily.Length + 1),
                ToggleMode = true,
                ButtonPressed = path == current,
                CustomMinimumSize = new Vector2(cell + 8, cell + 8),
            };
            button.Pressed += () => SetFlair(path);
            _flairGrid.AddChild(button);
        }
    }

    private void SetFlair(string path)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        Texture2D texture = null;
        if (!string.IsNullOrEmpty(path))
        {
            texture = InputGlyphs.LoadGlyph(path);
            if (texture == null) { SetStatus($"Could not load {path}: it is not imported yet or not an image."); return; }
        }
        if (binding.PromptFlair == texture) return;
        Change(texture == null ? "Clear mapping flair" : "Set mapping flair", binding, ActionBinding.PropertyName.PromptFlair, texture);
    }

    /// <summary>The family the override grid opens on: the override's own, else the one matching the input's device.</summary>
    private static string DefaultGlyphFamily(ActionBinding binding, JoypadStyle style)
    {
        var current = InputGlyphs.NameOf(binding?.PromptGlyph?.ResourcePath);
        if (current != null) return current.Substring(0, current.IndexOf('/'));
        return InputPrompts.DeviceKindOf(binding?.Source) switch
        {
            InputDeviceKind.Joypad => InputGlyphs.FamilyOf(style),
            InputDeviceKind.Touch => "touch",
            InputDeviceKind.Custom when binding?.Source?.DeviceType == "xr" => "meta_quest",
            _ => "keyboard_mouse",
        };
    }

    private void SelectGlyphFamily(string family)
    {
        for (int i = 0; i < _glyphFamily.ItemCount; i++)
            if (_glyphFamily.GetItemText(i) == family) { _glyphFamily.Select(i); return; }
    }

    private void RebuildGlyphGrid()
    {
        if (_glyphGrid == null) return;
        var binding = SelectedBinding();
        var family = _glyphFamily.Selected < 0 ? null : _glyphFamily.GetItemText(_glyphFamily.Selected);
        var filter = _glyphFilter.Text.Trim().ToLowerInvariant();
        var current = binding?.PromptGlyph?.ResourcePath;
        bool outline = GlyphOutline;
        // The grid shows glyphs as this mapping would: in its own tint when it has one.
        var tone = binding != null && binding.HasPromptTint ? GlyphTone.Tinted : GlyphTone;
        var tint = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        var state = $"{binding?.GetInstanceId()}|{family}|{filter}|{current}|{outline}|{tone}|{tint.ToHtml()}";
        if (state == _glyphGridState) return;
        _glyphGridState = state;
        foreach (var child in _glyphGrid.GetChildren()) child.QueueFree();
        if (binding == null || family == null) return;

        int cell = (int)Math.Round(28 * EditorScale);
        var glyphs = InputGlyphs.GetGlyphsIn(family);
        var all = new HashSet<string>(glyphs);
        int shown = 0;
        foreach (var glyph in glyphs)
        {
            bool isOutline = glyph.EndsWith(InputGlyphs.OutlineSuffix);
            // One variant of each glyph: the outlined one when the variant is Outline (where there is one), else the filled one.
            if (outline ? !isOutline && all.Contains(glyph + InputGlyphs.OutlineSuffix) : isOutline) continue;
            var name = glyph.Substring(family.Length + 1);
            if (filter.Length > 0 && !name.Contains(filter)) continue;
            if (++shown > MaxGridGlyphs) break;
            var path = InputGlyphs.PathOf(glyph);
            var button = new Button
            {
                Icon = InputGlyphs.RenderStrip(new[] { path }, cell, tone, tint),
                TooltipText = name,
                ToggleMode = true,
                ButtonPressed = path == current,
                CustomMinimumSize = new Vector2(cell + 8, cell + 8),
            };
            button.Pressed += () => SetGlyphOverride(path);
            _glyphGrid.AddChild(button);
        }
        if (shown == 0) _glyphGrid.AddChild(new Label { Text = "No glyphs match." });
    }

    private void SetGlyphOverride(string path)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        Texture2D texture = null;
        if (!string.IsNullOrEmpty(path))
        {
            texture = InputGlyphs.LoadGlyph(path);
            if (texture == null) { SetStatus($"Could not load {path}: it is not imported yet or not an image."); return; }
        }
        if (binding.PromptGlyph == texture) return;
        Change(texture == null ? "Clear mapping glyph" : "Set mapping glyph", binding, ActionBinding.PropertyName.PromptGlyph, texture);
    }

    /// <summary>Gives the selected mapping its own tint (<see cref="ActionBinding.NoTint"/>: none), undoably.</summary>
    private void SetOwnTint(Color color)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        if (color.A > 0f) color.A = 1f;
        if (binding.PromptTint == color) return;
        Change(color.A > 0f ? "Set mapping glyph tint" : "Clear mapping glyph tint", binding, ActionBinding.PropertyName.PromptTint, color);
    }

    private void PickCustomGlyph()
    {
        if (SelectedBinding() == null) return;
        if (_glyphDialog == null)
        {
            _glyphDialog = new EditorFileDialog
            {
                FileMode = EditorFileDialog.FileModeEnum.OpenFile,
                Access = EditorFileDialog.AccessEnum.Resources,
                Title = "Choose a glyph image",
            };
            _glyphDialog.AddFilter("*.svg, *.png, *.webp, *.jpg, *.jpeg", "Images");
            _glyphDialog.FileSelected += SetGlyphOverride;
            AddChild(_glyphDialog);
        }
        _glyphDialog.PopupFileDialog();
    }
}
#endif
