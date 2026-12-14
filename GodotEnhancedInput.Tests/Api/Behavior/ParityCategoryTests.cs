using System.Text;

namespace GodotEnhancedInput.Tests.Api.Behavior;

/// <summary>
/// The parity rows in the owner's six categories (Step 4 decision 5), kept distinct:
/// 1 exact agreement (every row listed nowhere: <see cref="BehaviorParityTests.Row"/> requires it to agree), split into
/// 1a exact C#/GDScript parity and 1b independently verified script-specific behavior (the RuleScope rows: script-only
/// entry points with no C# member, whose answers are checked against expectations stated in the row and against the
/// canonical C# rule condition and reads; Step 4 final decision 1);
/// 2 a necessary engine representation difference; 3 an existing script-boundary validation difference; 4 an
/// intentional script-specific return contract; 5 a genuine unresolved defect (all in KnownDifferences.tsv);
/// 6 a row that needs an API the owner has not approved (UnapprovedApiRows.tsv), counted in no coverage or agreement
/// figure. The counts are committed in ParitySummary.txt, so a row that moves between categories shows in its diff.
/// </summary>
[Collection("Godot")]
public sealed class ParityCategoryTests
{
    private static readonly Dictionary<string, (int Category, string Name)> Classes = new(StringComparer.Ordinal)
    {
        ["S3"] = (2, "necessary engine representation difference"),
        ["B1"] = (3, "existing script-boundary validation difference"),
        ["A1"] = (4, "intentional script-specific return contract"),
        ["G"] = (5, "genuine unresolved defect"),
        ["U1"] = (6, "unauthorized or nonexistent API proposal (covers one)"),
        ["U2"] = (6, "unauthorized or nonexistent API proposal (sets up through one)"),
    };

    private static int CategoryOf(string @class) =>
        Classes.TryGetValue(@class, out var c) ? c.Category : @class.StartsWith('G') ? 5 : 0;

