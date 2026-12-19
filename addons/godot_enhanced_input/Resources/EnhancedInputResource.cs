using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The common base of the plugin's three assets — <see cref="EnhancedInputAction"/>,
/// <see cref="EnhancedInputMappingContext"/> and <see cref="EnhancedInputConfig"/> — so that Godot's
/// <i>Create New Resource</i> dialog shows them together under one entry. It cannot be created itself.
/// </summary>
/// <remarks>
/// It shares the identity logic (<see cref="FallbackName"/>, <see cref="MatchesIdentity"/>), not the identity properties:
/// each asset declares its own exported <c>Name</c> and <c>Id</c>, because Godot lists a base script's exported
/// properties after the derived script's, under a header of their own — moved here, they would leave the top of the
/// Inspector and change the order saved files are written in.
/// </remarks>
[Tool]
[GlobalClass]
[Icon("res://addons/godot_enhanced_input/Icons/EnhancedInputResource.svg")]
public abstract partial class EnhancedInputResource : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="EnhancedInputResource"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    protected EnhancedInputResource() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>
    /// What an action's or a context's name reads when none is set: the resource name, else the file name without
    /// extension, else empty. (A config's name does not fall back.)
    /// </summary>
    [IgnoreMember]
    protected string FallbackName()
    {
        if (!string.IsNullOrEmpty(ResourceName)) return ResourceName;
        if (!string.IsNullOrEmpty(ResourcePath)) return ResourcePath.GetFile().GetBaseName();
        return string.Empty;
    }

    /// <summary>Whether a text is a resource's <paramref name="id"/>, its <paramref name="name"/> or one of <paramref name="formerIds"/>.</summary>
    [IgnoreMember]
    protected static bool MatchesIdentity(string idOrName, string id, string name, string[] formerIds)
    {
        if (string.IsNullOrEmpty(idOrName)) return false;
        if (idOrName == id || idOrName == name) return true;
        if (formerIds != null)
            foreach (var former in formerIds)
                if (former == idOrName) return true;
        return false;
    }
}
