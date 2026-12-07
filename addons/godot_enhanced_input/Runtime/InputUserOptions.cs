using Godot;

namespace GodotEnhancedInput;

/// <summary>What is fixed when an <see cref="InputUser"/> is created (<see cref="EnhancedInput.CreateUser"/>).</summary>
[GlobalClass]
public sealed partial class InputUserOptions : RefCounted
{
    /// <summary>A label for diagnostics and pickers (empty: one is made from the id).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The profile the user's rebinds are saved under (empty: one is made from the id, which is not lasting; a game that saves rebinds passes its own).</summary>
    public string ProfileId { get; set; } = string.Empty;

    /// <summary>The configuration the user loads (null: the host's as it is at creation; the user does not follow a later change).</summary>
    public EnhancedInputConfig Configuration { get; set; }

    /// <summary>Whether the configuration's startup contexts are pushed when the user is created.</summary>
    public bool ActivateStartupContexts { get; set; } = true;
}
