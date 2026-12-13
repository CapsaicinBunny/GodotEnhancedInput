using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput;

/// <summary>How glyphs are coloured when drawn (<see cref="InputGlyphs.RenderStrip(IReadOnlyList{string}, int, GlyphTone, Color, int, string)"/>).</summary>
public enum GlyphTone
{
    /// <summary>As drawn: light key caps and buttons, for dark backgrounds.</summary>
    Light,
    /// <summary>Inverted: dark key caps and buttons, for light backgrounds. Only grey parts invert; coloured ones keep their colour.</summary>
    Dark,
    /// <summary>Light glyphs multiplied by a colour.</summary>
    Tinted,
}

/// <summary>
/// The button-prompt glyphs that ship with the plugin (Kenney's <i>Input Prompts</i>, CC0, as SVG files in
/// <see cref="Folder"/>): which glyph files show a source — <c>key:space</c> → a Space key cap, <c>pad:a</c> → the
/// south face button as an Xbox, PlayStation, Nintendo or Steam Deck pad prints it, <c>wasd</c> → four key caps.
/// Joypad glyphs follow a <see cref="JoypadStyle"/>; <see cref="JoypadStyle.Generic"/> uses the Xbox set, since the
/// generic set has no labelled face buttons. XR hand tracking and controller controls have glyphs
/// (<see cref="DeviceControlGlyph"/>). Sources without artwork (InputMap actions, virtual controls, pens, motion sensors,
/// other backend devices such as eye trackers and wheels, hand joints, raw indices past the standard layout) have none.
/// Drawing works in the editor and in exported games: an SVG is drawn straight from its file where the file is there
/// (the editor), else from its imported texture (exports leave the source files out).
/// </summary>
public static class InputGlyphs
{
    /// <summary>The folder the glyph families are in (one sub-folder per family: <c>xbox</c>, <c>playstation</c>…).</summary>
    public const string Folder = "res://addons/godot_enhanced_input/Icons/Glyphs";

    /// <summary>
    /// The glyphs that show a source, as <c>family/name</c> (e.g. <c>keyboard_mouse/keyboard_space</c>), one per
    /// part, in reading order. Empty when the source, or any part of a composite, has no glyph (a pose or ray composite
    /// shows its device's glyph once, and is empty only when none of its parts has one).
    /// </summary>
    public static List<string> GetGlyphNames(InputSource source, JoypadStyle style = JoypadStyle.Generic)
    {
        var names = new List<string>();
        if (!Collect(source, style, names)) names.Clear();
        return names;
    }

    /// <summary>
    /// As <see cref="GetGlyphNames(InputSource, JoypadStyle)"/>; with <paramref name="outline"/>, each glyph that has an
    /// outlined variant (<c>…_outline</c>) uses it.
    /// </summary>
    public static List<string> GetGlyphNames(InputSource source, JoypadStyle style, bool outline)
    {
        var names = GetGlyphNames(source, style);
        if (outline)
            for (int i = 0; i < names.Count; i++)
                if (GlyphExists(PathOf(names[i] + OutlineSuffix))) names[i] += OutlineSuffix;
        return names;
    }

    /// <summary>The glyph files (<c>res://</c> paths to SVGs) that show a source; see <see cref="GetGlyphNames(InputSource, JoypadStyle)"/>.</summary>
    public static List<string> GetGlyphPaths(InputSource source, JoypadStyle style = JoypadStyle.Generic, bool outline = false)
    {
        var names = GetGlyphNames(source, style, outline);
        for (int i = 0; i < names.Count; i++) names[i] = PathOf(names[i]);
        return names;
    }

    /// <summary>
    /// The glyph files that show a binding: its own glyph for the family its input draws in
    /// (<see cref="ActionBinding.PromptGlyphFor"/> with <see cref="FamilyOf(InputSource, JoypadStyle)"/>) when that is
    /// saved as a file of its own, else those of its source. An embedded glyph (a sub-resource, with no file) has no path here;
    /// <see cref="RenderStrip(ActionBinding, JoypadStyle, int, GlyphTone, Color, bool)"/> still draws it.
    /// </summary>
    public static List<string> GetGlyphPaths(ActionBinding binding, JoypadStyle style = JoypadStyle.Generic, bool outline = false)
    {
        if (binding == null) return new List<string>();
        var before = _xr;
        _xr = binding.Controllers;   // an XR mapping for one controller draws that controller's glyphs
        try { return GlyphPathsIn(binding, style, outline); }
        finally { _xr = before; }
    }

    // A source's glyph files for a mapping limited to some controllers (an XR control draws that controller's glyphs).
    private static List<string> GetGlyphPaths(InputSource source, JoypadStyle style, ControllerFamilies controllers, bool outline)
    {
        var before = _xr;
        _xr = controllers;
        try { return GetGlyphPaths(source, style, outline); }
        finally { _xr = before; }
    }

    // A binding's glyph files for the controllers already set in _xr.
    private static List<string> GlyphPathsIn(ActionBinding binding, JoypadStyle style, bool outline)
    {
        var own = binding.PromptGlyphFor(FamilyOf(binding.Source, style));
        if (HasFile(own)) return new List<string> { own.ResourcePath };
        return GetGlyphPaths(binding.Source, style, outline);
    }

