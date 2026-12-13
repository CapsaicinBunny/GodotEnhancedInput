using Godot;
using GodotEnhancedInput.Tests.Compatibility;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs in loading 1.0.0-alpha.5 files (opt-in: they fail on the current code). Run with
/// <c>-- --explicit only --filter-class "*CompatibilitySuspectedBugTests"</c>.
/// </summary>
[Collection("Godot")]
public sealed class CompatibilitySuspectedBugTests
{
    private static Resource Load(string name)
        => ResourceLoader.Load($"{Alpha5FixtureTests.Folder}/{name}", null, ResourceLoader.CacheMode.IgnoreDeep);

    // Expected: an alpha-5 configuration loads (CHANGELOG 1.0.0-alpha.6: "Resources, scenes and recordings saved with
    // the old names still load"). Actual: when the file names the scheme script by path only (no uid: what
    // ResourceSaver writes outside the editor, and what this repository's own alpha-5 sample config.tres files were),
    // Godot cannot open res://addons/godot_enhanced_input/Resources/InputMode.cs, which alpha 6 renamed, and the whole
    // configuration fails to load (null). Every alpha-5 configuration names that script, even one with no schemes,
    // because its typed Modes array is always saved. The EnhancedInputConfig._Set mapping never runs. Files the editor
    // saved carry the script's uid, which InputControlScheme.cs.uid kept, and load (Alpha5FixtureTests). Production:
    // addons/godot_enhanced_input/Resources/InputControlScheme.cs (renamed from Resources/InputMode.cs, nothing left at
    // the old path); PR 90 rewrote samples/*/input/config.tres by hand for this reason.
    // Each alpha-5 file without uids: a configuration with schemes, one without any (the GDScript samples' shape in
    // alpha 5), a scheme resource of its own (an InputMode .tres), and a scene whose user node embeds a configuration.
    // Expected: each loads as its type; actual: null for every one.
    [Theory(Explicit = true)]
    [InlineData("config_embedded.tres", typeof(EnhancedInputConfig))]
    [InlineData("config_no_modes.tres", typeof(EnhancedInputConfig))]
    [InlineData("split/schemes/gamepad.tres", typeof(InputControlScheme))]
    [InlineData("scene.tscn", typeof(PackedScene))]
    public void AnAlpha5File_SavedWithoutUids_StillLoads(string name, System.Type type)
    {
        var loaded = Load(name);
        Assert.NotNull(loaded);
        Assert.IsType(type, loaded);
        if (loaded is EnhancedInputConfig { Id: not "cfg_empty" } config)
        {
            Assert.Equal(2, config.ControlSchemes.Count);
            Assert.Same(config.ControlSchemes[1], config.DefaultControlScheme);
        }
    }
}
