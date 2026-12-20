using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// Every scene and resource of this Godot project (the plugin's, the demo's, the samples'; the consumer smoke test is a
/// project of its own, run by its own CI job) sets only C# properties Godot still registers for the script it names. Godot loads a file whose property is no longer
/// registered without a word and drops the value, so a member hidden from scripts by mistake ([IgnoreMember] on an
/// export, or on what a scene sets) would otherwise go unnoticed. The demo and the samples stay outside the generator
/// and the reachability inventory (owner's Step 4 decision 6); this keeps checking them. Each script's property list
/// is the running engine's.
/// </summary>
[Collection("Godot")]
public sealed partial class SceneResourceCompatibilityTests
{
    private static string Root => Path.GetFullPath(Path.Combine(PublicApiTests.SnapshotDirectory, "..", ".."));

    [GeneratedRegex(@"\[ext_resource[^\]]*\]")]
    private static partial Regex ExtResource();

    [GeneratedRegex(@"\bid=""([^""]+)""")]
    private static partial Regex Id();

    [GeneratedRegex(@"\bpath=""([^""]+)""")]
    private static partial Regex PathOf();

    [GeneratedRegex(@"^script = ExtResource\(""([^""]+)""\)")]
    private static partial Regex ScriptLine();

    [GeneratedRegex(@"^([A-Z][A-Za-z0-9_]*) = ")]
    private static partial Regex CSharpProperty();

    private static IEnumerable<string> Files()
    {
        foreach (var top in new[] { "addons", "samples", "." })
        {
            var dir = Path.Combine(Root, top);
            if (!Directory.Exists(dir)) continue;
            var option = top == "." ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories;
            foreach (var f in Directory.EnumerateFiles(dir, "*.tscn", option).Concat(Directory.EnumerateFiles(dir, "*.tres", option)))
                yield return f;
        }
    }

    [Fact]
    public void EveryShippedSceneAndResource_SetsOnlyRegisteredCSharpProperties()
    {
        var registered = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var problems = new List<string>();
        int files = 0, checkedProperties = 0;
        foreach (var file in Files().Order(StringComparer.Ordinal))
        {
            files++;
            var text = File.ReadAllText(file).Replace("\r\n", "\n");
            var ext = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in ExtResource().Matches(text))
                if (Id().Match(m.Value) is { Success: true } id && PathOf().Match(m.Value) is { Success: true } path)
                    ext[id.Groups[1].Value] = path.Groups[1].Value;
            foreach (var section in text.Split("\n["))
            {
                var lines = section.Split('\n');
                string script = lines.Select(l => ScriptLine().Match(l)).Where(m => m.Success)
                    .Select(m => ext.GetValueOrDefault(m.Groups[1].Value)).FirstOrDefault();
                if (script == null || !script.EndsWith(".cs", StringComparison.Ordinal)) continue;
                if (!registered.TryGetValue(script, out var names))
                {
                    var loaded = ResourceLoader.Load<Script>(script);
                    Assert.True(loaded != null, $"{Path.GetRelativePath(Root, file)}: {script} does not load");
                    names = loaded.GetScriptPropertyList().Select(p => p["name"].AsString()).ToHashSet(StringComparer.Ordinal);
                    registered[script] = names;
                }
                foreach (var line in lines.Skip(1))
                {
                    if (CSharpProperty().Match(line) is not { Success: true } p) continue;
                    checkedProperties++;
                    if (!names.Contains(p.Groups[1].Value))
                        problems.Add($"{Path.GetRelativePath(Root, file)}: {Path.GetFileNameWithoutExtension(script)}.{p.Groups[1].Value} is set but Godot no longer registers it");
                }
            }
        }
        Assert.True(files > 30 && checkedProperties > 1000, $"only {files} files and {checkedProperties} properties found: is the repository root right ({Root})?");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
