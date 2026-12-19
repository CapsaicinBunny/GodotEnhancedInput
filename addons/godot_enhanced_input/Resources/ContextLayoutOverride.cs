using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// What an <see cref="InputBindingLayout"/> changes in one context: overrides of its bindings, and bindings
/// that exist only in the layout. The context is referred to by id (<see cref="EnhancedInputMappingContext.Id"/>,
/// its name or a former id), so renaming or moving its file breaks nothing.
/// </summary>
[Tool]
[GlobalClass]
public partial class ContextLayoutOverride : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="ContextLayoutOverride"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public ContextLayoutOverride() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The context (its id, name or a former id).</summary>
    [Export] public string ContextId { get; set; } = string.Empty;

    /// <summary>Overrides of the context's bindings, one per binding.</summary>
    [Export] public Array<BindingLayoutOverride> Bindings { get; set; } = new();

    /// <summary>Bindings that exist only in this layout (and the layouts that inherit from it).</summary>
    [Export] public Array<ActionBinding> Added { get; set; } = new();

    /// <summary>Whether it is about a context.</summary>
    [IgnoreMember]
    internal bool IsFor(EnhancedInputMappingContext context) => context != null && context.Matches(ContextId);

    /// <summary>The override of a binding (by <see cref="ActionBinding.Id"/>), or null.</summary>
    [IgnoreMember]
    public BindingLayoutOverride Find(string bindingId)
    {
        if (string.IsNullOrEmpty(bindingId)) return null;
        foreach (var o in Bindings)
            if (o != null && o.BindingId == bindingId) return o;
        return null;
    }

    /// <summary>Whether it changes nothing (and can be removed).</summary>
    internal bool IsEmpty
    {
        get
        {
            if (Added.Count > 0) return false;
            foreach (var o in Bindings)
                if (o != null && !o.IsEmpty) return false;
            return true;
        }
    }

    /// <inheritdoc/>
    public override string ToString() => $"{ContextId}: {Bindings.Count} override(s), {Added.Count} added";
}
