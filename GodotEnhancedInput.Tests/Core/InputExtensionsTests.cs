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
            Assert.True(InputExtensions.Unregister("com.example.base", out reason));
            Assert.Empty(reason);
            var base11 = new InputExtensionInfo("com.example.base", "1.1.0")
            {
                Name = "Base", RequiresPlugin = ">=1.0.0-alpha.1 <2.0.0", Capabilities = ExtensionCapabilities.Backend | ExtensionCapabilities.Haptics,
            };
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(base11));
            Assert.Equal(ExtensionRegistration.DuplicateId, InputExtensions.Register(new InputExtensionInfo("com.example.base", "1.2.0")));
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(needsBase));
            var found = InputExtensions.Find("com.example.base");
            Assert.Equal((base11.Id, base11.Version, base11.Name, base11.RequiresPlugin, base11.Capabilities),
                (found.Id, found.Version, found.Name, found.RequiresPlugin, found.Capabilities));
            Assert.Equal(new[] { "com.example.base", "com.example.addon" },
                InputExtensions.Registered.Where(e => e.Id.StartsWith("com.example.", System.StringComparison.Ordinal)).Select(e => e.Id));
        }
        finally
        {
            InputExtensions.Unregister("com.example.addon");
            InputExtensions.Unregister("com.example.base");
        }
    }

    [Fact]
    public void Unregister_IsRefused_WhileAnotherRegisteredExtensionDependsOnIt()
    {
        try
        {
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(new InputExtensionInfo("com.example.dep_b", "1.0.0")));
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(new InputExtensionInfo("com.example.dep_a", "1.0.0")
            { Dependencies = new Dictionary<string, string> { ["com.example.dep_b"] = ">=1.0.0" } }));

            Assert.False(InputExtensions.Unregister("com.example.dep_b", out var reason));
            Assert.Contains("com.example.dep_a", reason);
            Assert.NotNull(InputExtensions.Find("com.example.dep_b"));   // still registered: A's dependency holds

            Assert.True(InputExtensions.Unregister("com.example.dep_a"));
            Assert.True(InputExtensions.Unregister("com.example.dep_b"));
            Assert.False(InputExtensions.Unregister("com.example.dep_b", out reason));
            Assert.Contains("not registered", reason);
        }
        finally
        {
            InputExtensions.Unregister("com.example.dep_a");
            InputExtensions.Unregister("com.example.dep_b");
        }
    }

    // Every registered extension's dependencies are registered and within range, whatever order things happened in.
    [Fact]
    public void RegisteredExtensions_AlwaysHaveTheirDependencies_AfterAnyRegisterAndUnregisterOrder()
    {
        string[] ids = { "com.example.inv_a", "com.example.inv_b", "com.example.inv_c" };
        InputExtensionInfo Info(int i) => new(ids[i], "1.0.0")
        {
            Dependencies = i == 0 ? new Dictionary<string, string>() : new Dictionary<string, string> { [ids[i - 1]] = ">=1.0.0" },
        };
        var random = new System.Random(97);
        try
        {
            for (int step = 0; step < 500; step++)
            {
                int i = random.Next(ids.Length);
                if (random.Next(2) == 0) InputExtensions.Register(Info(i));
                else InputExtensions.Unregister(ids[i]);
                foreach (var e in InputExtensions.Registered)
                    foreach (var dependency in e.Dependencies)
                    {
                        var registered = InputExtensions.Find(dependency.Key);
                        Assert.True(registered != null && InputExtensions.Satisfies(registered.Version, dependency.Value),
                            $"step {step}: {e.Id} is registered but its dependency {dependency.Key} {dependency.Value} is not");
                    }
            }
        }
        finally
        {
            foreach (var id in ids.Reverse()) InputExtensions.Unregister(id);
        }
    }

    [Fact]
    public void Register_KeepsItsOwnCopy_SoChangingTheDictionaryAfterwardsChangesNothing()
    {
        var dependencies = new Dictionary<string, string>();
        try
        {
            Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(new InputExtensionInfo("com.example.copy", "1.0.0") { Dependencies = dependencies }));
            dependencies["com.example.never_registered"] = ">=1.0.0";   // would make the registered extension invalid
            var registered = InputExtensions.Find("com.example.copy");
            Assert.Empty(registered.Dependencies);
            Assert.Throws<System.NotSupportedException>(() => ((IDictionary<string, string>)registered.Dependencies).Add("com.example.x", "1.0.0"));
        }
        finally
        {
            InputExtensions.Unregister("com.example.copy");
        }
    }
}
