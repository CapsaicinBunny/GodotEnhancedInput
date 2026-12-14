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

    /// <summary>
    /// Everything Godot lets a script reach on each script-facing type, as the running engine reports it, against the
    /// committed Api/ScriptSurface.txt. Godot exposes every method, property and field of a C# script class whose types it
    /// can marshal, whatever its C# access, unless it is marked [IgnoreMember]: every nonpublic one is (the generator's
    /// SB052 requires it), but for its one rule: a [Tool] class's fields and properties stay registered, because the
    /// editor's reload saves and restores exactly what Godot registers (marked "kept" here). This lists the snake_case
    /// methods (the script API, as in the manifest), the public C# members and the signals, and fails on any other
    /// nonpublic member. Rewrite it on purpose with GEI_WRITE_API=1.
    /// </summary>
    [Fact]
    public void WhatScriptsCanReach_IsTheCommittedSurface()
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in Manifest().Keys)
        {
            var type = ClrType(name);
            var script = ResourceLoader.Load<Script>(type.GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path);
            foreach (var d in script.GetScriptMethodList())
            {
                var method = d["name"].AsString();
                lines.Add(method.Length > 0 && char.IsLower(method[0]) ? $"{name}.{method}() script" : $"{name}.{method}() {Access(type, method)}");
            }
            foreach (var d in script.GetScriptPropertyList())
            {
                var property = d["name"].AsString();
                var member = Member(type, property);
                bool writable = member switch { PropertyInfo p => p.SetMethod != null, FieldInfo f => !f.IsInitOnly, _ => false };
                string access = member == null ? "script" : Access(type, property);
                bool kept = member != null && access != "public" && IsTool(member.DeclaringType!);
                lines.Add($"{name}.{property} {access} {(writable ? "read-write" : "read-only")}{(kept ? " kept: [Tool] reload" : "")}");
            }
            foreach (var d in script.GetScriptSignalList()) lines.Add($"{name}.{d["name"].AsString()} signal");
        }

        // Nonpublic members are [IgnoreMember] (the generator's SB052): scripts reach only the public API, and a [Tool]
        // class's data, which the editor's reload needs.
        var nonPublic = lines.Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @" (private|internal|protected)\b") && !l.EndsWith(" kept: [Tool] reload", StringComparison.Ordinal)).ToList();
        Assert.True(nonPublic.Count == 0, $"{nonPublic.Count} nonpublic members scripts can reach:\n" + string.Join("\n", nonPublic));

        string path = Path.Combine(PublicApiTests.SnapshotDirectory, "ScriptSurface.txt");
        string text = "# What scripts can reach on each script-facing type (see ScriptBindingManifestTests). Generated: GEI_WRITE_API=1.\n"
                      + string.Join("\n", lines) + "\n";
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1") File.WriteAllText(path, text);
        Assert.True(File.Exists(path), $"No script surface at {path}: run once with GEI_WRITE_API=1.");
        var committed = File.ReadAllLines(path).Where(l => !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var added = lines.Except(committed).ToList();
        var removed = committed.Except(lines).ToList();
        Assert.True(added.Count + removed.Count == 0, "What scripts can reach changed. If that is intended, run with GEI_WRITE_API=1 and review "
            + "the diff of Api/ScriptSurface.txt.\n" + string.Join("\n", added.Select(l => "+ " + l).Concat(removed.Select(l => "- " + l))));
    }

    // Godot runs a class in the editor when it has [Tool] itself (not inherited) or is nested in such a class.
    private static bool IsTool(Type type)
        => type.IsDefined(typeof(ToolAttribute), inherit: false) || type.DeclaringType?.IsDefined(typeof(ToolAttribute), inherit: false) == true;

    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // The C# access of a member a script reaches (every overload's, from the class that declares it up the hierarchy).
    private static string Access(Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
        {
            // An overload marked [IgnoreMember] is not what Godot registers under the name.
            var found = t.GetMember(name, All).Where(m => m.GetCustomAttribute<IgnoreMemberAttribute>() == null).ToArray();
            if (found.Length == 0) continue;
            return string.Join(",", found.Select(m => m switch
            {
                MethodInfo x => AccessOf(x),
                PropertyInfo p => AccessOf(p.GetMethod ?? p.SetMethod),
                FieldInfo f => f.IsPublic ? "public" : f.IsAssembly ? "internal" : f.IsFamily ? "protected" : f.IsFamilyOrAssembly ? "protected internal" : "private",
                _ => "other",
            }).Distinct().Order(StringComparer.Ordinal));
        }
        return "engine";
    }

    private static string AccessOf(MethodBase m)
        => m.IsPublic ? "public" : m.IsAssembly ? "internal" : m.IsFamily ? "protected" : m.IsFamilyOrAssembly ? "protected internal" : "private";

    private static MemberInfo Member(Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
            if (t.GetMember(name, All).FirstOrDefault(m => m is PropertyInfo or FieldInfo) is { } m) return m;
        return null;
    }

    // The manifest's types are the C# classes it names, deriving from what it says.
    [Fact]
    public void TheManifestsTypes_AreThePluginsClasses()
    {
        foreach (var (name, (extends, _)) in Manifest())
            Assert.Equal(extends, ClrType(name).BaseType!.Name);
    }
}
