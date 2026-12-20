using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// The files released versions really saved still load in the current code, with the values they hold. Each folder
/// under Compatibility/Fixtures was written by that version's own code (tools/compat/capture-fixtures.sh): its saved
/// schema, one file per resource and node type with every stored property set, and one file of each JSON format.
/// Nothing in these tests names a type or property: a type, property or enum number added to the plugin is covered by
/// the next capture, and one that goes away fails here until <see cref="SavedSchemaChanges"/> says what happened to it
/// and the code still reads it.
/// </summary>
[Collection("Godot")]
public partial class ReleasedCompatibilityTests
{
    // The project folder, without asking Godot: theory data is listed before the engine starts.
    internal static string Root => typeof(ReleasedCompatibilityTests).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>()
        .First(a => a.Key == "GodotProjectDir").Value;

    internal static string FixturesFolder => System.IO.Path.Combine(Root, "GodotEnhancedInput.Tests", "Compatibility", "Fixtures");

    /// <summary>Every captured version, oldest first.</summary>
    public static TheoryData<string> Versions() => new(VersionNames());

    /// <summary>
    /// The name that stands for the code under test: its fixtures are captured into a temporary folder on first use,
    /// so every check below also runs on what the current code saves (a property that does not load back, a JSON
    /// format that does not write back the same) before any release is captured.
    /// </summary>
    internal const string Current = "current";

    /// <summary>Every captured release, oldest first, then <see cref="Current"/>.</summary>
    internal static List<string> VersionNames()
    {
        var names = System.IO.Directory.Exists(FixturesFolder)
            ? System.IO.Directory.GetDirectories(FixturesFolder).Select(System.IO.Path.GetFileName).ToList()
            : new List<string>();
        names.Sort(StringComparer.Ordinal);
        names.Add(Current);
        return names;
    }

