using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Where each on-screen control sits, as fractions of the screen (0…1), plus a size scale and an
/// opacity for all of them — so players can move, resize and fade controls, and the result can be
/// saved per player. Applied by <see cref="TouchLayoutRoot"/> to its child controls by node name.
/// </summary>
[Tool]
public partial class TouchLayout : Resource
{
    /// <summary>Control node name → rect in screen fractions.</summary>
    [Export] public Dictionary<string, Rect2> Rects { get; set; } = new();

    /// <summary>Size multiplier for every control (accessibility: bigger buttons).</summary>
    [Export(PropertyHint.Range, "0.5,3,0.05")] public float Scale { get; set; } = 1f;

    /// <summary>Opacity of every control.</summary>
    [Export(PropertyHint.Range, "0.1,1,0.05")] public float Opacity { get; set; } = 1f;

    /// <summary>The layout as JSON text.</summary>
    public string ToJson()
    {
        var rects = new JsonObject();
        foreach (var pair in Rects)
            rects[pair.Key] = new JsonArray(pair.Value.Position.X, pair.Value.Position.Y, pair.Value.Size.X, pair.Value.Size.Y);
        return new JsonObject { ["format"] = 1, ["scale"] = Scale, ["opacity"] = Opacity, ["rects"] = rects }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Reads a layout from JSON text, or returns null when it is not JSON. A rect that is not four numbers is skipped;
    /// a scale or opacity that is not a number is ignored, and one out of its range is clamped to it.
    /// </summary>
    public static TouchLayout FromJson(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root) return null;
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
    }

    private static bool TryFinite(JsonNode node, out float value)
    {
        value = 0f;
        return node is JsonValue v && v.TryGetValue(out value) && float.IsFinite(value);
    }

    /// <summary>Saves the layout as JSON (e.g. under user://).</summary>
    public Error SaveJson(string path)
    {
        var folder = path.GetBaseDir();
        if (!string.IsNullOrEmpty(folder)) DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder));
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null) return FileAccess.GetOpenError();
        file.StoreString(ToJson());
        return Error.Ok;
    }

    /// <summary>Loads a layout saved with <see cref="SaveJson"/>, or returns null.</summary>
    public static TouchLayout LoadJson(string path)
    {
        if (!FileAccess.FileExists(path)) return null;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        return file == null ? null : FromJson(file.GetAsText());
    }
}
