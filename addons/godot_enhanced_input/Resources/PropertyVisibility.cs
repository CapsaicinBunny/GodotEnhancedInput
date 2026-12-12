using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Inspector visibility that <c>_ValidateProperty</c> overrides share: a property that does not apply in the current
/// setup is hidden from the editor (it is still saved).
/// </summary>
internal static class PropertyVisibility
{
    /// <summary>Hides <paramref name="property"/> from the editor when <paramref name="hidden"/>.</summary>
    public static void HideIf(Godot.Collections.Dictionary property, bool hidden)
    {
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }

    /// <summary>Hides <paramref name="property"/> from the editor unless <paramref name="shown"/>.</summary>
    public static void ShowIf(Godot.Collections.Dictionary property, bool shown) => HideIf(property, !shown);

    /// <summary>Hides <paramref name="property"/> from the editor when it is the one named <paramref name="name"/> and <paramref name="hidden"/>.</summary>
    public static void HideIf(Godot.Collections.Dictionary property, string name, bool hidden)
    {
        if (hidden && property["name"].AsString() == name) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
