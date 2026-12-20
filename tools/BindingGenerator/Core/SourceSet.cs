using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// One of the plugin's build configurations: the compiler symbols and language settings Godot.NET.Sdk gives
/// GodotEnhancedInput.csproj for it. The generator analyzes the editor build and checks that the export builds give the
/// same output; a generator test reads the real values from MSBuild and fails when these drift from them. Platform symbols
/// (GODOT_LINUXBSD, GODOT_PC, ...) are left out: they change with the machine and the plugin does not use them.
/// </summary>
internal sealed record BuildConfiguration(string Name, IReadOnlyList<string> Symbols)
{
    /// <summary>What every configuration defines (Godot 4.8).</summary>
    public static readonly IReadOnlyList<string> Godot = new[]
    {
        "GODOT", "GODOT4", "GODOT4_8", "GODOT4_8_0", "GODOT4_OR_GREATER", "GODOT4_0_OR_GREATER", "GODOT4_1_OR_GREATER",
        "GODOT4_2_OR_GREATER", "GODOT4_3_OR_GREATER", "GODOT4_4_OR_GREATER", "GODOT4_5_OR_GREATER", "GODOT4_6_OR_GREATER",
        "GODOT4_7_OR_GREATER", "GODOT4_8_OR_GREATER", "GODOT4_8_0_OR_GREATER", "TRACE",
    };

    /// <summary>The editor build (Debug): every file, editor code included. The analysis reads this one.</summary>
    public static readonly BuildConfiguration Editor = new("Debug", Godot.Concat(new[] { "DEBUG", "TOOLS" }).ToArray());

    public static readonly BuildConfiguration ExportDebug = new("ExportDebug", Godot.Concat(new[] { "EXPORTDEBUG", "DEBUG" }).ToArray());

    public static readonly BuildConfiguration ExportRelease = new("ExportRelease", Godot.Concat(new[] { "EXPORTRELEASE" }).ToArray());

    public static readonly IReadOnlyList<BuildConfiguration> All = new[] { Editor, ExportDebug, ExportRelease };

    /// <summary>The project's LangVersion (Godot.NET.Sdk sets it), Nullable (unset: off) and AllowUnsafeBlocks (off).</summary>
    public const LanguageVersion Language = LanguageVersion.CSharp14;
    public const NullableContextOptions Nullable = NullableContextOptions.Disable;
    public const bool AllowUnsafe = false;

    public static bool IsPlatformSymbol(string symbol)
        => symbol.StartsWith("GODOT_", StringComparison.Ordinal);
}

/// <summary>
/// The plugin's hand-written C# source, compiled with Roslyn against Godot's C# API (no build, no MSBuild). Generated
/// binding files are left out: the analysis works from what people wrote and decides what the generated files must be.
/// Godot's own source generators do not run here, so their members (signal events, MethodName tables) are missing from
/// <see cref="Compilation"/>; the symbols the analysis reads do not depend on them. <see cref="AsBuilt"/> runs Godot's
/// generators (from the Godot.SourceGenerators package of the plugin's Godot version) for the checks that need them: the
/// build compiles with no error, and what Godot registers for scripts.
/// </summary>
internal sealed class SourceSet
{
    public const string GeneratedFolder = "Generated";
    public const string GeneratedSuffix = ".g.cs";

    public CSharpCompilation Compilation { get; }

    /// <summary>
    /// The game assembly's other hand-written files, outside the plugin's folder (the demo, the samples): not analyzed
    /// for bindings, but compiled with the plugin in <see cref="AsBuilt"/>, so the build checks (SB050) and what Godot
    /// registers for scripts (SB052, SB055) cover the whole assembly a game builds.
    /// </summary>
    public IReadOnlyList<SyntaxTree> Others { get; }

    public string Root { get; }
    public string AddonDirectory { get; }
    public BuildConfiguration Configuration { get; }

    private SourceSet(CSharpCompilation compilation, string root, string addon, BuildConfiguration configuration, IReadOnlyList<SyntaxTree>? others = null)
    {
        Compilation = compilation;
        Others = others ?? Array.Empty<SyntaxTree>();
        Configuration = configuration;
        Root = root;
        AddonDirectory = addon;
    }

