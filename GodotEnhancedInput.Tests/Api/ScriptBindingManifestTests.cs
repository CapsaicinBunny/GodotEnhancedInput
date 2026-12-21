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
    /// Everything Godot lets a script reach on every class the plugin ships to games (each script class under
    /// addons/godot_enhanced_input but the editor-only ones, whose file is all #if TOOLS; the demo and the samples are
    /// not the plugin, as for the generator), as the running engine reports it, against the committed Api/ScriptSurface.txt,
    /// each member with why it is reachable: <c>script</c> (the generated API, as in the manifest), <c>signal</c>,
    /// <c>export</c> (an [Export]: the inspector and saved files), <c>engine callback</c> (a <c>_</c> name),
    /// <c>native</c> (an override of an engine or .NET member, ToString say), <c>virtual</c> (a member a C# subclass
    /// overrides: the Extension API), <c>editor</c> (a [Tool] class's nonpublic data: the editor's reload saves and restores
    /// what Godot registers), <c>inspector heading</c> (an export group) or <c>accepted: …</c> (kept by a recorded decision, [ScriptReachable]). A member with none of
    /// these, a nonpublic one but a [Tool] class's data, or a snake_case method the manifest lacks fails: the
    /// generator's SB052 and SB053 hide them. This reads the engine; the generator reads the source, so the two check
    /// each other. Rewrite it on purpose with GEI_WRITE_API=1.
    /// </summary>
    [Fact]
    public void WhatScriptsCanReach_IsTheCommittedSurface_EachMemberClassified()
    {
        var manifest = Manifest();
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        var problems = new List<string>();
        var shipped = typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<ScriptPathAttribute>(inherit: false) is { } path && Shipped(path.Path))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);
        foreach (var type in shipped)
        {
            var script = ResourceLoader.Load<Script>(type.GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path);
            // The generated API of the class and of the plugin classes it extends (a base class's forms are listed under it).
            var api = new HashSet<string>(StringComparer.Ordinal);
            for (var t = type; t != null && t.Assembly == typeof(EnhancedInput).Assembly; t = t.BaseType)
                if (manifest.TryGetValue(t.Name, out var m)) api.UnionWith(m.Methods.Select(x => x.Name));
            foreach (var d in script.GetScriptMethodList())
            {
                var method = d["name"].AsString();
                var why = method.Length > 0 && char.IsLower(method[0]) ? (api.Contains(method) ? ScriptForm(type, method) : null) : Why(type, method, isProperty: false);
                lines.Add($"{type.Name}.{method}() {Access(type, method)} {why ?? "UNCLASSIFIED"}");
            }
            foreach (var d in script.GetScriptPropertyList())
            {
                var property = d["name"].AsString();
                var usage = (PropertyUsageFlags)d["usage"].AsInt64();
                if ((usage & (PropertyUsageFlags.Group | PropertyUsageFlags.Subgroup | PropertyUsageFlags.Category)) != 0)
                {
                    // An [ExportGroup]/[ExportSubgroup]/[ExportCategory] heading: the inspector's layout, not a value.
                    lines.Add($"{type.Name}.{property} inspector heading");
                    continue;
                }
                var member = Member(type, property);
                bool writable = member switch { PropertyInfo p => p.SetMethod != null, FieldInfo f => !f.IsInitOnly, _ => false };
                var why = api.Contains(property) ? "script" : member == null ? null : Why(type, property, isProperty: true);
                lines.Add($"{type.Name}.{property} {(member == null ? "script" : Access(type, property))} {(writable ? "read-write" : "read-only")} {why ?? "UNCLASSIFIED"}");
            }
            foreach (var d in script.GetScriptSignalList()) lines.Add($"{type.Name}.{d["name"].AsString()} signal");
        }

        // Nonpublic members are [IgnoreMember] (SB052) but for a [Tool] class's data or a recorded decision on the member
        // itself; a public one needs a reason (SB053).
        problems.AddRange(lines.Where(l => l.EndsWith(" UNCLASSIFIED", StringComparison.Ordinal)
                                           || System.Text.RegularExpressions.Regex.IsMatch(l, @" (private|internal|protected)\b")
                                              && !l.EndsWith(" editor", StringComparison.Ordinal) && !l.Contains(" accepted: ", StringComparison.Ordinal)));
        Assert.True(problems.Count == 0, $"{problems.Count} members scripts can reach without a reason:\n" + string.Join("\n", problems));

        string path = Path.Combine(PublicApiTests.SnapshotDirectory, "ScriptSurface.txt");
        string text = "# What scripts can reach on every class a game ships, and why (see ScriptBindingManifestTests). Generated: GEI_WRITE_API=1.\n"
                      + string.Join("\n", lines) + "\n";
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_API") == "1") File.WriteAllText(path, text);
        Assert.True(File.Exists(path), $"No script surface at {path}: run once with GEI_WRITE_API=1.");
        var committed = File.ReadAllLines(path).Where(l => !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var added = lines.Except(committed).ToList();
        var removed = committed.Except(lines).ToList();
        Assert.True(added.Count + removed.Count == 0, "What scripts can reach changed. If that is intended, run with GEI_WRITE_API=1 and review "
            + "the diff of Api/ScriptSurface.txt.\n" + string.Join("\n", added.Select(l => "+ " + l).Concat(removed.Select(l => "- " + l))));
    }

    /// <summary>
    /// SB052's exception (and SB053's), a member kept registered for scripts by a <c>[ScriptReachable]</c> decision, is the
    /// project owner's decision each time (#172). The approved ones are the single list
    /// tools/BindingGenerator/script-reachable-approved.json, each with its declaring type, complete signature and the
    /// build configurations it is approved for; the binding generator checks every configuration's source and compiled
    /// assembly against it. This checks the running editor build (Debug, TOOLS): every member of every class of the
    /// assembly, editor-only ones included, that carries the attribute (or, for its public members, whose class does) and
    /// is not [IgnoreMember] must be an entry approved for Debug, with the same signature, and every entry approved for
    /// Debug must be there.
    /// </summary>
    [Fact]
    public void Members_kept_by_a_ScriptReachable_decision_are_exactly_the_approved_ones()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(ApprovedListPath));
        var approved = json.RootElement.GetProperty("approved").EnumerateArray()
            .Where(e => e.GetProperty("configurations").EnumerateArray().Any(c => c.GetString() == "Debug"))
            .Select(e => $"{e.GetProperty("declaringType").GetString()} {e.GetProperty("kind").GetString()} {e.GetProperty("signature").GetString()}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Contains("GodotEnhancedInput.CalibrationWizard method private System.Void OnJoyConnectionChangedInEditor(System.Int64, System.Boolean)", approved);

        var kept = typeof(EnhancedInput).Assembly.GetTypes()
            .SelectMany(t => t.GetMembers(All)
                .Where(m => m is MethodInfo { IsSpecialName: false } or PropertyInfo or FieldInfo)
                .Where(m => m.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() == null
                            && m.GetCustomAttribute<IgnoreMemberAttribute>() == null)
                .Where(m => m.GetCustomAttribute<ScriptReachableAttribute>(inherit: false) != null
                            || IsPublic(m) && t.GetCustomAttribute<ScriptReachableAttribute>(inherit: false) != null)
                .Select(m => $"{TypeText(t)} {m switch { MethodInfo => "method", PropertyInfo => "property", _ => "field" }} {Signature(m)}"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(approved, kept);
    }

    /// <summary>
    /// SB052 on the demo and the samples, which compile into the same game assembly as the plugin: as the running engine
    /// reports each of their scripts, Godot registers no nonpublic member for scripts (nor a public property's nonpublic
    /// accessor), but by the generator's rules: a [Tool] class's data or an [Export]. A member kept by a [ScriptReachable]
    /// decision is the approved list's (the test above). Their public members are theirs, not the plugin's API (SB053
    /// covers the plugin only), so this does not list them.
    /// </summary>
    [Fact]
    public void TheDemoAndSamples_RegisterNoNonpublicMemberForScripts_ButByRule()
    {
        var types = typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<ScriptPathAttribute>(inherit: false) is { } p && !p.Path.StartsWith("res://addons/godot_enhanced_input/", StringComparison.Ordinal))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
        Assert.Contains(types, t => t.GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path.StartsWith("res://addons/godot_enhanced_input_demo/", StringComparison.Ordinal));
        Assert.Contains(types, t => t.GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path.StartsWith("res://samples/", StringComparison.Ordinal));
        var problems = new List<string>();
        foreach (var type in types)
        {
            var script = ResourceLoader.Load<Script>(type.GetCustomAttribute<ScriptPathAttribute>(inherit: false)!.Path);
            foreach (var d in script.GetScriptMethodList())
                if (NonpublicForScripts(type, d["name"].AsString(), isProperty: false)) problems.Add($"{type.FullName}.{d["name"].AsString()}()");
            foreach (var d in script.GetScriptPropertyList())
            {
                if (((PropertyUsageFlags)d["usage"].AsInt64() & (PropertyUsageFlags.Group | PropertyUsageFlags.Subgroup | PropertyUsageFlags.Category)) != 0) continue;
                if (NonpublicForScripts(type, d["name"].AsString(), isProperty: true)) problems.Add($"{type.FullName}.{d["name"].AsString()}");
            }
        }
        Assert.True(problems.Count == 0, $"{problems.Count} nonpublic members of the demo and the samples that scripts can reach (mark them [IgnoreMember]):\n" + string.Join("\n", problems));
    }

    // A member the class declares (an inherited one is its own class's), nonpublic for scripts (its access, or a property
    // accessor's), that no rule keeps: a [Tool] class's data, an [Export], a [ScriptReachable] decision.
    private static bool NonpublicForScripts(Type type, string name, bool isProperty)
    {
        var found = type.GetMember(name, All)
            .Where(m => m.GetCustomAttribute<IgnoreMemberAttribute>() == null && (isProperty ? m is PropertyInfo or FieldInfo : m is MethodInfo))
            .ToArray();
        bool nonPublic = found.Any(m => m switch
        {
            MethodInfo x => !x.IsPublic,
            FieldInfo f => !f.IsPublic,
            PropertyInfo p => p.GetMethod is { IsPublic: false } || p.SetMethod is { IsPublic: false },
            _ => false,
        });
        if (!nonPublic || isProperty && IsTool(type)) return false;
        return !found.Any(m => m.GetCustomAttribute<ExportAttribute>() != null || m.GetCustomAttribute<ScriptReachableAttribute>() != null);
    }

    private static string ApprovedListPath => Path.Combine(PublicApiTests.SnapshotDirectory, "..", "..", "tools", "BindingGenerator", "script-reachable-approved.json");

    // A member's signature as the approved list writes it (tools/BindingGenerator/Core/Approvals.cs, Signatures).
    private static string Signature(MemberInfo member) => member switch
    {
        MethodInfo m => $"{AccessText(m)} {(m.IsStatic ? "static " : "")}{TypeText(m.ReturnType)} {m.Name}({string.Join(", ", m.GetParameters().Select(p => TypeText(p.ParameterType)))})",
        PropertyInfo p => $"{((p.GetMethod ?? p.SetMethod)!.IsStatic ? "static " : "")}{TypeText(p.PropertyType)} {p.Name} {{ "
                          + (p.GetMethod is { } g ? AccessText(g) + " get; " : "") + (p.SetMethod is { } s ? AccessText(s) + " set; " : "") + "}",
        FieldInfo f => $"{(f.IsPublic ? "public" : f.IsAssembly ? "internal" : f.IsFamily ? "protected" : f.IsFamilyOrAssembly ? "protected internal" : f.IsFamilyAndAssembly ? "private protected" : "private")} "
                       + $"{(f.IsStatic ? "static " : "")}{TypeText(f.FieldType)} {f.Name}",
        _ => member.ToString(),
    };

    private static string AccessText(MethodBase m)
        => m.IsPublic ? "public" : m.IsAssembly ? "internal" : m.IsFamily ? "protected" : m.IsFamilyOrAssembly ? "protected internal" : m.IsFamilyAndAssembly ? "private protected" : "private";

    private static string TypeText(Type t)
    {
        if (t.IsByRef) return TypeText(t.GetElementType()) + "&";
        if (t.IsPointer) return TypeText(t.GetElementType()) + "*";
        if (t.IsArray) return TypeText(t.GetElementType()) + (t.IsSZArray ? "[]" : "[" + new string(',', t.GetArrayRank() - 1) + "]");
        if (t.IsGenericParameter) return (t.DeclaringMethod != null ? "!!" : "!") + t.GenericParameterPosition;
        if (t.IsConstructedGenericType) return TypeText(t.GetGenericTypeDefinition()) + "[" + string.Join(",", t.GenericTypeArguments.Select(TypeText)) + "]";
        if (t.IsNested) return TypeText(t.DeclaringType) + "+" + t.Name;
        return string.IsNullOrEmpty(t.Namespace) ? t.Name : t.Namespace + "." + t.Name;
    }

    private static bool IsPublic(MemberInfo member) => member switch
    {
        MethodInfo m => m.IsPublic,
        FieldInfo f => f.IsPublic,
        PropertyInfo p => p.GetMethod?.IsPublic == true || p.SetMethod?.IsPublic == true,
        EventInfo e => e.AddMethod?.IsPublic == true,
        _ => true,
    };

    // A class the plugin ships to games: under the plugin's folder (not the demo's or a sample's) and not editor-only
    // (an editor-only file is all #if TOOLS, so no game build has it).
    private static bool Shipped(string scriptPath)
        => scriptPath.StartsWith("res://addons/godot_enhanced_input/", StringComparison.Ordinal)
           && File.ReadLines(ProjectSettings.GlobalizePath(scriptPath)).FirstOrDefault()?.Trim() != "#if TOOLS";

    // A generated script form: "script", and for a private one (a form that returns a Godot collection, #169) the recorded
    // decision that keeps it, which a nonpublic form needs as any nonpublic member does.
    private static string ScriptForm(Type type, string method)
    {
        if (Access(type, method) == "public") return "script";
        // A private form is its declaring class's: a class extending it (TouchZone of TouchControl) reaches it as Godot does.
        ScriptReachableAttribute reachable = null;
        for (var t = type; reachable == null && t != null && t.Assembly == typeof(EnhancedInput).Assembly; t = t.BaseType)
            reachable = t.GetMember(method, All | BindingFlags.DeclaredOnly).Select(m => m.GetCustomAttribute<ScriptReachableAttribute>()).FirstOrDefault(a => a != null);
        return reachable == null ? null : "script, accepted: " + reachable.Reason;
    }

    // Why a member Godot registers under its C# name stays reachable, or null (see the test's summary).
    private static string Why(Type type, string name, bool isProperty)
    {
        // A [Tool] class's data first: the editor's reload saves and restores every field and property Godot registers,
        // whatever its name or access, so a nonpublic one there stays (SB052 exempts it).
        if (isProperty && IsTool(type) && Access(type, name) != "public") return "editor";
        if (name.StartsWith('_')) return "engine callback";
        for (var t = type; t != null && t.Assembly == typeof(EnhancedInput).Assembly; t = t.BaseType)
        {
            var found = t.GetMember(name, All).Where(x => x.GetCustomAttribute<IgnoreMemberAttribute>() == null
                                                       && (isProperty ? x is PropertyInfo or FieldInfo : x is MethodInfo)).ToArray();
            if (found.Length == 0) continue;
            if (found.Any(x => x.GetCustomAttribute<ExportAttribute>() != null)) return "export";
            // A nonpublic member is kept only by a decision recorded on the member itself, never through its class (SB052).
            var reachable = found.Select(x => x.GetCustomAttribute<ScriptReachableAttribute>()).FirstOrDefault(a => a != null)
                            ?? (Access(type, name) == "public" ? t.GetCustomAttribute<ScriptReachableAttribute>() : null);
            if (reachable != null) return "accepted: " + reachable.Reason;
            var accessors = found.SelectMany(x => x switch
            {
                MethodInfo mi => new[] { mi },
                PropertyInfo p => new[] { p.GetMethod, p.SetMethod }.Where(a => a != null),
                _ => Array.Empty<MethodInfo>(),
            }).ToList();
            if (accessors.Any(a => a.GetBaseDefinition().DeclaringType is { } root && root != a.DeclaringType && root.Assembly != typeof(EnhancedInput).Assembly)) return "native";
            if (accessors.Any(a => a.IsVirtual && !a.IsFinal)) return "virtual";
            if (isProperty && IsTool(type)) return "editor";
            return null;
        }
        return null;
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
