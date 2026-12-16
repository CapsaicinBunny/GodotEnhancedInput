using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// The JSON files in the committed fixtures: each readable format (a profile, a recording, a touch layout, a profiler
/// trace) loads without a warning and, while its format number is the current one, writes back byte for byte, so a
/// change to what a format writes has to raise its number. The formats the plugin only writes (an input capture, a
/// diagnostics report) have no reader to check: their file is compared with what the current code writes from the
/// same fixed input, while the format number is unchanged. The fixture folders themselves are locked by their
/// SHA256SUMS, and a corpus of hand-written damaged files (Compatibility/MalformedJson) is read as its expected.tsv says.
/// </summary>
[Collection("Godot")]
public class SavedJsonFixtureTests
{
    public static TheoryData<string> Versions() => ReleasedCompatibilityTests.Versions();

    // A readable format: how to read a file of it (null when refused) and write it again.
    private sealed record Readable(Func<string, List<string>, object> Load, Func<object, string> Write);

    private static readonly Dictionary<string, Readable> Readers = new(StringComparer.Ordinal)
    {
        ["profile"] = new((text, warnings) => InputProfile.FromJson(text, warnings), o => ((InputProfile)o).ToJson()),
        ["recording"] = new((text, _) => InputRecording.FromJson(text), o => ((InputRecording)o).ToJson()),
        ["touch_layout"] = new((text, _) => TouchLayout.FromJson(text), o => ((TouchLayout)o).ToJson()),
        ["profiler_trace"] = new((text, _) => InputProfiler.FromJson(text), o => ((InputProfiler)o).ToJson()),
    };

    // A format only written: what the current code writes from the input the fixture was captured from.
    private static readonly Dictionary<string, Func<string>> WrittenOnly = new(StringComparer.Ordinal)
    {
        ["input_capture"] = () => FixtureCapture.CaptureScenario().ToJson(),
        ["diagnostics_report"] = () => FixtureCapture.ReportScenario().ToJson(),
    };

