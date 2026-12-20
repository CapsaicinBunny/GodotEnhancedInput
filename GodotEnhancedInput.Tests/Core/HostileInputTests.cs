using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The trusted-input boundary (SECURITY.md): every loader that reads text a player or a stranger could have written gets
/// a shared hostile corpus and a field-by-field mutation of a valid file, and must return a value or a clean "no" (null,
/// a status, an error) without throwing, in bounded time, with no non-finite number in what it returns. A new public
/// loader fails <see cref="EveryLoader_IsInTheHostileCorpus"/> until it is added here.
/// </summary>
[Collection("Godot")]
public sealed class HostileInputTests
{
    private sealed record Loader(System.Func<string, object> Read, System.Func<string> Seed, System.Action<object> Check, System.Func<string, object> LoadFile = null);

    // Every loader of untrusted text, by "Type.Method", with a valid file to mutate and the invariants of what it returns.
    private static readonly Dictionary<string, Loader> Loaders = new()
    {
        ["InputProfile.FromJson"] = new(t => InputProfile.FromJson(t, new List<string>()), ProfileSeed, CheckProfile, p => InputProfile.Load(p)),
        ["InputRecording.FromJson"] = new(InputRecording.FromJson, RecordingSeed, CheckRecording, InputRecording.Load),
        ["TouchLayout.FromJson"] = new(TouchLayout.FromJson, LayoutSeed, CheckLayout, TouchLayout.LoadJson),
        ["InputProfiler.FromJson"] = new(t => InputProfiler.FromJson(t), () => new InputProfiler().ToJson(), _ => { }),
        ["InputSourceJson.FromJson"] = new(t => InputSourceJson.FromJson(ParseOrNull(t), out _), SourceSeed, _ => { }),
        ["InputSourcePath.ParseOrNull"] = new(InputSourcePath.ParseOrNull, () => "axis2d(key:w, key:s, key:a, key:d)", _ => { }),
        ["BindingEditing.TryParsePath"] = new(t => BindingEditing.TryParsePath(t, out _), () => "key:ctrl + key:s", _ => { }),
        ["BindingEditing.ParseGroups"] = new(t => BindingEditing.ParseGroups(t), () => "keyboard, gamepad", _ => { }),
        ["ControllerDetection.FromXRProfile"] = new(t => ControllerDetection.FromXRProfile(t), () => "/interaction_profiles/valve/index_controller", _ => { }),
    };

    // Public entry points that are not for untrusted text, and why.
    private static readonly Dictionary<string, string> NotLoaders = new()
    {
        ["InputSourcePath.Parse"] = "throws FormatException by contract; ParseOrNull is the entry point for untrusted text",
        ["InputProfile.Load"] = "reads a file, then InputProfile.FromJson (covered through LoadFile)",
        ["InputRecording.Load"] = "reads a file, then InputRecording.FromJson (covered through LoadFile)",
        ["TouchLayout.LoadJson"] = "reads a file, then TouchLayout.FromJson (covered through LoadFile)",
        ["InputProfiler.FrameFromJson"] = "one frame of a trace, read by InputProfiler.FromJson",
        ["CustomPayloads.Read"] = "hands the data to the extension's own reader (ExtensionContractTests covers a throwing one)",
        ["InputGlyphs.LoadGlyph"] = "loads a texture the game ships, through Godot's resource loader; not for untrusted paths",
    };

    // A loader is found by what it looks like, not by a list of names: a public static method that takes text (or a
    // parsed JSON node) first and whose name says it reads (From..., Load..., Parse..., Read..., Import..., Deserialize...,
    // and their Try... forms, which may return a bool with the value in an out parameter).
    private static readonly string[] LoaderPrefixes = { "From", "Load", "Parse", "Read", "Import", "Deserialize", "Decode" };

    private static bool LooksLikeALoader(MethodInfo m)
    {
        string name = m.Name.StartsWith("Try", System.StringComparison.Ordinal) ? m.Name[3..] : m.Name;
        if (!LoaderPrefixes.Any(prefix => name.StartsWith(prefix, System.StringComparison.Ordinal)) && !name.Contains("FromJson", System.StringComparison.Ordinal)) return false;
        if (m.GetParameters() is not { Length: > 0 } p) return false;
        if (p[0].ParameterType != typeof(string) && !typeof(JsonNode).IsAssignableFrom(p[0].ParameterType)) return false;
        if (m.ReturnType == typeof(void) || m.ReturnType == typeof(string)) return false;
        return m.ReturnType != typeof(bool) || p.Any(x => x.IsOut);
    }

