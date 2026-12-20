using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One option of an <see cref="ActionValueKind.Enum"/> action ("Reverse", "Neutral", "First"…). Bindings and
/// saved data refer to it by its <see cref="Id"/>, which never changes when options are reordered, nor when one is
/// renamed once its <see cref="Id"/> is set (an empty id follows the display name).
/// </summary>
[Tool]
[GlobalClass]
public partial class InputEnumOption : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="InputEnumOption"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public InputEnumOption() => ScriptRetention.EnsureOwnScript(this);

    private string _id = string.Empty;

    /// <summary>Stable identifier ("reverse", "first"). Empty: the display name in snake case.</summary>
    [Export]
    public string Id
    {
        get => string.IsNullOrEmpty(_id) ? DisplayName.ToSnakeCase() : _id;
        set => _id = value ?? string.Empty;
    }

    /// <summary>Text for menus and prompts.</summary>
    [Export] public string DisplayName { get; set; } = string.Empty;

    /// <summary>Creates an option in code.</summary>
    [IgnoreMember]
    public static InputEnumOption Create(string id, string displayName = null)
        => new() { Id = id, DisplayName = string.IsNullOrEmpty(displayName) ? id : displayName };

    /// <summary>The display name, or the id when there is none.</summary>
    [IgnoreMember]
    public string GetDisplayName() => string.IsNullOrEmpty(DisplayName) ? Id : DisplayName;

    /// <inheritdoc/>
    public override string ToString() => Id;
}
