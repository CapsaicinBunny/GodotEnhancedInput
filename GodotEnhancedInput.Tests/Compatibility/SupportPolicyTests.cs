using System.Text.RegularExpressions;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// The Godot and .NET versions docs/support-policy.md states are the ones the build and CI really use: the add-on's
/// Godot.NET.Sdk and target framework, the test project's SDK pin and engine package, the Godot editor CI downloads,
/// the .NET SDK family CI pins, the platforms CI tests on, and the README's requirement line. Changing one without the
/// others fails here.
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

    /// <summary>
    /// The target framework is the one both projects build for, and the SDK CI pins is of the family the policy names
    /// (the family, not the patch: a patch update of the pin needs no policy change).
    /// </summary>
    [Fact]
    public void The_stated_NET_versions_are_the_ones_built_with()
    {
        var policy = Policy();
        string framework = policy["dotnet"], family = policy["dotnet-sdk"];
        Assert.Matches("^\\d+\\.\\d+$", family);
        Assert.Contains($"<TargetFramework>{framework}</TargetFramework>", Read("GodotEnhancedInput.csproj"));
        Assert.Contains($"<TargetFramework>{framework}</TargetFramework>", Read("GodotEnhancedInput.Tests", "GodotEnhancedInput.Tests.csproj"));
        Assert.Equal("net" + family, framework);
        Assert.Matches($"default: {Regex.Escape(family)}\\.\\d+\\b", Read(".github", "actions", "setup-dotnet", "action.yml"));
        Assert.Contains($".NET {family[..family.IndexOf('.')]} SDK", Read("README.md"));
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

    /// <summary>
    /// Every Godot version the policy lists as tested is one CI really runs: the minimum is what the build and the test
    /// engine use (checked above); any other must appear in a workflow, so adding 4.9 to the list without testing on it
    /// fails here.
    /// </summary>
    [Fact]
    public void Every_listed_Godot_version_is_one_CI_runs()
    {
        var policy = Policy();
        var workflows = string.Join("\n", System.IO.Directory.GetFiles(System.IO.Path.Combine(Root, ".github"), "*.yml", System.IO.SearchOption.AllDirectories)
            .Select(System.IO.File.ReadAllText));
        var missing = policy["godot-tested"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(v => v != policy["godot-minimum"] && !workflows.Contains($"{v}-stable", StringComparison.Ordinal))
            .ToList();
        Assert.True(missing.Count == 0, $"docs/support-policy.md says Godot {string.Join(", ", missing)} is tested, but no workflow under .github runs it");
    }

    /// <summary>The policy does not call the API frozen before the freeze, and states where the freeze is intended.</summary>
    [Fact]
    public void The_policy_states_the_freeze_direction_without_claiming_a_freeze()
    {
        string doc = Read("docs", "support-policy.md");
        Assert.Contains("The API is not frozen yet.", doc);
        Assert.Contains("intended at beta 1 (beta 2 at the latest", doc);
        Assert.Contains("needs the project owner's approval", doc);
        Assert.DoesNotContain("API is frozen from", doc);
    }

    /// <summary>
    /// From 1.0.0-rc.1 on, every release in the changelog has its compatibility fixtures committed
    /// (Compatibility/Fixtures/&lt;version&gt;, from the release workflow's compat-fixtures artifact). The version being
    /// released (plugin.cfg's) is not required: its fixtures are captured by its own release run, reviewed and committed
    /// after it, so the gate never asks for files that cannot exist yet. The next release cannot be prepared until they
    /// are in.
    /// </summary>
    [Fact]
    public void Every_release_from_rc1_on_has_its_fixtures_committed()
    {
        string preparing = PluginVersion().Match(Read("addons", "godot_enhanced_input", "plugin.cfg")).Groups["v"].Value;
        Assert.NotEmpty(preparing);
        var missing = ChangelogVersion().Matches(Read("CHANGELOG.md")).Select(m => m.Groups["v"].Value)
            .Where(v => KeptCompatible(v) && v != preparing)
            .Where(v => !System.IO.Directory.Exists(System.IO.Path.Combine(ReleasedCompatibilityTests.FixturesFolder, v)))
            .ToList();
        Assert.True(missing.Count == 0,
            "Released without committed compatibility fixtures: " + string.Join(", ", missing)
            + " (commit the release workflow's compat-fixtures-<version> artifact, or run tools/compat/capture-fixtures.sh v<version>)");
    }

    // A release whose files are kept loadable: 1.0.0-rc.1 and later (rc and final releases; alphas and betas are not).
    internal static bool KeptCompatible(string version)
    {
        var m = SemVer().Match(version);
        if (!m.Success || int.Parse(m.Groups["major"].Value, System.Globalization.CultureInfo.InvariantCulture) < 1) return false;
        string pre = m.Groups["pre"].Value;
        return pre.Length == 0 || pre.StartsWith("rc.", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0.0-alpha.6", false)]
    [InlineData("1.0.0-beta.2", false)]
    [InlineData("0.9.0", false)]
    [InlineData("current-format", false)]
    [InlineData("1.0.0-rc.1", true)]
    [InlineData("1.0.0", true)]
    [InlineData("1.2.3", true)]
    public void Fixtures_are_required_from_rc1_on(string version, bool required) => Assert.Equal(required, KeptCompatible(version));

    /// <summary>
    /// The clean-project smoke test loads the newest captured release's fixtures by version order (a pre-release before
    /// its release: "-" sorts as "~", which sort -V puts first; checked by hand on 1.0.0-rc.2, 1.0.0-rc.10, 1.0.0,
    /// 1.1.0-rc.1), and the committed current-format ones before any release is captured.
    /// </summary>
    [Fact]
    public void The_smoke_test_loads_the_newest_release_fixtures_or_the_current_format()
    {
        string run = Read(".github", "consumer-smoke", "run.sh");
        Assert.Contains("-name '[0-9]*' -printf '%f\\n' | sed 's/-/~/g' | sort -V | sed 's/~/-/g' | tail -1", run);
        Assert.Contains("fixtures=\"$all/${newest:-current-format}\"", run);
        Assert.True(System.IO.Directory.Exists(System.IO.Path.Combine(ReleasedCompatibilityTests.FixturesFolder, "current-format", "resources")));
    }

    [GeneratedRegex("^version=\"(?<v>[^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex PluginVersion();

    [GeneratedRegex("^## \\[(?<v>\\d+\\.\\d+\\.\\d+[^\\]]*)\\]", RegexOptions.Multiline)]
    private static partial Regex ChangelogVersion();

    [GeneratedRegex("^(?<major>\\d+)\\.\\d+\\.\\d+(-(?<pre>[0-9A-Za-z.]+))?$")]
    private static partial Regex SemVer();
}
