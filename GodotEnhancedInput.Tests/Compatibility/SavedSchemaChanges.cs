namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Every deliberate change to what a released version saved: the one list kept by hand, and the tests make it
/// complete. A type, property or stored enum number that a released version saved and the current code no longer has
/// fails <see cref="ReleasedCompatibilityTests"/> until it is listed here, and listing it is not enough on its own:
/// a renamed type must still load from its old script path and uid, a renamed property must still be read under its
/// old name (the type's <c>_Set</c>), and the values must come through. Only <see cref="DroppedProperties"/> lets a
/// value go, with the reason it may. Empty until 1.0.0-rc.1: files saved by pre-releases are not kept compatible.
/// </summary>
internal static class SavedSchemaChanges
{
    /// <summary>A class renamed since a release: files saved with the old script still load as the new class.</summary>
    internal static readonly Dictionary<string, string> RenamedTypes = new()
    {
    };

    /// <summary>A property renamed since a release (type is the current class name): the old name is still read.</summary>
    internal static readonly Dictionary<(string Type, string Old), string> RenamedProperties = new()
    {
    };

    /// <summary>A property a release saved that is no longer read, and why losing its value is fine.</summary>
    internal static readonly Dictionary<(string Type, string Old), string> DroppedProperties = new()
    {
    };

    /// <summary>
    /// An enum member renamed since a release, as (old name, new name). Godot saves an exported enum by number, so a
    /// resource file keeps its meaning; listing it says the number still means the same thing under its new name.
    /// JSON files store members by name: a member a JSON format writes also needs its old name read (the fixtures'
    /// JSON files hold every source kind, so <see cref="SavedJsonFormatTests"/> fails until it is).
    /// </summary>
    internal static readonly HashSet<(string Old, string New)> RenamedEnumMembers = new()
    {
    };

    /// <summary>
    /// A stored property (current type, property) whose default changed since a release, and why it is fine that every
    /// file saved with the old default now reads the new one (Godot does not write a property that has its default).
    /// </summary>
    internal static readonly Dictionary<(string Type, string Property), string> ChangedDefaults = new()
    {
    };

    /// <summary>
    /// A JSON key (format name, key) whose values a migration changes or drops on purpose (a unit that changed, a setting
    /// that went away), and why: <see cref="SavedJsonFormatTests"/> otherwise fails when a value an older file held is
    /// not written back after reading it.
    /// </summary>
    internal static readonly Dictionary<(string Format, string Key), string> MigratedJsonKeys = new()
    {
    };

    internal static string CurrentType(string released) => RenamedTypes.TryGetValue(released, out var now) ? now : released;

    internal static string CurrentProperty(string type, string released)
        => RenamedProperties.TryGetValue((type, released), out var now) ? now : released;
}
