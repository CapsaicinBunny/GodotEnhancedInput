using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// The rules every JSON format follows, checked over <see cref="SavedJsonFormats.All"/> so a new format is held to them
/// as soon as it is listed: each format number it reads has a migration and a fixture; the files released versions
/// wrote load, and write back byte for byte while the format is unchanged (so changing what a format writes without
/// raising its number fails); a file a newer version wrote is refused and survives a save over it.
/// </summary>
[Collection("Godot")]
public class SavedJsonFormatTests
{
    private static string FormatFixtures => System.IO.Path.Combine(ReleasedCompatibilityTests.Root, "GodotEnhancedInput.Tests", "Compatibility", "FormatFixtures");

    public static TheoryData<string> Versions() => ReleasedCompatibilityTests.Versions();

    // Every fixture of the format: (where it came from, its text, its format number).
    private static List<(string From, string Text, int Format)> FixturesOf(SavedJsonFormat format)
    {
        var found = new List<(string, string, int)>();
        foreach (var version in ReleasedCompatibilityTests.VersionNames())
        {
            string file = System.IO.Path.Combine(ReleasedCompatibilityTests.FolderOf(version), "json", format.Name + ".json");
            if (System.IO.File.Exists(file)) found.Add((version, System.IO.File.ReadAllText(file), FormatOf(System.IO.File.ReadAllText(file))));
        }
        if (System.IO.Directory.Exists(FormatFixtures))
            foreach (var file in System.IO.Directory.GetFiles(FormatFixtures, format.Name + ".v*.json"))
                found.Add((System.IO.Path.GetFileName(file), System.IO.File.ReadAllText(file), FormatOf(System.IO.File.ReadAllText(file))));
        return found;
    }

    private static int FormatOf(string text) => JsonNode.Parse(text)?["format"] is { } n && JsonIO.TryWholeNumber(n, out int f) ? f : 0;

    /// <summary>Every format reads a range of numbers, and has the migration from each one before the current to the next.</summary>
    [Fact]
    public void Every_format_migrates_every_number_it_reads()
    {
        var problems = new List<string>();
        foreach (var entry in SavedJsonFormats.All)
        {
            var f = entry.Format;
            if (f.Oldest < 1 || f.Oldest > f.Current) problems.Add($"{f.Name}: reads {f.Oldest} to {f.Current}");
            for (int n = f.Oldest; n < f.Current; n++)
                if (!f.Migrations.ContainsKey(n)) problems.Add($"{f.Name}: no migration from format {n} to {n + 1}");
            foreach (int from in f.Migrations.Keys)
                if (from < f.Oldest || from >= f.Current) problems.Add($"{f.Name}: a migration from {from}, outside {f.Oldest} to {f.Current - 1}");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// Every format number a readable format still reads has a fixture: one a release wrote (Fixtures/&lt;version&gt;/json)
    /// or, for a number no release wrote, one in FormatFixtures (&lt;name&gt;.v&lt;N&gt;.json). Raising a format's number
    /// without keeping a file of the old one fails here.
    /// </summary>
    [Fact]
    public void Every_number_a_format_reads_has_a_fixture()
    {
        var problems = new List<string>();
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null))
        {
            var numbers = FixturesOf(entry.Format).Select(x => x.Format).ToHashSet();
            for (int n = entry.Format.Oldest; n <= entry.Format.Current; n++)
                if (!numbers.Contains(n)) problems.Add($"{entry.Format.Name}: no fixture of format {n} (add Compatibility/FormatFixtures/{entry.Format.Name}.v{n}.json)");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// Every JSON file a release wrote loads without a warning; one still in the current format writes back exactly as it
    /// was read, so a change to what a format writes has to raise its number (and so add a migration and a fixture).
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_json_files_load_and_write_back_unchanged(string version)
    {
        var problems = new List<string>();
        int seen = 0;
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null))
        {
            string file = System.IO.Path.Combine(ReleasedCompatibilityTests.FolderOf(version), "json", entry.Format.Name + ".json");
            if (!System.IO.File.Exists(file)) continue;
            seen++;
            string text = System.IO.File.ReadAllText(file);
            var log = new EngineErrorLog();
            OS.AddLogger(log);
            object loaded;
            try { loaded = entry.Load(text); }
            finally { OS.RemoveLogger(log); }
            foreach (var e in log.Entries.Where(e => e.OnMainThread)) problems.Add($"{entry.Format.Name}: reading said \"{e.Message}\"");
            if (loaded == null)
            {
                problems.Add($"{entry.Format.Name}: did not load");
                continue;
            }
            if (FormatOf(text) == entry.Format.Current && entry.ToJson(loaded) != text)
                problems.Add($"{entry.Format.Name}: format {entry.Format.Current} unchanged, but it writes back differently (raise its number and add a migration if the change is meant)\n"
                             + $"  read:    {Clip(text)}\n  written: {Clip(entry.ToJson(loaded))}");
        }
        Assert.True(seen > 0, $"no JSON fixtures for {version}");
        Assert.True(problems.Count == 0, $"JSON files {version} wrote:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// A file of an older format keeps every value it held through the migrations: each scalar value in the old file
    /// (a name, a number, a flag, an enum member) is still somewhere in what the current code writes after reading it.
    /// A migration that renames or moves a key keeps its values and passes; one that forgets a key, or a reader that
    /// skips an entry it no longer understands, fails, unless the key is listed in
    /// <see cref="SavedSchemaChanges.MigratedJsonKeys"/> with the reason its values may change.
    /// </summary>
    [Fact]
    public void Older_json_files_keep_every_value_through_the_migrations()
    {
        var problems = new List<string>();
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null && e.ToJson != null))
        {
            foreach (var (from, text, format) in FixturesOf(entry.Format).Where(x => x.Format < entry.Format.Current))
            {
                var loaded = entry.Load(text);
                if (loaded == null)
                {
                    problems.Add($"{entry.Format.Name} ({from}, format {format}): did not load");
                    continue;
                }
                var kept = Leaves(JsonNode.Parse(entry.ToJson(loaded)), entry.Format.Name).GroupBy(l => l.Value).ToDictionary(g => g.Key, g => g.Count());
                foreach (var held in Leaves(JsonNode.Parse(text), entry.Format.Name).GroupBy(l => l.Value))
                {
                    int had = held.Count(), has = kept.GetValueOrDefault(held.Key);
                    if (has < had) problems.Add($"{entry.Format.Name} ({from}, format {format}): {held.First().Where} = {held.Key} is lost after reading ({had} in the file, {has} written back)");
                }
            }
        }
        Assert.True(problems.Count == 0, "Values an older JSON file held that the current code drops:\n" + string.Join("\n", problems));
    }

