using FluentAssertions;
using Godot;
using GodotEnhancedInput.Demo.Platformer;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>
/// Saves the input resources the GDScript samples use. A GDScript game makes these in the editor (GDScript cannot
/// call the C# factories), so they are saved by Godot from the same C# definitions the C# samples build at run time.
/// Run with GEI_WRITE_SAMPLES=1 after changing a definition.
/// </summary>
[Collection("Godot")]
public sealed class SampleResourceWriter(EngineFixture fixture)
{
    public const string PlatformerGd = "res://samples/platformer_gd/input";
    public const string ControlsMenuGd = "res://samples/controls_menu_gd/input";

    [Fact]
    public void WriteSampleResources_WhenRequested()
    {
        _ = fixture;
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_SAMPLES") != "1") return;
        var input = new PlatformerInput();
        SaveConfig(PlatformerGd, input.Config);
        SaveConfig(ControlsMenuGd, ControlsMenuInput());
    }

    /// <summary>The controls-menu sample's input: rebindable keyboard and pad slots, and an empty secondary slot.</summary>
    internal static EnhancedInputConfig ControlsMenuInput()
    {
        var jump = EnhancedInputAction.Create("jump");
        var fire = EnhancedInputAction.Create("fire");
        var crouch = EnhancedInputAction.Create("crouch");
        jump.DisplayName = "Jump";
        fire.DisplayName = "Fire";
        crouch.DisplayName = "Crouch";
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        gameplay.Add(jump, InputSource.ForKey(Key.Space), new PressedTrigger()).Rebindable("jump_key", "Jump", "Keyboard");
        gameplay.Add(jump, InputSource.Nothing(), new PressedTrigger()).Rebindable("jump_key_2", "Jump (second key)", "Keyboard");
        gameplay.Add(jump, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger()).Rebindable("jump_pad", "Jump", "Gamepad");
        gameplay.Add(fire, InputSource.ForKey(Key.F), new PressedTrigger()).Rebindable("fire_key", "Fire", "Keyboard");
        gameplay.Add(crouch, InputSource.ForKey(Key.C), new PressedTrigger()).Rebindable("crouch_key", "Crouch", "Keyboard");
        return new EnhancedInputConfig
        {
            Actions = new() { jump, fire, crouch },
            Contexts = new() { gameplay },
            StartupContexts = new() { gameplay },
        };
    }

    private static void SaveConfig(string folder, EnhancedInputConfig config)
    {
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder + "/actions"));
        foreach (var action in config.Actions) Save(action, $"{folder}/actions/{action.Id}.tres");
        foreach (var context in config.Contexts) Save(context, $"{folder}/{context.Id}.tres");
        Save(config, $"{folder}/config.tres");
    }

    private static void Save(Resource resource, string path)
    {
        ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
        resource.TakeOverPath(path);
    }
}
