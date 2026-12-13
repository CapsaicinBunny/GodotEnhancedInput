using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Names that 1.0.0-alpha.6 changed still load: a configuration's "Modes" and "DefaultMode", a branch modifier's
/// "InputMode", and a recording whose cut was written as "ModeChanged".
/// </summary>
[Collection("Godot")]
public sealed class RenamedSettingsTests(EngineFixture fixture)
{
    [Fact]
    public void AConfiguration_SavedWithModes_LoadsIntoControlSchemes()
    {
        var pad = new InputControlScheme { Name = "pad" };
        var config = new EnhancedInputConfig();
        config.Set("Modes", new Godot.Collections.Array { pad });
        config.Set("DefaultMode", pad);
        Assert.Same(pad, Assert.Single(config.ControlSchemes));
        Assert.Same(pad, config.DefaultControlScheme);
    }

    [Fact]
    public void ABranchModifier_SavedWithInputMode_LoadsIntoControlScheme()
    {
        var branch = new BranchModifier();
        branch.Set("InputMode", "pad");
        Assert.Equal("pad", branch.ControlScheme);
    }

    [Fact]
    public void ARecording_WithTheOldReasonName_ReadsAsControlSchemeChanged()
    {
        string json = $$"""{"format":{{InputRecording.FormatVersion}},"ticks":[{"dt":0.016,"in":[{"t":"clear","why":"ModeChanged"}]}]}""";
        var recording = InputRecording.FromJson(json);
        Assert.NotNull(recording);
        Assert.Equal(InputEndReason.ControlSchemeChanged, Assert.Single(recording.Ticks[0].Inputs).Reason);
    }
}
