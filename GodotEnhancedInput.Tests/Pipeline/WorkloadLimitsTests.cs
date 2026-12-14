using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The workload limits page (docs/limits.md) against the code: every limit constant of the add-on, the backend post
/// bound and the saved-file budgets, each with the value the code uses, and no limit the code no longer has. What
/// happens past each limit is tested where the limit lives (InputOverloadTests, NestingSafetyTests,
/// PersistenceBudgetTests and the others the page names).
/// </summary>
public class WorkloadLimitsTests
{
    [Fact]
    public void ThePage_StatesEveryLimit_WithTheValueTheCodeUses()
    {
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "docs", "limits.md"));
        var stated = Regex.Matches(page, @"`(\w+)\.(\w+)` \| (\d[\d,]*)")
            .ToDictionary(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}", m => long.Parse(m.Groups[3].Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture));
        var expected = new Dictionary<string, long>();
        foreach (var type in typeof(InputPlayer).Assembly.GetTypes())
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (field.IsLiteral && !field.IsPrivate && IsLimitName(field.Name) && (field.FieldType == typeof(int) || field.FieldType == typeof(long))
                    && type.Namespace == "GodotEnhancedInput" && !type.Name.Contains('<') && !type.Name.Contains('`'))
                    expected[$"{type.Name}.{field.Name}"] = System.Convert.ToInt64(field.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture);
        // A virtual property, not a constant: its default, read from a backend that does not override it.
        var maxPendingPosts = typeof(InputBackend).GetProperty("MaxPendingPosts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        expected["InputBackend.MaxPendingPosts"] = (int)maxPendingPosts.GetValue(new DefaultLimitBackend())!;
        // The saved-file budgets are per format.
        expected["SavedJsonFormats.Profile"] = SavedJsonFormats.Profile.MaxBytes;
        expected["SavedJsonFormats.TouchLayout"] = SavedJsonFormats.TouchLayout.MaxBytes;
        expected["SavedJsonFormats.Recording"] = SavedJsonFormats.Recording.MaxBytes;
        expected["SavedJsonFormats.ProfilerTrace"] = SavedJsonFormats.ProfilerTrace.MaxBytes;
        foreach (var (name, value) in expected)
        {
            stated.Should().ContainKey(name, $"docs/limits.md must state {name} and what happens past it");
            stated[name].Should().Be(value, $"docs/limits.md states {name}");
        }
        stated.Keys.Except(expected.Keys).Should().BeEmpty("docs/limits.md states limits the code no longer has");
    }

    private static bool IsLimitName(string name)
        => name.StartsWith("Max", System.StringComparison.Ordinal) || name.StartsWith("DefaultMax", System.StringComparison.Ordinal)
           || name.EndsWith("Capacity", System.StringComparison.Ordinal) || name.EndsWith("History", System.StringComparison.Ordinal)
           || name.EndsWith("Limit", System.StringComparison.Ordinal);

    private sealed class DefaultLimitBackend : InputBackend
    {
        public override string Name => "limits";
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        return dir?.FullName ?? throw new System.InvalidOperationException("repository root not found");
    }
}
