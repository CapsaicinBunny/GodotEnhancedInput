using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Maps prompt icon keys (see <see cref="InputPrompts.GetIconKey"/>) to textures. A key may be given
/// per style as <c>xbox/joy_a</c>, <c>playstation/joy_a</c>, <c>nintendo/joy_a</c>, <c>generic/joy_a</c>;
/// the style-specific entry is tried first, then the plain key. Fill a set with the glyphs that ship
/// with the plugin (see <see cref="InputGlyphs"/>) or with your own artwork.
/// </summary>
[Tool]
public partial class PromptIconSet : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="PromptIconSet"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public PromptIconSet() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>Icon key → texture.</summary>
    [Export] public Godot.Collections.Dictionary<string, Texture2D> Icons { get; set; } = new();

    /// <summary>Another set to ask when this one has no icon (e.g. a shared keyboard set).</summary>
    [Export] public PromptIconSet Fallback { get; set; }

    /// <summary>The icon for a key in a style, or null. A <see cref="Fallback"/> chain that loops back is followed once.</summary>
    [IgnoreMember]
    public Texture2D GetIcon(string iconKey, JoypadStyle style = JoypadStyle.Generic)
    {
        if (string.IsNullOrEmpty(iconKey)) return null;
        var styled = $"{style.ToString().ToLowerInvariant()}/{iconKey}";
        HashSet<PromptIconSet> visited = null;   // made only when there is a fallback to follow
        for (var set = this; set != null; set = set.Fallback)
        {
            bool first = visited == null && ReferenceEquals(set, this);
            if (first) visited = set.Fallback == null ? null : new() { this };
            else if (!(visited ??= new() { this }).Add(set)) return null;   // a Fallback cycle: every set was asked once
            if (set.Icons == null) continue;
            if (set.Icons.TryGetValue(styled, out var texture) && texture != null) return texture;
            if (set.Icons.TryGetValue(iconKey, out texture) && texture != null) return texture;
        }
        return null;
    }

    /// <summary>
    /// The icon for a prompt, or null. A binding's own glyph for the prompt's family
    /// (<see cref="ActionBinding.PromptGlyphFor"/>: its family override, else <see cref="ActionBinding.PromptGlyph"/>)
    /// wins while the binding is not rebound (a rebound source gets the icon of what it was rebound to). The family is the
    /// one of the controllers the user's layout limits the binding to (<see cref="ActionPrompt.Controllers"/>).
    /// </summary>
    [IgnoreMember]
    public Texture2D GetIcon(ActionPrompt prompt)
    {
        if (prompt.LayoutSetsGlyph) return prompt.LayoutGlyph ?? GetIcon(prompt.IconKey, prompt.Style);
        var binding = prompt.Binding;
        if (binding != null && ReferenceEquals(prompt.Source, binding.Source) && binding.PromptGlyphFor(InputGlyphs.FamilyOf(binding.Source, prompt.Style, prompt.Controllers)) is { } own)
            return own;
        return GetIcon(prompt.IconKey, prompt.Style);
    }

    /// <summary>
    /// BBCode for a <see cref="RichTextLabel"/>: the icon as an image (at <paramref name="height"/> pixels when
    /// given), or the prompt's text in bold when there is no icon or it has no file path.
    /// </summary>
    public string ToBBCode(ActionPrompt prompt, int height = 0)
    {
        var icon = GetIcon(prompt);
        if (icon != null && !string.IsNullOrEmpty(icon.ResourcePath))
            return height > 0 ? $"[img height={height}]{icon.ResourcePath}[/img]" : $"[img]{icon.ResourcePath}[/img]";
        return $"[b]{Escape(prompt.Text)}[/b]";
    }

    /// <summary>BBCode for several prompts joined with <paramref name="separator"/>.</summary>
    public string ToBBCode(IEnumerable<ActionPrompt> prompts, string separator = " / ", int height = 0)
    {
        var parts = new List<string>();
        foreach (var prompt in prompts) parts.Add(ToBBCode(prompt, height));
        return string.Join(separator, parts);
    }

    /// <summary>Plain text in BBCode: square brackets are escaped.</summary>
    [IgnoreMember]
    internal static string Escape(string text) => (text ?? string.Empty).Replace("[", "[lb]");
}
