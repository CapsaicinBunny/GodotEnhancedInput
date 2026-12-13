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
    // saved carry the script's uid, which InputControlScheme.cs.uid kept, and load (Alpha5FixtureTests).
    [Fact(Explicit = true)]
    public void AConfiguration_SavedWithoutUids_StillLoads()
    {
        var config = Load("config_embedded.tres") as EnhancedInputConfig;
        Assert.NotNull(config);
        Assert.Equal(2, config.ControlSchemes.Count);
        Assert.Same(config.ControlSchemes[1], config.DefaultControlScheme);
    }

    // As above, for a configuration without any scheme (the GDScript samples' shape in alpha 5).
    [Fact(Explicit = true)]
    public void AConfigurationWithoutSchemes_SavedWithoutUids_StillLoads()
        => Assert.IsType<EnhancedInputConfig>(Load("config_no_modes.tres"));

    // As above, for a scheme resource of its own (an InputMode .tres): expected an InputControlScheme, actual null.
    [Fact(Explicit = true)]
    public void ASchemeFile_SavedWithoutUids_StillLoads()
        => Assert.IsType<InputControlScheme>(Load("split/schemes/gamepad.tres"));

    // As above, for a scene whose user node embeds a configuration: expected the scene, actual null.
    [Fact(Explicit = true)]
    public void AScene_SavedWithoutUids_StillLoads()
        => Assert.IsType<PackedScene>(Load("scene.tscn"));
}
