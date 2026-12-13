using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>Extension registration: version ranges, dependencies and refusals (docs/extensions.md, "Registration").</summary>
[Collection("Godot")]
public sealed class InputExtensionsTests
{
    [Fact]
    public void PluginVersion_IsTheOneInPluginCfg()
    {
        var config = new ConfigFile();
        Assert.Equal(Error.Ok, config.Load("res://addons/godot_enhanced_input/plugin.cfg"));
        Assert.Equal(InputExtensions.PluginVersion, config.GetValue("plugin", "version").AsString());
    }

    [Theory]
    [InlineData("1.0.0", ">=1.0.0 <2.0.0", true)]
    [InlineData("2.0.0", ">=1.0.0 <2.0.0", false)]
    [InlineData("1.0.0-alpha.6", ">=1.0.0", false)]
    [InlineData("1.0.0-alpha.6", ">=1.0.0-alpha.1 <1.0.0", true)]
    [InlineData("1.0.0-alpha.10", ">1.0.0-alpha.9", true)]
    [InlineData("1.0.0-beta.1", ">1.0.0-alpha.9", true)]
    [InlineData("1.0.0-alpha", "<1.0.0-alpha.1", true)]
    [InlineData("1.2.3+build.5", "=1.2.3", true)]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.3", "", true)]
    [InlineData("1.10.0", ">1.9.0", true)]
    public void Satisfies_FollowsSemanticVersionPrecedence(string version, string range, bool expected)
        => Assert.Equal(expected, InputExtensions.Satisfies(version, range));

    [Theory]
    [InlineData("1.0", "")]
    [InlineData("01.0.0", "")]
    [InlineData("1.0.0", ">=one")]
    [InlineData("1.0.0", "~1.0.0")]
    public void Satisfies_RefusesMalformedInput(string version, string range)
        => Assert.Throws<System.FormatException>(() => InputExtensions.Satisfies(version, range));

    [Fact]
    public void Register_ChecksIdVersionPluginAndDependencies_AndARefusalRegistersNothing()
    {
        try
        {
            Assert.Equal(ExtensionRegistration.InvalidId, InputExtensions.Register(new InputExtensionInfo("Custom Devices", "1.0.0")));
            Assert.Equal(ExtensionRegistration.InvalidVersion, InputExtensions.Register(new InputExtensionInfo("com.example.a", "v1")));
            Assert.Equal(ExtensionRegistration.InvalidVersion, InputExtensions.Register(new InputExtensionInfo("com.example.a", "1.0.0") { RequiresPlugin = "~1" }));
            Assert.Equal(ExtensionRegistration.IncompatiblePlugin,
                InputExtensions.Register(new InputExtensionInfo("com.example.a", "1.0.0") { RequiresPlugin = ">=2.0.0" }, out var reason));
            Assert.Contains(InputExtensions.PluginVersion, reason);
            var needsBase = new InputExtensionInfo("com.example.addon", "1.0.0") { Dependencies = new Dictionary<string, string> { ["com.example.base"] = ">=1.1.0" } };
            Assert.Equal(ExtensionRegistration.MissingDependency, InputExtensions.Register(needsBase));
            Assert.DoesNotContain(InputExtensions.Registered, e => e.Id.StartsWith("com.example.", System.StringComparison.Ordinal));

            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(new InputExtensionInfo("com.example.base", "1.0.0")));
            Assert.Equal(ExtensionRegistration.MissingDependency, InputExtensions.Register(needsBase));   // 1.0.0 is below the range
            Assert.True(InputExtensions.Unregister("com.example.base"));
            var base11 = new InputExtensionInfo("com.example.base", "1.1.0")
            {
                Name = "Base", RequiresPlugin = ">=1.0.0-alpha.1 <2.0.0", Capabilities = ExtensionCapabilities.Backend | ExtensionCapabilities.Haptics,
            };
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(base11));
            Assert.Equal(ExtensionRegistration.DuplicateId, InputExtensions.Register(new InputExtensionInfo("com.example.base", "1.2.0")));
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(needsBase));
            Assert.Same(base11, InputExtensions.Find("com.example.base"));
            Assert.Equal(new[] { "com.example.base", "com.example.addon" },
                InputExtensions.Registered.Where(e => e.Id.StartsWith("com.example.", System.StringComparison.Ordinal)).Select(e => e.Id));
        }
        finally
        {
            InputExtensions.Unregister("com.example.addon");
            InputExtensions.Unregister("com.example.base");
        }
    }
}