    // Every scalar of a JSON tree, as canonical text with the key path it was found at; "format" and the keys a
    // migration is allowed to change are left out.
    private static List<(string Value, string Where)> Leaves(JsonNode node, string format)
    {
        var found = new List<(string, string)>();
        void Walk(JsonNode n, string where, string key)
        {
            if (key == "format" && where == "format") return;
            if (key != null && SavedSchemaChanges.MigratedJsonKeys.ContainsKey((format, key))) return;
            switch (n)
            {
                case null: return;
                case JsonObject o:
                    foreach (var (k, v) in o) Walk(v, where.Length == 0 ? k : where + "." + k, k);
                    break;
                case JsonArray a:
                    for (int i = 0; i < a.Count; i++) Walk(a[i], $"{where}[{i}]", null);
                    break;
                case JsonValue v:
                    string text = v.TryGetValue(out double d) ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                        : v.TryGetValue(out bool b) ? (b ? "true" : "false")
                        : v.ToJsonString();
                    found.Add((text, where));
                    break;
            }
        }
        Walk(node, "", null);
        return found;
    }

    private static string Clip(string text) => text.Length <= 400 ? text : text[..400] + "...";

    /// <summary>
    /// A file of a newer format than this version reads is refused, not guessed at, and a save over it keeps it (as
    /// &lt;file&gt;.format&lt;N&gt;.bak): running an older build never destroys what a newer one saved. A damaged file is kept
    /// the same way (&lt;file&gt;.unreadable.bak). Saving the same thing again adds no backup.
    /// </summary>
    [Fact]
    public void A_file_this_version_cannot_read_is_refused_and_kept_when_saved_over()
    {
        string folder = ProjectSettings.GlobalizePath("user://gei_compat/newer");
        System.IO.Directory.CreateDirectory(folder);
        var problems = new List<string>();
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null && e.Save != null))
        {
            var f = entry.Format;
            var current = FixturesOf(f).LastOrDefault(x => x.Format == f.Current);
            Assert.True(current.Text != null, $"{f.Name}: no fixture of format {f.Current}");
            var newer = JsonNode.Parse(current.Text)!.AsObject();
            newer["format"] = f.Current + 1;
            newer["from_the_future"] = true;
            string newerText = newer.ToJsonString();

            var log = new EngineErrorLog();
            OS.AddLogger(log);
            try
            {
                if (entry.Load(newerText) != null) problems.Add($"{f.Name}: format {f.Current + 1} loaded");

                foreach (var (existing, backupSuffix) in new[] { (newerText, $".format{f.Current + 1}.bak"), ("{ damaged", ".unreadable.bak") })
                {
                    string path = System.IO.Path.Combine(folder, f.Name + ".json");
                    foreach (var old in System.IO.Directory.GetFiles(folder, f.Name + ".json*")) System.IO.File.Delete(old);
                    System.IO.File.WriteAllText(path, existing);
                    var saved = entry.Save(entry.Load(current.Text), path);
                    if (saved != Error.Ok) problems.Add($"{f.Name}: saving over it failed ({saved})");
                    string backup = path + backupSuffix;
                    if (!System.IO.File.Exists(backup)) problems.Add($"{f.Name}: saving over {Describe(existing)} kept no {backupSuffix}");
                    else if (System.IO.File.ReadAllText(backup) != existing) problems.Add($"{f.Name}: {backupSuffix} does not hold what was there");
                    if (entry.Load(System.IO.File.ReadAllText(path)) == null) problems.Add($"{f.Name}: the saved file does not load");

                    // Saving again keeps the first backup as it is (what is there now is this version's own file).
                    entry.Save(entry.Load(current.Text), path);
                    if (System.IO.File.Exists(backup) && System.IO.File.ReadAllText(backup) != existing) problems.Add($"{f.Name}: a second save replaced {backupSuffix}");
                }
            }
            finally { OS.RemoveLogger(log); }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// Review finding B4: an older build saving over newer files again and again keeps every one of them, not just the
    /// first. A newer file is kept in a free backup when a different one has the name already; the same text is not kept
    /// twice; a file older than the format reads is kept too; and when every backup name is taken the save is refused and
    /// the file left as it is.
    /// </summary>
    [Fact]
    public void Saving_over_newer_files_again_keeps_every_one()
    {
        string folder = ProjectSettings.GlobalizePath("user://gei_compat/backups");
        System.IO.Directory.CreateDirectory(folder);
        var problems = new List<string>();
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null && e.Save != null))
        {
            var f = entry.Format;
            var current = FixturesOf(f).Last(x => x.Format == f.Current);
            string Newer(string marker)
            {
                var root = JsonNode.Parse(current.Text)!.AsObject();
                root["format"] = f.Current + 1;
                root["from_the_future"] = marker;
                return root.ToJsonString();
            }
            string path = System.IO.Path.Combine(folder, f.Name + ".json");
            string stem = $"{path}.format{f.Current + 1}";
            void Clear() { foreach (var old in System.IO.Directory.GetFiles(folder, f.Name + ".json*")) System.IO.File.Delete(old); }
            Error SaveOver(string existing)
            {
                System.IO.File.WriteAllText(path, existing);
                return entry.Save(entry.Load(current.Text), path);
            }
            string Held(string file) => System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file) : null;

            var log = new EngineErrorLog();
            OS.AddLogger(log);
            try
            {
                Clear();
                string first = Newer("first"), second = Newer("second");
                SaveOver(first);
                SaveOver(second);
                if (Held(stem + ".bak") != first) problems.Add($"{f.Name}: the first newer file is not in {stem}.bak");
                if (Held(stem + ".2.bak") != second) problems.Add($"{f.Name}: the second newer file was not kept (.2.bak)");

                SaveOver(second);   // the same text again: kept already, no third backup
                if (System.IO.File.Exists(stem + ".3.bak")) problems.Add($"{f.Name}: the same newer file was kept twice");

                // Every name taken by a different backup: refused, and the newer file is left as it is.
                Clear();
                for (int n = 1; n <= SavedJsonFormat.MaxBackups; n++)
                    System.IO.File.WriteAllText(n == 1 ? stem + ".bak" : $"{stem}.{n}.bak", Newer("kept " + n));
                string last = Newer("last");
                if (SaveOver(last) == Error.Ok) problems.Add($"{f.Name}: saved with every backup name taken");
                if (Held(path) != last) problems.Add($"{f.Name}: the newer file was overwritten though it could not be kept");

                // A file older than the format reads is kept the same way.
                if (f.Oldest > 0)
                {
                    Clear();
                    var old = JsonNode.Parse(current.Text)!.AsObject();
                    old["format"] = f.Oldest - 1;
                    string oldText = old.ToJsonString();
                    SaveOver(oldText);
                    if (Held($"{path}.format{f.Oldest - 1}.bak") != oldText) problems.Add($"{f.Name}: a file too old to read was not kept");
                }
                Clear();
            }
            finally { OS.RemoveLogger(log); }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static string Describe(string text) => text.StartsWith('{') && text.Contains("from_the_future") ? "a newer file" : "a damaged file";

    /// <summary>A file that is a format's current number goes through the migrations of none, one written as 1.0 (GDScript's JSON) too.</summary>
    [Fact]
    public void Format_numbers_written_as_floats_are_read()
    {
        foreach (var entry in SavedJsonFormats.All.Where(e => e.Load != null))
        {
            var current = FixturesOf(entry.Format).LastOrDefault(x => x.Format == entry.Format.Current);
            var root = JsonNode.Parse(current.Text)!.AsObject();
            root["format"] = (double)entry.Format.Current;
            Assert.True(entry.Format.Read(root.ToJsonString(), out _, out int written, out var problem) == SavedJsonStatus.Read, $"{entry.Format.Name}: {problem}");
            Assert.Equal(entry.Format.Current, written);
        }
    }

    /// <summary>
    /// The migration chain itself, on a made-up format: an old file goes through each step in order and ends at the
    /// current number; one with no number is the unnumbered format; one older than the oldest or newer than the current
    /// is refused, saying which.
    /// </summary>
    [Fact]
    public void Migrations_run_in_order_from_the_number_a_file_has()
    {
        var format = new SavedJsonFormat("thing", "a thing", current: 4, oldest: 2, unnumbered: 2, requiredKey: "items",
            new Dictionary<int, Action<JsonObject>>
            {
                [2] = root => root["steps"] = (string)root["steps"] + "2",
                [3] = root => root["steps"] = (string)root["steps"] + "3",
            });
        Assert.Equal(SavedJsonStatus.Read, format.Read("{\"format\": 2, \"items\": [], \"steps\": \"\"}", out var root, out int written, out _));
        Assert.Equal(2, written);
        Assert.Equal("23", (string)root["steps"]);
        Assert.Equal(4, (int)root["format"]);
        Assert.Equal(SavedJsonStatus.Read, format.Read("{\"format\": 3, \"items\": [], \"steps\": \"\"}", out root, out _, out _));
        Assert.Equal("3", (string)root["steps"]);
        Assert.Equal(SavedJsonStatus.Read, format.Read("{\"items\": [], \"steps\": \"\"}", out root, out written, out _));
        Assert.Equal((2, "23"), (written, (string)root["steps"]));
        Assert.Equal(SavedJsonStatus.TooOld, format.Read("{\"format\": 1, \"items\": []}", out _, out _, out _));
        Assert.Equal(SavedJsonStatus.Newer, format.Read("{\"format\": 5, \"items\": []}", out _, out written, out var problem));
        Assert.Equal(5, written);
        Assert.Contains("format 5 is not supported", problem);
        Assert.Equal(SavedJsonStatus.NotThisFormat, format.Read("{\"format\": 4}", out _, out _, out _));
        Assert.Equal(SavedJsonStatus.NotThisFormat, format.Read("{\"format\": 4, \"items\": [], \"items\": []}", out _, out _, out _));
        Assert.Equal(SavedJsonStatus.NotThisFormat, format.Read("[]", out _, out _, out _));
        Assert.Equal(SavedJsonStatus.NotJson, format.Read("{", out _, out _, out _));
        Assert.Equal(SavedJsonStatus.NotJson, format.Read(null, out _, out _, out _));
    }

    /// <summary>A recorded tick with a negative delta is read as a tick in which no time passed, with a warning.</summary>
    [Theory]
    [InlineData("-1")]
    [InlineData("-1e300")]
    public void A_negative_tick_delta_is_read_as_zero(string delta)
    {
        var recording = InputRecording.FromJson($"{{\"format\": 3, \"ticks\": [{{\"dt\": 0.5}}, {{\"dt\": {delta}}}, {{\"dt\": 0.25}}]}}");
        Assert.NotNull(recording);
        Assert.Equal(new[] { 0.5, 0.0, 0.25 }, recording.Ticks.Select(t => t.Delta));
    }

    /// <summary>A file larger than <see cref="TextFiles.MaxReadBytes"/> is not read into memory.</summary>
    [Fact]
    public void A_file_too_large_to_be_a_saved_file_is_not_read()
    {
        string path = ProjectSettings.GlobalizePath("user://gei_compat/huge.json");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        try
        {
            using (var file = System.IO.File.Create(path)) file.SetLength(TextFiles.MaxReadBytes + 1);   // sparse: no disk used
            Assert.Equal(Error.OutOfMemory, TextFiles.Read(path, out var text));
            Assert.Null(text);
            InputProfile.Load(path, null, out var status);
            Assert.Equal(ProfileLoadStatus.Unreadable, status);
            Assert.Null(InputRecording.Load(path));
        }
        finally { System.IO.File.Delete(path); }
    }
}