    // The XR controllers the glyphs being looked up are for (a mapping's ActionBinding.Controllers); see DeviceControlGlyph.
    [System.ThreadStatic] private static ControllerFamilies _xr;

    /// <summary>
    /// As <see cref="GetGlyphNames(InputSource, JoypadStyle)"/> for a mapping limited to <paramref name="controllers"/>: an XR
    /// control is drawn with that controller's glyphs (a Valve Index's buttons from the Index family).
    /// </summary>
    public static List<string> GetGlyphNames(InputSource source, JoypadStyle style, ControllerFamilies controllers)
    {
        var before = _xr;
        _xr = controllers;
        try { return GetGlyphNames(source, style); }
        finally { _xr = before; }
    }

    /// <summary>As <see cref="FamilyOf(InputSource, JoypadStyle)"/> for a mapping limited to <paramref name="controllers"/>.</summary>
    public static string FamilyOf(InputSource source, JoypadStyle style, ControllerFamilies controllers)
    {
        var before = _xr;
        _xr = controllers;
        try { return FamilyOf(source, style); }
        finally { _xr = before; }
    }

    /// <summary>Whether a texture is saved as a file of its own (not embedded as a sub-resource, not built in code).</summary>
    private static bool HasFile(Resource resource)
    {
        var path = resource?.ResourcePath;
        return !string.IsNullOrEmpty(path) && !path.Contains("::");
    }

    /// <summary>
    /// Whether a glyph file is there: the file itself (in the editor) or its imported texture (in exported games, which
    /// leave the source files out).
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public static bool GlyphExists(string path)
        => !string.IsNullOrEmpty(path) && (FileAccess.FileExists(path) || ResourceLoader.Exists(path));

    /// <summary>The suffix of a glyph's outlined variant.</summary>
    internal const string OutlineSuffix = "_outline";

    /// <summary>The file of a glyph given as <c>family/name</c>.</summary>
    internal static string PathOf(string glyph) => $"{Folder}/{glyph}.svg";

