using BindingGenerator.Targets;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

internal sealed record GeneratorResult(ApiModel Model, IReadOnlyList<Diagnostic> Diagnostics, SortedDictionary<string, string> Files, string AddonRelative)
{
    /// <summary>The nonpublic members Godot registers for scripts that need [IgnoreMember] (SB052, SB053), for --annotate.</summary>
    public IReadOnlyList<ScriptSurface.Exposed> ToHide { get; init; } = Array.Empty<ScriptSurface.Exposed>();

    /// <summary>The nonpublic members Godot registers that stay registered, each with the rule's reason (a [Tool] class's data).</summary>
    public IReadOnlyList<ScriptSurface.Exposed> Kept { get; init; } = Array.Empty<ScriptSurface.Exposed>();
}

/// <summary>Analysis, then every output (the C# bindings and each target's files), then the comparison with the disk.</summary>
internal static class Generator
{
    public const string AddonRelative = "addons/godot_enhanced_input";

    /// <summary>
    /// The plugin in the repository: analyzed as the editor build, then checked as every build configuration, with
    /// Godot's source generators run on it: each must compile with no error (SB050), the export builds must give the
    /// same output (SB051), no nonpublic member of a class a game ships may be registered for scripts (SB052), and each
    /// member a [ScriptReachable] decision keeps registered, in any class, must be approved for that configuration in
    /// the approved list (SB055, <see cref="Approvals"/>). The build checks compile the whole game assembly: the plugin
    /// with the demo and the samples (<see cref="SourceSet.Others"/>); SB052 and SB055 cover their classes too.
    /// </summary>
    public static GeneratorResult Run(string root, AnalyzerOptions options, IEnumerable<IScriptTarget> targets, string addonRelative = AddonRelative)
    {
        var targetList = targets.ToList();
        var approved = Approvals.Load(root);
        var editor = SourceSet.Load(root, addonRelative, BuildConfiguration.Editor);
        var result = Run(editor, options, targetList, addonRelative);
        // The configurations are independent: checked side by side (Roslyn compilations are safe to read in parallel).
        var checks = BuildConfiguration.All.Select(configuration => Task.Run(() =>
        {
            var source = configuration == BuildConfiguration.Editor ? editor : SourceSet.Load(root, addonRelative, configuration);
            var own = configuration == BuildConfiguration.Editor ? result : Run(source, options, targetList, addonRelative);
            var (built, trees, godot) = source.AsBuilt(CSharpFiles(own));
            var found = CheckCompiles(source, SourceSet.ErrorsOf(built, godot)).ToList();
            if (configuration != BuildConfiguration.Editor) found.AddRange(CheckSameOutput(result, own, configuration));
            // SB052 and SB055 cover every class the game's assembly compiles (the demo's and the samples' too); SB053, the
            // public second surface, the plugin's own classes.
            var exposed = ScriptSurface.NonPublic(built, trees)
                .Concat(ScriptSurface.SecondSurface(built, trees).Where(e => e.Decided || InFolder(e.Type, addonRelative))).ToList();
            found.AddRange(CheckApprovals(exposed, approved, configuration));
            found.AddRange(SignalEmitters.Check(built, addonRelative));
            found.AddRange(ScriptBuilders.Check(built, addonRelative));
            found.AddRange(ScriptArguments.Check(built, addonRelative));
            return (configuration, found, Exposed: exposed, Built: built);
        })).ToArray();
        var diagnostics = (List<Diagnostic>)result.Diagnostics;
        var runs = checks.Select(c => c.GetAwaiter().GetResult()).ToList();
        foreach (var d in runs.SelectMany(r => r.found).DistinctBy(d => d.ToString())) diagnostics.Add(d);
        var shipped = Shipped(runs.Select(r => r.Exposed), runs.Single(r => r.configuration == BuildConfiguration.ExportRelease).Built);
        var toHide = shipped.Where(e => e.Kept == null).ToList();
        diagnostics.AddRange(toHide.Select(ScriptSurface.ToDiagnostic));
        return result with { ToHide = toHide, Kept = shipped.Where(e => e.Kept != null).ToList() };
    }

    /// <summary>
    /// SB055 for one configuration: the members Godot registers there (<paramref name="exposed"/>, every class, editor-only
    /// ones included) that a [ScriptReachable] decision keeps, against the approved list.
    /// </summary>
    public static IEnumerable<Diagnostic> CheckApprovals(IEnumerable<ScriptSurface.Exposed> exposed, IReadOnlyList<ApprovedMember> approved, BuildConfiguration configuration)
        => Approvals.Check(exposed.Where(e => e.Decided).Select(e => e.ToDecided()).ToList(), approved, configuration.Name, "the source as Godot's generators register it for");

    /// <summary>SB055 for <paramref name="source"/> as built with <paramref name="result"/>'s files (tests).</summary>
    public static IEnumerable<Diagnostic> CheckApprovals(SourceSet source, GeneratorResult result, IReadOnlyList<ApprovedMember> approved)
    {
        var (built, trees, _) = source.AsBuilt(CSharpFiles(result));
        return CheckApprovals(ScriptSurface.NonPublic(built, trees).Concat(ScriptSurface.SecondSurface(built, trees)), approved, source.Configuration);
    }

