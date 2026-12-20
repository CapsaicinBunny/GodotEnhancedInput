using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One case of a <see cref="BranchModifier"/> in <see cref="BranchCondition.OptionCases"/>: the modifiers run while its
/// Enum action has the option <see cref="Option"/>.
/// </summary>
[Tool]
public partial class BranchCase : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="BranchCase"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public BranchCase() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The option id this case is for (one of the Enum action's <see cref="InputEnumOption.Id"/>s).</summary>
    [Export] public string Option { get; set; } = string.Empty;

    /// <summary>The modifiers run while the action has that option.</summary>
    [Export] public Godot.Collections.Array<InputModifier> Modifiers { get; set; } = new();

    /// <summary>A case: <paramref name="modifiers"/> while the action has <paramref name="option"/>.</summary>
    [IgnoreMember]
    public static BranchCase Create(string option, params InputModifier[] modifiers)
    {
        var item = new BranchCase { Option = option ?? string.Empty };
        foreach (var modifier in modifiers) item.Modifiers.Add(modifier);
        return item;
    }
}