    [Fact]
    public void EveryLoader_IsInTheHostileCorpus()
    {
        var found = typeof(InputProfile).Assembly.GetExportedTypes()
            .Where(t => ApiTiers.Of(t) != ApiTier.Unsupported)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(LooksLikeALoader)
            .Select(m => $"{m.DeclaringType.Name}.{m.Name}")
            .ToHashSet();
        var covered = Loaders.Keys.Concat(NotLoaders.Keys).ToHashSet();
        Assert.True(found.SetEquals(covered),
            "Every public loader needs a hostile corpus entry in HostileInputTests (or a reason in NotLoaders).\n" +
            $"Missing: {string.Join(", ", found.Except(covered))}\nStale: {string.Join(", ", covered.Except(found))}");
    }

    // Every saved format with a public reader, by its name in SavedJsonFormats.All, and its loader here.
    private static readonly Dictionary<string, string> SavedFormatLoaders = new()
    {
        ["profile"] = "InputProfile.FromJson",
        ["recording"] = "InputRecording.FromJson",
        ["touch layout"] = "TouchLayout.FromJson",
        ["profiler trace"] = "InputProfiler.FromJson",
    };

    [Fact]
    public void EverySavedFormatWithAReader_IsInTheHostileCorpus()
    {
        var readable = SavedJsonFormats.All.Select(f => f.Name).ToHashSet();   // every format in All is read back
        Assert.True(readable.SetEquals(SavedFormatLoaders.Keys),
            "Every saved format with a reader (SavedJsonFormats.All) needs its loader in SavedFormatLoaders and in the hostile corpus.\n" +
            $"Missing: {string.Join(", ", readable.Except(SavedFormatLoaders.Keys))}\nStale: {string.Join(", ", SavedFormatLoaders.Keys.Except(readable))}");
        Assert.All(SavedFormatLoaders.Values, loader => Assert.True(Loaders.ContainsKey(loader), $"{loader} is not in Loaders"));
    }

