using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Where each on-screen control sits, as fractions of the screen (0…1), plus a size scale and an
/// opacity for all of them — so users can move, resize and fade controls, and the result can be
/// saved per user. Applied by <see cref="TouchLayoutRoot"/> to its child controls by node name.
/// </summary>
[Tool]
public partial class TouchLayout : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="TouchLayout"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public TouchLayout() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>Control node name → rect in screen fractions.</summary>
    [Export] public Dictionary<string, Rect2> Rects { get; set; } = new();

    /// <summary>Size multiplier for every control (accessibility: bigger buttons).</summary>
    [Export(PropertyHint.Range, "0.5,3,0.05")] public float Scale { get; set; } = 1f;

    /// <summary>Opacity of every control.</summary>
    [Export(PropertyHint.Range, "0.1,1,0.05")] public float Opacity { get; set; } = 1f;

    /// <summary>The layout as JSON text.</summary>
    [IgnoreMember]
    public string ToJson()
    {
        var rects = new JsonObject();
        foreach (var pair in Rects)
            rects[pair.Key] = new JsonArray(pair.Value.Position.X, pair.Value.Position.Y, pair.Value.Size.X, pair.Value.Size.Y);
        return new JsonObject { ["format"] = FormatVersion, ["scale"] = Scale, ["opacity"] = Opacity, ["rects"] = rects }
            .ToJsonString(JsonIO.Indented);
    }

    /// <summary>
    /// Reads a layout from JSON text, or returns null when it is not JSON, an object in it repeats a key, or it has no
    /// format number or one other than <see cref="FormatVersion"/> (a layout saved by another version). A rect that is not four numbers is skipped;
    /// a scale or opacity that is not a number is ignored, and one out of its range is clamped to it.
    /// </summary>
    [IgnoreMember]
    public static TouchLayout FromJson(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            // The envelope (JSON object, no repeated key, a format number this version reads) is checked as every saved
            // format's is: a layout of another format, or without one, is no layout.
            if (SavedJsonFormats.TouchLayout.Open(text, out var root, out _, out _) != SavedJsonStatus.Ok) return null;
            var layout = new TouchLayout();
            if (TryFinite(root["scale"], out var scale)) layout.Scale = Mathf.Clamp(scale, 0.5f, 3f);
            if (TryFinite(root["opacity"], out var opacity)) layout.Opacity = Mathf.Clamp(opacity, 0.1f, 1f);
            if (root["rects"] is JsonObject rects)
                foreach (var pair in rects)
                    if (pair.Value is JsonArray a && a.Count == 4
                        && TryFinite(a[0], out var x) && TryFinite(a[1], out var y) && TryFinite(a[2], out var w) && TryFinite(a[3], out var h))
                        layout.Rects[pair.Key] = new Rect2(x, y, w, h);
            return layout;
        }
        catch (JsonException) { return null; }
        // An object read from text is built when first read: one that repeats a key throws then, not when parsed.
        catch (System.ArgumentException) { return null; }
    }

    private static bool TryFinite(JsonNode node, out float value)
    {
        value = 0f;
        return node is JsonValue v && v.TryGetValue(out value) && float.IsFinite(value);
    }

    /// <summary>The format number of the JSON <see cref="ToJson"/> writes, and the only one <see cref="FromJson"/> reads.</summary>
    internal const int FormatVersion = 1;

    /// <summary>Saves the layout as JSON (e.g. under user://).</summary>
    [IgnoreMember]
    public Error SaveJson(string path)
    {
        // A file there that this version cannot read (a newer format, a damaged file) is kept first (SavedFileBackups).
        return SavedFileBackups.Save(SavedJsonFormats.TouchLayout, path, ToJson());
    }

    /// <summary>Loads a layout saved with <see cref="SaveJson"/>, or returns null.</summary>
    [IgnoreMember]
    public static TouchLayout LoadJson(string path)
    {
        var read = TextFiles.Read(path, SavedJsonFormats.TouchLayout.MaxBytes, out var text);
        if (read == Error.ParameterRangeError) GD.PushWarning($"[GodotEnhancedInput] {path}: larger than the {SavedJsonFormats.TouchLayout.MaxSize} a touch layout may be; not loaded.");
        return text == null ? null : FromJson(text);
    }
}