    /// <summary>The glyph (<c>family/name</c>) of a glyph file in <see cref="Folder"/>, or null for any other file.</summary>
    internal static string NameOf(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith(Folder + "/", StringComparison.Ordinal) || !path.EndsWith(".svg", StringComparison.Ordinal)) return null;
        return path.Substring(Folder.Length + 1, path.Length - Folder.Length - 1 - ".svg".Length);
    }

    /// <summary>The glyph families that ship (<c>keyboard_mouse</c>, <c>xbox</c>, <c>playstation</c>…), sorted.</summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> GetFamilies()
    {
        if (!DirAccess.DirExistsAbsolute(Folder)) return new List<string>();
        var families = new List<string>(DirAccess.GetDirectoriesAt(Folder));
        families.Sort(System.StringComparer.Ordinal);
        return families;
    }

    /// <summary>The glyphs of one family, as <c>family/name</c>, sorted.</summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> GetGlyphsIn(string family)
    {
        var glyphs = new List<string>();
        if (string.IsNullOrEmpty(family) || !DirAccess.DirExistsAbsolute($"{Folder}/{family}")) return glyphs;
        var seen = new HashSet<string>();
        foreach (var file in DirAccess.GetFilesAt($"{Folder}/{family}"))
        {
            // In exported games only the imports are listed (name.svg.import).
            var name = file.EndsWith(".svg", StringComparison.Ordinal) ? file : file.EndsWith(".svg.import", StringComparison.Ordinal) ? file.Substring(0, file.Length - ".import".Length) : null;
            if (name != null && seen.Add(name)) glyphs.Add($"{family}/{name.Substring(0, name.Length - ".svg".Length)}");
        }
        glyphs.Sort(System.StringComparer.Ordinal);
        return glyphs;
    }

    /// <summary>The family whose glyphs show a joypad style's buttons.</summary>
    public static string FamilyOf(JoypadStyle style) => Pad(style).Family.TrimEnd('/');

    /// <summary>
    /// The glyph family a source's glyphs come from in <paramref name="style"/> ("keyboard_mouse" for a key, the
    /// style's family for a joypad button, "touch"…): the family a binding's per-family override is looked up in
    /// (<see cref="ActionBinding.PromptGlyphFor"/>). The style's family when the source has no glyph.
    /// </summary>
    public static string FamilyOf(InputSource source, JoypadStyle style)
    {
        var names = source == null ? null : GetGlyphNames(source, style);
        if (names != null && names.Count > 0)
        {
            int slash = names[0].IndexOf('/');
            if (slash > 0) return names[0].Substring(0, slash);
        }
        return FamilyOf(style);
    }

    /// <summary>The imported texture of a glyph file, or null when it is missing, not imported yet or not a texture.</summary>
    public static Texture2D LoadGlyph(string path)
        => !string.IsNullOrEmpty(path) && ResourceLoader.Exists(path) ? ResourceLoader.Load(path) as Texture2D : null;

    private static readonly Dictionary<string, ImageTexture> StripCache = new();
    private static readonly Regex SvgHeight = new("<svg[^>]*?\\sheight=\"([0-9.]+)\"", RegexOptions.Compiled);

    /// <summary>Most strips <see cref="RenderStrip(IReadOnlyList{string}, int, GlyphTone, Color, int, string)"/> keeps; past it, the cache starts over.</summary>
    internal const int MaxCachedStrips = 2048;

    /// <summary>Forgets every drawn strip, so the next ones are drawn from the files again (after a custom image changed).</summary>
    public static void ClearCache() => StripCache.Clear();

    // A texture without a file of its own (embedded, or built in code) is drawn by reference: "#texture:<instance id>".
    private const string EmbeddedPrefix = "#texture:";

    private static string EmbeddedPath(Resource texture) => EmbeddedPrefix + texture.GetInstanceId();

    /// <summary>
    /// The glyph files side by side in one texture, <paramref name="height"/> pixels high, as they are (light
    /// glyphs). See <see cref="RenderStrip(IReadOnlyList{string}, int, GlyphTone, Color, int, string)"/>.
    /// </summary>
    public static ImageTexture RenderStrip(IReadOnlyList<string> paths, int height, int maxGlyphs = 6)
        => RenderStrip(paths, height, GlyphTone.Light, Colors.White, maxGlyphs);

    /// <summary>
    /// The glyph files side by side in one texture, <paramref name="height"/> pixels high, in a tone. An SVG whose file
    /// is there (the editor) is drawn straight from it, crisp at any size; otherwise, and for other images (a custom glyph),
    /// the imported texture is scaled to the height. At most <paramref name="maxGlyphs"/> are drawn. A
    /// <paramref name="flair"/> file (see <see cref="GetFlairs"/>) is drawn over the last glyph: its grey parts invert in the
    /// dark tone like the glyphs, its colours stay, and it is never tinted. Null when there are no glyphs or one cannot be
    /// read. Cached per files, height, tone, tint and flair (up to <see cref="MaxCachedStrips"/>; see <see cref="ClearCache"/>);
    /// a strip whose flair could not be read is drawn without it and not cached.
    /// </summary>
    public static ImageTexture RenderStrip(IReadOnlyList<string> paths, int height, GlyphTone tone, Color tint, int maxGlyphs = 6, string flair = null)
    {
        if (paths == null || paths.Count == 0 || height <= 0) return null;
        int count = Mathf.Min(paths.Count, Mathf.Max(1, maxGlyphs));
        var keyBuilder = new System.Text.StringBuilder().Append(height).Append('|').Append((int)tone);
        if (tone == GlyphTone.Tinted) keyBuilder.Append('|').Append(tint.ToHtml());
        if (!string.IsNullOrEmpty(flair)) keyBuilder.Append("|+").Append(flair);
        for (int i = 0; i < count; i++) keyBuilder.Append('|').Append(paths[i]);
        var key = keyBuilder.ToString();
        if (StripCache.TryGetValue(key, out var cached)) return cached;

        var images = new List<Image>(count);
        int width = 0;
        for (int i = 0; i < count; i++)
        {
            var image = Load(paths[i], height);
            if (image == null) return null;
            images.Add(image);
            width += image.GetWidth();
        }

        var strip = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        int x = 0;
        foreach (var image in images)
        {
            strip.BlitRect(image, new Rect2I(Vector2I.Zero, image.GetSize()), new Vector2I(x, (height - image.GetHeight()) / 2));
            x += image.GetWidth();
        }
        ApplyTone(strip, tone, tint);
        bool complete = true;
        if (!string.IsNullOrEmpty(flair))
        {
            var overlay = Load(flair, height);
            complete = overlay != null;
            if (overlay != null)
            {
                if (tone == GlyphTone.Dark) InvertGreys(overlay);
                var last = images[^1];
                // Centred on the last glyph (flairs share the glyphs' canvas).
                var at = new Vector2I(width - last.GetWidth() + (last.GetWidth() - overlay.GetWidth()) / 2, (height - overlay.GetHeight()) / 2);
                strip.BlendRect(overlay, new Rect2I(Vector2I.Zero, overlay.GetSize()), at);
            }
        }
        var texture = ImageTexture.CreateFromImage(strip);
        if (!complete) return texture;   // try the flair again next time
        if (StripCache.Count >= MaxCachedStrips) StripCache.Clear();
        StripCache[key] = texture;
        return texture;
    }

    /// <summary>
    /// A binding's glyphs (<see cref="GetGlyphPaths(ActionBinding, JoypadStyle, bool)"/>, or its embedded
    /// <see cref="ActionBinding.PromptGlyph"/>) as one strip, with its <see cref="ActionBinding.PromptFlair"/> over the last
    /// one: tinted with its own <see cref="ActionBinding.PromptTint"/> when it has one, else in <paramref name="tone"/> and
    /// <paramref name="tint"/>. Null when it has no glyphs or one cannot be read.
    /// </summary>
    public static ImageTexture RenderStrip(ActionBinding binding, JoypadStyle style, int height, GlyphTone tone, Color tint, bool outline = false)
        => binding == null ? null : RenderMapping(binding, binding.Controllers, null, style, height, tone, tint, outline);

    /// <summary>
    /// A prompt's glyphs as one strip, for what is bound <b>now</b>: the source in use (rebinds applied) in the prompt's
    /// controller family (<see cref="ActionPrompt.Style"/>). The binding's own <see cref="ActionBinding.PromptGlyph"/>
    /// shows while it is not rebound (it pictures the original input); its <see cref="ActionBinding.PromptTint"/> and
    /// <see cref="ActionBinding.PromptFlair"/> belong to the mapping and stay. An XR mapping is drawn for the controllers
    /// the player's layout limits it to (<see cref="ActionPrompt.Controllers"/>). Null when there are no glyphs.
    /// </summary>
    public static ImageTexture RenderStrip(ActionPrompt prompt, int height, GlyphTone tone, Color tint, bool outline = false)
    {
        var binding = prompt.Binding;
        if (binding == null)
        {
            var paths = prompt.Source == null ? new List<string>() : GetGlyphPaths(prompt.Source, prompt.Style, outline);
            return paths.Count == 0 ? null : RenderStrip(paths, height, tone, tint);
        }
        if (prompt.LayoutSetsGlyph)
        {
            // The layout's glyph (or the automatic one of its source), with the mapping's tint and flair.
            var glyph = prompt.LayoutGlyph;
            var paths = glyph == null ? GetGlyphPaths(prompt.Source, prompt.Style, prompt.Controllers, outline)
                : new List<string> { HasFile(glyph) ? glyph.ResourcePath : EmbeddedPath(glyph) };
            if (paths.Count == 0) return null;
            var flair = FlairPathOf(binding) ?? (binding.PromptFlair != null ? EmbeddedPath(binding.PromptFlair) : null);
            return binding.HasPromptTint
                ? RenderStrip(paths, height, GlyphTone.Tinted, new Color(binding.PromptTint, 1f), flair: flair)
                : RenderStrip(paths, height, tone, tint, flair: flair);
        }
        bool rebound = !ReferenceEquals(prompt.Source, binding.Source);
        return RenderMapping(binding, prompt.Controllers, rebound ? prompt.Source : null, prompt.Style, height, tone, tint, outline);
    }

    // A mapping's strip for the controllers it is limited to: its own glyph (unless rebound to another source), else the
    // source's glyphs; its tint and flair.
    private static ImageTexture RenderMapping(ActionBinding binding, ControllerFamilies controllers, InputSource reboundTo, JoypadStyle style, int height, GlyphTone tone, Color tint, bool outline)
    {
        var before = _xr;
        _xr = controllers;
        try { return RenderMappingIn(binding, reboundTo, style, height, tone, tint, outline); }
        finally { _xr = before; }
    }

    private static ImageTexture RenderMappingIn(ActionBinding binding, InputSource reboundTo, JoypadStyle style, int height, GlyphTone tone, Color tint, bool outline)
    {
        List<string> paths;
        if (reboundTo != null) paths = GetGlyphPaths(reboundTo, style, outline);
        else if (binding.PromptGlyphFor(FamilyOf(binding.Source, style)) is { } own && !HasFile(own)) paths = new List<string> { EmbeddedPath(own) };
        else paths = GlyphPathsIn(binding, style, outline);
        if (paths.Count == 0) return null;
        var flair = FlairPathOf(binding) ?? (binding.PromptFlair != null ? EmbeddedPath(binding.PromptFlair) : null);
        return binding.HasPromptTint
            ? RenderStrip(paths, height, GlyphTone.Tinted, new Color(binding.PromptTint, 1f), flair: flair)
            : RenderStrip(paths, height, tone, tint, flair: flair);
    }

    /// <summary>
    /// The file of a binding's <see cref="ActionBinding.PromptFlair"/>, or null when it has none or it has no file of its
    /// own (an embedded flair is still drawn by <see cref="RenderStrip(ActionBinding, JoypadStyle, int, GlyphTone, Color, bool)"/>).
    /// </summary>
    internal static string FlairPathOf(ActionBinding binding)
        => HasFile(binding?.PromptFlair) ? binding.PromptFlair.ResourcePath : null;

    /// <summary>The family the flairs are in.</summary>
    internal const string FlairFamily = "flairs";

    /// <summary>
    /// The flairs that ship (<c>flairs/flair_…</c>: arrows, progress circles, numbers, badges, the disabled sign), sorted —
    /// overlays drawn over a glyph. The family's controller pictures are glyphs, not flairs.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> GetFlairs()
    {
        var flairs = GetGlyphsIn(FlairFamily);
        flairs.RemoveAll(name => !name.StartsWith(FlairFamily + "/flair_", StringComparison.Ordinal));
        return flairs;
    }

    private static Image Load(string path, int height)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(EmbeddedPrefix, StringComparison.Ordinal))
            return ulong.TryParse(path.Substring(EmbeddedPrefix.Length), out var id) ? Scaled(GodotObject.InstanceFromId(id) as Texture2D, height) : null;
        // An SVG straight from its file where it is there (crisp); exported games only have the imported texture.
        if (path.EndsWith(".svg", StringComparison.Ordinal) && FileAccess.FileExists(path)) return Rasterize(path, height);
        return Scaled(LoadGlyph(path), height);
    }

    /// <summary>Inverts the grey parts of an image (white to black), leaving coloured parts as they are.</summary>
    private static void InvertGreys(Image image)
    {
        var data = image.GetData();
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            int r = data[i], g = data[i + 1], b = data[i + 2];
            if (System.Math.Max(r, System.Math.Max(g, b)) - System.Math.Min(r, System.Math.Min(g, b)) > 24) continue;
            data[i] = (byte)(255 - r);
            data[i + 1] = (byte)(255 - g);
            data[i + 2] = (byte)(255 - b);
        }
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data);
    }

    /// <summary>Recolours light glyphs: dark ones have their grey parts inverted (for light backgrounds), tinted ones are multiplied by a colour.</summary>
    private static void ApplyTone(Image image, GlyphTone tone, Color tint)
    {
        if (tone == GlyphTone.Light) return;
        if (tone == GlyphTone.Dark)
        {
            InvertGreys(image);
            return;
        }
        var data = image.GetData();
        byte r = (byte)Mathf.RoundToInt(tint.R * 255), g = (byte)Mathf.RoundToInt(tint.G * 255), b = (byte)Mathf.RoundToInt(tint.B * 255);
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            data[i] = (byte)(data[i] * r / 255);
            data[i + 1] = (byte)(data[i + 1] * g / 255);
            data[i + 2] = (byte)(data[i + 2] * b / 255);
        }
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data);
    }

    private static Image Rasterize(string path, int height)
    {
        if (!FileAccess.FileExists(path)) return null;
        var svg = FileAccess.GetFileAsString(path);
        if (string.IsNullOrEmpty(svg)) return null;
        var match = SvgHeight.Match(svg);
        float native = match.Success && float.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 ? h : 64f;
        var image = new Image();
        if (image.LoadSvgFromString(svg, height / native) != Error.Ok || image.IsEmpty()) return null;
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    /// <summary>A texture's image (an imported glyph, a custom image) scaled to a height, keeping its aspect.</summary>
    private static Image Scaled(Texture2D texture, int height)
    {
        // A copy: the texture's own image is never changed.
        var image = texture?.GetImage()?.Duplicate() as Image;
        if (image == null || image.IsEmpty()) return null;
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        int width = Mathf.Max(1, Mathf.RoundToInt(image.GetWidth() * (float)height / image.GetHeight()));
        image.Resize(width, height, Image.Interpolation.Lanczos);
        return image;
    }

    // ------------------------------------------------------------------
    //  Sources
    // ------------------------------------------------------------------

    private const string Keyboard = "keyboard_mouse/";
    private const string Touch = "touch/";

    private static bool Collect(InputSource source, JoypadStyle style, List<string> names)
    {
        if (source == null) return false;
        switch (source.Kind)
        {
            case SourceKind.Key:
                return Add(names, KeyGlyph(source.Key));
            case SourceKind.KeyAxis1D:
                if (source.NegativeKey == Key.Left && source.PositiveKey == Key.Right) return Add(names, Keyboard + "keyboard_arrows_horizontal");
                if (source.NegativeKey == Key.Up && source.PositiveKey == Key.Down) return Add(names, Keyboard + "keyboard_arrows_vertical");
                return Add(names, KeyGlyph(source.NegativeKey)) && Add(names, KeyGlyph(source.PositiveKey));
            case SourceKind.KeyAxis2D:
                if (source.UpKey == Key.Up && source.NegativeKey == Key.Left && source.DownKey == Key.Down && source.PositiveKey == Key.Right)
                    return Add(names, Keyboard + "keyboard_arrows_all");
                return Add(names, KeyGlyph(source.UpKey)) && Add(names, KeyGlyph(source.NegativeKey))
                    && Add(names, KeyGlyph(source.DownKey)) && Add(names, KeyGlyph(source.PositiveKey));
            case SourceKind.MouseButton:
                return Add(names, MouseGlyph(source.MouseButton));
            case SourceKind.MouseMotion:
            case SourceKind.MouseScreenMotion:
                return Add(names, Keyboard + "mouse_move");
            case SourceKind.MousePosition:
                return Add(names, Keyboard + "mouse");
            case SourceKind.MouseWheel:
                return Add(names, Keyboard + "mouse_scroll");
            case SourceKind.JoyButton:
                return source.RawIndex <= (int)JoyButton.Touchpad && Add(names, Pad(style).Button(source.EffectiveJoyButton));
            case SourceKind.JoyAxis:
                return Add(names, Pad(style).Axis(source.EffectiveJoyAxis, source.AxisRange));
            case SourceKind.JoyStick:
                return Add(names, Pad(style).Stick(source.JoyStick == JoyStickSide.Right, null));
            case SourceKind.JoyTouchpad:
                return Add(names, Pad(style).TouchpadGlyph);
            case SourceKind.Touch:
                return Add(names, Touch + source.TouchChannel switch
                {
                    TouchChannel.Pressed => "touch_tap",
                    TouchChannel.Position or TouchChannel.Contact => "touch_finger_one",
                    TouchChannel.Count => "touch_finger_two",
                    TouchChannel.Pressure => "touch_tap_hold",
                    _ => "touch_swipe_move",
                });
            case SourceKind.DeviceControl:
                return Add(names, DeviceControlGlyph(source.DeviceType, source.ControlName, _xr));
            case SourceKind.Gesture:
                return Add(names, Touch + source.GestureChannel switch
                {
                    GestureChannel.Pinch => "touch_zoom_in",
                    GestureChannel.Rotate => "touch_rotate_right",
                    GestureChannel.TwoFingerDrag => "touch_swipe_two_move",
                    _ => "touch_swipe_move",
                });
            case SourceKind.Composite:
                if (source.Parts == null || source.Parts.Count == 0 || !InputSource.EnterParts()) return false;   // none, or a composite holding itself
                try { return CollectComposite(source, style, names); }
                finally { InputSource.LeaveParts(); }
            default:
                return false;
        }
    }

    // A composite's glyphs: a sample's once, from whichever parts have one; an axis or chord part by part.
    private static bool CollectComposite(InputSource source, JoypadStyle style, List<string> names)
    {
        if (source.CompositeMode is CompositeMode.Pose or CompositeMode.Pose2D or CompositeMode.Ray)
        {
            // One sample from one device: its glyph once, from whichever parts have one.
            int before = names.Count;
            foreach (var part in source.Parts)
            {
                var partNames = new List<string>();
                if (!Collect(part, style, partNames)) continue;
                foreach (var name in partNames)
                    if (!names.GetRange(before, names.Count - before).Contains(name)) names.Add(name);
            }
            return names.Count > before;
        }
        int first = names.Count;
        foreach (var part in source.Parts)
        {
            if (source.IsAxisComposite && (part == null || part.Kind == SourceKind.None)) continue;   // a part not set yet
            if (!Collect(part, style, names)) return false;
        }
        return names.Count > first;
    }

    private static bool Add(List<string> names, string glyph)
    {
        if (string.IsNullOrEmpty(glyph)) return false;
        names.Add(glyph);
        return true;
    }

    /// <summary>The key-cap glyph of a key (by its key code; physical keys show their US position).</summary>
    internal static string KeyGlyph(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return Keyboard + "keyboard_" + key.ToString().ToLowerInvariant();
        if (key >= Key.Key0 && key <= Key.Key9) return Keyboard + "keyboard_" + (key - Key.Key0);
        if (key >= Key.Kp0 && key <= Key.Kp9) return Keyboard + "keyboard_" + (key - Key.Kp0);
        if (key >= Key.F1 && key <= Key.F12) return Keyboard + "keyboard_f" + (key - Key.F1 + 1);
        bool mac = OS.GetName() == "macOS";
        string name = key switch
        {
            Key.Space => "space",
            Key.Enter => "enter",
            Key.KpEnter => "numpad_enter",
            Key.Escape => "escape",
            Key.Tab or Key.Backtab => "tab",
            Key.Backspace => "backspace",
            Key.Shift => "shift",
            Key.Ctrl => "ctrl",
            Key.Alt => mac ? "option" : "alt",
            Key.Meta => mac ? "command" : "win",
            Key.Capslock => "capslock",
            Key.Numlock => "numlock",
            Key.Scrolllock => "scroll_lock",
            Key.Insert => "insert",
            Key.Delete => "delete",
            Key.Home => "home",
            Key.End => "end",
            Key.Pageup => "page_up",
            Key.Pagedown => "page_down",
            Key.Up => "arrow_up",
            Key.Down => "arrow_down",
            Key.Left => "arrow_left",
            Key.Right => "arrow_right",
            Key.Print => "printscreen",
            Key.Pause => "pause",
            Key.Minus or Key.KpSubtract => "minus",
            Key.Equal => "equals",
            Key.Plus or Key.KpAdd => "plus",
            Key.Asterisk or Key.KpMultiply => "asterisk",
            Key.Slash or Key.KpDivide => "slash_forward",
            Key.Backslash => "slash_back",
            Key.Bracketleft => "bracket_open",
            Key.Bracketright => "bracket_close",
            Key.Less => "bracket_less",
            Key.Greater => "bracket_greater",
            Key.Semicolon => "semicolon",
            Key.Colon => "colon",
            Key.Apostrophe => "apostrophe",
            Key.Quotedbl => "quote",
            Key.Comma => "comma",
            Key.Period or Key.KpPeriod => "period",
            Key.Quoteleft or Key.Asciitilde => "tilde",
            Key.Asciicircum => "caret",
            Key.Exclam => "exclamation",
            Key.Question => "question",
            Key.Underscore => "underscore",
            _ => null,
        };
        return name == null ? null : Keyboard + "keyboard_" + name;
    }

    /// <summary>
    /// The glyph of a backend device's control, for the devices the plugin knows: XR hand tracking (<c>@xr:hand</c>,
    /// <c>hand/grab</c>, <c>hand/pinch</c>) shows hands; XR controller controls, by the names XR uses (<c>trigger</c>,
    /// <c>grip</c>, <c>primary</c>, <c>ax_button</c>…), show the Meta Quest set (right hand: XR does not say which);
    /// XR poses (<c>aim/position</c>…) the controller. Null for anything else.
    /// </summary>
    public static string DeviceControlGlyph(string deviceType, string control) => DeviceControlGlyph(deviceType, control, ControllerFamilies.None);

    /// <summary>
    /// As <see cref="DeviceControlGlyph(string, string)"/> for a mapping limited to <paramref name="controllers"/>: a Valve
    /// Index mapping's buttons, triggers, thumbstick and trackpad come from the Index glyphs; a Vive's or a Windows Mixed
    /// Reality controller's trackpad from the Index trackpad (they have no glyphs of their own); the rest, and any other
    /// mapping, from the Meta Quest glyphs.
    /// </summary>
    public static string DeviceControlGlyph(string deviceType, string control, ControllerFamilies controllers)
    {
        if (deviceType != "xr" || string.IsNullOrEmpty(control)) return null;
        var xr = controllers & ControllerBrands.XR;
        if (xr == ControllerFamilies.ValveIndex)
        {
            switch (control)
            {
                case "trigger" or "trigger_click" or "trigger_touch": return Index + "index_rt";
                case "primary" or "thumbstick": return Index + "index_stick_r";
                case "primary_click" or "primary_touch": return Index + "index_stick_r_press";
                case "secondary" or "trackpad" or "secondary_touch": return Index + "index_track";
                case "secondary_click": return Index + "index_track_press";
                case "ax_button" or "ax_touch": return Index + "index_button_a";
                case "by_button" or "by_touch": return Index + "index_button_b";
                case "menu_button" or "select_button": return Index + "index_button";
            }
        }
        else if (xr == ControllerFamilies.ViveController)
        {
            switch (control)
            {
                case "primary" or "primary_touch": return Index + "index_track";
                case "primary_click": return Index + "index_track_press";
            }
        }
        else if (xr == ControllerFamilies.MixedReality)
        {
            switch (control)
            {
                case "secondary" or "secondary_touch": return Index + "index_track";
                case "secondary_click": return Index + "index_track_press";
            }
        }
        switch (control)
        {
            case "hand": return Touch + "touch_hand_open";
            case "hand/grab": return Touch + "touch_hand_closed";
            case "hand/pinch": return Touch + "touch_zoom_out";
            case "trigger" or "trigger_click" or "trigger_value": return Quest + "quest_trigger_right";
            case "grip" or "grip_click" or "squeeze": return Quest + "quest_grip_right";
            case "primary" or "thumbstick": return Quest + "quest_stick_r";
            case "primary_click" or "thumbstick_click": return Quest + "quest_stick_r_press";
            case "ax_button" or "a_button" or "x_button": return Quest + "quest_button_a";
            case "by_button" or "b_button" or "y_button": return Quest + "quest_button_b";
            case "menu_button" or "menu": return Quest + "quest_button_menu";
        }
        if (control.StartsWith("hand/", StringComparison.Ordinal) || control.StartsWith("eyes/", StringComparison.Ordinal) || control == "body") return null;
        foreach (var part in PoseParts)
            if (control.EndsWith(part, StringComparison.Ordinal)) return Quest + "controller_quest_right";
        return null;
    }

    private const string Quest = "meta_quest/";
    private const string Index = "valve_index/";
    private static readonly string[] PoseParts = { "/position", "/orientation", "/rotation", "/linear_velocity", "/angular_velocity" };

    /// <summary>The glyph of a mouse button (wheel directions included).</summary>
    internal static string MouseGlyph(MouseButton button)
    {
        string name = button switch
        {
            MouseButton.Left => "mouse_left",
            MouseButton.Right => "mouse_right",
            MouseButton.Middle => "mouse_scroll",
            MouseButton.WheelUp => "mouse_scroll_up",
            MouseButton.WheelDown => "mouse_scroll_down",
            MouseButton.WheelLeft or MouseButton.WheelRight => "mouse_scroll",
            MouseButton.Xbutton1 => "mouse_side_back",
            MouseButton.Xbutton2 => "mouse_side_forward",
            _ => null,
        };
        return name == null ? null : Keyboard + name;
    }

    // ------------------------------------------------------------------
    //  Joypad families
    // ------------------------------------------------------------------

    /// <summary>The glyph names of one joypad family.</summary>
    private sealed class PadGlyphs
    {
        public string Family;
        public Dictionary<JoyButton, string> Buttons;
        public string TriggerLeft, TriggerRight;
        public string StickLeft, StickRight;   // prefixes: "<prefix>", "<prefix>_up", "<prefix>_horizontal"…
        public string Touchpad;

        public string Button(JoyButton button)
            => Buttons.TryGetValue(button, out var name) && name != null ? Family + name : null;

        public string Stick(bool right, string suffix)
            => Family + (right ? StickRight : StickLeft) + (suffix == null ? string.Empty : "_" + suffix);

        public string Axis(JoyAxis axis, JoyAxisRange range)
        {
            switch (axis)
            {
                case JoyAxis.TriggerLeft: return Family + TriggerLeft;
                case JoyAxis.TriggerRight: return Family + TriggerRight;
                case JoyAxis.LeftX or JoyAxis.RightX:
                    return Stick(axis == JoyAxis.RightX, range switch { JoyAxisRange.Positive => "right", JoyAxisRange.Negative => "left", _ => "horizontal" });
                case JoyAxis.LeftY or JoyAxis.RightY:
                    return Stick(axis == JoyAxis.RightY, range switch { JoyAxisRange.Positive => "down", JoyAxisRange.Negative => "up", _ => "vertical" });
                default: return null;
            }
        }

        public string TouchpadGlyph => Touchpad == null ? null : Family + Touchpad;
    }

    private static PadGlyphs Pad(JoypadStyle style) => style switch
    {
        JoypadStyle.PlayStation => PlayStation,
        JoypadStyle.Nintendo => Nintendo,
        JoypadStyle.SteamDeck => SteamDeck,
        _ => Xbox,
    };

    private static Dictionary<JoyButton, string> Common(string prefix, string dpad) => new()
    {
        [JoyButton.DpadUp] = dpad + "_up",
        [JoyButton.DpadDown] = dpad + "_down",
        [JoyButton.DpadLeft] = dpad + "_left",
        [JoyButton.DpadRight] = dpad + "_right",
        [JoyButton.LeftStick] = prefix + "_stick_l_press",
        [JoyButton.RightStick] = prefix + "_stick_r_press",
    };

    private static Dictionary<JoyButton, string> With(Dictionary<JoyButton, string> buttons, params (JoyButton Button, string Name)[] more)
    {
        foreach (var (button, name) in more) buttons[button] = name;
        return buttons;
    }

    private static readonly PadGlyphs Xbox = new()
    {
        Family = "xbox/",
        Buttons = With(Common("xbox", "xbox_dpad"),
            (JoyButton.A, "xbox_button_a"), (JoyButton.B, "xbox_button_b"), (JoyButton.X, "xbox_button_x"), (JoyButton.Y, "xbox_button_y"),
            (JoyButton.LeftShoulder, "xbox_lb"), (JoyButton.RightShoulder, "xbox_rb"),
            (JoyButton.Back, "xbox_button_view"), (JoyButton.Start, "xbox_button_menu"), (JoyButton.Guide, "xbox_guide"),
            (JoyButton.Misc1, "xbox_button_share"),
            // Paddle1-4 are upper right, upper left, lower right, lower left: the Elite's P1, P3, P2, P4.
            (JoyButton.Paddle1, "xbox_elite_paddle_top_right"), (JoyButton.Paddle2, "xbox_elite_paddle_top_left"),
            (JoyButton.Paddle3, "xbox_elite_paddle_bottom_right"), (JoyButton.Paddle4, "xbox_elite_paddle_bottom_left")),
        TriggerLeft = "xbox_lt", TriggerRight = "xbox_rt",
        StickLeft = "xbox_stick_l", StickRight = "xbox_stick_r",
    };

    private static readonly PadGlyphs PlayStation = new()
    {
        Family = "playstation/",
        Buttons = With(Common("playstation", "playstation_dpad"),
            (JoyButton.A, "playstation_button_cross"), (JoyButton.B, "playstation_button_circle"),
            (JoyButton.X, "playstation_button_square"), (JoyButton.Y, "playstation_button_triangle"),
            (JoyButton.LeftShoulder, "playstation_trigger_l1"), (JoyButton.RightShoulder, "playstation_trigger_r1"),
            (JoyButton.Back, "playstation5_button_create"), (JoyButton.Start, "playstation5_button_options"),
            (JoyButton.Misc1, "playstation5_button_mute"), (JoyButton.Touchpad, "playstation5_touchpad_press"),
            (JoyButton.Paddle1, "playstation5_elite_rb"), (JoyButton.Paddle2, "playstation5_elite_lb")),
        TriggerLeft = "playstation_trigger_l2", TriggerRight = "playstation_trigger_r2",
        StickLeft = "playstation_stick_l", StickRight = "playstation_stick_r",
        Touchpad = "playstation5_touchpad_touch",
    };

    // Buttons by position: Godot's A is the bottom button, which a Nintendo pad labels B.
    private static readonly PadGlyphs Nintendo = new()
    {
        Family = "nintendo_switch/",
        Buttons = With(Common("switch", "switch_dpad"),
            (JoyButton.A, "switch_button_b"), (JoyButton.B, "switch_button_a"), (JoyButton.X, "switch_button_y"), (JoyButton.Y, "switch_button_x"),
            (JoyButton.LeftShoulder, "switch_button_l"), (JoyButton.RightShoulder, "switch_button_r"),
            (JoyButton.Back, "switch_button_minus"), (JoyButton.Start, "switch_button_plus"), (JoyButton.Guide, "switch_button_home")),
        TriggerLeft = "switch_button_zl", TriggerRight = "switch_button_zr",
        StickLeft = "switch_stick_l", StickRight = "switch_stick_r",
    };

    private static readonly PadGlyphs SteamDeck = new()
    {
        Family = "steam_deck/",
        Buttons = With(Common("steamdeck", "steamdeck_dpad"),
            (JoyButton.A, "steamdeck_button_a"), (JoyButton.B, "steamdeck_button_b"), (JoyButton.X, "steamdeck_button_x"), (JoyButton.Y, "steamdeck_button_y"),
            (JoyButton.LeftShoulder, "steamdeck_button_l1"), (JoyButton.RightShoulder, "steamdeck_button_r1"),
            (JoyButton.Back, "steamdeck_button_view"), (JoyButton.Start, "steamdeck_button_options"), (JoyButton.Guide, "steamdeck_button_guide"),
            (JoyButton.Misc1, "steamdeck_button_quickaccess"),
            (JoyButton.Paddle1, "steamdeck_button_r4"), (JoyButton.Paddle2, "steamdeck_button_l4"),
            (JoyButton.Paddle3, "steamdeck_button_r5"), (JoyButton.Paddle4, "steamdeck_button_l5")),
        TriggerLeft = "steamdeck_button_l2", TriggerRight = "steamdeck_button_r2",
        StickLeft = "steamdeck_stick_l", StickRight = "steamdeck_stick_r",
        Touchpad = "steamdeck_trackpad",
    };
}
