using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// The plugin's hand-written C# source, compiled with Roslyn against Godot's C# API (no build, no MSBuild). Generated
/// binding files are left out: the analysis works from what people wrote and decides what the generated files must be.
/// Godot's own source generators do not run here, so their members (signal events, MethodName tables) are missing and
/// the compilation has errors about them; the symbols the analysis reads do not depend on them.
/// </summary>
internal sealed class SourceSet
{
    public const string GeneratedFolder = "Generated";
    public const string GeneratedSuffix = ".g.cs";

    public CSharpCompilation Compilation { get; }
    public string Root { get; }
    public string AddonDirectory { get; }

    private SourceSet(CSharpCompilation compilation, string root, string addon)
    {
        Compilation = compilation;
        Root = root;
        AddonDirectory = addon;
    }

    /// <summary>The plugin under <paramref name="root"/> (the repository).</summary>
    public static SourceSet Load(string root, string addonRelative = "addons/godot_enhanced_input")
    {
        var addon = Path.Combine(root, addonRelative);
        if (!Directory.Exists(addon)) throw new DirectoryNotFoundException($"No plugin source at {addon}.");
        var files = Directory.EnumerateFiles(addon, "*.cs", SearchOption.AllDirectories)
            .Where(f => !IsGenerated(f))
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Path: Path.GetRelativePath(root, f).Replace('\\', '/'), Text: File.ReadAllText(f)));
        return FromSources(files, root, addon);
    }

    /// <summary>Sources given directly (tests).</summary>
    public static SourceSet FromSources(IEnumerable<(string Path, string Text)> sources, string root = "", string addon = "")
    {
        // TOOLS: the editor build, which compiles every file; the analysis sees the whole API.
        var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: new[] { "TOOLS", "DEBUG", "GODOT", "GODOT4" });
        var trees = sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, options, s.Path)).ToList();
        var compilation = CSharpCompilation.Create("GodotEnhancedInput", trees, References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable,
                allowUnsafe: true));
        return new SourceSet(compilation, root, addon);
    }

    public static bool IsGenerated(string path)
        => path.EndsWith(GeneratedSuffix, StringComparison.Ordinal)
           && path.Replace('\\', '/').Contains("/" + GeneratedFolder + "/", StringComparison.Ordinal);

    private static IReadOnlyList<MetadataReference>? _references;

    // The .NET runtime's assemblies, and Godot's from the tool's own output (its package references put them there).
    private static IReadOnlyList<MetadataReference> References()
    {
        if (_references != null) return _references;
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is var n && (n.StartsWith("System", StringComparison.Ordinal)
                                                         || n.StartsWith("Microsoft.", StringComparison.Ordinal) && !n.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
                                                         || n is "mscorlib.dll" or "netstandard.dll"))
            .ToList();
        foreach (var godot in new[] { "GodotSharp.dll", "GodotSharpEditor.dll" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, godot);
            if (!File.Exists(path)) throw new FileNotFoundException($"{godot} is missing next to the generator (restore its packages).", path);
            paths.Add(path);
        }
        return _references = paths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();
    }
}