    [Fact]
    public void EveryRecordedRow_HasACategory_AndTheUnapprovedRowsAreKeptApart()
    {
        var problems = new List<string>();
        foreach (var (row, known) in BehaviorParityTests.KnownIn(BehaviorParityTests.KnownDifferencesFile))
        {
            int c = CategoryOf(known.Class);
            if (c is < 2 or > 5) problems.Add($"{BehaviorParityTests.KnownDifferencesFile}: {row}: class {known.Class} is not a category 2-5 class");
        }
        foreach (var (row, known) in BehaviorParityTests.KnownIn(BehaviorParityTests.UnapprovedRowsFile))
            if (CategoryOf(known.Class) != 6) problems.Add($"{BehaviorParityTests.UnapprovedRowsFile}: {row}: class {known.Class} is not U1 or U2");
        _ = BehaviorParityTests.KnownDifferences.Value;   // throws if a row is listed in both files
        // A script-specific row is in no recorded file (it must agree), and covers only script-only entry points (the
        // manifest's members with no C# member).
        var scriptOnly = ScriptOnlyEntryPoints();
        foreach (var row in BehaviorCases.All.Where(r => BehaviorCases.ScriptSpecificRows.Contains(r.Name)))
        {
            if (BehaviorParityTests.KnownDifferences.Value.ContainsKey(row.Name)) problems.Add($"{row.Name}: a script-specific row is recorded as a difference");
            foreach (var c in row.Covers.Where(c => !scriptOnly.Contains(c))) problems.Add($"{row.Name}: {c} has a C# member, so its row is a parity row");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The script-only entry points: manifest members with a reason and no C# member.</summary>
    private static HashSet<string> ScriptOnlyEntryPoints()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "bindings", "gdscript.json")));
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in doc.RootElement.GetProperty("types").EnumerateArray())
            foreach (var kind in new[] { "methods", "properties" })
                if (type.TryGetProperty(kind, out var list))
                    foreach (var m in list.EnumerateArray())
                        if (!m.TryGetProperty("member", out _)) found.Add($"{type.GetProperty("name").GetString()}.{m.GetProperty("name").GetString()}");
        return found;
    }

    [Fact]
    public void TheCategoryCounts_AreTheCommittedSummary()
    {
        var known = BehaviorParityTests.KnownDifferences.Value;
        var rows = BehaviorCases.All;
        int total = rows.Count();
        var byCategory = new SortedDictionary<int, int>();
        var byClass = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            int c = known.TryGetValue(row.Name, out var k) ? CategoryOf(k.Class) : 1;
            byCategory[c] = byCategory.GetValueOrDefault(c) + 1;
            if (k != null) byClass[k.Class] = byClass.GetValueOrDefault(k.Class) + 1;
        }
        int unapproved = byCategory.GetValueOrDefault(6), approved = total - unapproved;
        var scriptSpecific = rows.Where(r => BehaviorCases.ScriptSpecificRows.Contains(r.Name)).ToList();
        int specific = scriptSpecific.Count, exact = byCategory.GetValueOrDefault(1) - specific;

        // Coverage counts only the rows about the approved API (categories 1 to 5).
        var members = BehaviorCoverageTests.Members().Distinct().ToHashSet(StringComparer.Ordinal);
        var covered = rows.Where(r => !(known.TryGetValue(r.Name, out var k) && CategoryOf(k.Class) == 6))
            .SelectMany(r => r.Covers).Where(members.Contains).ToHashSet(StringComparer.Ordinal);

        var text = new StringBuilder();
        text.Append("# Parity rows by the owner's categories (Step 4 decision 5). Written by ParityCategoryTests: GEI_WRITE_API=1.\n");
        text.Append($"rows: {total} ({approved} about the approved API, {unapproved} in category 6 kept apart)\n");
        text.Append($"snake_case members with a row about the approved API: {covered.Count} of {members.Count}\n");
        text.Append($"1 agreement: {byCategory.GetValueOrDefault(1)} of {approved} approved-API rows ({100.0 * byCategory.GetValueOrDefault(1) / approved:0.0}%)\n");
        text.Append($"  1a exact C#/GDScript parity: {exact}\n");
        var specificMembers = scriptSpecific.SelectMany(r => r.Covers).Distinct().Count();
        var onlySpecific = covered.Where(m => !rows.Any(r => !BehaviorCases.ScriptSpecificRows.Contains(r.Name)
            && !(known.TryGetValue(r.Name, out var k) && CategoryOf(k.Class) == 6) && r.Covers.Contains(m))).Count();
        text.Append($"  1b independently verified script-specific behavior: {specific} rows, {specificMembers} members ({onlySpecific} with no other approved-API row)\n");
        foreach (int c in new[] { 2, 3, 4, 5 })
        {
            var classes = byClass.Where(p => CategoryOf(p.Key) == c).Select(p => $"{p.Key} {p.Value}");
            text.Append($"{c} {Classes.First(p => p.Value.Category == c).Value.Name}: {byCategory.GetValueOrDefault(c)}");
            text.Append(byCategory.GetValueOrDefault(c) > 0 ? $" ({string.Join(", ", classes)})\n" : "\n");
        }
        text.Append($"6 unauthorized or nonexistent API proposals (outside the figures above): {unapproved}");
        text.Append(unapproved > 0 ? $" ({string.Join(", ", byClass.Where(p => CategoryOf(p.Key) == 6).Select(p => $"{p.Key} {p.Value}"))})\n" : "\n");
        // The members only category 6 rows reach: an approved member with no row of its own about the approved API.
        foreach (var m in members.Where(m => !covered.Contains(m)).Order(StringComparer.Ordinal))
            text.Append($"  no approved-API row: {m}\n");

        string path = Path.Combine(PublicApiTests.SnapshotDirectory, "Behavior", "ParitySummary.txt");
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1") File.WriteAllText(path, text.ToString());
        Assert.True(File.Exists(path), $"No {path}: run once with GEI_WRITE_API=1.");
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), text.ToString());
    }
}
