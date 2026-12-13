using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Names that 1.0.0-alpha.6 changed still load: a configuration's "Modes" and "DefaultMode", a branch modifier's
/// "InputMode", and a recording whose cut was written as "ModeChanged".
/// </summary>
[Collection("Godot")]
public sealed class RenamedSettingsTests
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

    [Theory]
    [InlineData(true, "InputMode.cs")]
    [InlineData(false, "InputControlScheme.cs")]
    [InlineData(false, "InputMode.cs")]
    public void AConfigurationFile_SavedWithModes_LoadsAndResavesUnderTheNewNames(bool withUid, string schemeScript)
    {
        // As a 1.0.0-alpha.5 build wrote it: the scheme script under its old file name (InputMode.cs), with its uid
        // (the editor) or without one (a file written at run time with no uid cache, or by hand).
        string uid = withUid ? " uid=\"uid://bsp413l17pos0\"" : string.Empty;
        string text = $$"""
            [gd_resource type="Resource" script_class="EnhancedInputConfig" load_steps=5 format=3]

            [ext_resource type="Script"{{uid}} path="res://addons/godot_enhanced_input/Resources/{{schemeScript}}" id="1"]
            [ext_resource type="Script" path="res://addons/godot_enhanced_input/Resources/EnhancedInputConfig.cs" id="2"]

            [sub_resource type="Resource" id="pad"]
            script = ExtResource("1")
            Name = "pad"
            Groups = PackedStringArray("gamepad")
            SwitchOn = 2
            SettingDefaults = Dictionary[String, float]({"look": 2.5})

            [sub_resource type="Resource" id="keys"]
            script = ExtResource("1")
            Name = "keys"

            [resource]
            script = ExtResource("2")
            Name = "old"
            Modes = Array[ExtResource("1")]([SubResource("keys"), SubResource("pad")])
            DefaultMode = SubResource("pad")
            """;
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei-renamed-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "old_config.tres");
            System.IO.File.WriteAllText(path, text);
            var config = ResourceLoader.Load<EnhancedInputConfig>(path, null, ResourceLoader.CacheMode.Ignore);
            Assert.NotNull(config);
            Assert.Equal(new[] { "keys", "pad" }, config.ControlSchemes.Select(s => s.Name).ToArray());
            Assert.Same(config.ControlSchemes[1], config.DefaultControlScheme);
            Assert.All(config.ControlSchemes, s => Assert.Equal(typeof(InputControlScheme), s.GetType()));
            Assert.Equal(new[] { "gamepad" }, config.DefaultControlScheme.Groups);
            Assert.Equal((DeviceKinds)2, config.DefaultControlScheme.SwitchOn);
            Assert.Equal(2.5, config.DefaultControlScheme.SettingDefaults["look"]);

            var resaved = System.IO.Path.Combine(dir, "resaved.tres");
            Assert.Equal(Error.Ok, ResourceSaver.Save(config, resaved));
            var written = System.IO.File.ReadAllText(resaved);
            Assert.Contains("ControlSchemes = ", written);
            Assert.Contains("DefaultControlScheme = ", written);
            Assert.DoesNotContain("Modes = ", written);
            Assert.DoesNotContain("DefaultMode = ", written);
            Assert.DoesNotContain("InputMode.cs", written);
            var again = ResourceLoader.Load<EnhancedInputConfig>(resaved, null, ResourceLoader.CacheMode.Ignore);
            Assert.Equal(new[] { "keys", "pad" }, again.ControlSchemes.Select(s => s.Name).ToArray());
            Assert.Same(again.ControlSchemes[1], again.DefaultControlScheme);
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    [Fact]
    public void AControlSchemeFile_NamingTheOldScriptWithoutUid_LoadsAsAControlScheme()
    {
        const string text = """
            [gd_resource type="Resource" script_class="InputMode" load_steps=2 format=3]

            [ext_resource type="Script" path="res://addons/godot_enhanced_input/Resources/InputMode.cs" id="1"]

            [resource]
            script = ExtResource("1")
            Name = "pad"
            Groups = PackedStringArray("gamepad")
            """;
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei-renamed-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "pad.tres");
            System.IO.File.WriteAllText(path, text);
            var scheme = ResourceLoader.Load<InputControlScheme>(path, null, ResourceLoader.CacheMode.Ignore);
            Assert.NotNull(scheme);
            Assert.Equal("pad", scheme.Name);
            Assert.True(scheme.HasGroup("gamepad"));
        }
        finally { System.IO.Directory.Delete(dir, true); }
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

    [Fact]
    public void AProfilerTrace_WithTheOldReasonName_ReadsAsControlSchemeChanged()
    {
        const string json = """{"format":2,"frames":[{"tick":1,"actions":[{"a":"jump","k":"Digital","end":"ModeChanged"}]}]}""";
        var profiler = InputProfiler.FromJson(json);
        Assert.NotNull(profiler);
        var action = Assert.Single(Assert.Single(profiler.Frames).Actions);
        Assert.Equal(InputEndReason.ControlSchemeChanged, action.EndReason);
    }
}
