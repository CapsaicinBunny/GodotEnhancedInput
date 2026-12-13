using System.Text.RegularExpressions;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// The Godot and .NET versions docs/support-policy.md states are the ones the build and CI really use: the add-on's
/// Godot.NET.Sdk and target framework, the test project's SDK pin and engine package, the Godot editor CI downloads,
/// the .NET SDK CI pins, the platforms CI tests on, and the README's requirement line. Changing one without the others
/// fails here.
/// </summary>
public partial class SupportPolicyTests
{
    private static string Root => ReleasedCompatibilityTests.Root;

    private static string Read(params string[] path) => System.IO.File.ReadAllText(System.IO.Path.Combine([Root, .. path]));

    private static Dictionary<string, string> Policy()
    {
        var doc = Read("docs", "support-policy.md");
        var block = PolicyBlock().Match(doc);
        Assert.True(block.Success, "docs/support-policy.md has no support-policy block");
        var values = new Dictionary<string, string>();
        foreach (var line in block.Groups["body"].Value.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return values;
    }

    [GeneratedRegex("<!-- support-policy:[^>]*-->\\s*```text\\n(?<body>.*?)```", RegexOptions.Singleline)]
    private static partial Regex PolicyBlock();

    [Fact]
    public void The_stated_Godot_version_is_the_one_built_and_tested_against()
    {
        // Built against the minimum, so one build loads on it and every later Godot; tested on each listed version.
        string godot = Policy()["godot-minimum"];
        Assert.Contains(godot, Policy()["godot-tested"].Split(',', StringSplitOptions.TrimEntries));
        Assert.Matches($"Sdk=\"Godot.NET.Sdk/{Regex.Escape(godot)}\\.0\"", Read("GodotEnhancedInput.csproj"));
        Assert.Contains($"\"Godot.NET.Sdk\": \"{godot}.0\"", Read("GodotEnhancedInput.Tests", "global.json"));
        Assert.Contains($"<GodotSdkVersion Condition=\"'$(GodotSdkVersion)' == ''\">{godot}.0</GodotSdkVersion>", Read("GodotEnhancedInput.Tests", "Directory.Build.props"));
        Assert.Matches($"2dog.engine\" Version=\"{Regex.Escape(godot)}\\.0\\.", Read("GodotEnhancedInput.Tests", "GodotEnhancedInput.Tests.csproj"));
        Assert.Matches($"default: {Regex.Escape(godot)}-stable", Read(".github", "actions", "setup-godot", "action.yml"));
        Assert.Contains($"Requires **Godot {godot} or later (.NET edition)**", Read("README.md"));
    }

    [Fact]
    public void The_stated_NET_versions_are_the_ones_built_with()
    {
        var policy = Policy();
        string framework = policy["dotnet"];
        Assert.Contains($"<TargetFramework>{framework}</TargetFramework>", Read("GodotEnhancedInput.csproj"));
        Assert.Contains($"<TargetFramework>{framework}</TargetFramework>", Read("GodotEnhancedInput.Tests", "GodotEnhancedInput.Tests.csproj"));
        Assert.Matches($"default: {Regex.Escape(policy["dotnet-sdk"])}\\b", Read(".github", "actions", "setup-dotnet", "action.yml"));
        Assert.Contains($".NET {framework[3..framework.IndexOf('.')]} SDK", Read("README.md"));
    }

    [Fact]
    public void The_stated_platforms_are_the_ones_CI_tests_on()
    {
        var stated = Policy()["platforms"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        string ci = Read(".github", "workflows", "ci.yml");
        var tested = PlatformList().Matches(ci).SelectMany(m => m.Groups["os"].Value.Split(',', StringSplitOptions.TrimEntries))
            .Select(os => os.Trim('"').Replace("-latest", "").Replace("ubuntu", "linux")).ToHashSet();
        Assert.True(stated.SetEquals(tested), $"policy says {string.Join(", ", stated)}; ci.yml tests {string.Join(", ", tested)}");
    }

    [GeneratedRegex("platforms='\\[(?<os>[^\\]]*)\\]'")]
    private static partial Regex PlatformList();
}
