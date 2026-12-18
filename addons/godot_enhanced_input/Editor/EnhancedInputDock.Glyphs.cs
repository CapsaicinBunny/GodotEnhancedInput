#if TOOLS
using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Button-prompt glyphs (<see cref="InputGlyphs"/>) in the Mappings workspace: next to each input path in the tree,
/// and the mapping inspector's <b>Glyph selection</b> section — how every mapping's glyphs are shown (prompt pack,
/// layout family, preview size, style, tint), the mapping's own glyph for one controller family
/// (<see cref="ActionBinding.PromptGlyphsByFamily"/>) or for every family (<see cref="ActionBinding.PromptGlyph"/>), its own
/// tint (<see cref="ActionBinding.PromptTint"/>), a flair over it (<see cref="ActionBinding.PromptFlair"/>) and a preview.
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
    private Label _glyphSource, _glyphOverrideTitle;
    private HFlowContainer _glyphChips;
    private OptionButton _glyphFamily, _glyphScope;
    private LineEdit _glyphFilter;
    private HFlowContainer _glyphGrid;
    private Button _glyphAuto, _glyphCustom;
    private CheckBox _ownTint;
    private ColorPickerButton _ownTintColor, _glyphTintPicker;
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

    /// <summary>The colour glyphs are tinted with when the style is Tinted (a mapping's own tint wins). Default: the accent colour.</summary>
    // Kept out of Godot's script members: it is a view of the editor settings, not dock state, and the save before a
    // C# reload would read it on copies of the dock that were never set up, and the restore would write it (#172).
    [IgnoreMember]
    private Color GlyphTint
    {
        get
        {
            var value = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, "glyph_tint", _ui.Accent) ?? _ui.Accent;
            return value.VariantType == Variant.Type.Color ? value.AsColor() : _ui.Accent;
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
    //  The inspector's Glyph selection section
    // ------------------------------------------------------------------

    private Control BuildGlyphSection()
    {
        var section = _ui.Section("Glyph selection", out var body, foldKey: "glyphs");
        section.Name = "GlyphSection";

        // How the dock draws every mapping's glyphs (kept in this editor's settings for the project; the game draws its own).
        body.AddChild(_ui.Subheading("Preview in this editor"));
        body.AddChild(_ui.MutedLabel("How the dock draws glyphs. The game draws prompts for the pad in use.", small: true, wrap: true));
        body.AddChild(_ui.Field("Prompt pack", GlyphOption(2, i => i == 0 ? "Kenney · Solid" : "Kenney · Outline", "glyph_outline", 0,
            "The glyphs that ship (Kenney's Input Prompts): filled, or their outlined variant where the pack has one.")));
        body.AddChild(_ui.Pair(
            _ui.Field("Layout family", GlyphOption(GlyphChoices.Length, i => GlyphChoices[i].Label, "mapping_glyphs", GlyphsAuto,
                "Which pad's glyphs joypad inputs show. Auto follows the first connected joypad (generic when none is connected or it is not recognised); Off hides glyphs in the tree.")),
            _ui.Field("Preview size", GlyphOption(GlyphSizes.Length, i => GlyphSizes[i], "glyph_size", 1, "How tall glyphs are in the tree."))));
        _glyphTintPicker = new ColorPickerButton
        {
            Color = GlyphTint, EditAlpha = false, CustomMinimumSize = new Vector2(0, 24 * EditorScale),
            TooltipText = "The colour glyphs are tinted with when the style is Tinted. A mapping's own tint wins.",
        };
        _glyphTintPicker.PopupClosed += () =>
        {
            if (_glyphTintPicker.Color == GlyphTint) return;
            GlyphTint = _glyphTintPicker.Color;
            InputGlyphs.ClearCache();   // strips in the old tint are not needed any more
            RebuildBindings();
        };
        body.AddChild(_ui.Pair(
            _ui.Field("Style", GlyphOption(GlyphTones.Length, i => GlyphTones[i], "glyph_tone", 0,
                "Light glyphs for dark themes, dark ones for light themes, or tinted with the colour beside. Auto follows the editor theme.")),
            _ui.Field("Tint", _glyphTintPicker)));
        body.AddChild(_ui.Subheading("Saved on this mapping"));
        body.AddChild(_ui.Note("Glyph overrides are presentation only. The physical binding still comes from the input path. "
                               + "A mapping limited to one make of controller is drawn, and overridden, in that make's glyphs."));

        // This mapping's own glyph.
        _glyphOverrideTitle = _ui.Subheading("Glyph override");
        body.AddChild(_glyphOverrideTitle);
        var scopeRow = _ui.Row(6);
        _glyphScope = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Override the glyph in this controller family only, or in every family." };
        _glyphScope.AddItem("This family", 0);
        _glyphScope.AddItem("Every family", 1);
        _glyphScope.ItemSelected += _ => UpdateGlyphPanel(SelectedBinding());
        scopeRow.AddChild(_glyphScope);
        _glyphFamily = new OptionButton { TooltipText = "Browse glyphs from another family" };
        foreach (var family in InputGlyphs.GetFamilies())
            if (family != InputGlyphs.FlairFamily) _glyphFamily.AddItem(family);
        _glyphFamily.ItemSelected += _ => RebuildGlyphGrid();
        scopeRow.AddChild(_glyphFamily);
        body.AddChild(scopeRow);
        var filterRow = _ui.Row(6);
        _glyphFilter = new LineEdit { PlaceholderText = "Filter glyphs…", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _glyphFilter.TextChanged += _ => RebuildGlyphGrid();
        filterRow.AddChild(_glyphFilter);
        _glyphAuto = _ui.Button("Auto", () => SetGlyphOverride(null), tooltip: "Show the glyph of the mapping's input again (in this scope).");
        filterRow.AddChild(_glyphAuto);
        body.AddChild(filterRow);
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 170 * EditorScale),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _glyphGrid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_glyphGrid);
        body.AddChild(scroll);
        _glyphSource = _ui.MutedLabel(string.Empty, small: true, wrap: true);
        body.AddChild(_glyphSource);

        var ownRow = _ui.Row(6);
        _glyphCustom = _ui.Button("Custom image…", PickCustomGlyph, "Load", "Use your own image (SVG, PNG, WebP, JPEG) in this scope.");
        ownRow.AddChild(_glyphCustom);
        _ownTint = new CheckBox { Text = "Own tint", TooltipText = "Tint this mapping's glyph with its own colour, whatever the style." };
        _ownTint.Toggled += on => SetOwnTint(on ? _ownTintColor.Color : ActionBinding.NoTint);
        ownRow.AddChild(_ownTint);
        _ownTintColor = new ColorPickerButton { EditAlpha = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 24 * EditorScale) };
        // Only a colour actually picked counts: opening and closing the picker changes nothing.
        _ownTintColor.PopupClosed += () => { if (_ownTintColor.Color != _ownTintShown) SetOwnTint(_ownTintColor.Color); };
        ownRow.AddChild(_ownTintColor);
        body.AddChild(ownRow);

        // A flair drawn over this mapping's glyph.
        _flairFold = new FoldableContainer { Title = "Flair", Folded = true };
        _flairFold.FoldingChanged += folded => { if (!folded) RebuildFlairGrid(); };
        var flairBox = _ui.Column(6);
        flairBox.AddChild(_ui.MutedLabel("Drawn over this mapping's glyph (the last one when there are several): an arrow, a progress circle, a number, a badge.", small: true, wrap: true));
        _flairNone = _ui.Button("None", () => SetFlair(null), tooltip: "No flair.");
        flairBox.AddChild(_flairNone);
        var flairScroll = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 140 * EditorScale),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _flairGrid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        flairScroll.AddChild(_flairGrid);
        flairBox.AddChild(flairScroll);
        _flairFold.AddChild(flairBox);
        body.AddChild(_flairFold);

        // Preview.
        body.AddChild(_ui.Subheading("Preview"));
        _glyphPreview = new TextureRect { StretchMode = TextureRect.StretchModeEnum.KeepCentered, CustomMinimumSize = new Vector2(0, 48 * EditorScale), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        body.AddChild(_glyphPreview);
        _glyphChips = new HFlowContainer();
        body.AddChild(_glyphChips);
        return section;
    }

    private OptionButton GlyphOption(int count, Func<int, string> label, string key, int fallback, string tooltip)
    {
        var option = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tooltip, FitToLongestItem = false };
        for (int i = 0; i < count; i++) option.AddItem(label(i), i);
        option.Select(GlyphSetting(key, fallback, count));
        option.ItemSelected += index =>
        {
            SaveGlyphSetting(key, (int)index);
            RebuildBindings();   // also refreshes the inspector
        };
        return option;
    }

    /// <summary>The glyph family the selected mapping's input draws in now (its override is kept per family).</summary>
    private string GlyphFamilyOf(ActionBinding binding)
        => InputGlyphs.FamilyOf(binding?.Source, GlyphStyleFor(binding) ?? JoypadStyle.Generic, binding?.Controllers ?? ControllerFamilies.None);

    private bool GlyphScopeIsFamily => _glyphScope == null || _glyphScope.Selected <= 0;

    /// <summary>The override in the chosen scope: the family's own, or the one for every family.</summary>
    private Texture2D ScopedGlyph(ActionBinding binding)
    {
        if (binding == null) return null;
        if (!GlyphScopeIsFamily) return binding.PromptGlyph;
        var family = GlyphFamilyOf(binding);
        return binding.PromptGlyphsByFamily != null && binding.PromptGlyphsByFamily.TryGetValue(family, out var own) ? own : null;
    }

    private static string FamilyTitle(string family) => family switch
    {
        "xbox" => "Xbox",
        "playstation" => "PlayStation",
        "nintendo_switch" => "Switch",
        "nintendo_switch_2" => "Switch 2",
        "nintendo_gamecube" => "GameCube",
        "nintendo_wii" => "Wii",
        "nintendo_wiiu" => "Wii U",
        "steam_deck" => "Steam Deck",
        "steam_controller" => "Steam Controller",
        "steam_frame" => "Steam Frame",
        "valve_index" => "Valve Index",
        "meta_quest" => "Meta Quest",
        "keyboard_mouse" => "Keyboard & Mouse",
        "touch" => "Touch",
        "playdate" => "Playdate",
        "generic" => "Generic",
        _ => family,
    };

    /// <summary>Shows the selected mapping's glyph and where it comes from; refreshes the grids.</summary>
    private void UpdateGlyphPanel(ActionBinding binding)
    {
        if (_glyphPreview == null) return;
        var style = GlyphStyleFor(binding) ?? JoypadStyle.Generic;
        var family = GlyphFamilyOf(binding);
        _glyphOverrideTitle.Text = GlyphScopeIsFamily ? $"GLYPH OVERRIDE · {FamilyTitle(family).ToUpperInvariant()}" : "GLYPH OVERRIDE · EVERY FAMILY";
        _glyphPreview.Texture = GlyphStripFor(binding, style, (int)Math.Round(40 * EditorScale));
        var scoped = ScopedGlyph(binding);
        _glyphAuto.Disabled = scoped == null;
        foreach (var control in new BaseButton[] { _glyphCustom, _ownTint, _ownTintColor }) control.Disabled = binding == null;
        _glyphFamily.Disabled = _glyphScope.Disabled = binding == null;
        _ownTint.SetPressedNoSignal(binding?.HasPromptTint ?? false);
        _ownTintColor.Color = _ownTintShown = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        _glyphFilter.Editable = binding != null;
        _flairNone.Disabled = binding?.PromptFlair == null;

        var own = binding?.PromptGlyphFor(family);
        if (binding == null) _glyphSource.Text = "Select a mapping to see its glyph.";
        else if (own != null)
        {
            var path = own.ResourcePath;
            var name = InputGlyphs.NameOf(path);
            bool familyOwn = binding.PromptGlyphsByFamily != null && binding.PromptGlyphsByFamily.ContainsKey(family);
            _glyphSource.Text = (familyOwn ? $"Override for {FamilyTitle(family)}: " : "Override for every family: ")
                + (name ?? (string.IsNullOrEmpty(path) ? "custom image (embedded)" : $"custom image {path}"));
        }
        else
        {
            var names = InputGlyphs.GetGlyphNames(binding.Source, style, GlyphOutline);
            _glyphSource.Text = names.Count == 0 ? "No glyph for this input: pick one above." : "Automatic from the input path · presentation only";
        }
        if (binding?.PromptFlair != null)
        {
            var flairPath = binding.PromptFlair.ResourcePath;
            _glyphSource.Text += $"\nFlair: {InputGlyphs.NameOf(flairPath) ?? (string.IsNullOrEmpty(flairPath) ? "(embedded)" : flairPath)}";
            var flairFile = InputGlyphs.FlairPathOf(binding);
            if (flairFile != null && !InputGlyphs.GlyphExists(flairFile)) _glyphSource.Text += " (cannot be drawn: the file is missing)";
        }
        // Say so when a glyph should show but cannot be drawn (a moved, deleted or unreadable file).
        if (binding != null && _glyphPreview.Texture == null && (own != null || InputGlyphs.GetGlyphPaths(binding, style, GlyphOutline).Count > 0))
            _glyphSource.Text += "\nThe glyph cannot be drawn: its file is missing or unreadable.";

        _glyphChips.QueueFreeChildren();
        if (binding != null)
        {
            _glyphChips.AddChild(_ui.Tag($"Layout: {(GlyphChoice == GlyphsAuto ? $"Auto ({style})" : GlyphChoices[GlyphChoice].Label)}"));
            _glyphChips.AddChild(_ui.Tag($"Pack: Kenney · {(GlyphOutline ? "Outline" : "Solid")}"));
            _glyphChips.AddChild(_ui.Tag($"Style: {(binding.HasPromptTint ? "Own tint" : GlyphTone.ToString())}"));
        }

        if (binding != _glyphGridBinding)
        {
            _glyphGridBinding = binding;
            SelectGlyphFamily(DefaultGlyphFamily(binding, scoped, family));
        }
        RebuildGlyphGrid();
        if (!_flairFold.Folded) RebuildFlairGrid();
    }

    /// <summary>The flairs that ship, each previewed over the selected mapping's glyph (alone when it has none).</summary>
    private void RebuildFlairGrid()
    {
        if (_flairGrid == null) return;
        var binding = SelectedBinding();
        var style = GlyphStyleFor(binding) ?? JoypadStyle.Generic;
        bool outline = GlyphOutline;
        var tone = binding != null && binding.HasPromptTint ? GlyphTone.Tinted : GlyphTone;
        var tint = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        var glyphs = binding == null ? new List<string>() : InputGlyphs.GetGlyphPaths(binding, style, outline);
        var state = $"{binding?.GetInstanceId()}|{string.Join(",", glyphs)}|{outline}|{tone}|{tint.ToHtml()}|{InputGlyphs.FlairPathOf(binding)}";
        if (state == _flairGridState) return;
        _flairGridState = state;
        _flairGrid.QueueFreeChildren();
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

    /// <summary>The family the grid opens on: the scoped override's own, else the one the input draws in.</summary>
    private static string DefaultGlyphFamily(ActionBinding binding, Texture2D scoped, string family)
    {
        var current = InputGlyphs.NameOf(scoped?.ResourcePath);
        if (current != null) return current.Substring(0, current.IndexOf('/'));
        if (binding?.Source?.DeviceType == "xr") return "meta_quest";
        return family;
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
        var current = ScopedGlyph(binding)?.ResourcePath;
        bool outline = GlyphOutline;
        // The grid shows glyphs as this mapping would: in its own tint when it has one.
        var tone = binding != null && binding.HasPromptTint ? GlyphTone.Tinted : GlyphTone;
        var tint = binding != null && binding.HasPromptTint ? new Color(binding.PromptTint, 1f) : GlyphTint;
        var state = $"{binding?.GetInstanceId()}|{family}|{filter}|{current}|{outline}|{tone}|{tint.ToHtml()}";
        if (state == _glyphGridState) return;
        _glyphGridState = state;
        _glyphGrid.QueueFreeChildren();
        if (binding == null || family == null) return;

        int cell = (int)Math.Round(28 * EditorScale);
        var glyphs = InputGlyphs.GetGlyphsIn(family);
        var all = new HashSet<string>(glyphs);
        int shown = 0;
        foreach (var glyph in glyphs)
        {
            bool isOutline = glyph.EndsWith(InputGlyphs.OutlineSuffix);
            // One variant of each glyph: the outlined one when the pack is Outline (where there is one), else the filled one.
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
        if (shown == 0) _glyphGrid.AddChild(_ui.MutedLabel("No glyphs match."));
    }

    /// <summary>Sets (or with null clears) the mapping's glyph in the chosen scope, undoably.</summary>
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
        if (ScopedGlyph(binding) == texture) return;
        if (!GlyphScopeIsFamily)
        {
            Change(texture == null ? "Clear mapping glyph" : "Set mapping glyph", binding, ActionBinding.PropertyName.PromptGlyph, texture);
            return;
        }
        var family = GlyphFamilyOf(binding);
        var map = new Godot.Collections.Dictionary<string, Texture2D>(binding.PromptGlyphsByFamily ?? new Godot.Collections.Dictionary<string, Texture2D>());
        if (texture == null) map.Remove(family);
        else map[family] = texture;
        Change(texture == null ? $"Clear mapping glyph ({FamilyTitle(family)})" : $"Set mapping glyph ({FamilyTitle(family)})",
            binding, ActionBinding.PropertyName.PromptGlyphsByFamily, map);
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
            _glyphDialog = NewFileDialog(EditorFileDialog.FileModeEnum.OpenFile, EditorFileDialog.AccessEnum.Resources, "Choose a glyph image",
                new[] { ("*.svg, *.png, *.webp, *.jpg, *.jpeg", "Images") });
            _glyphDialog.FileSelected += SetGlyphOverride;
            AddChild(_glyphDialog);
        }
        _glyphDialog.PopupFileDialog();
    }
}
#endif
