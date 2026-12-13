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
/// <see cref="Compilation"/>; the symbols the analysis reads do not depend on them. <see cref="CompileErrors"/> adds
/// stand-ins for those members and returns every error that is left, which the check requires to be none.
/// </summary>
internal sealed class SourceSet
{
    public const string GeneratedFolder = "Generated";
    public const string GeneratedSuffix = ".g.cs";

    public CSharpCompilation Compilation { get; }
    public string Root { get; }
    public string AddonDirectory { get; }
    public BuildConfiguration Configuration { get; }

    private SourceSet(CSharpCompilation compilation, string root, string addon, BuildConfiguration configuration)
    {
        Compilation = compilation;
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
        return FromSources(files, root, addon, configuration);
    }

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
    /// The compilation's errors with the files the generator writes (<paramref name="generated"/>) and stand-ins for Godot's
    /// generated members added: none, for source the real build compiles. An error here means the analysis read
    /// something other than what the build compiles, or a generated file does not compile.
    /// </summary>
    public IReadOnlyList<Microsoft.CodeAnalysis.Diagnostic> CompileErrors(IEnumerable<(string Path, string Text)> generated)
    {
        var withGenerated = Compilation.AddSyntaxTrees(generated.Select(g => CSharpSyntaxTree.ParseText(g.Text, ParseOptions(Configuration), g.Path)));
        return withGenerated.AddSyntaxTrees(GodotGeneratedMembers.For(withGenerated, ParseOptions(Configuration)))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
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