    private static readonly Lazy<string> CurrentFolder = new(() =>
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-current-fixtures-{System.Environment.ProcessId}");
        if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, recursive: true);
        FixtureCapture.CaptureInto(folder);
        return folder;
    });

    /// <summary>The folder holding a version's fixtures.</summary>
    internal static string FolderOf(string version) => version == Current ? CurrentFolder.Value : System.IO.Path.Combine(FixturesFolder, version);

    private static List<SavedSchema.SavedType> ReleasedSchema(string version)
        => SavedSchema.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(FolderOf(version), "schema.txt")));

    private static Dictionary<string, SavedSchema.SavedType> CurrentSchema()
        => SavedSchema.Read().ToDictionary(t => t.Name);

    // ---- the current schema ---------------------------------------------------------------------------------------

    /// <summary>
    /// The saved schema of the current code matches Compatibility/SavedSchema.txt, so every change to what a file
    /// holds shows up in review as a diff of that file. Rewrite it with GEI_WRITE_API=1.
    /// </summary>
    [Fact]
    public void Current_saved_schema_matches_the_snapshot()
    {
        string path = System.IO.Path.Combine(Root, "GodotEnhancedInput.Tests", "Compatibility", "SavedSchema.txt");
        string text = "# What a saved file of the add-on can hold. Generated (GEI_WRITE_API=1 dotnet run ...): do not edit by hand.\n"
                      + SavedSchema.Write(SavedSchema.Read()) + JsonFormatLines();
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1") System.IO.File.WriteAllText(path, text);
        string stored = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).ReplaceLineEndings("\n") : "";
        Assert.True(stored == text,
            "The saved schema changed (a stored property, enum number, script path or uid). Rewrite "
            + "GodotEnhancedInput.Tests/Compatibility/SavedSchema.txt with GEI_WRITE_API=1 and review the diff; "
            + "ReleasedCompatibilityTests then say whether released files still load.\n" + FirstDifference(stored, text));
    }

    // The JSON formats, so a format number that changes shows in the same diff.
    private static string JsonFormatLines()
    {
        var text = new System.Text.StringBuilder();
        foreach (var format in SavedJsonFormats.All)
            text.Append($"json {format.Name} format {format.Current} reads {format.Oldest}-{format.Current}\n");
        // Exports the plugin writes and never reads: their format numbers, from what they write.
        text.Append($"json input capture format {FormatOf(new InputCapture().ToJson())} (written only)\n");
        text.Append($"json diagnostics report format {FormatOf(DiagnosticsReport.Capture().ToJson())} (written only)\n");
        return text.ToString();
    }

    private static int FormatOf(string json) => System.Text.Json.Nodes.JsonNode.Parse(json)!["format"]!.GetValue<int>();

    private static string FirstDifference(string expected, string actual)
    {
        var a = expected.Split('\n');
        var b = actual.Split('\n');
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            string x = i < a.Length ? a[i] : "<end>", y = i < b.Length ? b[i] : "<end>";
            if (x != y) return $"line {i + 1}: snapshot '{x}', code '{y}'";
        }
        return "";
    }

    // ---- what each release saved ------------------------------------------------------------------------------------

    /// <summary>
    /// Every script a release saved files with still loads from that path (a file saved at run time names its scripts
    /// by path only) and its uid still names a script (a file the editor saved names them by uid first). A class that
    /// was renamed or moved keeps a script at its old path that loads as the new class, and keeps its old uid.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_scripts_still_load_by_path_and_uid(string version)
    {
        var uids = AllScriptUids();
        var problems = new List<string>();
        foreach (var type in ReleasedSchema(version))
        {
            if (!Godot.FileAccess.FileExists(type.Script) || ResourceLoader.Load<Script>(type.Script) is not CSharpScript)
                problems.Add($"{type.Name}: {type.Script} no longer loads (keep a script at the old path)");
            if (!string.IsNullOrEmpty(type.Uid) && !uids.ContainsKey(type.Uid))
                problems.Add($"{type.Name}: its uid {type.Uid} is no longer any script's (keep the old .cs.uid beside the renamed script)");
        }
        Assert.True(problems.Count == 0, $"Files saved by {version} would not find these scripts:\n" + string.Join("\n", problems));
    }

    /// <summary>Every uid in a .cs.uid file of the add-on, with the script it names.</summary>
    internal static Dictionary<string, string> AllScriptUids()
    {
        var uids = new Dictionary<string, string>();
        string addon = System.IO.Path.Combine(Root, "addons", "godot_enhanced_input");
        foreach (var file in System.IO.Directory.EnumerateFiles(addon, "*.cs.uid", System.IO.SearchOption.AllDirectories))
            uids[System.IO.File.ReadAllText(file).Trim()] = file[..^4];
        return uids;
    }

    /// <summary>
    /// Every property a release stored is still read: the current class stores it under the same name, or under a new
    /// name listed in <see cref="SavedSchemaChanges.RenamedProperties"/> and read under the old one by the class's
    /// <c>_Set</c>, or it is listed in <see cref="SavedSchemaChanges.DroppedProperties"/>. Its Godot type is the same.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_properties_are_still_read(string version)
    {
        var current = CurrentSchema();
        var problems = new List<string>();
        foreach (var released in ReleasedSchema(version))
        {
            string typeName = SavedSchemaChanges.CurrentType(released.Name);
            if (!current.TryGetValue(typeName, out var now))
            {
                problems.Add($"{released.Name}: the class is gone (list it in SavedSchemaChanges.RenamedTypes, keeping a script at {released.Script})");
                continue;
            }
            var props = now.Properties.ToDictionary(p => p.Name);
            foreach (var p in released.Properties)
            {
                if (SavedSchemaChanges.DroppedProperties.ContainsKey((typeName, p.Name))) continue;
                string name = SavedSchemaChanges.CurrentProperty(typeName, p.Name);
                if (!props.TryGetValue(name, out var stored))
                {
                    problems.Add($"{typeName}.{p.Name}: no longer stored (rename: list it in RenamedProperties and read the old name in _Set; else DroppedProperties with a reason)");
                    continue;
                }
                if (stored.Type != p.Type) problems.Add($"{typeName}.{name}: saved as {p.Type}, now {stored.Type}");
                if (name != p.Name && !SetReads(typeName, p.Name, p.Type))
                    problems.Add($"{typeName}.{p.Name}: renamed to {name}, but _Set does not read the old name");
            }
        }
        Assert.True(problems.Count == 0, $"Properties {version} saved that the current code drops:\n" + string.Join("\n", problems));
    }

    // Whether the class's _Set takes the property under its old name (what Godot calls for a stored name the class
    // does not list).
    private static bool SetReads(string typeName, string property, Variant.Type type)
    {
        var clr = SavedSchema.SavedTypes().First(t => t.Name == typeName);
        var obj = (GodotObject)Activator.CreateInstance(clr);
        try { return obj._Set(property, SampleOf(type)); }
        finally { SavedSchema.Free(obj); }
    }

    private static Variant SampleOf(Variant.Type type) => type switch
    {
        Variant.Type.Bool => true,
        Variant.Type.Int => 1,
        Variant.Type.Float => 1.0,
        Variant.Type.String => "x",
        Variant.Type.StringName => new StringName("x"),
        Variant.Type.PackedStringArray => new[] { "x" },
        Variant.Type.Array => new Godot.Collections.Array(),
        Variant.Type.Dictionary => new Godot.Collections.Dictionary(),
        _ => default,
    };

    /// <summary>
    /// Every enum number a release stored still means what it meant. Godot saves an exported enum or flags property by
    /// number, so a number that is gone, or a name that moved to another number, changes what old files say. A member
    /// renamed in place is fine once listed in <see cref="SavedSchemaChanges.RenamedEnumMembers"/>.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_enum_numbers_keep_their_meaning(string version)
    {
        var current = CurrentSchema();
        var problems = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var released in ReleasedSchema(version))
        {
            if (!current.TryGetValue(SavedSchemaChanges.CurrentType(released.Name), out var now)) continue;
            var props = now.Properties.ToDictionary(p => p.Name);
            foreach (var p in released.Properties)
            {
                if (p.EnumValues.Count == 0 || !props.TryGetValue(SavedSchemaChanges.CurrentProperty(now.Name, p.Name), out var stored)) continue;
                foreach (var (number, name) in p.EnumValues)
                {
                    if (!stored.EnumValues.TryGetValue(number, out var nowName))
                    {
                        problems.Add($"{now.Name}.{stored.Name}: {number} ({name}) is no longer a value");
                        continue;
                    }
                    if (nowName == name || SavedSchemaChanges.RenamedEnumMembers.Contains((name, nowName))) continue;
                    var moved = stored.EnumValues.FirstOrDefault(v => v.Value == name);
                    problems.Add(moved.Value == name
                        ? $"{now.Name}.{stored.Name}: {name} moved from {number} to {moved.Key} (old files now read {nowName})"
                        : $"{now.Name}.{stored.Name}: {number} was {name}, now {nowName} (a rename: list (\"{name}\", \"{nowName}\") in RenamedEnumMembers)");
                }
            }
        }
        Assert.True(problems.Count == 0, $"Enum numbers {version} saved that mean something else now:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// Every property a release stored keeps its default value. Godot leaves a property with its default out of the
    /// file, so a file saved with the default reads whatever the default is now: changing one changes every such file
    /// (and every action, trigger or modifier that was never edited) without a diff in it. A default changed on purpose
    /// is listed in <see cref="SavedSchemaChanges.ChangedDefaults"/> with why old files may change.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_defaults_are_unchanged(string version)
    {
        var current = CurrentSchema();
        var problems = new List<string>();
        foreach (var released in ReleasedSchema(version))
        {
            if (!current.TryGetValue(SavedSchemaChanges.CurrentType(released.Name), out var now)) continue;
            var props = now.Properties.ToDictionary(p => p.Name);
            foreach (var p in released.Properties)
            {
                if (p.Default == null || !props.TryGetValue(SavedSchemaChanges.CurrentProperty(now.Name, p.Name), out var stored)) continue;
                if (SavedSchemaChanges.ChangedDefaults.ContainsKey((now.Name, stored.Name))) continue;
                if (RenameTypesIn(stored.Default ?? "") != RenameTypesIn(p.Default))
                    problems.Add($"{now.Name}.{stored.Name}: default was {p.Default}, now {stored.Default} (files saved with the old default now read the new one)");
            }
        }
        Assert.True(problems.Count == 0, $"Defaults {version} saved files rely on that changed:\n" + string.Join("\n", problems));
    }

    // ---- the files themselves ------------------------------------------------------------------------------------

    /// <summary>
    /// Every resource and scene a release saved at run time (scripts named by path) loads as the right class, without an
    /// error or warning, and holds the values it was saved with.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_files_saved_at_run_time_load_with_their_values(string version) => LoadEvery(version, byUid: false);

    /// <summary>
    /// The same files as the editor saves them (each script named by uid, its path a fallback): they load though every
    /// path in them is wrong, so a script can move without breaking a file the editor saved.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_files_saved_by_the_editor_load_by_uid(string version) => LoadEvery(version, byUid: true);

    private static void LoadEvery(string version, bool byUid)
    {
        string folder = FolderOf(version);
        var schema = ReleasedSchema(version).ToDictionary(t => t.Script);
        var expected = ReadValues(System.IO.Path.Combine(folder, "values.txt"));
        string scratch = $"user://gei_compat/{version}/{(byUid ? "uid" : "path")}";
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(scratch));
        var problems = new List<string>();
        int checkedFiles = 0;
        foreach (var sub in new[] { "resources", "scenes" })
        {
            string from = System.IO.Path.Combine(folder, sub);
            if (!System.IO.Directory.Exists(from)) continue;
            foreach (var file in System.IO.Directory.GetFiles(from).OrderBy(f => f, StringComparer.Ordinal))
            {
                string released = System.IO.Path.GetFileNameWithoutExtension(file);
                string text = System.IO.File.ReadAllText(file);
                if (byUid) text = ByUid(text, schema);
                string path = $"{scratch}/{System.IO.Path.GetFileName(file)}";
                System.IO.File.WriteAllText(ProjectSettings.GlobalizePath(path), text);
                checkedFiles++;
                problems.AddRange(LoadOne(path, released, expected.GetValueOrDefault(released) ?? new()));
            }
        }
        Assert.True(checkedFiles > 0, $"no fixtures in {folder}");
        Assert.True(problems.Count == 0,
            $"Files {version} saved{(byUid ? " (scripts by uid)" : "")} that do not load as saved:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// Every scenario a version saved (a configuration with its contexts, bindings, actions, nested sources, modifiers,
    /// triggers and sequence inside it) loads without an error or warning and holds its whole tree of values as saved
    /// (scenarios/&lt;name&gt;.txt): what a single resource per file cannot show, shared and nested sub-resources.
    /// </summary>
    [Theory, MemberData(nameof(Versions))]
    public void Released_scenarios_load_with_their_whole_tree(string version)
    {
        string from = System.IO.Path.Combine(FolderOf(version), "scenarios");
        var files = System.IO.Directory.Exists(from) ? System.IO.Directory.GetFiles(from, "*.tres").OrderBy(f => f, StringComparer.Ordinal).ToList() : new();
        Assert.True(files.Count > 0, $"no scenarios in {from}");
        string scratch = $"user://gei_compat/{version}/scenarios";
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(scratch));
        var problems = new List<string>();
        foreach (var file in files)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(file), path = $"{scratch}/{name}.tres";
            System.IO.File.WriteAllText(ProjectSettings.GlobalizePath(path), System.IO.File.ReadAllText(file));
            var log = new EngineErrorLog();
            OS.AddLogger(log);
            Resource loaded;
            try { loaded = ResourceLoader.Load(path, "", ResourceLoader.CacheMode.IgnoreDeep); }
            finally { OS.RemoveLogger(log); }
            foreach (var entry in log.Entries.Where(e => e.OnMainThread)) problems.Add($"{name}: loading reported \"{entry.Message}\"");
            if (loaded == null)
            {
                problems.Add($"{name}: did not load");
                continue;
            }
            var want = System.IO.File.ReadAllLines(System.IO.Path.ChangeExtension(file, ".txt"));
            var got = SavedTree.Of(loaded);
            for (int i = 0; i < Math.Max(want.Length, got.Count); i++)
            {
                string w = i < want.Length ? want[i] : "(nothing)", g = i < got.Count ? got[i] : "(nothing)";
                if (w == g) continue;
                problems.Add($"{name}: line {i + 1} saved \"{w}\", loaded \"{g}\"");
                break;
            }
            // Which paths reach one shared object (<name>.shared.txt, captured since 2026-12; older folders have none).
            string sharedFile = System.IO.Path.ChangeExtension(file, ".shared.txt");
            if (System.IO.File.Exists(sharedFile))
            {
                var wantShared = System.IO.File.ReadAllLines(sharedFile).Where(l => l.Length > 0).ToList();
                var gotShared = SavedTree.Shared(loaded);
                foreach (var line in wantShared.Except(gotShared)) problems.Add($"{name}: saved as one object, loaded otherwise: {line}");
                foreach (var line in gotShared.Except(wantShared)) problems.Add($"{name}: loaded as one object, saved otherwise: {line}");
            }
        }
        Assert.True(problems.Count == 0, $"Scenarios {version} saved that do not load as saved:\n" + string.Join("\n", problems));
    }

    // Each script reference as the editor writes it: uid="..." with the path after it; the path is made wrong on
    // purpose, so only the uid can find the script.
    private static string ByUid(string text, Dictionary<string, SavedSchema.SavedType> schema)
        => ScriptReference().Replace(text, m =>
        {
            string path = m.Groups["path"].Value;
            string uid = schema.TryGetValue(path, out var type) ? type.Uid : SavedSchema.UidOf(path);
            return string.IsNullOrEmpty(uid) ? m.Value : $"[ext_resource type=\"Script\" uid=\"{uid}\" path=\"res://moved_away/{path[6..]}\"";
        });

    [GeneratedRegex("\\[ext_resource type=\"Script\" path=\"(?<path>res://[^\"]+)\"")]
    private static partial Regex ScriptReference();

    private static List<string> LoadOne(string path, string released, List<(string Property, string Value)> expected)
    {
        var problems = new List<string>();
        string typeName = SavedSchemaChanges.CurrentType(released);
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        GodotObject loaded = null;
        try
        {
            var resource = ResourceLoader.Load(path, "", ResourceLoader.CacheMode.IgnoreDeep);
            loaded = resource is PackedScene scene ? scene.Instantiate() : resource;
        }
        finally { OS.RemoveLogger(log); }
        foreach (var entry in log.Entries.Where(e => e.OnMainThread))
            problems.Add($"{released}: loading reported \"{entry.Message}\"");
        if (loaded == null)
        {
            problems.Add($"{released}: did not load");
            return problems;
        }
        try
        {
            // A stand-in script at a renamed class's old path loads as a subclass of the new one.
            if (loaded.GetType().Name != typeName && loaded.GetType().BaseType?.Name != typeName)
            {
                problems.Add($"{released}: loaded as {loaded.GetType().Name}, not {typeName}");
                return problems;
            }
            var now = SavedValues.Of(loaded).Select(Split).ToDictionary(v => v.Property, v => v.Value);
            foreach (var (property, value) in expected)
            {
                if (SavedSchemaChanges.DroppedProperties.ContainsKey((typeName, property))) continue;
                string name = SavedSchemaChanges.CurrentProperty(typeName, property);
                string want = RenameTypesIn(value);
                // A stand-in at a renamed class's old path counts as the new class (it is one).
                if (!now.TryGetValue(name, out var got)) problems.Add($"{typeName}.{name}: not stored any more");
                else if (RenameTypesIn(got) == want) continue;
                else if (got != want) problems.Add($"{typeName}.{name}: saved {want}, loaded {got}");
            }
        }
        finally
        {
            if (loaded is Node node) node.Free();
        }
        return problems;
    }

    private static string RenameTypesIn(string value)
    {
        foreach (var (old, now) in SavedSchemaChanges.RenamedTypes) value = value.Replace("<" + old + ">", "<" + now + ">", StringComparison.Ordinal);
        return value;
    }

    private static (string Property, string Value) Split(string line)
    {
        int eq = line.IndexOf(" = ", StringComparison.Ordinal);
        return (line[..eq], line[(eq + 3)..]);
    }

    // values.txt: "Type.Property = value" lines, grouped by type.
    private static Dictionary<string, List<(string, string)>> ReadValues(string path)
    {
        var values = new Dictionary<string, List<(string, string)>>();
        foreach (var line in System.IO.File.ReadAllLines(path))
        {
            if (line.Length == 0) continue;
            int dot = line.IndexOf('.');
            var (property, value) = Split(line[(dot + 1)..]);
            string type = line[..dot];
            if (!values.TryGetValue(type, out var list)) values[type] = list = new();
            list.Add((property, value));
        }
        return values;
    }
}
