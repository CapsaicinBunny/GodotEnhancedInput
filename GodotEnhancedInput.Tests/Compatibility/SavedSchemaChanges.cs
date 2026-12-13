namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Every deliberate change to what a released version saved: the one list kept by hand, and the tests make it
/// complete. A type, property or stored enum number that a released version saved and the current code no longer has
/// fails <see cref="ReleasedCompatibilityTests"/> until it is listed here, and listing it is not enough on its own:
/// a renamed type must still load from its old script path and uid, a renamed property must still be read under its
/// old name (the type's <c>_Set</c>), and the values must come through. Only <see cref="DroppedProperties"/> lets a
/// value go, with the reason it may.
/// </summary>
internal static class SavedSchemaChanges
{
    /// <summary>A class renamed since a release: files saved with the old script still load as the new class.</summary>
    internal static readonly Dictionary<string, string> RenamedTypes = new()
    {
        ["ActionEvent"] = "ActionEventEffect",     // 1.0.0-alpha.6; stand-in script at Sequences/ActionEvent.cs
        ["InputMode"] = "InputControlScheme",      // 1.0.0-alpha.6; stand-in script at Resources/InputMode.cs
    };

    /// <summary>A property renamed since a release (type is the current class name): the old name is still read.</summary>
    internal static readonly Dictionary<(string Type, string Old), string> RenamedProperties = new()
    {
        [("BranchModifier", "InputMode")] = "ControlScheme",                  // 1.0.0-alpha.6
        [("DirectionTrigger", "Once")] = "OneShot",                           // 1.0.0-alpha.6
        [("EnhancedInputConfig", "DefaultMode")] = "DefaultControlScheme",    // 1.0.0-alpha.6
        [("EnhancedInputConfig", "Modes")] = "ControlSchemes",                // 1.0.0-alpha.6
    };

    /// <summary>A property a release saved that is no longer read, and why losing its value is fine.</summary>
    internal static readonly Dictionary<(string Type, string Old), string> DroppedProperties = new()
    {
        // 1.0.0-alpha.5 also wrote its read-only alias of Name (for an effect of another kind than Event); Name holds the value.
        [("ActionEventEffect", "EventName")] = "a read-only copy of Name",
    };

    /// <summary>
    /// An enum member renamed since a release, as (old name, new name). Godot saves an exported enum by number, so the
    /// file keeps its meaning; listing it says the number still means the same thing under its new name.
    /// </summary>
    internal static readonly HashSet<(string Old, string New)> RenamedEnumMembers = new()
    {
        // ControllerFamilies (was ControllerTypes), 1.0.0-alpha.6
        ("DualShock3", "PlayStation3"), ("DualShock4", "PlayStation4"), ("DualSense", "PlayStation5"),
        ("DualSenseEdge", "PlayStation5Edge"), ("SteamInput", "SteamVirtual"), ("OtherPads", "Generic"),
        // BranchCondition, 1.0.0-alpha.6
        ("InputMode", "ControlScheme"),
    };

    internal static string CurrentType(string released) => RenamedTypes.TryGetValue(released, out var now) ? now : released;

    internal static string CurrentProperty(string type, string released)
        => RenamedProperties.TryGetValue((type, released), out var now) ? now : released;
}
