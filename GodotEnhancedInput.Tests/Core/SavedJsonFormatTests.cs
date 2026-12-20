using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// Every saved JSON format the plugin reads back starts with the same envelope check (SavedJsonFormat.Open): JSON, an
/// object of that kind with no repeated key, and a whole format number this version reads. A file that fails it is no
/// file of that kind: null, nothing half-read. Before, touch layouts and profiler traces read any format number (a
/// layout saved by a later version, or <c>{}</c>, loaded as a layout) and a recording without one was taken as format 1.
/// </summary>
[Collection("Godot")]
public sealed class SavedJsonFormatTests
{
    // name, the smallest valid file of the current format, and its reader (true when it read a file).
    private static readonly (string Name, SavedJsonFormat Format, string Valid, Func<string, bool> Reads)[] Formats =
    [
        ("profile", SavedJsonFormats.Profile, "{\"format\": 1}", text => InputProfile.FromJson(text) != null),
        ("recording", SavedJsonFormats.Recording, "{\"format\": 3, \"ticks\": []}", text => InputRecording.FromJson(text) != null),
        ("touch layout", SavedJsonFormats.TouchLayout, "{\"format\": 1}", text => TouchLayout.FromJson(text) != null),
        ("profiler trace", SavedJsonFormats.ProfilerTrace, "{\"format\": 2, \"frames\": []}", text => InputProfiler.FromJson(text) != null),
    ];

    public static TheoryData<string> Names() => new(Formats.Select(f => f.Name));

    private static (string Name, SavedJsonFormat Format, string Valid, Func<string, bool> Reads) Of(string name) => Formats.Single(f => f.Name == name);