    private static bool InFolder(INamedTypeSymbol type, string folder)
        => type.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal));

    private static IEnumerable<(string, string)> CSharpFiles(GeneratorResult result)
        => result.Files.Where(f => f.Key.EndsWith(SourceSet.GeneratedSuffix, StringComparison.Ordinal)).Select(f => (f.Key, f.Value));

    /// <summary>
    /// SB052's members, once each over every configuration: nonpublic members Godot registers for scripts, on classes the
    /// exported game has (<paramref name="shipped"/>; editor-only classes are left out).
    /// </summary>
    public static List<ScriptSurface.Exposed> Shipped(IEnumerable<List<ScriptSurface.Exposed>> exposed, CSharpCompilation shipped)
        => exposed.SelectMany(e => e)
            .Where(e => shipped.GetTypeByMetadataName(MetadataName(e.Type)) != null)
            .DistinctBy(e => (MetadataName(e.Type), e.Member.Name, e.Member.Locations.FirstOrDefault()?.GetLineSpan().ToString()))
            .ToList();

    private static string MetadataName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var t = type.ContainingType; t != null; t = t.ContainingType) name = t.MetadataName + "+" + name;
        return type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + name : name;
    }

    /// <summary>SB050: an error in the source, with the generated files and Godot's generators, as a build configuration compiles it.</summary>
    public static IEnumerable<Diagnostic> CheckCompiles(SourceSet source, IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> errors)
    {
        foreach (var e in errors.Take(10))
        {
            var span = e.Location.GetLineSpan();
            yield return new Diagnostic(Severity.Error, "SB050",
                $"the {source.Configuration.Name} build does not compile for the analysis: {e.Id} {e.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}",
                e.Location.IsInSource ? $"{span.Path}:{span.StartLinePosition.Line + 1}" : null);
        }
        if (errors.Count > 10)
            yield return new Diagnostic(Severity.Error, "SB050", $"... and {errors.Count - 10} more error(s) in the {source.Configuration.Name} build.");
    }

    /// <summary>SB050 for <paramref name="result"/>'s source as built (tests).</summary>
    public static IEnumerable<Diagnostic> CheckCompiles(SourceSet source, GeneratorResult result)
    {
        var (built, _, godot) = source.AsBuilt(CSharpFiles(result));
        return CheckCompiles(source, SourceSet.ErrorsOf(built, godot));
    }

    /// <summary>
    /// SB051: a build configuration gives other outputs than the editor build (a script member under #if TOOLS, say):
    /// the committed files would not match what that build compiles.
    /// </summary>
    public static IEnumerable<Diagnostic> CheckSameOutput(GeneratorResult editor, GeneratorResult other, BuildConfiguration configuration)
    {
        foreach (var path in editor.Files.Keys.Union(other.Files.Keys).OrderBy(p => p, StringComparer.Ordinal))
        {
            editor.Files.TryGetValue(path, out var a);
            other.Files.TryGetValue(path, out var b);
            if (a == b) continue;
            yield return new Diagnostic(Severity.Error, "SB051", a == null ? $"only the {configuration.Name} build generates {path}."
                : b == null ? $"the {configuration.Name} build does not generate {path}: keep script members out of #if TOOLS."
                : $"{path} differs in the {configuration.Name} build: keep script members out of #if TOOLS.", path);
        }
        foreach (var code in other.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.ToString())
                     .Except(editor.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.ToString())))
            yield return new Diagnostic(Severity.Error, "SB051", $"only in the {configuration.Name} build: {code}");
    }

    public static GeneratorResult Run(SourceSet source, AnalyzerOptions options, IEnumerable<IScriptTarget> targets, string addonRelative = AddonRelative)
    {
        var analyzer = new Analyzer(source, options);
        var model = analyzer.Run();
        var diagnostics = analyzer.Diagnostics.ToList();
        var files = CSharpBindingEmitter.Emit(model, addonRelative);
        foreach (var (path, text) in SignalEmitters.Emit(source.Compilation, addonRelative)) files[path] = text;
        foreach (var target in targets)
        {
            diagnostics.AddRange(target.Validate(model, analyzer));
            foreach (var (path, text) in target.Emit(model)) files[path] = text;
        }
        return new GeneratorResult(model, diagnostics, files, addonRelative);
    }

    /// <summary>What differs between the outputs and the disk: missing, different, or generated files nothing writes now.</summary>
    public static List<string> Compare(string root, GeneratorResult result)
    {
        var problems = new List<string>();
        foreach (var (path, text) in result.Files)
        {
            var full = Path.Combine(root, path);
            if (!File.Exists(full)) problems.Add($"{path} is missing");
            else if (File.ReadAllText(full).Replace("\r\n", "\n") != text) problems.Add($"{path} is out of date");
        }
        foreach (var path in GeneratedOnDisk(root, result.AddonRelative))
            if (!result.Files.ContainsKey(path)) problems.Add($"{path} is generated but nothing generates it now (delete it)");
        return problems;
    }

    /// <summary>Writes every output that differs and deletes stale generated files; returns what changed.</summary>
    public static List<string> Write(string root, GeneratorResult result)
    {
        var changes = new List<string>();
        foreach (var (path, text) in result.Files)
        {
            var full = Path.Combine(root, path);
            if (File.Exists(full) && File.ReadAllText(full).Replace("\r\n", "\n") == text) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
            changes.Add($"wrote {path}");
        }
        foreach (var path in GeneratedOnDisk(root, result.AddonRelative).Where(p => !result.Files.ContainsKey(p)))
        {
            File.Delete(Path.Combine(root, path));
            changes.Add($"deleted {path}");
        }
        return changes;
    }

    private static IEnumerable<string> GeneratedOnDisk(string root, string addonRelative)
    {
        var dir = Path.Combine(root, addonRelative, SourceSet.GeneratedFolder);
        if (!Directory.Exists(dir)) return Enumerable.Empty<string>();
        return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(SourceSet.GeneratedSuffix, StringComparison.Ordinal) || f.EndsWith(SourceSet.GeneratedSuffix + ".uid", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'));
    }
}
