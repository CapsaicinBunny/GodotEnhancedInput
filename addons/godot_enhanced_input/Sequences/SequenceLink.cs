using Godot;

namespace GodotEnhancedInput;

/// <summary>A link in an <see cref="InputSequence"/>: after node <see cref="From"/> comes node <see cref="To"/>.</summary>
[Tool]
public partial class SequenceLink : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="SequenceLink"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public SequenceLink() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The id of the node the link leaves.</summary>
    [Export] public int From { get; set; }

    /// <summary>The id of the node it leads to.</summary>
    [Export] public int To { get; set; }

    /// <summary>A link between two nodes.</summary>
    [IgnoreMember]
    public static SequenceLink Create(int from, int to) => new() { From = from, To = to };
}