    public static IEnumerable<object[]> LoaderCases => Loaders.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(LoaderCases))]
    public void TheHostileCorpus_IsRefusedCleanly(string loader)
    {
        var l = Loaders[loader];
        var problems = new List<string>();
        foreach (var text in Corpus(l.Seed())) Feed(loader, l, text, problems);
        AssertNone(problems);
    }

    [Theory]
    [MemberData(nameof(LoaderCases))]
    public void EveryFieldOfAValidFile_MutatedToHostileValues_IsReadCleanly(string loader)
    {
        var l = Loaders[loader];
        var seed = l.Seed();
        Assert.NotNull(l.Read(seed));   // the seed itself is valid
        if (ParseOrNull(seed) is not { } root) return;   // a path, not JSON
        var problems = new List<string>();
        foreach (var mutated in Mutations(root)) Feed(loader, l, mutated, problems);
        AssertNone(problems);
    }

    [Theory]
    [MemberData(nameof(LoaderCases))]
    public void TheHostileCorpus_ReadFromAFile_IsRefusedCleanly(string loader)
    {
        var l = Loaders[loader];
        if (l.LoadFile == null) return;
        const string path = "user://gei_hostile_input.json";
        try
        {
            Assert.Null(l.LoadFile("user://gei_no_such_file.json"));
            var problems = new List<string>();
            foreach (var text in Corpus(l.Seed()).Take(24))
            {
                using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write)) file.StoreString(text ?? "");
                Feed(loader + " (file)", () => l.LoadFile(path), l.Check, text, problems);
            }
            AssertNone(problems);
        }
        finally { DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path)); }
    }

    private static void Feed(string loader, Loader l, string text, List<string> problems)
        => Feed(loader, () => l.Read(text), l.Check, text, problems);

    // Reads once: a throw, a read over the time bound, or a result that breaks the format's invariants is a problem.
    // The bound grows with the text: the corpus holds valid files of 80 MB and more, which take about 9 s to read in a
    // loaded container, so a flat 10 s failed on load alone. 10 s plus 0.25 s per MiB (about 30 s at 80 MB) still
    // catches a hang or a read that grows with the square of the text (18 MB in 3 s would make 80 MB about a minute).
    private static double TimeBoundSeconds(string text) => 10 + 0.25 * (text?.Length ?? 0) / (1024.0 * 1024.0);

    private static void Feed(string loader, System.Func<object> read, System.Action<object> check, string text, List<string> problems)
    {
        var clock = Stopwatch.StartNew();
        object result;
        try { result = read(); }
        catch (System.Exception e)
        {
            problems.Add($"{loader} threw {e.GetType().Name} ({e.Message}) for: {Excerpt(text)}");
            return;
        }
        if (clock.Elapsed.TotalSeconds > TimeBoundSeconds(text)) problems.Add($"{loader} took {clock.Elapsed.TotalSeconds:0.0}s (bound {TimeBoundSeconds(text):0.0}s) for: {Excerpt(text)}");
        if (result == null) return;
        try { check(result); }
        catch (System.Exception e) { problems.Add($"{loader} returned a broken value ({e.Message.Split('\n')[0]}) for: {Excerpt(text)}"); }
    }

    // Known defects these tests find, each with its open issue, left out of the assertions until it is fixed (not
    // skipped: every other input still runs, and TheDeferredDefects_StillHappen fails once one is fixed, so its row goes).
    private static readonly (string Loader, string Problem, int Issue)[] Deferred =
    {
        ("InputRecording.FromJson", "a tick's delta is finite and not negative (-", 111),   // a negative tick delta is accepted
    };

    private static bool IsDeferred(string problem)
        => Deferred.Any(d => problem.StartsWith(d.Loader + " ", System.StringComparison.Ordinal) && problem.Contains(d.Problem, System.StringComparison.Ordinal));

    private static void AssertNone(List<string> problems)
    {
        problems.RemoveAll(IsDeferred);
        Assert.True(problems.Count == 0, $"{problems.Count} hostile inputs were not refused cleanly:\n" + string.Join("\n", problems.Take(25)));
    }

    [Fact]
    public void TheDeferredDefects_StillHappen()
    {
        // #111: a recording whose tick has a negative delta loads as it is.
        var recording = InputRecording.FromJson("{\"format\":" + InputRecording.FormatVersion + ",\"ticks\":[{\"dt\":-1,\"in\":[]}]}");
        Assert.NotNull(recording);
        var problems = new List<string>();
        Feed("InputRecording.FromJson", () => recording, CheckRecording, "(negative delta)", problems);
        Assert.Single(problems);
        Assert.True(IsDeferred(problems[0]), problems[0]);
    }

    // Issue #141: every string of a valid file, key or value, replaced by half a UTF-16 surrogate pair, one at a time
    // (from the audit's probe P26 in 4d835ea7): read cleanly (a refusal, a warning or a value), never an exception.
    [Theory]
    [MemberData(nameof(LoaderCases))]
    public void EveryStringOfAValidFile_AsALoneSurrogate_IsReadCleanly(string loader)
    {
        var l = Loaders[loader];
        var seed = l.Seed();
        if (ParseOrNull(seed) == null) return;   // a path, not JSON
        var problems = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(seed, "\"(?:[^\"\\\\]|\\\\.)*\""))
        {
            foreach (var half in new[] { "\\ud800", "\\udfff", "x\\udc00y" })
            {
                string text = seed[..m.Index] + "\"" + half + "\"" + seed[(m.Index + m.Length)..];
                Feed(loader, l, text, problems);
            }
        }
        AssertNone(problems);
    }

    // #141: a key (or a string) with half a pair refuses the whole file, as text that is not JSON, at any depth; a whole
    // pair (a character outside the Basic Multilingual Plane) still reads, and a repeated key is still found.
    [Fact]
    public void ALoneSurrogateKey_IsRefusedAsNotJson_AndAWholePairStillReads()
    {
        string Profile(string key) => "{\"format\":" + InputProfile.FormatVersion + ",\"name\":\"p\",\"settings\":{\"" + key + "\":1}}";
        foreach (var json in new[]
                 {
                     "{\"\\ud800\":1,\"format\":" + InputProfile.FormatVersion + "}",
                     Profile("\\ud800"),
                     Profile("a\\udc00"),
                     "{\"format\":" + InputProfile.FormatVersion + ",\"overrides\":[{\"id\":\"jump\",\"source\":{\"\\ud83d\":1}}]}",
                     "{\"format\":" + InputProfile.FormatVersion + ",\"name\":\"\\ud800\"}",   // a value: at 95d80fa5 it threw too
                 })
        {
            Assert.Null(InputProfile.FromJson(json, new List<string>(), out var status));
            Assert.Equal(ProfileLoadStatus.NotAProfile, status);   // as text that is not JSON
            Assert.Equal(SavedJsonStatus.NotJson, SavedJsonFormats.Profile.Open(json, out _, out _, out var problem));
            Assert.Contains("surrogate", problem);
            Assert.Null(TouchLayout.FromJson(json));
        }

        var smile = InputProfile.FromJson(Profile("\\ud83d\\ude00"), new List<string>());   // a whole pair, escaped
        Assert.NotNull(smile);
        Assert.True(smile.HasSetting("\U0001F600"));
        var raw = InputProfile.FromJson(Profile("\U0001F600"), new List<string>());   // and as it is
        Assert.True(raw.HasSetting("\U0001F600"));

        var repeated = "{\"format\":" + InputProfile.FormatVersion + ",\"name\":\"a\",\"name\":\"b\"}";
        Assert.Equal(SavedJsonStatus.RepeatedKey, SavedJsonFormats.Profile.Open(repeated, out _, out _, out _));
    }

    private static string Excerpt(string text) => text == null ? "null" : text.Length <= 160 ? text : text[..160] + $"… ({text.Length} chars)";

    private static JsonNode ParseOrNull(string text)
    {
        try { return text == null ? null : JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    // ------------------------------------------------------------------
    //  The corpus
    // ------------------------------------------------------------------

    private static IEnumerable<string> Corpus(string seed)
    {
        yield return null;
        yield return "";
        yield return "   ";
        yield return "null";
        yield return "true";
        yield return "0";
        yield return "-1e400";
        yield return "\"text\"";
        yield return "[]";
        yield return "{}";
        yield return "{";
        yield return "}{";
        yield return "\u0000\u0001\u0002";
        yield return "﻿" + seed;                         // a byte-order mark
        yield return seed[..(seed.Length / 2)];              // cut off half-way
        yield return seed + seed;                            // two documents
        yield return seed.Replace("1", "NaN", System.StringComparison.Ordinal);
        yield return seed.Replace("0", "Infinity", System.StringComparison.Ordinal);
        yield return "{\"format\": 99999}";
        yield return "{\"format\": -1}";
        yield return "{\"format\": 1e308}";
        yield return "{\"format\": \"1\"}";
        yield return "{\"format\": 1, \"format\": 2}";       // a repeated key
        yield return new string('[', 100_000) + new string(']', 100_000);   // nested past any depth limit
        yield return new string('{', 1) + string.Concat(Enumerable.Repeat("\"a\":{", 5_000)) + new string('}', 5_001);
        yield return "\"" + new string('x', 4_000_000) + "\"";              // a long string
        yield return "axis1d(" + string.Concat(Enumerable.Repeat("axis1d(", 20_000)) + "key:a" + new string(')', 20_001);
        yield return string.Join(" + ", Enumerable.Repeat("key:a", 50_000));
        yield return "key:" + new string('a', 100_000);
        // Each key and string of the file, one at a time, as half of a UTF-16 pair: JSON that parses, but whose text
        // cannot be read.
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(seed, "\"(?:[^\"\\\\]|\\\\.)*\""))
            yield return seed[..m.Index] + "\"\\ud800\"" + seed[(m.Index + m.Length)..];
        yield return "{\"format\": 1, \"\\udfff\": 1}";
        if (ParseOrNull(seed) is JsonObject root)
        {
            // Every array of the file made enormous (oversized collections), and every object given thousands of keys.
            foreach (var big in Oversized(root)) yield return big;
        }
    }

    private static IEnumerable<string> Oversized(JsonObject root)
    {
        foreach (var (path, node) in Walk(root))
        {
            if (node is JsonArray array && array.Count > 0)
            {
                var copy = root.DeepClone();
                var target = (JsonArray)At(copy, path);
                var first = target[0]?.DeepClone();
                target.Clear();
                for (int i = 0; i < 200_000; i++) target.Add(first?.DeepClone());
                yield return copy.ToJsonString();
            }
        }
        var wide = (JsonObject)root.DeepClone();
        for (int i = 0; i < 100_000; i++) wide[$"k{i}"] = i;
        yield return wide.ToJsonString();
    }

    // Each field of the file replaced, one at a time, with each hostile value, and each object field removed.
    private static IEnumerable<string> Mutations(JsonNode root)
    {
        var hostile = new System.Func<JsonNode>[]
        {
            () => null, () => JsonValue.Create("x"), () => JsonValue.Create(""), () => JsonValue.Create(-1), () => JsonValue.Create(1e300),
            () => JsonValue.Create(-1e300), () => JsonValue.Create(2147483648L), () => JsonValue.Create(true), () => new JsonArray(),
            () => new JsonObject(), () => new JsonArray(1, "x", null), () => JsonValue.Create(new string('z', 10_000)),
        };
        foreach (var (path, _) in Walk(root))
        {
            if (path.Count == 0) continue;
            foreach (var make in hostile)
            {
                var copy = root.DeepClone();
                Set(copy, path, make());
                yield return copy.ToJsonString();
            }
            if (path[^1] is string)
            {
                var copy = root.DeepClone();
                ((JsonObject)At(copy, path.Take(path.Count - 1).ToList())).Remove((string)path[^1]);
                yield return copy.ToJsonString();
            }
        }
    }

    private static IEnumerable<(List<object> Path, JsonNode Node)> Walk(JsonNode node, List<object> path = null)
    {
        path ??= new List<object>();
        yield return (path, node);
        switch (node)
        {
            case JsonObject o:
                foreach (var pair in o.ToList())
                    foreach (var inner in Walk(pair.Value, new List<object>(path) { pair.Key })) yield return inner;
                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                    foreach (var inner in Walk(a[i], new List<object>(path) { i })) yield return inner;
                break;
        }
    }

    private static JsonNode At(JsonNode root, List<object> path)
    {
        var node = root;
        foreach (var step in path) node = step is string key ? node[key] : node[(int)step];
        return node;
    }

    private static void Set(JsonNode root, List<object> path, JsonNode value)
    {
        var parent = At(root, path.Take(path.Count - 1).ToList());
        if (path[^1] is string key) parent[key] = value;
        else parent[(int)path[^1]] = value;
    }

    // ------------------------------------------------------------------
    //  Valid files, and what a loaded one must hold
    // ------------------------------------------------------------------

    private static string ProfileSeed()
    {
        var profile = new InputProfile();
        profile.SetOverride("jump", InputSource.ForKey(Key.J));
        profile.SetOverride("move", InputSource.Composite(CompositeMode.Axis2D,
            InputSource.ForKey(Key.W), InputSource.ForKey(Key.S), InputSource.ForKey(Key.A), InputSource.ForKey(Key.D)));
        profile.SetSetting("look_sensitivity", 1.5);
        profile.SetFlag("invert_y", true);
        return profile.ToJson();
    }

    private static void CheckProfile(object loaded)
    {
        var profile = (InputProfile)loaded;
        foreach (var name in profile.SettingNames) Assert.True(double.IsFinite(profile.GetSetting(name)), $"setting {name} is finite");
    }

    private static string RecordingSeed()
    {
        var recording = new InputRecording { Notes = "seed" };
        var tick = new RecordedTick { Delta = 0.02 };
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventKey { PhysicalKeycode = Key.A, Keycode = Key.A, Pressed = true } });
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.5f, Device = 1 } });
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = "trigger", Device = 3, Value = new Vector4(0.5f, 0, 0, 0) });
        tick.Inputs.Add(new RecordedInput
        {
            Kind = RecordedInputKind.Pose, Name = "grip", Device = 1, Value = new Vector4(1, 2, 3, 0), Lane1 = new Vector4(0, 0, 0, 1),
            Flags = (int)(TrackingFlags.Position | TrackingFlags.Rotation), Sequence = 7,
        });
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.PhysicalKey, Code = (long)Key.A, Device = 0, Reason = InputEndReason.FocusLost });
        recording.Ticks.Add(tick);
        recording.Ticks.Add(new RecordedTick { Delta = 0.016 });
        return recording.ToJson();
    }

    private static void CheckRecording(object loaded)
    {
        var recording = (InputRecording)loaded;
        foreach (var tick in recording.Ticks)
        {
            Assert.True(double.IsFinite(tick.Delta) && tick.Delta >= 0, $"a tick's delta is finite and not negative ({tick.Delta})");
            foreach (var input in tick.Inputs)
                Assert.True(Finite(input.Value) && Finite(input.Lane1), $"a recorded value is finite ({input.Value}, {input.Lane1})");
        }
    }

    private static string LayoutSeed()
    {
        var layout = new TouchLayout { Scale = 1.25f, Opacity = 0.8f };
        layout.Rects["stick"] = new Rect2(10, 20, 200, 200);
        layout.Rects["fire"] = new Rect2(900, 500, 120, 120);
        return layout.ToJson();
    }

    private static void CheckLayout(object loaded)
    {
        var layout = (TouchLayout)loaded;
        Assert.True(float.IsFinite(layout.Scale) && float.IsFinite(layout.Opacity));
        foreach (var rect in layout.Rects.Values)
            Assert.True(float.IsFinite(rect.Position.X) && float.IsFinite(rect.Position.Y) && float.IsFinite(rect.Size.X) && float.IsFinite(rect.Size.Y),
                $"a rect is finite ({rect})");
    }

    private static string SourceSeed()
        => InputSourceJson.ToJson(InputSource.Composite(CompositeMode.Axis2D,
            InputSource.ForKey(Key.W), InputSource.ForKey(Key.S), InputSource.ForKey(Key.A), InputSource.ForKey(Key.D))).ToJsonString();

    private static bool Finite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
}
