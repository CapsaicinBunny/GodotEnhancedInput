using BindingGenerator.Targets;

namespace BindingGenerator.Core;

internal sealed record GeneratorResult(ApiModel Model, IReadOnlyList<Diagnostic> Diagnostics, SortedDictionary<string, string> Files, string AddonRelative);

/// <summary>Analysis, then every output (the C# bindings and each target's files), then the comparison with the disk.</summary>
internal static class Generator
{
    public const string AddonRelative = "addons/godot_enhanced_input";

    /// <summary>
    /// The plugin in the repository: analyzed as the editor build, then checked as every build configuration (each must
    /// compile with no error but Godot's generated members, and the export builds must give the same output).
    /// </summary>
    public static GeneratorResult Run(string root, AnalyzerOptions options, IEnumerable<IScriptTarget> targets, string addonRelative = AddonRelative)
    {
        var targetList = targets.ToList();
        var editor = SourceSet.Load(root, addonRelative, BuildConfiguration.Editor);
        var result = Run(editor, options, targetList, addonRelative);
        // The configurations are independent: checked side by side (Roslyn compilations are safe to read in parallel).
        var checks = BuildConfiguration.All.Select(configuration => Task.Run(() =>
        {
            if (configuration == BuildConfiguration.Editor) return CheckCompiles(editor, result).ToList();
            var source = SourceSet.Load(root, addonRelative, configuration);
            var other = Run(source, options, targetList, addonRelative);
            return CheckCompiles(source, other).Concat(CheckSameOutput(result, other, configuration)).ToList();
        })).ToArray();
        var diagnostics = (List<Diagnostic>)result.Diagnostics;
        foreach (var check in checks) diagnostics.AddRange(check.GetAwaiter().GetResult());
        return result;
    }

    /// <summary>
    /// SB050: an error in the source, with the C# files <paramref name="result"/> generates, as a build configuration
    /// compiles it (Godot's generated members stood in for).
    /// </summary>
    public static IEnumerable<Diagnostic> CheckCompiles(SourceSet source, GeneratorResult result)
    {
        var errors = source.CompileErrors(result.Files.Where(f => f.Key.EndsWith(SourceSet.GeneratedSuffix, StringComparison.Ordinal))
            .Select(f => (f.Key, f.Value)));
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
