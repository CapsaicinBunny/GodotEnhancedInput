using System.Reflection;
using System.Text.Json;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The binding manifest (docs/bindings/gdscript.json, written by tools/BindingGenerator from the C# source) is exactly what
/// Godot exposes to scripts: for every script-facing type, the same snake_case methods with the same arguments and
/// return types as the engine reports for its script, and the same script properties. The generator reads the source;
/// this reads the running engine, so a method Godot leaves out (an argument it cannot marshal, a class outside a file of
/// its own name) or a manifest that drifted fails here.
/// </summary>
[Collection("Godot")]
public sealed class ScriptBindingManifestTests
{
    private static string ManifestPath => Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "docs", "bindings", "gdscript.json");

    private sealed record Method(string Name, string Kind, string[] Parameters, string Returns);

    private static Dictionary<string, (string Extends, List<Method> Methods)> Manifest()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(ManifestPath));
        var types = new Dictionary<string, (string, List<Method>)>(StringComparer.Ordinal);
        foreach (var type in json.RootElement.GetProperty("types").EnumerateArray())
        {
            var methods = type.GetProperty("methods").EnumerateArray().Select(m => new Method(
                m.GetProperty("name").GetString(),
                m.TryGetProperty("kind", out var kind) ? kind.GetString() : "method",
                m.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("type").GetString()).ToArray(),
                m.GetProperty("returns").GetString())).ToList();
            types[type.GetProperty("name").GetString()] = (type.GetProperty("extends").GetString(), methods);
        }
        return types;
    }

    private static Type ClrType(string name) => typeof(EnhancedInput).Assembly.GetTypes().Single(t => t.Name == name && t.Namespace == "GodotEnhancedInput");

    // The Variant type Godot reports for a GDScript type name from the manifest.
    private static Variant.Type VariantOf(string type) => type switch
    {
        "void" or "Variant" => Variant.Type.Nil,
        "bool" => Variant.Type.Bool,
        "int" => Variant.Type.Int,
        "float" => Variant.Type.Float,
        "String" => Variant.Type.String,
        "StringName" => Variant.Type.StringName,
        "NodePath" => Variant.Type.NodePath,
        "Dictionary" => Variant.Type.Dictionary,
        _ when type.StartsWith("Array", StringComparison.Ordinal) => Variant.Type.Array,
        _ when type.StartsWith("Dictionary[", StringComparison.Ordinal) => Variant.Type.Dictionary,
        _ when Enum.TryParse<Variant.Type>(type, out var builtin) => builtin,   // Vector2, Color, Quaternion, Packed*Array…
        _ => Variant.Type.Object,
    };

    [Fact]
    public void TheManifest_ListsExactlyTheMethodsGodotExposes_WithTheirSignatures()
    {
        var manifest = Manifest();
        Assert.True(manifest.Count >= 30, $"{manifest.Count} types in the manifest");
        var problems = new List<string>();
        foreach (var (name, (_, methods)) in manifest)
        {
            var type = ClrType(name);
            var path = type.GetCustomAttribute<ScriptPathAttribute>(inherit: false)?.Path;
            Assert.True(path != null, $"{name} is no script Godot knows (no file of its own name)");
            var script = ResourceLoader.Load<Script>(path);
            Assert.NotNull(script);

            // Godot's list holds the script's own methods and its script base classes' (a VirtualButton has TouchControl's).
            var expected = new Dictionary<string, Method>(StringComparer.Ordinal);
            for (var t = type; t != null && manifest.ContainsKey(t.Name); t = t.BaseType)
                foreach (var m in manifest[t.Name].Methods.Where(m => m.Kind == "method"))
                    expected.TryAdd(m.Name, m);

            var exposed = script.GetScriptMethodList().Select(d => d)
                .Where(d => d["name"].AsString() is var n && n.Length > 0 && char.IsLower(n[0]))
                .GroupBy(d => d["name"].AsString()).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var missing in expected.Keys.Except(exposed.Keys)) problems.Add($"{name}.{missing}: in the manifest, not exposed by Godot");
            foreach (var extra in exposed.Keys.Except(expected.Keys)) problems.Add($"{name}.{extra}: exposed by Godot, not in the manifest");

            foreach (var (method, info) in exposed.Where(e => expected.ContainsKey(e.Key)))
            {
                var m = expected[method];
                var args = info["args"].AsGodotArray().Select(a => a.AsGodotDictionary()).ToList();
                if (args.Count != m.Parameters.Length)
                {
                    problems.Add($"{name}.{method}: {args.Count} arguments in Godot, {m.Parameters.Length} in the manifest");
                    continue;
                }
                for (int i = 0; i < args.Count; i++)
                    if ((Variant.Type)args[i]["type"].AsInt32() != VariantOf(m.Parameters[i]))
                        problems.Add($"{name}.{method}: argument {i} is {(Variant.Type)args[i]["type"].AsInt32()} in Godot, {m.Parameters[i]} in the manifest");
                var returns = (Variant.Type)info["return"].AsGodotDictionary()["type"].AsInt32();
                if (returns != VariantOf(m.Returns))
                    problems.Add($"{name}.{method}: returns {returns} in Godot, {m.Returns} in the manifest");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheManifestsScriptProperties_AreScriptPropertiesInGodot()
    {
        var problems = new List<string>();
        foreach (var (name, (_, methods)) in Manifest())
        {
            var properties = methods.Where(m => m.Kind != "method").ToList();
            if (properties.Count == 0) continue;
            var script = ResourceLoader.Load<Script>(ClrType(name).GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path);
            var listed = script.GetScriptPropertyList().Select(d => d["name"].AsString()).ToHashSet(StringComparer.Ordinal);
            problems.AddRange(properties.Where(p => !listed.Contains(p.Name)).Select(p => $"{name}.{p.Name}"));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // The manifest's types are the C# classes it names, deriving from what it says.
    [Fact]
    public void TheManifestsTypes_AreThePluginsClasses()
    {
        foreach (var (name, (extends, _)) in Manifest())
            Assert.Equal(extends, ClrType(name).BaseType!.Name);
    }
}