    /// <summary>The plugin under <paramref name="root"/> (the repository).</summary>
    public static SourceSet Load(string root, string addonRelative = "addons/godot_enhanced_input", BuildConfiguration? configuration = null)
    {
        var addon = Path.Combine(root, addonRelative);
        if (!Directory.Exists(addon)) throw new DirectoryNotFoundException($"No plugin source at {addon}.");
        var files = Directory.EnumerateFiles(addon, "*.cs", SearchOption.AllDirectories)
            .Where(f => !IsGenerated(f))
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => (Path: Path.GetRelativePath(root, f).Replace('\\', '/'), Text: File.ReadAllText(f)));
        var set = FromSources(files, root, addon, configuration);
        var addonPrefix = addonRelative.TrimEnd('/') + "/";
        var others = GameFiles(root)
            .Where(f => !f.StartsWith(addonPrefix, StringComparison.Ordinal))
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, f)), ParseOptions(set.Configuration), f))
            .ToList();
        return new SourceSet(set.Compilation, set.Root, set.AddonDirectory, set.Configuration, others);
    }

    /// <summary>Folders of the repository that GodotEnhancedInput.csproj leaves out of the game's assembly.</summary>
    public static readonly IReadOnlyList<string> NotCompiled = new[] { "GodotEnhancedInput.Tests", "tools", "bin", "obj" };

    /// <summary>
    /// Every C# file GodotEnhancedInput.csproj compiles into the game's assembly, relative to <paramref name="root"/>:
    /// every <c>*.cs</c> but under <see cref="NotCompiled"/> (top-level folders) or a folder whose name starts with a dot
    /// (the SDK's default exclusion, .godot among them). A generator test compares this with MSBuild's Compile items.
    /// </summary>
    public static List<string> GameFiles(string root)
        => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => f.Split('/') is var parts && !NotCompiled.Contains(parts[0]) && !parts[..^1].Any(p => p.StartsWith('.')))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Sources given directly (tests).</summary>
    public static SourceSet FromSources(IEnumerable<(string Path, string Text)> sources, string root = "", string addon = "",
        BuildConfiguration? configuration = null)
    {
        configuration ??= BuildConfiguration.Editor;
        var trees = sources.Select(s => CSharpSyntaxTree.ParseText(s.Text, ParseOptions(configuration), s.Path)).ToList();
        var compilation = CSharpCompilation.Create("GodotEnhancedInput", trees, References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: BuildConfiguration.Nullable,
                allowUnsafe: BuildConfiguration.AllowUnsafe));
        return new SourceSet(compilation, root, addon, configuration);
    }

    private static CSharpParseOptions ParseOptions(BuildConfiguration configuration)
        => new(BuildConfiguration.Language, preprocessorSymbols: configuration.Symbols);

    /// <summary>
    /// The compilation as the real build sees it: with the files the generator writes (<paramref name="generated"/>) and
    /// what Godot's own C# source generators (the plugin's Godot version, from Godot.SourceGenerators) add to it: the
    /// MethodName/PropertyName/SignalName tables, signal events, and the method and property lists Godot registers for
    /// scripts. Also returns those generators' diagnostics.
    /// </summary>
    public (CSharpCompilation Compilation, IReadOnlyList<SyntaxTree> GodotTrees, IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> GodotDiagnostics)
        AsBuilt(IEnumerable<(string Path, string Text)> generated)
    {
        var withGenerated = Compilation.AddSyntaxTrees(generated.Select(g => CSharpSyntaxTree.ParseText(g.Text, ParseOptions(Configuration), g.Path)))
            .AddSyntaxTrees(Others);
        var options = new BuildOptions(new Dictionary<string, string>
        {
            ["build_property.GodotProjectDir"] = string.IsNullOrEmpty(Root) ? Path.GetTempPath() : Root,
            ["build_property.IsGodotToolsProject"] = "false",
            ["build_property.GodotDisabledSourceGenerators"] = "",
        });
        GeneratorDriver driver = CSharpGeneratorDriver.Create(GodotGenerators().Select(g => g), parseOptions: ParseOptions(Configuration), optionsProvider: options);
        driver = driver.RunGeneratorsAndUpdateCompilation(withGenerated, out var output, out var diagnostics);
        var trees = driver.GetRunResult().GeneratedTrees;
        return ((CSharpCompilation)output, trees, diagnostics);
    }

    private static IReadOnlyList<ISourceGenerator>? _godotGenerators;

    private static IReadOnlyList<ISourceGenerator> GodotGenerators()
    {
        if (_godotGenerators != null) return _godotGenerators;
        var path = Path.Combine(AppContext.BaseDirectory, "Godot.SourceGenerators.dll");
        if (!File.Exists(path)) throw new FileNotFoundException("Godot.SourceGenerators.dll is missing next to the generator (restore its packages).", path);
        var assembly = System.Reflection.Assembly.LoadFrom(path);
        var list = new List<ISourceGenerator>();
        // Its code fixes need Roslyn's workspaces, which the tool leaves out: only the generators are loaded.
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
        foreach (var type in types.Where(t => !t.IsAbstract && t.GetCustomAttributes(typeof(GeneratorAttribute), false).Length > 0))
        {
            var instance = Activator.CreateInstance(type);
            if (instance is IIncrementalGenerator incremental) list.Add(incremental.AsSourceGenerator());
            else if (instance is ISourceGenerator source) list.Add(source);
        }
        return _godotGenerators = list;
    }

    private sealed class BuildOptions(Dictionary<string, string> global) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider
    {
        private static readonly Options Empty = new(new Dictionary<string, string>());
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GlobalOptions { get; } = new Options(global);
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;
        public override Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;

        private sealed class Options(Dictionary<string, string> values) : Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
        }
    }

    /// <summary>The errors of the compilation as built (<see cref="AsBuilt"/>): none, for source the real build compiles.</summary>
    public static IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> ErrorsOf(CSharpCompilation built, IEnumerable<Microsoft.CodeAnalysis.Diagnostic> godot)
        => godot.Concat(built.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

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
