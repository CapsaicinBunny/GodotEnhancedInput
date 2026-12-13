using BindingGenerator.Targets;

namespace BindingGenerator.Core;

internal sealed record GeneratorResult(ApiModel Model, IReadOnlyList<Diagnostic> Diagnostics, SortedDictionary<string, string> Files, string AddonRelative);

/// <summary>Analysis, then every output (the C# bindings and each target's files), then the comparison with the disk.</summary>
internal static class Generator
{
    public const string AddonRelative = "addons/godot_enhanced_input";

    public static GeneratorResult Run(string root, AnalyzerOptions options, IEnumerable<IScriptTarget> targets, string addonRelative = AddonRelative)
    {
        var source = SourceSet.Load(root, addonRelative);
        return Run(source, options, targets, addonRelative);
    }

    public static GeneratorResult Run(SourceSet source, AnalyzerOptions options, IEnumerable<IScriptTarget> targets, string addonRelative = AddonRelative)
    {
        var analyzer = new Analyzer(source, options);
        var model = analyzer.Run();
        var diagnostics = analyzer.Diagnostics.ToList();
        var files = CSharpBindingEmitter.Emit(model, addonRelative);
        foreach (var target in targets)
        {
            diagnostics.AddRange(target.Validate(model, analyzer));
            foreach (var (path, text) in target.Emit(model)) files[path] = text;
        }
        StageCatalog.Emit(StageCatalog.Read(source, diagnostics), addonRelative, files);
        DiagnosticCatalog.Emit(DiagnosticCatalog.Read(source, diagnostics), addonRelative, files);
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