    // "recording-every-entry.json" is a recording.
    private static string FormatName(string file)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(file);
        int cut = name.IndexOfAny(new[] { '-', '.' });
        return cut < 0 ? name : name[..cut];
    }

    private static int FormatOf(string text) => JsonNode.Parse(text)?["format"] is { } n && JsonIO.TryWholeNumber(n, out int f) ? f : 0;

    private static string[] JsonFiles(string version)
    {
        string folder = System.IO.Path.Combine(ReleasedCompatibilityTests.FolderOf(version), "json");
        var files = System.IO.Directory.Exists(folder) ? System.IO.Directory.GetFiles(folder, "*.json") : Array.Empty<string>();
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    /// <summary>Every JSON file of a fixture folder is of a format this test knows, and every format has one.</summary>
    [Theory, MemberData(nameof(Versions))]
    public void Every_json_fixture_is_of_a_known_format(string version)
    {
        var files = JsonFiles(version);
        Assert.NotEmpty(files);
        var unknown = files.Where(f => !Readers.ContainsKey(FormatName(f)) && !WrittenOnly.ContainsKey(FormatName(f))).Select(System.IO.Path.GetFileName).ToList();
        Assert.True(unknown.Count == 0, "JSON fixtures of no known format: " + string.Join(", ", unknown));
        foreach (var name in Readers.Keys.Concat(WrittenOnly.Keys))
            Assert.True(files.Any(f => FormatName(f) == name), $"{version} has no {name} fixture");
        foreach (var format in SavedJsonFormats.All)
            Assert.True(Readers.ContainsKey(format.Name.Replace(' ', '_')), $"the {format.Name} format is read back but not checked here");
    }

    /// <summary>
    /// Every readable JSON file loads without a warning (the profile's own list, or the engine's log); one still in the
    /// current format writes back exactly as it was read.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Readable_json_fixtures_load_and_write_back_unchanged(string version)
    {
        var problems = new List<string>();
        foreach (var file in JsonFiles(version).Where(f => Readers.ContainsKey(FormatName(f))))
        {
            string name = System.IO.Path.GetFileName(file), format = FormatName(file);
            var reader = Readers[format];
            string text = System.IO.File.ReadAllText(file);
            var warnings = new List<string>();
            var log = new EngineErrorLog();
            OS.AddLogger(log);
            object loaded;
            try { loaded = reader.Load(text, warnings); }
            finally { OS.RemoveLogger(log); }
            foreach (var w in warnings) problems.Add($"{name}: reading warned \"{w}\"");
            foreach (var e in log.Entries.Where(e => e.OnMainThread)) problems.Add($"{name}: reading said \"{e.Message}\"");
            if (loaded == null)
            {
                problems.Add($"{name}: did not load");
                continue;
            }
            int current = SavedJsonFormats.All.First(f => f.Name.Replace(' ', '_') == format).Current;
            string written = reader.Write(loaded);
            if (FormatOf(text) == current && written != text)
                problems.Add($"{name}: format {current} unchanged, but it writes back differently (a change to what it writes raises its number)\n"
                             + $"  {FirstDifference(text, written)}");
        }
        Assert.True(problems.Count == 0, $"JSON fixtures of {version}:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// Saved JSON ends its lines with "\n" on every operating system (Step 8, W1): what the plugin writes holds no "\r".
    /// A file saved with "\r\n" line breaks (as Windows saves were before) still reads, without a warning, to what its
    /// "\n" form reads to, and is written back in "\n": byte for byte the fixture while its format is the current one.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Json_saved_with_CRLF_line_breaks_still_reads_and_is_written_back_with_LF(string version)
    {
        var problems = new List<string>();
        int checkedFiles = 0;
        foreach (var file in JsonFiles(version).Where(f => Readers.ContainsKey(FormatName(f))))
        {
            string name = System.IO.Path.GetFileName(file), format = FormatName(file);
            string text = System.IO.File.ReadAllText(file);
            Assert.DoesNotContain('\r', text);   // the committed fixtures are LF; a CR here would make this test pass on nothing
            string crlf = text.Replace("\n", "\r\n", StringComparison.Ordinal);
            var warnings = new List<string>();
            object loaded = Readers[format].Load(crlf, warnings);
            if (loaded == null) { problems.Add($"{name}: refused with CRLF line breaks"); continue; }
            foreach (var w in warnings) problems.Add($"{name}: reading CRLF warned \"{w}\"");
            string written = Readers[format].Write(loaded);
            if (written.Contains('\r')) problems.Add($"{name}: written back with a \\r");
            int current = SavedJsonFormats.All.First(f => f.Name.Replace(' ', '_') == format).Current;
            if (FormatOf(text) == current && written != text)
                problems.Add($"{name}: read from CRLF, it writes back differently from the LF fixture\n  {FirstDifference(text, written)}");
            checkedFiles++;
        }
        foreach (var (format, write) in WrittenOnly)
            if (write().Contains('\r')) problems.Add($"{format}: written with a \\r");
        Assert.True(problems.Count == 0, $"JSON fixtures of {version}:\n" + string.Join("\n", problems));
        Assert.True(checkedFiles > 0, $"{version} has no readable JSON fixture");
    }

    /// <summary>
    /// A line break inside a string value is data, not formatting: it is written escaped ("\n" as two characters, never a
    /// raw line break), and reads back as the same line break on every operating system.
    /// </summary>
    [Fact]
    public void A_line_break_inside_a_saved_string_is_kept_as_data()
    {
        var profile = new InputProfile { Name = "first line\nsecond line\r\nthird" };
        string json = profile.ToJson();
        Assert.DoesNotContain('\r', json);
        Assert.Contains("first line\\nsecond line\\r\\nthird", json, StringComparison.Ordinal);
        var back = InputProfile.FromJson(json);
        Assert.NotNull(back);
        Assert.Equal("first line\nsecond line\r\nthird", back.Name);
    }

    /// <summary>
    /// A format only written is what the current code writes from the same fixed input, while its format number is the
    /// one the current code writes: changing what an export holds has to raise its number.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Written_only_json_fixtures_match_the_current_writer(string version)
    {
        var problems = new List<string>();
        foreach (var file in JsonFiles(version).Where(f => WrittenOnly.ContainsKey(FormatName(f))))
        {
            string text = System.IO.File.ReadAllText(file), now = WrittenOnly[FormatName(file)]();
            if (FormatOf(text) == FormatOf(now) && text != now)
                problems.Add($"{System.IO.Path.GetFileName(file)}: format {FormatOf(now)} unchanged, but the current code writes it differently\n  {FirstDifference(text, now)}");
        }
        Assert.True(problems.Count == 0, $"Written-only JSON fixtures of {version}:\n" + string.Join("\n", problems));
    }

    private static string FirstDifference(string expected, string actual)
    {
        int i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i]) i++;
        int from = Math.Max(0, i - 40);
        string Cut(string s) => from >= s.Length ? "" : s.Substring(from, Math.Min(100, s.Length - from));
        return $"from {i}: fixture \"{Cut(expected)}\", now \"{Cut(actual)}\"";
    }

    // ---- the folders are what was committed ----------------------------------------------------------------------

    /// <summary>
    /// Every committed fixture folder holds exactly the files its SHA256SUMS lists, each with its checksum: a fixture
    /// edited by hand, added or removed fails here (a folder changes only by an approved commit that recaptures it).
    /// </summary>
    [Fact]
    public void Committed_fixture_folders_match_their_checksums()
    {
        var folders = ReleasedCompatibilityTests.VersionNames().Where(v => v != ReleasedCompatibilityTests.Current).ToList();
        var problems = new List<string>();
        foreach (var version in folders) problems.AddRange(ChecksumProblems(ReleasedCompatibilityTests.FolderOf(version)).Select(p => $"{version}: {p}"));
        Assert.True(problems.Count == 0, "Fixture folders that are not what was committed:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// The reviewed current-format fixtures are committed (Fixtures/current-format), captured from a committed revision
    /// by its own capture code, so the checks above run on stored files and not only on what the code under test writes
    /// just before reading it.
    /// </summary>
    [Fact]
    public void The_current_format_fixtures_are_committed()
    {
        string folder = System.IO.Path.Combine(ReleasedCompatibilityTests.FixturesFolder, "current-format");
        Assert.True(System.IO.Directory.Exists(folder), $"{folder} is missing (tools/compat/capture-fixtures.sh --current-format)");
        var source = System.IO.File.ReadAllLines(System.IO.Path.Combine(folder, "source.txt"));
        Assert.Contains("version: current-format", source);
        Assert.Contains(source, l => l.StartsWith("commit: ", StringComparison.Ordinal) && l.Length == "commit: ".Length + 40);
        Assert.Empty(ChecksumProblems(folder));
    }

    internal static List<string> ChecksumProblems(string folder)
    {
        var problems = new List<string>();
        string sums = System.IO.Path.Combine(folder, "SHA256SUMS");
        if (!System.IO.File.Exists(sums)) return new List<string> { "no SHA256SUMS" };
        var listed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in System.IO.File.ReadAllLines(sums))
        {
            if (line.Length == 0) continue;
            int gap = line.IndexOf("  ", StringComparison.Ordinal);
            if (gap != 64)
            {
                problems.Add($"SHA256SUMS line \"{line}\" is not \"<sha256>  <file>\"");
                continue;
            }
            string path = line[(gap + 2)..];
            if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            listed[path] = line[..gap];
        }
        var present = System.IO.Directory.GetFiles(folder, "*", System.IO.SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Where(f => f != "SHA256SUMS").ToHashSet(StringComparer.Ordinal);
        foreach (var file in present.Where(f => !listed.ContainsKey(f)).OrderBy(f => f, StringComparer.Ordinal)) problems.Add($"{file} is not in SHA256SUMS");
        foreach (var (file, sum) in listed.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!present.Contains(file))
            {
                problems.Add($"{file} is listed but missing");
                continue;
            }
            string actual = Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(System.IO.Path.Combine(folder, file)))).ToLowerInvariant();
            if (actual != sum) problems.Add($"{file} changed (sha256 {actual}, committed {sum})");
        }
        return problems;
    }

    // ---- damaged files --------------------------------------------------------------------------------------------

    private static string MalformedFolder => System.IO.Path.Combine(ReleasedCompatibilityTests.Root, "GodotEnhancedInput.Tests", "Compatibility", "MalformedJson");

    /// <summary>
    /// Each hand-written damaged or unusual file in Compatibility/MalformedJson is read as expected.tsv says, written
    /// before the code was run: refused (no object, and for a profile the status), or loaded with the warning named
    /// (or none). Every file is listed, and every listed file exists.
    /// </summary>
    [Fact]
    public void Malformed_json_files_are_read_as_expected()
    {
        var expected = System.IO.File.ReadAllLines(System.IO.Path.Combine(MalformedFolder, "expected.tsv"))
            .Where(l => l.Length > 0 && !l.StartsWith('#')).Select(l => l.Split('\t')).ToList();
        var problems = new List<string>();
        var files = System.IO.Directory.GetFiles(MalformedFolder, "*.json").Select(System.IO.Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var f in files.Where(f => expected.All(e => e[0] != f))) problems.Add($"{f}: not in expected.tsv");
        foreach (var row in expected)
        {
            string file = row[0], outcome = row[1], said = row.Length > 2 ? row[2] : "";
            string path = System.IO.Path.Combine(MalformedFolder, file);
            if (!System.IO.File.Exists(path))
            {
                problems.Add($"{file}: listed but missing");
                continue;
            }
            string text = System.IO.File.ReadAllText(path);
            var warnings = new List<string>();
            var log = new EngineErrorLog();
            OS.AddLogger(log);
            object loaded;
            var status = ProfileLoadStatus.None;
            bool profile = FormatName(file) == "profile";
            try { loaded = profile ? InputProfile.FromJson(text, warnings, out status) : Readers[FormatName(file)].Load(text, warnings); }
            finally { OS.RemoveLogger(log); }
            var messages = warnings.Concat(log.Entries.Where(e => e.OnMainThread).Select(e => e.Message)).ToList();
            string got = loaded == null ? (profile ? "refused:" + status : "refused") : "loaded";
            if (got != outcome) problems.Add($"{file}: expected {outcome}, got {got} ({string.Join(" | ", messages)})");
            else if (said == "-" && messages.Count > 0) problems.Add($"{file}: expected no warning, got \"{string.Join(" | ", messages)}\"");
            else if (said.Length > 0 && said != "-" && !messages.Any(m => m.Contains(said, StringComparison.Ordinal)))
                problems.Add($"{file}: expected a message containing \"{said}\", got \"{string.Join(" | ", messages)}\"");
        }
        Assert.True(problems.Count == 0, "Damaged JSON files read otherwise than expected:\n" + string.Join("\n", problems));
    }
}