    // The valid file with its format number replaced by another JSON value (null: the key left out).
    private static string WithFormat(string valid, string format)
    {
        int start = valid.IndexOf("\"format\": ", StringComparison.Ordinal);
        int end = valid.IndexOfAny([',', '}'], start);
        return format == null
            ? valid.Remove(start, end - start + (valid[end] == ',' ? 1 : 0)).Replace("{ ", "{", StringComparison.Ordinal)
            : valid[..start] + "\"format\": " + format + valid[end..];
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_current_format_is_read_also_written_as_a_float(string name)
    {
        var f = Of(name);
        Assert.Equal(f.Format.Current, f.Format.Oldest);   // no format has a readable older number yet (compatibility starts at rc.1)
        Assert.True(f.Reads(f.Valid));
        Assert.True(f.Reads(WithFormat(f.Valid, f.Format.Current + ".0")), "GDScript's JSON writes whole numbers as floats");
        Assert.True(f.Reads(f.Valid.Replace("{", "{\"a key a later version adds\": [1, {\"x\": 2}], ", StringComparison.Ordinal)), "unknown keys are ignored");
        Assert.Equal(SavedJsonStatus.Ok, f.Format.Open(f.Valid, out _, out int format, out _));
        Assert.Equal(f.Format.Current, format);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void A_file_of_another_format_or_without_one_is_refused(string name)
    {
        var f = Of(name);
        var cases = new (string Format, SavedJsonStatus Status)[]
        {
            (null, SavedJsonStatus.NoFormat),
            ("\"1\"", SavedJsonStatus.NoFormat),
            ("1.5", SavedJsonStatus.NoFormat),
            ("1e30", SavedJsonStatus.NoFormat),
            ("null", SavedJsonStatus.NoFormat),
            ("[1]", SavedJsonStatus.NoFormat),
            ("true", SavedJsonStatus.NoFormat),
            ("0", SavedJsonStatus.Older),
            ("-1", SavedJsonStatus.Older),
            ((f.Format.Current + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), SavedJsonStatus.Newer),
            ("99", SavedJsonStatus.Newer),
        };
        if (f.Format.Current > 1) cases = [.. cases, ((f.Format.Current - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), SavedJsonStatus.Older)];
        foreach (var (format, status) in cases)
        {
            string text = WithFormat(f.Valid, format);
            Assert.False(f.Reads(text), $"{name} read with format {format ?? "(none)"}: {text}");
            Assert.Equal(status, f.Format.Open(text, out var root, out _, out var problem));
            Assert.Null(root);
            Assert.False(string.IsNullOrEmpty(problem));
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void A_file_that_is_no_JSON_object_of_its_kind_is_refused(string name)
    {
        var f = Of(name);
        var cases = new (string Text, SavedJsonStatus Status)[]
        {
            ("", SavedJsonStatus.NotJson),
            ("   ", SavedJsonStatus.NotJson),
            ("{", SavedJsonStatus.NotJson),
            (f.Valid[..^1], SavedJsonStatus.NotJson),
            ("﻿" + f.Valid, SavedJsonStatus.NotJson),
            (f.Valid + " trailing", SavedJsonStatus.NotJson),
            ("// a comment\n" + f.Valid, SavedJsonStatus.NotJson),
            (f.Valid.Replace("}", ",}", StringComparison.Ordinal), SavedJsonStatus.NotJson),
            ("null", SavedJsonStatus.NotThisKind),
            ("[" + f.Valid + "]", SavedJsonStatus.NotThisKind),
            ("12", SavedJsonStatus.NotThisKind),
            ("{}", SavedJsonStatus.NoFormat),
            (f.Valid.Replace("{", "{\"format\": " + f.Format.Current + ", ", StringComparison.Ordinal), SavedJsonStatus.RepeatedKey),
            (new string('[', 70) + new string(']', 70), SavedJsonStatus.NotJson),
        };
        foreach (var (text, status) in cases)
        {
            Assert.False(f.Reads(text), $"{name} read: {text}");
            Assert.Equal(status, f.Format.Open(text, out _, out _, out _));
        }
        if (f.Format.RequiredKey is { } key)
        {
            string without = WithFormat("{\"format\": 0}", f.Format.Current.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.False(f.Reads(without), $"{name} read without \"{key}\"");
            Assert.Equal(SavedJsonStatus.NotThisKind, f.Format.Open(without, out _, out _, out _));
        }
    }

    [Fact]
    public void A_profile_says_why_it_was_refused_as_before()
    {
        var warnings = new List<string>();
        Assert.Null(InputProfile.FromJson("{\"format\": 99}", warnings));
        Assert.Null(InputProfile.FromJson("{\"format\": 1, \"format\": 1}", warnings));
        Assert.Null(InputProfile.FromJson("{\"name\": \"x\"}", warnings));
        Assert.Equal(
            [
                $"profile format 99 is not supported (this version reads up to {InputProfile.FormatVersion})",
                "not an input profile (a key is repeated)",
                "not an input profile (no format number)",
            ],
            warnings);
    }

    [Fact]
    public void A_profile_override_id_given_twice_keeps_its_last_entry_and_says_so()
    {
        // The entries as the profile writes them, then the first id given again.
        static System.Text.Json.Nodes.JsonObject Entry(string id, InputSource source)
        {
            var p = new InputProfile();
            p.SetOverride(id, source);
            return (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(p.ToJson())!["overrides"]![0]!.DeepClone();
        }
        static string Profile(params System.Text.Json.Nodes.JsonObject[] entries)
            => new System.Text.Json.Nodes.JsonObject { ["format"] = 1, ["overrides"] = new System.Text.Json.Nodes.JsonArray(entries) }.ToJsonString();
        static InputSource Override(InputProfile p, string id) => p.TryGetOverride(id, out var source) ? source : null;

        var warnings = new List<string>();
        var profile = InputProfile.FromJson(Profile(Entry("act_jump", InputSource.ForKey(Key.J)), Entry("act_fire", InputSource.ForKey(Key.F)), Entry("act_jump", InputSource.ForKey(Key.K))), warnings);
        Assert.NotNull(profile);
        Assert.Equal(Key.K, Override(profile, "act_jump")?.Key);
        Assert.Equal(Key.F, Override(profile, "act_fire")?.Key);
        Assert.Equal(["'act_jump' is repeated; its last entry is used"], warnings);

        // A later entry that cannot be read is skipped as before: the earlier one stays, and only the skip is reported.
        warnings.Clear();
        var broken = Entry("act_jump", InputSource.ForKey(Key.K));
        broken["source"] = new System.Text.Json.Nodes.JsonObject { ["kind"] = "Teleporter" };
        profile = InputProfile.FromJson(Profile(Entry("act_jump", InputSource.ForKey(Key.J)), broken), warnings);
        Assert.Equal(Key.J, Override(profile!, "act_jump")?.Key);
        var warning = Assert.Single(warnings);
        Assert.StartsWith("skipped 'act_jump'", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_profile_load_changes_nothing_the_user_has()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-failed-load-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.Settings.SetValue("sensitivity", 0.25);
            string name = user.Profiles.Current.Name;
            foreach (var text in new[]
            {
                "{\"format\": 99, \"name\": \"x\", \"settings\": {\"sensitivity\": 0.9}}",
                "{\"format\": 0, \"name\": \"x\", \"settings\": {\"sensitivity\": 0.9}}",
                "{\"name\": \"x\", \"settings\": {\"sensitivity\": 0.9}}",
                "{\"format\": 1, \"name\": \"x\", \"settings\": {\"sensitivity\": 0.9",
                "{\"format\": 1, \"name\": \"x\", \"settings\": {\"sensitivity\": 0.9}, \"settings\": {}}",
            })
            {
                string path = System.IO.Path.Combine(folder, "p.json");
                System.IO.File.WriteAllText(path, text);
                Assert.NotEqual(ProfileLoadStatus.Loaded, user.Profiles.Load(path));
                Assert.Equal(0.25, user.Settings.GetValue("sensitivity", -1.0));
                Assert.Equal(name, user.Profiles.Current.Name);
            }
        }
        finally
        {
            host.Free();
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    // A profiler trace read back keeps the event arrival counts it was saved with (PR 95 ca8581df; before, they were
    // dropped, so a trace loaded and saved again said no event had arrived).
    [Fact]
    public void A_profiler_trace_read_back_keeps_its_arrival_counts()
    {
        string text = "{\"format\":2,\"arrivals\":[{\"device\":\"keyboard\",\"count\":5,\"average_per_second\":139.66,\"kind\":\"measured_event_arrival\"},"
                      + "{\"device\":7,\"count\":1},{\"device\":\"pad\",\"count\":-3,\"average_per_second\":-1}],\"frames\":[]}";
        var profiler = InputProfiler.FromJson(text);
        Assert.NotNull(profiler);
        Assert.Equal(new[] { "keyboard", "pad" }, profiler.Arrivals.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var keyboard = profiler.Arrivals["keyboard"];
        Assert.Equal((5L, 139.66), (keyboard.Count, keyboard.AverageRate));
        Assert.Equal((0L, 0.0), (profiler.Arrivals["pad"].Count, profiler.Arrivals["pad"].AverageRate));   // nonsense reads as nothing counted
        Assert.Contains("\"device\":\"keyboard\",\"count\":5,\"average_per_second\":139.66", profiler.ToJson().Replace(" ", "").Replace("\n", ""));
        keyboard.Add(1_000_000);   // counting again goes on from the count read, and the rate is measured again
        Assert.Equal(6L, keyboard.Count);
        Assert.NotEqual(139.66, keyboard.AverageRate);
    }
}
